using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace DreamDustPackaging
{
    internal sealed class RandomPackageStock
    {
        // Separate draws keep the game's own health, reputation and loot rolls intact.
        internal static readonly Random SeedSource = new Random();
        private static readonly int[] ThreeSizes = { 60, 90, 100 };
        private static readonly int[] TwoSizes = { 80, 100 };
        internal readonly List<Entry> Entries = new List<Entry>();

        internal sealed class Entry
        {
            internal string Id;
            internal Action PlaceOriginal;
            internal Action DiscardOriginal;
            // The callback owns the replacement even if vanilla skips its placement.
            internal Func<GameItem, bool> PlaceBox;
        }

        internal void Place(Random random, bool evidence, bool seller, bool full)
        {
            Entry selected = null;
            Medicine selectedMedicine = null;
            int candidates = 0;
            foreach (Entry entry in Entries)
            {
                Medicine medicine = entry.Id == null ? null : Package.FindMedicine(entry.Id);
                if (medicine == null || entry.PlaceBox == null)
                    continue;

                if (evidence && entry.Id == Package.DustId && random.NextDouble() < 0.003)
                    medicine = Package.FindMedicine("nightmare_dust");
                else if (random.NextDouble() >= ReplacementChance(medicine, seller, full))
                    continue;

                if (random.Next(++candidates) == 0)
                {
                    selected = entry;
                    selectedMedicine = medicine;
                }
            }

            bool placed = false;
            if (selected != null)
            {
                GameItem box = null;
                try
                {
                    box = CreateCase(random, selectedMedicine, full);
                    placed = box != null && selected.PlaceBox(box);
                }
                catch (Exception e)
                {
                    if (box != null && box.unitCount > 0)
                        box.Destroy();
                    UnityEngine.Debug.LogError("[DreamDustPackaging] Random case could not be placed: " + e);
                }
            }

            foreach (Entry entry in Entries)
            {
                if (placed && entry == selected)
                    entry.DiscardOriginal();
                else
                    entry.PlaceOriginal();
            }
        }

        // Per original eligible unit. Divide the extra-unit budget by the weighted
        // extra units in a case. Full merchant cases use the higher full-case mean.
        internal static double ReplacementChance(Medicine medicine, bool seller, bool full)
        {
            double budget;
            switch (medicine.ItemId)
            {
                case "caffeine_pill":
                case "birth_control_pill": budget = 0.11; break;
                case "fanta_pill": budget = 0.02; break;
                case Package.DustId: budget = 0.09; break;
                case "zyanide_pill": budget = 0.09; break;
                case "pink_alt_injector": budget = 0.0075; break;
                default: return 0;
            }
            // Repeatable offers have their own budget per successful vanilla stock roll.
            if (seller)
                budget *= 0.5;
            int[] distribution = medicine.Sizes.Length == 2 ? TwoSizes : ThreeSizes;
            double meanExtra = 0;
            int previous = 0;
            for (int i = 0; i < distribution.Length; i++)
            {
                meanExtra += (distribution[i] - previous) * (medicine.Sizes[i] - 1);
                previous = distribution[i];
            }
            return budget * (full ? 100 : 200) / meanExtra;
        }

        private static GameItem CreateCase(Random random, Medicine medicine, bool full)
        {
            int[] distribution = medicine.Sizes.Length == 2 ? TwoSizes : ThreeSizes;
            int draw = random.Next(100);
            int tier = Array.FindIndex(distribution, limit => draw < limit);
            int capacity = medicine.Sizes[tier];
            int amount = full ? capacity : random.Next(1, capacity + 1);
            string id = Package.ProductionBoxId(medicine, capacity, false);
            if (!DirectoryMaster.Has<GameItem>(id) || !DirectoryMaster.Has<GameItem>(medicine.ItemId))
                return null;

            GameItem box = DirectoryMaster.Item(id, true);
            bool filled = false;
            try
            {
                var contents = (GameInventory)box.contentWindow.childElement;
                for (int i = 0; i < amount; i++)
                {
                    GameItem unit = DirectoryMaster.Item(medicine.ItemId, true);
                    if (unit == null)
                        return null;
                    if (GraphUtils.TryAcceptAll(contents, unit, 1) != 0)
                    {
                        unit.Destroy();
                        return null;
                    }
                }
                Package.SetFactorySeal(box, amount == capacity);
                filled = true;
                return box;
            }
            finally
            {
                if (!filled)
                    box.Destroy();
            }
        }

        internal static bool PlaceInCrate(GameItem crate, GameItem box)
        {
            var inventory = (GameInventory)crate.contentWindow.childElement;
            SlotMarker slot = inventory.TryFindOneValidInventorySlot(box);
            if (slot != null && slot.inventory == inventory && slot.TryAcceptOnce(1) == 1
                && box.parentInventory == inventory)
                return true;
            box.Destroy();
            return false;
        }
    }

    [HarmonyPatch]
    internal static class RandomPackageCrates
    {
        private const string SeedTag = "PPS_MED_PACK_LOOT_SEED";
        private static readonly Action<GameItem, GameItem> AddVanilla =
            (Action<GameItem, GameItem>)Delegate.CreateDelegate(typeof(Action<GameItem, GameItem>),
                AccessTools.Method(typeof(PreBuiltItemHelper), "TryAdd"));
        [ThreadStatic] private static RandomPackageStock stock;
        [ThreadStatic] private static GameItem crate;

        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(PreBuiltItemHelper), "FillMedical");
            yield return AccessTools.Method(typeof(PreBuiltItemHelper), "FillEvidence");
            yield return AccessTools.Method(typeof(PreBuiltItemHelper), "FillService");
        }

        private static void Prefix(GameItem __0, out RandomPackageStock __state)
        {
            __state = null;
            if (stock != null || __0 == null || __0.contentWindow == null
                || !(__0.contentWindow.childElement is GameInventory))
                return;
            crate = __0;
            __state = stock = new RandomPackageStock();
        }

        private static Exception Finalizer(GameItem __0, MethodBase __originalMethod, RandomPackageStock __state,
            Exception __exception)
        {
            if (__state == null)
                return __exception;
            stock = null;
            crate = null;
            if (__exception != null)
            {
                foreach (var entry in __state.Entries)
                    entry.PlaceOriginal();
                return __exception;
            }

            // Native luck refill may rebuild a crate once at unlock. Reuse its saved
            // seed so reopening and loading do not provide a fresh packaging draw.
            if (!__0.IsTag(SeedTag))
            {
                int seed = RandomPackageStock.SeedSource.Next();
                __0.ModifyTag(SeedTag, tag => tag.Enable().SetInt(seed), false);
            }
            __state.Place(new Random(__0.GetTagReadonly(SeedTag).GetInt()),
                __originalMethod.Name == "FillEvidence", false, false);
            return null;
        }

        [HarmonyPatch(typeof(PreBuiltItemHelper), "TryAdd")]
        private static class Collect
        {
            private static bool Prefix(GameItem __0, GameItem __1)
            {
                if (stock == null || __0 != crate || __1 == null)
                    return true;
                stock.Entries.Add(new RandomPackageStock.Entry
                {
                    Id = __1.unitCount == 1 ? __1.identifier : null,
                    PlaceOriginal = () => AddVanilla(__0, __1),
                    DiscardOriginal = () => __1.Destroy(),
                    PlaceBox = box => RandomPackageStock.PlaceInCrate(__0, box)
                });
                return false;
            }
        }
    }

    [HarmonyPatch]
    internal static class RandomPackageSellers
    {
        [ThreadStatic] private static RandomPackageStock stock;
        [ThreadStatic] private static bool scavFallbackPending;

        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(StoreClientList), "AddScavGeneralStock");
            yield return AccessTools.Method(typeof(StoreClientListSupplier), "AddScavMedStock");
            yield return AccessTools.Method("StoreClientList+<>c:<CreatePettyThief>b__57_0");
            yield return AccessTools.Method("StoreClientListSurplus+<>c:<CreateMedicalSurplusClient>b__1_0");
            yield return AccessTools.Method("StoreClientListSurplus+<>c:<CreateMedicalSurplusClient>b__1_1");
            yield return AccessTools.Method("StoreClientListSurplus+<>c:<CreateSubstanceSurplusClient>b__2_0");
            yield return AccessTools.Method("StoreClientListSurplus+<>c:<CreateSubstanceSurplusClient>b__2_1");
            yield return AccessTools.Method("StoreClientList+<>c__DisplayClass45_0:<CreateLowerLevelChemist>b__0");
            yield return AccessTools.Method("StoreClientList+<>c:<CreateRareLowerLevelChemist>b__75_0");
        }

        private static void Prefix(MethodBase __originalMethod, out RandomPackageStock __state)
        {
            __state = null;
            if (stock == null)
            {
                __state = stock = new RandomPackageStock();
                scavFallbackPending = __originalMethod.Name == "AddScavGeneralStock";
            }
        }

        private static Exception Finalizer(MethodBase __originalMethod, RandomPackageStock __state, Exception __exception)
        {
            if (__state == null || stock != __state)
                return __exception;
            stock = null;
            scavFallbackPending = false;
            if (__exception != null)
            {
                foreach (var entry in __state.Entries)
                    entry.PlaceOriginal();
                return __exception;
            }
            string name = __originalMethod.Name;
            bool full = name.Contains("SurplusClient") || name.Contains("Chemist");
            __state.Place(RandomPackageStock.SeedSource, false, true, full);
            return null;
        }

        // The general scavenger checks the actual counter before offering fallback fruit.
        [HarmonyPatch(typeof(EmporiumEntry), "IsFrontCounterEmptyNonOwned")]
        private static class FlushScavStockBeforeFallback
        {
            private static void Prefix()
            {
                if (!scavFallbackPending)
                    return;
                RandomPackageStock pending = stock;
                stock = null;
                scavFallbackPending = false;
                pending.Place(RandomPackageStock.SeedSource, false, true, false);
            }
        }

        private static bool PlaceBox(PlayerStore store, GameItem box, bool stolen, bool ignorePerk, int forcedHeat)
        {
            var entry = EmporiumEntry.Instance;
            if (entry == null || entry.frontInvinvElement == null)
            {
                box.Destroy();
                return false;
            }

            // The stock pipeline can place the case on another page when the main counter is full.
            if (!store.TryAddDirectSellingItemToTable(box, false, stolen, ignorePerk, forcedHeat))
                return false;
            if (StolenHelper.IsStolenItem(box))
            {
                int heat = box.GetTagReadonly(StolenHelper.STOLEN_VALUE_INT).GetInt();
                var contents = (GameInventory)box.contentWindow.childElement;
                foreach (GameItem item in contents.childItems)
                    StolenHelper.InitStolenItem(item, heat);
            }
            return true;
        }

        [HarmonyPatch(typeof(PlayerStore), "AddDirectSellingItemToTable",
            new[] { typeof(string), typeof(bool), typeof(bool), typeof(bool), typeof(int) })]
        private static class CollectId
        {
            private static bool Prefix(PlayerStore __instance, string __0, bool __1, bool __2, bool __3, int __4)
            {
                if (stock == null)
                    return true;
                stock.Entries.Add(new RandomPackageStock.Entry
                {
                    Id = __1 ? null : __0,
                    PlaceOriginal = () => __instance.AddDirectSellingItemToTable(__0, __1, __2, __3, __4),
                    DiscardOriginal = () => { },
                    PlaceBox = box => PlaceBox(__instance, box, __2, __3, __4)
                });
                return false;
            }
        }

        [HarmonyPatch(typeof(PlayerStore), "AddDirectSellingItemToTable",
            new[] { typeof(GameItem), typeof(bool), typeof(bool), typeof(bool), typeof(int) })]
        private static class CollectItem
        {
            private static bool Prefix(PlayerStore __instance, GameItem __0, bool __1, bool __2, bool __3, int __4)
            {
                if (stock == null)
                    return true;
                stock.Entries.Add(new RandomPackageStock.Entry
                {
                    Id = !__1 && __0 != null && __0.unitCount == 1 && __0.parentInventory == null
                        ? __0.identifier : null,
                    PlaceOriginal = () => __instance.AddDirectSellingItemToTable(__0, __1, __2, __3, __4),
                    DiscardOriginal = () => __0.Destroy(),
                    PlaceBox = box => PlaceBox(__instance, box, __2, __3, __4)
                });
                return false;
            }
        }
    }
}
