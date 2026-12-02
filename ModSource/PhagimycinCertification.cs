using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace DreamDustPackaging
{
    internal sealed class PhagimycinCertification
    {
        private const string Machine = "MedicineCraftingbyKuon.CertificateMachine";
        private Harmony harmony;
        private readonly List<MethodBase> targets = new List<MethodBase>();

        internal void Enable()
        {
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
            if (provider.Manifest.ModVersion != "2026.11.29.2")
            {
                UnityEngine.Debug.LogWarning("[DreamDustPackaging] Whole-case certification supports Patent Medicine 2026.11.29.2.");
                return;
            }

            try
            {
                harmony = mod.HarmonyInstance;
                PhagimycinCertificationPatches.CanLoad = ModReflect.StaticMethod<Func<GameItem, bool>>(
                    "MedicineCraftingbyKuon.BrandCertification", "CanLoad");

                MethodBase commit = ModReflect.Target(Machine, "Commit");
                targets.Add(commit);
                harmony.Patch(commit, prefix: new HarmonyMethod(typeof(PhagimycinCertificationPatches), "BeforeCommit"),
                    postfix: new HarmonyMethod(typeof(PhagimycinCertificationPatches), "AfterCommit"),
                    transpiler: new HarmonyMethod(typeof(PhagimycinCertificationPatches), "ReplacePowerCall"));

                MethodBase preview = ModReflect.Target(Machine, "Preview");
                targets.Add(preview);
                harmony.Patch(preview, postfix: new HarmonyMethod(typeof(PhagimycinCertificationPatches), "AfterPreview"),
                    transpiler: new HarmonyMethod(typeof(PhagimycinCertificationPatches), "ExpandPreviewItems"));

                MethodBase extractPreview = ModReflect.Target(Machine, "ExtractionPreview");
                targets.Add(extractPreview);
                harmony.Patch(extractPreview,
                    transpiler: new HarmonyMethod(typeof(PhagimycinCertificationPatches), "ExpandPreviewItems"));

                MethodBase filter = ModReflect.Target(Machine, "<.ctor>b__45_3",
                    new[] { typeof(GameItem), typeof(GameInventory) });
                targets.Add(filter);
                harmony.Patch(filter, postfix: new HarmonyMethod(typeof(PhagimycinCertificationPatches), "AllowCase"));
                UnityEngine.Debug.Log("[DreamDustPackaging] Whole-case patent medicine certification ready.");
            }
            catch (Exception error)
            {
                Disable();
                UnityEngine.Debug.LogError("[DreamDustPackaging] Whole-case certification unavailable: " + error);
            }
        }

        internal void Disable()
        {
            ModHook.OnModAssetsLoaded -= OnAssetsLoaded;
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
                if (item.identifier != spec.Medicine.ItemId || !GeneralHelper.IsItemEffectivelyOwned(item)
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

        private static bool WholeCasesPlanned(object batch, GameInventory drugs)
        {
            var planned = new HashSet<GameItem>(ModReflect.Get<List<GameItem>>(batch, "Items"));
            foreach (GameItem box in drugs.childItems)
            {
                PackageSize spec = Package.FindBox(box.identifier);
                if (spec == null || spec.Medicine.ItemId != Package.UnlicensedPhagimycin)
                    continue;
                GameInventory contents = EligibleContents(box);
                if (contents == null)
                    continue;
                int count = 0;
                foreach (GameItem pill in contents.childItems)
                    if (planned.Contains(pill))
                        count++;
                if (count > 0 && count != contents.childItems.Count)
                    return false;
            }
            return true;
        }

        private static void AfterPreview(object __result, GameGridInventory ___drugs)
        {
            if (__result != null && string.IsNullOrEmpty(ModReflect.Get<string>(__result, "Reason"))
                && !WholeCasesPlanned(__result, ___drugs))
                ModReflect.Set(__result, "Reason", PackagingMod.Text("certifier_partial_phagimycin_case"));
        }

        private static bool BeforeCommit(object __0, GameGridInventory ___drugs)
        {
            return WholeCasesPlanned(__0, ___drugs);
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
                foreach (GameItem pill in ModReflect.Get<List<GameItem>>(batch, "Items"))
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
                    changed.Add(box, box.IsTag(Package.FactorySealTag));
                    Package.ChangePhagimycinCase(box, after, false);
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
            foreach (GameItem pill in ModReflect.Get<List<GameItem>>(__0, "Items"))
            {
                GameItem box = ParentCase(pill);
                if (box != null && box.contentWindow != null && refreshed.Add(box))
                    Package.RefreshMedicineTypes(box, (GameInventory)box.contentWindow.childElement);
            }
        }
    }
}
