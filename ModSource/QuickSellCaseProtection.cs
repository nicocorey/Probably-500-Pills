using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace DreamDustPackaging
{
    internal sealed class QuickSellCaseProtection
    {
        private const string QuickSellId = "chiqingsan.QuickSell";
        private const string QuickSell = "QuickSell.QuickSellMod";
        private Harmony harmony;
        private MethodBase protection;
        private static bool stockingReady;
        private readonly List<MethodBase> stockingPatches = new List<MethodBase>();

        internal void Enable() { ModHook.OnModAssetsLoaded += OnAssetsLoaded; }

        internal void Disable()
        {
            ModHook.OnModAssetsLoaded -= OnAssetsLoaded;
            RemoveStockingPatches();
            if (protection != null)
                harmony.Unpatch(protection, HarmonyPatchType.Prefix, harmony.Id);
            protection = null;
            harmony = null;
        }

        private void OnAssetsLoaded(LoadedMod mod)
        {
            if (mod.Manifest.ID != PackagingMod.Id)
                return;
            ModHook.OnModAssetsLoaded -= OnAssetsLoaded;
            LoadedMod quickSell = ModLoader.Mods.Find(m => m.Manifest.ID == QuickSellId);
            if (quickSell == null || !quickSell.IsEnabled)
                return;
            harmony = mod.HarmonyInstance;
            try
            {
                var allowed = (MethodInfo)ModReflect.Target(QuickSell, "Allowed", new[] { typeof(GameItem), typeof(StoreClient) });
                if (allowed.IsStatic || allowed.ReturnType != typeof(bool))
                    throw new InvalidOperationException("Unexpected QuickSell Allowed signature.");
                harmony.Patch(allowed, prefix: new HarmonyMethod(typeof(QuickSellCaseProtection), "BeforeAllowed"));
                protection = allowed;
            }
            catch (Exception error)
            {
                PackagingMod.LogWarning("QuickSell case protection unavailable (v" + quickSell.Manifest.ModVersion
                    + "): " + error.GetBaseException().Message);
                return;
            }

            if (!PackagingMod.QuickSellWholeCaseStockingEnabled)
            {
                PackagingMod.LogInfo("QuickSell case protection ready. Whole-case stocking is disabled.");
                return;
            }

            try
            {
                Type[] pair = { typeof(GameItem), typeof(StoreClient) };
                PatchStocking(QuickSell, "IsPackagingContainer", postfix: "RecognizeCase",
                    signature: new[] { typeof(GameItem) }, result: typeof(bool));
                PatchStocking(QuickSell, "GetStagedQuote", postfix: "AddSealToStagedQuote",
                    transpiler: "ValidateStagedQuote", signature: pair, result: typeof(long));
                PatchStocking(QuickSell, "HintMask", transpiler: "RewriteHintRisk", signature: pair, result: typeof(int));
                PatchStocking(QuickSell, "RejectReason", transpiler: "RewriteRejectionRisk", signature: pair, result: typeof(string));
                PatchStocking(QuickSell + "+<RestockPass>d__192", "MoveNext", transpiler: "RewriteRestockPass");
                PatchStocking(QuickSell + "+<>c__DisplayClass192_0", "<RestockPass>g__CheckMove|6", transpiler: "RewriteMoveCheck");

                foreach (string price in new[] { "<Restock>b__190_1", "<RestockPass>b__192_3", "<RestockPass>b__192_4",
                    "<RestockPass>b__192_8", "<RestockPass>b__192_19", "<RestockPass>b__192_21" })
                    PatchStocking(QuickSell + "+<>c", price, transpiler: "RewriteSinglePrice");
                PatchStocking(QuickSell + "+<>c__DisplayClass68_0", "<ConfirmProtectedBatch>b__0", transpiler: "RewriteSinglePrice");
                PatchStocking(QuickSell + "+<>c__DisplayClass68_1", "<ConfirmProtectedBatch>b__8", transpiler: "RewriteSinglePrice");
                stockingReady = true;
                PackagingMod.LogInfo("QuickSell whole-case stocking and case protection ready (v"
                    + quickSell.Manifest.ModVersion + ").");
            }
            catch (Exception error)
            {
                RemoveStockingPatches();
                PackagingMod.LogWarning("QuickSell whole-case stocking unavailable (v" + quickSell.Manifest.ModVersion
                    + "). Case protection is active. " + error.GetBaseException().Message);
            }
        }

        private void PatchStocking(string type, string method, string postfix = null, string transpiler = null,
            Type[] signature = null, Type result = null)
        {
            MethodInfo original = (MethodInfo)ModReflect.Target(type, method, signature);
            if (result != null && original.ReturnType != result)
                throw new InvalidOperationException("Unexpected QuickSell return type: " + method);
            stockingPatches.Add(original);
            harmony.Patch(original,
                postfix: postfix == null ? null : new HarmonyMethod(typeof(QuickSellCaseProtection), postfix),
                transpiler: transpiler == null ? null : new HarmonyMethod(typeof(QuickSellCaseProtection), transpiler));
        }

        private void RemoveStockingPatches()
        {
            stockingReady = false;
            for (int i = stockingPatches.Count - 1; i >= 0; i--)
                harmony.Unpatch(stockingPatches[i], HarmonyPatchType.All, harmony.Id);
            stockingPatches.Clear();
        }

        private static bool BeforeAllowed(GameItem __0, StoreClient __1, ref bool __result)
        {
            if (__0 == null)
                return true;

            var parent = __0.parentInventory as PackagingInventory;
            if (parent != null)
            {
                GameItem box = GraphUtils.FindParentType<GameItem>(parent, null, null);
                // The packaging machine's module bay uses the same inventory type.
                if (IsCase(box) && box.contentWindow.childElement == parent)
                {
                    __result = false;
                    return false;
                }
            }

            PackageSize spec = Package.FindBox(__0.identifier);
            if (spec == null)
                return true;
            if (stockingReady && PackagingMod.QuickSellWholeCaseStockingEnabled
                && IsCase(__0) && __0.unitCount == 1 && !LockHelper.IsCurrentlyLocked(__0))
            {
                var contents = (PackagingInventory)__0.contentWindow.childElement;
                if (__1 != null && (__1.isSecurity || __1.IsFaction("FACTION_SECURITY")) && IsStolenWithContents(__0))
                {
                    __result = false;
                    return false;
                }
                if (contents.childItems.Count > 0 && Package.Count(contents) <= spec.Capacity
                    && contents.childItems.All(item => item.unitCount > 0 && spec.Medicine.MatchesItem(item.identifier)))
                    return true;
            }
            __result = false;
            return false;
        }

        private static bool IsCase(GameItem item)
        {
            return Package.CaseInventory(item) != null;
        }

        private static bool IsStolenWithContents(GameItem item)
        {
            if (StolenHelper.IsStolenItem(item))
                return true;
            PackagingInventory contents = Package.CaseInventory(item);
            if (contents != null)
                foreach (GameItem unit in contents.childItems)
                    if (unit.unitCount > 0 && StolenHelper.IsStolenItem(unit))
                        return true;
            return false;
        }

        private static int HighestFoundChance(GameItem item)
        {
            PackagingInventory contents = Package.CaseInventory(item);
            if (contents == null)
                return StolenHelper.GetFoundChance(item);
            int heat = StolenHelper.IsStolenItem(item) ? StolenHelper.GetFoundChance(item) : 0;
            foreach (GameItem unit in contents.childItems)
                if (unit.unitCount > 0 && StolenHelper.IsStolenItem(unit))
                    heat = Math.Max(heat, StolenHelper.GetFoundChance(unit));
            return heat;
        }

        private static void RecognizeCase(GameItem __0, ref bool __result)
        {
            __result = __result || IsCase(__0);
        }

        private static bool TreatContentsAsSingleItem(GameItem item, string tag)
        {
            // QuickSell exempts complete guns from its loose-container checks. Cases get that same
            // exemption in the two stocking methods without adding a gun tag to saved items.
            return IsCase(item) || item.IsTag(tag);
        }

        private static void AddSealToStagedQuote(GameItem __0, ref long __result)
        {
            if (__0 != null)
                __result = PackageSealTradePrice.AddSealPremium(__0, __result);
        }

        private static IEnumerable<CodeInstruction> ValidateStagedQuote(IEnumerable<CodeInstruction> source)
        {
            var code = new List<CodeInstruction>(source);
            MethodInfo price = AccessTools.DeclaredMethod(typeof(GameItem), "GetNegociatedValue");
            if (code.Count(i => i.Calls(price)) != 1)
                throw new InvalidOperationException("Unexpected QuickSell staged price path.");
            return code;
        }

        private static int CaseAllowance(int allowance, GameItem item)
        {
            return IsCase(item) ? 0 : allowance;
        }

        private static IEnumerable<CodeInstruction> RewriteRestockPass(IEnumerable<CodeInstruction> source)
        {
            var instructions = new List<CodeInstruction>(source);
            RewriteRisk(instructions, 2, 2, 1);
            RewriteContainerCheck(instructions);
            MethodInfo price = AccessTools.DeclaredMethod(typeof(GameItem), "GetNegociatedValue");
            int firstPrice = instructions.FindIndex(instruction => instruction.Calls(price));
            int nextPrice = firstPrice < 1 ? -1 : instructions.FindIndex(firstPrice + 1, instruction => instruction.Calls(price));
            if (nextPrice < 0 || !instructions[firstPrice - 1].IsLdloc())
                throw new InvalidOperationException("Unexpected QuickSell post-transfer quote.");
            // The first price reads the moved item. The next reads it again for the rollback message.
            int allowance = FindAllowance(instructions, firstPrice + 1, nextPrice - firstPrice - 1);
            InsertAllowanceCheck(instructions, allowance, instructions[firstPrice - 1].Clone());
            RewritePrices(instructions, 2);
            return instructions;
        }

        private static IEnumerable<CodeInstruction> RewriteMoveCheck(IEnumerable<CodeInstruction> source)
        {
            var instructions = new List<CodeInstruction>(source);
            RewriteRisk(instructions, 2, 1, 1);
            RewriteContainerCheck(instructions);
            int allowance = FindAllowance(instructions, 0, instructions.Count);
            InsertAllowanceCheck(instructions, allowance, new CodeInstruction(OpCodes.Ldarg_1));
            return instructions;
        }

        private static IEnumerable<CodeInstruction> RewriteHintRisk(IEnumerable<CodeInstruction> source)
        {
            var instructions = new List<CodeInstruction>(source);
            RewriteRisk(instructions, 1, 1, 0);
            return instructions;
        }

        private static IEnumerable<CodeInstruction> RewriteRejectionRisk(IEnumerable<CodeInstruction> source)
        {
            var instructions = new List<CodeInstruction>(source);
            RewriteRisk(instructions, 1, 0, 0);
            return instructions;
        }

        // Preserve QuickSell's own rule settings, risk ranking and final move validation.
        private static void RewriteRisk(List<CodeInstruction> instructions, int stolen, int contraband, int heat)
        {
            MethodInfo isStolen = AccessTools.DeclaredMethod(typeof(StolenHelper), "IsStolenItem");
            MethodInfo isContraband = AccessTools.DeclaredMethod(typeof(ContrabandHelper), "IsContraband");
            MethodInfo foundChance = AccessTools.DeclaredMethod(typeof(StolenHelper), "GetFoundChance");
            foreach (CodeInstruction instruction in instructions)
            {
                if (instruction.Calls(isStolen))
                {
                    instruction.operand = AccessTools.DeclaredMethod(typeof(QuickSellCaseProtection), "IsStolenWithContents");
                    stolen--;
                }
                else if (instruction.Calls(isContraband))
                {
                    instruction.operand = AccessTools.DeclaredMethod(typeof(Package), "IsContrabandWithContents");
                    contraband--;
                }
                else if (instruction.Calls(foundChance))
                {
                    instruction.operand = AccessTools.DeclaredMethod(typeof(QuickSellCaseProtection), "HighestFoundChance");
                    heat--;
                }
            }
            if (stolen != 0 || contraband != 0 || heat != 0)
                throw new InvalidOperationException("Unexpected QuickSell risk checks.");
        }

        private static void RewriteContainerCheck(List<CodeInstruction> instructions)
        {
            MethodInfo isTag = AccessTools.DeclaredMethod(typeof(GameItem), "IsTag", new[] { typeof(string) });
            MethodInfo treatAsSingleItem = AccessTools.DeclaredMethod(typeof(QuickSellCaseProtection), "TreatContentsAsSingleItem");
            int matches = 0;
            for (int i = 1; i < instructions.Count; i++)
                if (instructions[i].Calls(isTag) && instructions[i - 1].LoadsConstant("ADV_GUN_TAG"))
                {
                    instructions[i].opcode = OpCodes.Call;
                    instructions[i].operand = treatAsSingleItem;
                    matches++;
                }
            if (matches != 1)
                throw new InvalidOperationException("Unexpected QuickSell container gate count: " + matches);
        }

        private static int FindAllowance(List<CodeInstruction> instructions, int start, int count)
        {
            int index = -1;
            for (int i = start; i < start + count; i++)
                if ((instructions[i].opcode == OpCodes.Call || instructions[i].opcode == OpCodes.Callvirt)
                    && instructions[i].operand is MethodInfo
                    && ((MethodInfo)instructions[i].operand).Name == "get_AllowanceAmount")
                {
                    if (index >= 0)
                        throw new InvalidOperationException("Multiple QuickSell allowance checks in stocking block.");
                    index = i;
                }
            if (index < 0)
                throw new InvalidOperationException("QuickSell allowance check was not found.");
            return index;
        }

        private static void InsertAllowanceCheck(List<CodeInstruction> instructions, int index, CodeInstruction loadItem)
        {
            instructions.Insert(index + 1, loadItem);
            instructions.Insert(index + 2, new CodeInstruction(OpCodes.Call,
                AccessTools.DeclaredMethod(typeof(QuickSellCaseProtection), "CaseAllowance")));
        }

        private static IEnumerable<CodeInstruction> RewriteSinglePrice(IEnumerable<CodeInstruction> source)
        {
            var instructions = new List<CodeInstruction>(source);
            RewritePrices(instructions, 1);
            return instructions;
        }

        private static void RewritePrices(List<CodeInstruction> instructions, int expected)
        {
            MethodInfo price = AccessTools.DeclaredMethod(typeof(GameItem), "GetNegociatedValue");
            MethodInfo withSeal = AccessTools.DeclaredMethod(typeof(PackageSealTradePrice), "GetTradePrice");
            int matches = 0;
            foreach (CodeInstruction instruction in instructions)
                if (instruction.Calls(price))
                {
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = withSeal;
                    matches++;
                }
            if (matches != expected)
                throw new InvalidOperationException("Unexpected QuickSell price call count: " + matches);
        }
    }
}
