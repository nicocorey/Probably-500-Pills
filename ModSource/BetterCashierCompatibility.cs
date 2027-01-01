using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace DreamDustPackaging
{
    internal sealed class BetterCashierCompatibility
    {
        private const string BetterCashierId = "better-cashier";
        private const string LegacyVersion = "1.8.4";
        private const string CachedDisplayVersion = "1.8.5";
        private const string CashierItemListType = "BetterCashier.CashierItemList";
        private const string CashierPricePassType = "BetterCashier.CashierPricePass";
        private const string BargainPreviewType = "BetterCashier.BargainPreview";
        private const string SellButtonTweakType = "BetterCashier.SellButtonTweak";
        private const string CrimePreviewType = "BetterCashier.CrimePreview";
        private const string RepMultiplierLineType = "BetterCashier.RepMultiplierLine";

        private Harmony harmony;
        private readonly List<MethodBase> patches = new List<MethodBase>();

        internal void Enable() { ModHook.OnModAssetsLoaded += OnAssetsLoaded; }

        internal void Disable()
        {
            ModHook.OnModAssetsLoaded -= OnAssetsLoaded;
            RemovePatches();
            harmony = null;
        }

        private void OnAssetsLoaded(LoadedMod mod)
        {
            if (mod.Manifest.ID != PackagingMod.Id)
                return;
            ModHook.OnModAssetsLoaded -= OnAssetsLoaded;

            LoadedMod betterCashier = ModLoader.Mods.Find(m => m.Manifest.ID == BetterCashierId);
            if (betterCashier == null || !betterCashier.IsEnabled)
                return;
            string version = betterCashier.Manifest.ModVersion;
            harmony = mod.HarmonyInstance;
            try
            {
                Type[] itemSignature = { typeof(GameItem) };
                Type[] cardSignature = version == LegacyVersion ? itemSignature : new[] { typeof(GameItem), typeof(bool) };
                bool structuredKeys = ModReflect.FindType(CashierItemListType + "+CardGroupKey") != null;
                if (version != LegacyVersion && version != CachedDisplayVersion)
                {
                    // 2.0 also fills the shared cache directly from DisplayTotal.
                    // Whichever reader runs first must store the same price, exactly once.
                    Patch(CashierPricePassType, "ReadPrice", cardSignature, transpiler: "RewriteSinglePrice");
                    if (structuredKeys)
                        Patch(CashierPricePassType, "DisplayTotal", new[] { typeof(List<GameItem>) },
                            transpiler: "RewriteSinglePrice");
                }
                else
                {
                    if (version == LegacyVersion)
                    {
                        Patch(CashierItemListType, "FindClampDoubleItem", new[] { typeof(StoreClient) }, transpiler: "RewriteSinglePrice");
                        Patch(SellButtonTweakType, "CanBuyCounter", Type.EmptyTypes, transpiler: "RewriteDoublePrice");
                        Patch(CrimePreviewType, "EstimateSaleCrime", Type.EmptyTypes, transpiler: "RewriteSinglePrice");
                        Patch(RepMultiplierLineType, "ComputeItemValues", null, transpiler: "RewriteSinglePrice");
                        Patch(RepMultiplierLineType, "TradeItems", new[] { typeof(StoreClient), typeof(bool) }, transpiler: "RewriteSinglePrice");
                    }

                    Patch(CashierItemListType, "DisplayValue", cardSignature, transpiler: "RewriteSinglePrice");
                    Patch(BargainPreviewType, "ValueOf", itemSignature, transpiler: "RewriteSinglePrice");
                }

                Patch(BargainPreviewType, "SimulateValueWithFinalMod",
                    new[] { typeof(GameItem), typeof(string), typeof(int) }, prefix: "BeforeSimulatedValue");
                if (structuredKeys)
                {
                    // Match the visual group and the two keys used for selection/auto-expand.
                    Patch(CashierItemListType, "RefreshCore", new[] { typeof(NegociationUIManager) },
                        transpiler: "RewriteGroupPath");
                    Patch(CashierItemListType, "CardKeyForKnownOwned",
                        new[] { typeof(StoreClient), typeof(GameItem), typeof(bool), typeof(bool) },
                        transpiler: "RewriteGroupPath");
                    Patch(CashierItemListType, "StableSingleCardKey",
                        new[] { typeof(StoreClient), typeof(GameItem) }, transpiler: "RewriteGroupPath");
                }
                else
                    Patch(CashierItemListType, "GroupKey", cardSignature, postfix: "AppendSealToGroupKey");
                Patch(CashierItemListType, "LoadIcon", itemSignature, prefix: "BeforeLoadIcon");

                PackagingMod.LogInfo("Better Cashier compatibility ready (v" + version + ").");
            }
            catch (Exception error)
            {
                RemovePatches();
                PackagingMod.LogWarning("Better Cashier compatibility unavailable (v" + version + "): "
                    + error.GetBaseException().Message);
            }
        }

        private void Patch(string type, string method, Type[] parameters,
            string prefix = null, string postfix = null, string transpiler = null)
        {
            MethodBase original = ModReflect.Target(type, method, parameters);
            patches.Add(original);
            harmony.Patch(original,
                prefix: prefix == null ? null : new HarmonyMethod(typeof(BetterCashierCompatibility), prefix),
                postfix: postfix == null ? null : new HarmonyMethod(typeof(BetterCashierCompatibility), postfix),
                transpiler: transpiler == null ? null : new HarmonyMethod(typeof(BetterCashierCompatibility), transpiler));
        }

        private void RemovePatches()
        {
            if (harmony == null)
            {
                patches.Clear();
                return;
            }
            for (int i = patches.Count - 1; i >= 0; i--)
                harmony.Unpatch(patches[i], HarmonyPatchType.All, harmony.Id);
            patches.Clear();
        }

        private static bool BeforeLoadIcon(GameItem __0, ref UnityEngine.Sprite __result)
        {
            var element = __0 as GameItemElement;
            if (element == null || Package.FindBox(element.identifier) == null
                || string.IsNullOrEmpty(element.spritePath))
                return true;

            UnityEngine.Sprite sprite = element.ResolveSpriteByName(element.spritePath);
            if (sprite == null)
                return true;

            __result = sprite;
            return false;
        }

        private static string SealKey(GameItem item)
        {
            if (Package.FindBox(item.identifier) == null)
                return "";
            return item.IsTag(Package.FactorySealTag)
                ? "|sealed" : (item.IsTag(Package.RepackedTag) ? "|repacked" : "|opened");
        }

        private static void AppendSealToGroupKey(GameItem __0, ref string __result)
        {
            if (__0 != null && !string.IsNullOrEmpty(__result))
                __result += SealKey(__0);
        }

        private static string GroupPath(GameItem item)
        {
            // The suffix exists only in the grouping key. LoadIcon still sees the real path.
            string suffix = SealKey(item);
            return suffix.Length == 0 ? item.spritePath : item.spritePath + suffix;
        }

        private static IEnumerable<CodeInstruction> RewriteGroupPath(IEnumerable<CodeInstruction> source, MethodBase original)
        {
            var code = new List<CodeInstruction>(source);
            MethodInfo path = AccessTools.PropertyGetter(typeof(GameItem), "spritePath");
            int index = code.FindIndex(i => i.Calls(path));
            if (index < 0 || code.FindLastIndex(i => i.Calls(path)) != index)
                throw new InvalidOperationException("Unexpected group path reads in " + original.Name);
            if (original.Name == "RefreshCore")
            {
                ConstructorInfo key = index + 2 < code.Count ? code[index + 2].operand as ConstructorInfo : null;
                if (key == null || code[index + 2].opcode != OpCodes.Newobj
                    || key.DeclaringType.FullName != CashierItemListType + "+CardGroupKey")
                    throw new InvalidOperationException("Missing Better Cashier card group constructor.");
            }
            code[index].opcode = OpCodes.Call;
            code[index].operand = AccessTools.DeclaredMethod(typeof(BetterCashierCompatibility), "GroupPath");
            return code;
        }

        private static bool BeforeSimulatedValue(GameItem __0, string __1, int __2, ref long __result)
        {
            if (Package.CaseInventory(__0) == null)
                return true;
            if (string.IsNullOrEmpty(__1) || __2 == 0 || __0.FindItemFeatureByID(__1) != null)
            {
                __result = PackageSealTradePrice.GetTradePrice(__0);
                return false;
            }

            // Vanilla passes the box's deal factor down to each dose before rounding.
            // Quote against a temporary feature list without firing add/remove events.
            List<ItemFeature> original = __0.itemFeatures;
            var offer = new ItemFeature(__1);
            offer.identifier = __1;
            offer.SetValueStage(ItemFeature.ValueStage.Final);
            offer.SetPreExposedValueMod(__2, true);
            try
            {
                __0.itemFeatures = new List<ItemFeature>(original) { offer };
                __result = PackageSealTradePrice.GetTradePrice(__0);
                return false;
            }
            finally
            {
                __0.itemFeatures = original;
            }
        }

        private static IEnumerable<CodeInstruction> RewriteSinglePrice(IEnumerable<CodeInstruction> source)
        {
            return RewritePrices(source, 1);
        }

        private static IEnumerable<CodeInstruction> RewriteDoublePrice(IEnumerable<CodeInstruction> source)
        {
            return RewritePrices(source, 2);
        }

        private static IEnumerable<CodeInstruction> RewritePrices(IEnumerable<CodeInstruction> source, int expected)
        {
            var instructions = new List<CodeInstruction>(source);
            MethodInfo price = AccessTools.DeclaredMethod(typeof(GameItem), "GetNegociatedValue");
            MethodInfo withSeal = AccessTools.DeclaredMethod(typeof(PackageSealTradePrice), "GetTradePrice");
            int matches = 0;
            foreach (CodeInstruction instruction in instructions)
            {
                if (instruction.Calls(price))
                {
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = withSeal;
                    matches++;
                }
            }
            if (matches != expected)
                throw new InvalidOperationException("Unexpected Better Cashier price call count: " + matches
                    + " (expected " + expected + ").");
            return instructions;
        }
    }
}
