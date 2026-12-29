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
        internal static bool UsesNativeImmunivax { get; private set; }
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
            if (provider == null || !provider.IsEnabled)
                return;
            string version = provider.Manifest.ModVersion;
            bool workshopAdapter = version == "2026.12.03.2" || version == "2026.12.03.5"
                || version == "2026.12.04.10" || version == "2026.12.17.1" || version == "2026.12.23.1"
                || version == "2026.12.25.1";
            UsesNativeImmunivax = workshopAdapter || version == "2026.11.30.1";
            if (!UsesNativeImmunivax && version != "2026.11.29.2")
            {
                PackagingMod.LogWarning("Unsupported Patent Medicine version for whole-case certification: "
                    + version);
                return;
            }

            try
            {
                harmony = mod.HarmonyInstance;
                PhagimycinCertificationPatches.CanLoad = ModReflect.StaticMethod<Func<GameItem, bool>>(
                    "MedicineCraftingbyKuon.BrandCertification", "CanLoad");

                string planner = UsesNativeImmunivax ? BatchAdapter : Machine;
                MethodBase commit = ModReflect.Target(planner, "Commit");
                targets.Add(commit);
                harmony.Patch(commit, prefix: new HarmonyMethod(typeof(PhagimycinCertificationPatches), "BeforeCommit"),
                    postfix: new HarmonyMethod(typeof(PhagimycinCertificationPatches), "AfterCommit"),
                    transpiler: new HarmonyMethod(typeof(PhagimycinCertificationPatches), "ReplacePowerCall"));

                MethodBase preview = ModReflect.Target(planner, "Preview");
                targets.Add(preview);
                harmony.Patch(preview, postfix: UsesNativeImmunivax ? null
                    : new HarmonyMethod(typeof(PhagimycinCertificationPatches), "AfterPreview"),
                    transpiler: new HarmonyMethod(typeof(PhagimycinCertificationPatches), "ExpandPreviewItems"));

                MethodBase extractPreview = ModReflect.Target(planner, "ExtractionPreview");
                targets.Add(extractPreview);
                harmony.Patch(extractPreview,
                    transpiler: new HarmonyMethod(typeof(PhagimycinCertificationPatches), "ExpandPreviewItems"));

                if (UsesNativeImmunivax)
                {
                    MethodBase reason = ModReflect.Target(Machine, "Reason");
                    targets.Add(reason);
                    harmony.Patch(reason, postfix: new HarmonyMethod(typeof(PhagimycinCertificationPatches), "AfterBatchReason"));
                }

                MethodBase filter = workshopAdapter
                    ? ModReflect.Target(BatchAdapter, "CanPlace", new[] { typeof(GameItem), typeof(GameItem) })
                    : ModReflect.Target(Machine, UsesNativeImmunivax ? "<.ctor>b__35_3" : "<.ctor>b__45_3",
                        new[] { typeof(GameItem), typeof(GameInventory) });
                targets.Add(filter);
                harmony.Patch(filter, postfix: new HarmonyMethod(typeof(PhagimycinCertificationPatches),
                    workshopAdapter ? "AllowCaseInTray" : "AllowCase"));
                PackagingMod.LogInfo("Whole-case patent medicine certification ready. Patent Medicine "
                    + version + ".");
            }
            catch (Exception error)
            {
                RemoveCertificationHooks();
                PackagingMod.LogError("Whole-case certification unavailable: " + error);
            }
        }

        internal void Disable()
        {
            ModHook.OnModAssetsLoaded -= OnAssetsLoaded;
            RemoveCertificationHooks();
            UsesNativeImmunivax = false;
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

        private static IEnumerable<CodeInstruction> ExpandPreviewItems(IEnumerable<CodeInstruction> source)
        {
            var instructions = new List<CodeInstruction>(source);
            MethodInfo target = AccessTools.PropertyGetter(typeof(GameInventory), "childItems");
            int index = SingleCall(instructions, target);
            instructions[index].opcode = OpCodes.Call;
            instructions[index].operand = AccessTools.DeclaredMethod(typeof(PhagimycinCertificationPatches), "GetPreviewItems");
            return instructions;
        }

        private static IEnumerable<CodeInstruction> ReplacePowerCall(IEnumerable<CodeInstruction> source)
        {
            var instructions = new List<CodeInstruction>(source);
            MethodInfo target = AccessTools.DeclaredMethod(typeof(PowerHelper), "DrawPowerSource");
            int index = SingleCall(instructions, target);
            CodeInstruction call = instructions[index];
            var batch = new CodeInstruction(OpCodes.Ldarg_1);
            batch.labels.AddRange(call.labels);
            call.labels.Clear();
            call.operand = AccessTools.DeclaredMethod(typeof(PhagimycinCertificationPatches), "ChangeCasesAndDrawPower");
            instructions.Insert(index, batch);
            return instructions;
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
