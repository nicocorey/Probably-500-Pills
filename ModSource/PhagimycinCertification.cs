using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace DreamDustPackaging
{
    internal sealed class PhagimycinCertification
    {
        private const string Machine = "MedicineCraftingbyKuon.CertificateMachine";
        private const string BatchAdapter = "MedicineCraftingbyKuon.CertifierBatchAdapter";
        private const string Batch = "MedicineCraftingbyKuon.CertifierBatch";
        private const string Mode = "MedicineCraftingbyKuon.CertificationMode";
        private Harmony harmony;
        private readonly List<MethodBase> targets = new List<MethodBase>();

        internal void Enable()
        {
            if (PackagingMod.PatentCompatibilityEnabled)
                ModHook.OnModAssetsLoaded += OnAssetsLoaded;
        }

        private void OnAssetsLoaded(LoadedMod mod)
        {
            if (mod.Manifest.ID != PackagingMod.Id)
                return;
            ModHook.OnModAssetsLoaded -= OnAssetsLoaded;
            LoadedMod provider = ModLoader.Mods.Find(m => m.Manifest.ID == PackagingMod.PatentMedicineId);
            if (!PackagingMod.PatentCompatibilityEnabled || provider == null || !provider.IsEnabled)
                return;
            string version = provider.Manifest.ModVersion;
            // Only these historical builds used compiler-generated tray filters. Never
            // guess a lambda number if a new provider changes or removes CanPlace.
            bool legacy = version == "2026.11.29.2";
            bool oldGithub = version == "2026.11.30.1";
            bool workshopAdapter = !legacy && !oldGithub;

            try
            {
                // Resolve every target before installing any patches. Commit must be
                // an instance method: the injected ldarg.1 is the batch, not 'this'.
                Type batch = legacy ? null : RequiredType(Batch);
                MethodBase commit = legacy ? ModReflect.Target(Machine, "Commit")
                    : BatchMethod(BatchAdapter, "Commit", false, typeof(bool), batch);
                MethodBase preview = legacy ? ModReflect.Target(Machine, "Preview")
                    : BatchMethod(BatchAdapter, "Preview", false, batch, RequiredType(Mode));
                MethodBase extractPreview = legacy ? ModReflect.Target(Machine, "ExtractionPreview")
                    : BatchMethod(BatchAdapter, "ExtractionPreview", false, batch);
                MethodBase reason = legacy ? null : BatchMethod(Machine, "Reason", true, typeof(string), batch);
                MethodBase filter = workshopAdapter
                    ? BatchMethod(BatchAdapter, "CanPlace", true, typeof(bool), typeof(GameItem), typeof(GameItem))
                    : BatchMethod(Machine, oldGithub ? "<.ctor>b__35_3" : "<.ctor>b__45_3", false,
                        typeof(bool), typeof(GameItem), typeof(GameInventory));
                harmony = mod.HarmonyInstance;
                PhagimycinCertificationPatches.CanLoad = ModReflect.StaticMethod<Func<GameItem, bool>>(
                    "MedicineCraftingbyKuon.BrandCertification", "CanLoad");
                if (PhagimycinCertificationPatches.CanLoad == null)
                    throw new InvalidOperationException("Missing BrandCertification.CanLoad(GameItem).");

                targets.Add(commit);
                harmony.Patch(commit, prefix: new HarmonyMethod(typeof(PhagimycinCertificationPatches), "BeforeCommit"),
                    postfix: new HarmonyMethod(typeof(PhagimycinCertificationPatches), "AfterCommit"),
                    transpiler: new HarmonyMethod(typeof(PhagimycinCertificationPatches),
                        legacy ? "ReplacePowerCall" : "ValidateAndReplacePowerCall"));

                targets.Add(preview);
                harmony.Patch(preview, postfix: !legacy ? null
                    : new HarmonyMethod(typeof(PhagimycinCertificationPatches), "AfterPreview"),
                    transpiler: new HarmonyMethod(typeof(PhagimycinCertificationPatches),
                        legacy ? "ExpandPreviewItems" : "ExpandTrayItems"));

                targets.Add(extractPreview);
                harmony.Patch(extractPreview,
                    transpiler: new HarmonyMethod(typeof(PhagimycinCertificationPatches),
                        legacy ? "ExpandPreviewItems" : "ExpandTrayItems"));

                if (reason != null)
                {
                    targets.Add(reason);
                    harmony.Patch(reason, postfix: new HarmonyMethod(typeof(PhagimycinCertificationPatches), "AfterBatchReason"));
                }

                // Open the tray last, only once both previews and the transaction are safe.
                targets.Add(filter);
                harmony.Patch(filter, postfix: new HarmonyMethod(typeof(PhagimycinCertificationPatches),
                    workshopAdapter ? "AllowCaseInTray" : "AllowCase"),
                    transpiler: workshopAdapter ? new HarmonyMethod(typeof(PhagimycinCertificationPatches),
                        "ValidateTrayFilter") : null);
                PackagingMod.LogInfo("Whole-case patent medicine certification ready. Patent Medicine "
                    + version + (workshopAdapter ? " (batch adapter detected)." : " (legacy adapter)."));
            }
            catch (Exception error)
            {
                RemoveCertificationHooks();
                PackagingMod.LogWarning("Whole-case certification and extraction unavailable (Patent Medicine "
                    + version + "). Loose doses and packaging remain available. " + error.GetBaseException().Message);
            }
        }

        private static Type RequiredType(string name)
        {
            Type type = ModReflect.FindType(name);
            if (type == null)
                throw new InvalidOperationException("Missing certification type: " + name);
            return type;
        }

        private static MethodInfo BatchMethod(string type, string name, bool isStatic, Type result, params Type[] args)
        {
            MethodInfo method = (MethodInfo)ModReflect.Target(type, name, args);
            if (method.IsStatic != isStatic || method.ReturnType != result || method.DeclaringType.FullName != type)
                throw new InvalidOperationException("Unexpected certification signature: " + type + "." + name);
            return method;
        }

        internal void Disable()
        {
            ModHook.OnModAssetsLoaded -= OnAssetsLoaded;
            RemoveCertificationHooks();
        }

        private void RemoveCertificationHooks()
        {
            for (int i = targets.Count - 1; i >= 0; i--)
                harmony.Unpatch(targets[i], HarmonyPatchType.All, harmony.Id);
            targets.Clear();
            PhagimycinCertificationPatches.CanLoad = null;
        }
    }

    internal static class PhagimycinCertificationPatches
    {
        internal static Func<GameItem, bool> CanLoad;

        private static void AllowCase(GameItem __0, GameItem ___machine, ref bool __result)
        {
            if (!__result && __0 != null && GeneralHelper.IsItemOwned(___machine, __0))
                __result = EligibleContents(__0) != null;
        }

        private static void AllowCaseInTray(GameItem __0, GameItem __1, ref bool __result)
        {
            // Retain CanPlace's machine, ownership and display-only checks for the outer case.
            if (!__result && __1 != null && __1 != __0 && !GeneralHelper.IsDisplayOnly(__1))
                AllowCase(__1, __0, ref __result);
        }

        private static GameInventory EligibleContents(GameItem box)
        {
            PackageSize spec = Package.FindBox(box.identifier);
            if (spec == null || !spec.Medicine.PatentMedicine || box.contentWindow == null
                || LockHelper.IsCurrentlyLocked(box))
                return null;

            var contents = box.contentWindow.childElement as PackagingInventory;
            if (contents == null || contents.childItems.Count == 0 || Package.Count(contents) > spec.Capacity)
                return null;
            foreach (GameItem item in contents.childItems)
                if (!spec.Medicine.MatchesItem(item.identifier) || !GeneralHelper.IsItemEffectivelyOwned(item)
                    || !CanLoad(item))
                    return null;
            return contents;
        }

        private static List<GameItem> GetPreviewItems(GameInventory drugs)
        {
            var items = new List<GameItem>();
            foreach (GameItem item in drugs.childItems)
            {
                GameInventory contents = EligibleContents(item);
                if (contents == null)
                    items.Add(item);
                else
                    items.AddRange(contents.childItems);
            }
            return items;
        }

        private static IEnumerable<CodeInstruction> ValidateTrayFilter(IEnumerable<CodeInstruction> source)
        {
            var code = new List<CodeInstruction>(source);
            int owned = RequireCall(code, 0, code.Count, "GeneralHelper", "IsItemOwned");
            int display = RequireCall(code, owned + 1, code.Count, "GeneralHelper", "IsDisplayOnly");
            RequireCall(code, display + 1, code.Count, "MedicineCraftingbyKuon.BrandCertification", "CanLoad");
            return code;
        }

        private static IEnumerable<CodeInstruction> ExpandTrayItems(IEnumerable<CodeInstruction> source)
        {
            return ExpandItems(source, true);
        }

        private static IEnumerable<CodeInstruction> ExpandPreviewItems(IEnumerable<CodeInstruction> source)
        {
            return ExpandItems(source, false);
        }

        private static IEnumerable<CodeInstruction> ExpandItems(IEnumerable<CodeInstruction> source, bool requireTray)
        {
            var instructions = new List<CodeInstruction>(source);
            MethodInfo target = AccessTools.PropertyGetter(typeof(GameInventory), "childItems");
            int index = SingleCall(instructions, target);
            if (requireTray)
            {
                FieldInfo tray = index > 0 ? instructions[index - 1].operand as FieldInfo : null;
                if (tray == null || instructions[index - 1].opcode != OpCodes.Ldfld || tray.Name != "drugs"
                    || tray.DeclaringType.FullName != "MedicineCraftingbyKuon.CertifierBatchAdapter"
                    || !typeof(GameInventory).IsAssignableFrom(tray.FieldType))
                    throw new InvalidOperationException("Preview no longer reads the medicine tray.");
            }
            instructions[index].opcode = OpCodes.Call;
            instructions[index].operand = AccessTools.DeclaredMethod(typeof(PhagimycinCertificationPatches), "GetPreviewItems");
            return instructions;
        }

        private static IEnumerable<CodeInstruction> ReplacePowerCall(IEnumerable<CodeInstruction> source)
        {
            return InjectCaseChange(source, false);
        }

        private static IEnumerable<CodeInstruction> ValidateAndReplacePowerCall(IEnumerable<CodeInstruction> source)
        {
            return InjectCaseChange(source, true);
        }

        private static IEnumerable<CodeInstruction> InjectCaseChange(IEnumerable<CodeInstruction> source, bool checkBatch)
        {
            var instructions = new List<CodeInstruction>(source);
            MethodInfo target = AccessTools.DeclaredMethod(typeof(PowerHelper), "DrawPowerSource");
            int index = SingleCall(instructions, target);
            if (checkBatch)
                ValidateBatchCommit(instructions, index);
            CodeInstruction call = instructions[index];
            var batch = new CodeInstruction(OpCodes.Ldarg_1);
            batch.labels.AddRange(call.labels);
            call.labels.Clear();
            call.operand = AccessTools.DeclaredMethod(typeof(PhagimycinCertificationPatches), "ChangeCasesAndDrawPower");
            instructions.Insert(index, batch);
            return instructions;
        }

        // Inspect the actual instructions Harmony is about to use, including changes
        // from other mods. Do not depend on IL offsets or generated closure names.
        private static void ValidateBatchCommit(List<CodeInstruction> code, int power)
        {
            const string brand = "MedicineCraftingbyKuon.BrandCertification";
            const string supplies = "MedicineCraftingbyKuon.CertificationSupplies";
            const string adapter = "MedicineCraftingbyKuon.CertifierBatchAdapter";
            FieldInfo cost = power > 0 ? code[power - 1].operand as FieldInfo : null;
            if (cost == null || cost.Name != "Power" || cost.FieldType != typeof(int)
                || cost.DeclaringType.FullName != "MedicineCraftingbyKuon.CertifierBatch"
                || code[power - 1].opcode != OpCodes.Ldfld || power + 1 >= code.Count || !code[power + 1].IsStloc())
                throw new InvalidOperationException("Unexpected certification power cost or success flag.");
            int stamp = RequireCall(code, 0, power, brand, "Stamp");
            RequireCall(code, 0, power, brand, "TakeIsotope");
            int stock = RequireCall(code, stamp + 1, power, adapter, "SetExtractionStock");
            RequireCall(code, stock + 1, power, supplies, "SetCount");

            bool validItems = false;
            for (int i = 0; i < stamp; i++)
            {
                FieldInfo field = code[i].operand as FieldInfo;
                if (field == null || field.Name != "Items" || code[i].opcode != OpCodes.Ldfld
                    || field.DeclaringType.FullName != "MedicineCraftingbyKuon.CertifierBatch")
                    continue;
                Type list = field.FieldType;
                if (!list.IsGenericType || list.GetGenericTypeDefinition() != typeof(List<>))
                    break;
                Type entry = list.GetGenericArguments()[0];
                if (!entry.IsGenericType || entry.GetGenericTypeDefinition() != typeof(ValueTuple<,>))
                    break;
                Type[] pair = entry.GetGenericArguments();
                validItems = pair[0] == typeof(GameItem)
                    && pair[1].FullName == "MedicineCraftingbyKuon.CertificateWork";
                break;
            }
            if (!validItems)
                throw new InvalidOperationException("Unexpected CertifierBatch.Items layout.");

            // A failed power draw must still be inside the provider's rollback region.
            int undo = RequireCall(code, power + 1, code.Count, "System.Action", "Invoke");
            int finallyStart = -1;
            for (int i = power + 1; i <= undo; i++)
                foreach (ExceptionBlock block in code[i].blocks)
                    if (block.blockType == ExceptionBlockType.BeginFinallyBlock)
                        finallyStart = i;
            if (finallyStart < 0 || finallyStart >= undo || !code[finallyStart].IsLdloc()
                || code[finallyStart].LocalIndex() != code[power + 1].LocalIndex()
                || (code[finallyStart + 1].opcode != OpCodes.Brtrue && code[finallyStart + 1].opcode != OpCodes.Brtrue_S))
                throw new InvalidOperationException("Missing certification rollback after power draw.");
            int restore = RequireCall(code, undo + 1, code.Count, supplies, "SetCount");
            RequireCall(code, restore + 1, code.Count, adapter, "SetExtractionStock");
        }

        private static int RequireCall(List<CodeInstruction> code, int start, int end, string owner, string name)
        {
            for (int i = start; i < end; i++)
            {
                MethodInfo method = code[i].operand as MethodInfo;
                if (method != null && (code[i].opcode == OpCodes.Call || code[i].opcode == OpCodes.Callvirt)
                    && method.Name == name && method.DeclaringType.FullName == owner)
                    return i;
            }
            throw new InvalidOperationException("Missing or reordered certification call: " + owner + "." + name);
        }

        private static int SingleCall(List<CodeInstruction> instructions, MethodInfo target)
        {
            int index = -1;
            for (int i = 0; i < instructions.Count; i++)
                if (target != null && Equals(instructions[i].operand, target)
                    && (instructions[i].opcode == OpCodes.Call || instructions[i].opcode == OpCodes.Callvirt))
                {
                    if (index >= 0)
                        throw new InvalidOperationException("Certification hook has multiple matches: " + target);
                    index = i;
                }
            if (index < 0)
                throw new InvalidOperationException("Certification hook is missing: " + target);
            return index;
        }

        private static IEnumerable<GameItem> PlannedDrugs(object batch)
        {
            // The newer adapter records (GameItem, CertificateWork) for each planned dose.
            foreach (object entry in ModReflect.Get<IEnumerable>(batch, "Items"))
            {
                var drug = entry as GameItem;
                if (drug == null)
                    drug = (GameItem)((ITuple)entry)[0];
                yield return drug;
            }
        }

        private static bool WholeCasesPlanned(object batch)
        {
            var planned = new HashSet<GameItem>(PlannedDrugs(batch));
            var checkedBoxes = new HashSet<GameItem>();
            foreach (GameItem pill in planned)
            {
                GameItem box = ParentCase(pill);
                PackageSize spec = box == null ? null : Package.FindBox(box.identifier);
                if (spec == null || spec.Medicine.ItemId != Package.UnlicensedPhagimycin || !checkedBoxes.Add(box))
                    continue;
                var contents = (GameInventory)box.contentWindow.childElement;
                foreach (GameItem tablet in contents.childItems)
                    if (!planned.Contains(tablet))
                        return false;
            }
            return true;
        }

        private static void AfterPreview(object __result)
        {
            if (__result != null && string.IsNullOrEmpty(ModReflect.Get<string>(__result, "Reason"))
                && !WholeCasesPlanned(__result))
                ModReflect.Set(__result, "Reason", PackagingMod.Text("certifier_partial_phagimycin_case"));
        }

        private static void AfterBatchReason(object __0, ref string __result)
        {
            if (__result == null && !WholeCasesPlanned(__0))
                __result = PackagingMod.Text("certifier_partial_phagimycin_case");
        }

        private static bool BeforeCommit(object __0)
        {
            return WholeCasesPlanned(__0);
        }

        private static GameItem ParentCase(GameItem pill)
        {
            var contents = pill.parentInventory as PackagingInventory;
            return contents == null ? null : GraphUtils.FindParentType<GameItem>(contents, null, null);
        }

        private static bool ChangeCasesAndDrawPower(GameItem battery, int power, object batch)
        {
            // This call is inside the original Commit try/finally, after Stamp and before success is recorded.
            var changed = new Dictionary<GameItem, bool>();
            bool committed = false;
            try
            {
                foreach (GameItem pill in PlannedDrugs(batch))
                {
                    GameItem box = ParentCase(pill);
                    PackageSize before = box == null ? null : Package.FindBox(box.identifier);
                    if (before == null || before.Medicine.ItemId != Package.UnlicensedPhagimycin)
                        continue;

                    var contents = (GameInventory)box.contentWindow.childElement;
                    if (pill.identifier == Package.UnlicensedPhagimycin)
                        continue;
                    foreach (GameItem tablet in contents.childItems)
                        if (tablet.identifier != Package.LicensedPhagimycin)
                            return false;

                    PackageSize after = Package.PhagimycinCounterpart(before, true);
                    if (after == null || !DirectoryMaster.Has<GameItem>(after.Id))
                        return false;
                    bool sealedCase = box.IsTag(Package.FactorySealTag);
                    changed.Add(box, sealedCase);
                    Package.ChangePhagimycinCase(box, after, sealedCase);
                }

                committed = PowerHelper.DrawPowerSource(battery, power);
                return committed;
            }
            finally
            {
                if (!committed)
                    foreach (KeyValuePair<GameItem, bool> entry in changed)
                    {
                        PackageSize spec = Package.PhagimycinCounterpart(Package.FindBox(entry.Key.identifier), false);
                        Package.ChangePhagimycinCase(entry.Key, spec, entry.Value);
                    }
            }
        }

        private static void AfterCommit(object __0, bool __result)
        {
            if (!__result)
                return;
            var refreshed = new HashSet<GameItem>();
            foreach (GameItem pill in PlannedDrugs(__0))
            {
                GameItem box = ParentCase(pill);
                if (box != null && box.contentWindow != null && refreshed.Add(box))
                    Package.RefreshMedicineTypes(box, (GameInventory)box.contentWindow.childElement);
            }
        }
    }
}
