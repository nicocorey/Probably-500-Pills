using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace DreamDustPackaging
{
    public sealed class PackagingMod : IMod
    {
        internal const string Id = "pps-dream-dust-packaging";
        internal const string PatentMedicineId = "MedicineCraftingbyKuon";
        private static ConfigEntry<bool> discardEmptyPackages;
        private static ConfigEntry<string> randomPackageStockRate;
        private static ModLog log;
        private readonly PhagimycinCertification phagimycinCertification = new PhagimycinCertification();
        private readonly QuickSellCaseProtection quickSellCaseProtection = new QuickSellCaseProtection();
        private readonly BetterCashierCompatibility betterCashierCompatibility = new BetterCashierCompatibility();
        private readonly WarehouseSaleBudget warehouseSaleBudget = new WarehouseSaleBudget();
        internal static bool PatentCompatibilityEnabled { get; private set; }
        internal static bool QuickSellWholeCaseStockingEnabled { get; private set; }

        internal static bool DiscardEmptyPackages
        {
            get { return discardEmptyPackages != null && discardEmptyPackages.Value; }
        }

        internal static double RandomPackageStockMultiplier
        {
            get
            {
                string mode = randomPackageStockRate == null ? "standard" : randomPackageStockRate.Value;
                if (mode == "off")
                    return 0.0;
                if (mode == "low")
                    return 0.5;
                if (mode == "high")
                    return 2.0;
                return 1.0;
            }
        }

        public void Init(ModManifest manifest)
        {
            log = manifest == null ? null : new ModLog(manifest);
            string modId = manifest == null ? Id : manifest.ID;
            ModConfig config = ModHelper.GetConfig(modId);
            discardEmptyPackages = config.Define("discard_empty_packages", false, "",
                () => Text("config_discard_empty_packages"),
                () => Text("config_discard_empty_packages_tooltip"), false);
            PatentCompatibilityEnabled = config.Define("patent_medicine_compatibility", true, "",
                () => Text("config_patent_medicine_compatibility"),
                () => Text("config_patent_medicine_compatibility_tooltip"), requiresRestart: true).Value;
            QuickSellWholeCaseStockingEnabled = config.Define("quicksell_whole_case_stocking", true, "",
                () => Text("config_quicksell_whole_case_stocking"),
                () => Text("config_quicksell_whole_case_stocking_tooltip"), requiresRestart: true).Value;
            randomPackageStockRate = config.Define("random_package_stock_rate", "standard", "",
                () => Text("config_random_package_stock_rate"),
                new[] { "off", "low", "standard", "high" },
                () => Text("config_random_package_stock_rate_tooltip"), requiresRestart: false);
            LogInfo("Ready: batch medicine cases registered (vanilla and optional patent medicines).");
        }

        public void OnEnable()
        {
            ModHook.OnModItemDirectoryInit += Package.Register;
            phagimycinCertification.Enable();
            quickSellCaseProtection.Enable();
            betterCashierCompatibility.Enable();
            warehouseSaleBudget.Enable();
        }

        public void OnDisable()
        {
            ModHook.OnModItemDirectoryInit -= Package.Register;
            warehouseSaleBudget.Disable();
            betterCashierCompatibility.Disable();
            quickSellCaseProtection.Disable();
            phagimycinCertification.Disable();
        }

        internal static void LogInfo(string message)
        {
            if (log != null)
                log.Log(message);
            else
                UnityEngine.Debug.Log("[DreamDustPackaging] " + message);
        }

        internal static void LogWarning(string message)
        {
            if (log != null)
                log.Warning(message);
            else
                UnityEngine.Debug.LogWarning("[DreamDustPackaging] " + message);
        }

        internal static void LogError(string message)
        {
            if (log != null)
                log.Error(message);
            else
                UnityEngine.Debug.LogError("[DreamDustPackaging] " + message);
        }

        internal static string Text(string key, params object[] args)
        {
            return ModHelper.GetLocalized(Id, key, args);
        }
    }

    internal sealed class PackagingInventory : GameGridInventory
    {
        internal PackagingInventory(int width, int height) : base(width, height) { }

        // Single-item transfers apply the quantity limit, including when moving a stack.
        public override bool SupportsGroupPlacement { get { return false; } }
    }

    [HarmonyPatch(typeof(SlotMarker), "TryAcceptOnce")]
    internal static class PackageTransfer
    {
        private static void Prefix(SlotMarker __instance, out PackagingInventory __state)
        {
            __state = null;
            if (__instance.item == null)
                return;

            var source = __instance.item.parentInventory as PackagingInventory;
            if (source == null)
                return;
            GameInventory destination = __instance.targetItem == null
                ? __instance.inventory
                : __instance.targetItem.parentInventory;
            if (destination != null && destination != source)
                __state = source;
        }

        private static void Postfix(int __result, PackagingInventory __state)
        {
            if (__result <= 0 || __state == null)
                return;

            GameItem box = GraphUtils.FindParentType<GameItem>(__state, null, null);
            if (box == null || box.contentWindow == null || box.contentWindow.childElement != __state)
                return;
            // A successful external transfer also covers split stacks and merges.
            Package.BreakSeal(box);
            if (PackagingMod.DiscardEmptyPackages && __state.childItems.Count == 0)
                ModHelper.StartCoroutine(PackagingMod.Id, DiscardAfterTransfer(box, __state));
        }

        private static IEnumerator DiscardAfterTransfer(GameItem box, PackagingInventory source)
        {
            // Let drag and unload handlers finish before destroying the inventory window.
            yield return null;
            if (PackagingMod.DiscardEmptyPackages && box.contentWindow != null
                && box.contentWindow.childElement == source && box.parentInventory != null
                && source.childItems.Count == 0 && GeneralHelper.IsItemOwned(box))
                box.Destroy();
        }
    }

    // The scrollable inventory's fast stack can bypass TryAcceptOnce.
    [HarmonyPatch(typeof(SlotMarker), "StackItemUnchecked")]
    internal static class PackageStackTransfer
    {
        private static void Prefix(GameItem __0, GameItem __1, int __2, out PackagingInventory __state)
        {
            __state = __0.parentInventory as PackagingInventory;
            if (__state != null && (__1.parentInventory == __state || __2 == 0 || __0.unitCount <= 0))
                __state = null;
        }

        private static void Postfix(PackagingInventory __state)
        {
            if (__state == null)
                return;
            GameItem box = GraphUtils.FindParentType<GameItem>(__state, null, null);
            if (Package.CaseInventory(box) == __state)
                Package.BreakSeal(box);
        }
    }

    internal sealed class Medicine
    {
        private const string LegacyImmunivaxId = "PE_immunivax";
        private const string NativeImmunivaxId = "large_purple_injector";

        internal readonly string ItemId;
        internal readonly string SpriteStem;
        internal readonly int CellsPerItem;
        internal readonly int[] Sizes;
        internal readonly bool PatentMedicine;
        private readonly string quantityKey;
        private readonly string nameKey;

        internal Medicine(string itemId, string quantityKey, string nameKey, string spriteStem,
            int cellsPerItem, params int[] sizes)
        {
            ItemId = itemId;
            this.quantityKey = quantityKey;
            this.nameKey = nameKey;
            SpriteStem = spriteStem;
            CellsPerItem = cellsPerItem;
            Sizes = sizes;
        }

        internal Medicine(string itemId, string quantityKey, int cellsPerItem, params int[] sizes)
            : this(itemId, quantityKey, "medicine_" + itemId.ToLowerInvariant(), itemId.ToLowerInvariant(),
                cellsPerItem, sizes)
        {
            PatentMedicine = true;
        }

        internal string ProductionItemId
        {
            get
            {
                // Recipes are populated after startup and can be rebuilt when a save loads.
                // The certifier may be unavailable even when pressing works normally.
                if (ItemId == LegacyImmunivaxId)
                {
                    ChemFinisherRecipe recipe = ChemFinisherRecipe.GetRecipeById(NativeImmunivaxId);
                    if (recipe != null && recipe.requiredVolume > 0)
                        return NativeImmunivaxId;
                }
                return ItemId;
            }
        }

        internal bool MatchesItem(string id)
        {
            // Keep the case ID and accept legacy contents while the patent mod migrates old saves.
            return id == ItemId || (ItemId == LegacyImmunivaxId && id == NativeImmunivaxId);
        }

        internal string Name
        {
            get
            {
                return nameKey == null
                    ? LocHelper.GetLocalizedItem("item_" + ItemId + "_name")
                    : PackagingMod.Text(nameKey);
            }
        }

        internal string Quantity(int count)
        {
            return PackagingMod.Text(quantityKey, count);
        }

        internal string PackageName(string name, string quantity, int capacity)
        {
            if (quantityKey == "quantity_vials")
                quantity = PackagingMod.Text("case_quantity_vials", capacity);
            else if (quantityKey == "quantity_injectors")
                quantity = PackagingMod.Text("case_quantity_injectors_" + capacity, capacity);
            return PackagingMod.Text("case_name", name, quantity);
        }
    }

    internal sealed class PackageSize
    {
        internal readonly Medicine Medicine;
        internal readonly int Capacity;
        internal readonly bool Luxury;
        internal readonly bool Legacy;
        private readonly string layoutSuffix;

        internal PackageSize(Medicine medicine, int capacity, bool luxury, bool legacy, string layoutSuffix = "")
        {
            Medicine = medicine;
            Capacity = capacity;
            Luxury = luxury;
            Legacy = legacy;
            this.layoutSuffix = layoutSuffix;
        }

        internal string Id
        {
            get
            {
                string prefix = Legacy ? Package.BoxPrefix : "pps_med_pack_" + Medicine.ItemId + "_";
                return prefix + Capacity + layoutSuffix + (Luxury ? "_luxury" : "");
            }
        }

        internal string SpriteKey
        {
            get
            {
                string key = Medicine.SpriteStem + "_case_" + Capacity + layoutSuffix;
                return !Legacy && Medicine.ItemId == Package.DustId ? "new_" + key : key;
            }
        }

        internal bool SupportsResealing
        {
            get { return layoutSuffix == "_large" || Medicine.ItemId == "pink_alt_injector"; }
        }

        internal string OpenedSpriteKey
        {
            get { return SupportsResealing ? SpriteKey + "_opened" : null; }
        }

        internal int InventoryWidth
        {
            get
            {
                if (Medicine.CellsPerItem == 3)
                    return Capacity / 5 * Medicine.CellsPerItem;
                if (Medicine.CellsPerItem == 6)
                    return Capacity == 2 ? 4 : 8;
                if (Medicine.PatentMedicine && Medicine.CellsPerItem == 4)
                    return Medicine.ItemId == "salve" ? (Capacity == 3 ? 2 : 4) : (Capacity == 10 ? 8 : 4);
                if (Medicine.CellsPerItem == 4)
                    return Capacity == 5 ? 4 : 8;
                return Capacity >= 30 ? 10 : 5;
            }
        }
    }

    internal static class Package
    {
        internal const string DustId = "dream_dust";
        internal const string UnlicensedPhagimycin = "unlicensed_phagimycin_pill";
        internal const string LicensedPhagimycin = "phagimycin_pill";
        internal const string BoxPrefix = "pps_dream_dust_box_";
        internal const string FactorySealTag = "PPS_MED_PACK_FACTORY_SEAL";
        internal const string RepackedTag = "PPS_MED_PACK_REPACKED";
        private static readonly string[] MedicineTypes =
        {
            "MEDICAL", "HOUSEHOLD_GOOD", "NARCOTIC", "SUBSTANCE", "POISON", "CONTRABAND"
        };
        private static readonly Medicine[] Medicines =
        {
            new Medicine(DustId, "quantity_vials", "medicine_dream_dust", DustId, 1, 5, 10, 30),
            new Medicine("nightmare_dust", "quantity_vials", "medicine_nightmare_dust", "nightmare_dust", 1, 5, 10, 15),
            new Medicine("caffeine_pill", "quantity_tablets", null, "caffeine_pill", 1, 10, 20, 50),
            new Medicine("fanta_pill", "quantity_tablets", null, "phanta_pill", 1, 10, 20, 50),
            new Medicine("birth_control_pill", "quantity_tablets", null, "birth_control_pill", 1, 10, 20, 50),
            new Medicine("zyanide_pill", "quantity_tablets", null, "zyanide_pill", 1, 5, 10, 15),
            new Medicine("pink_alt_injector", "quantity_injectors", null, "nomore_injector", 4, 5, 10)
        };
        private static readonly Medicine[] PatentMedicines =
        {
            new Medicine(UnlicensedPhagimycin, "quantity_tablets", 1, 10, 20, 50),
            new Medicine("pink_injector", "quantity_injectors", 4, 5, 10),
            new Medicine("PE_immunivax", "quantity_injectors", 4, 2, 5),
            new Medicine("black_injector", "quantity_injectors", 4, 2, 5),
            new Medicine("salve", "quantity_salve", 4, 3, 6),
            new Medicine("blue_blood_bag", "quantity_bags", 6, 2, 4, 8),
            new Medicine("pure_white_injector", "quantity_injector_units", 3, 5, 10, 20)
        };
        private static readonly Medicine LicensedPills =
            new Medicine(LicensedPhagimycin, "quantity_tablets", 1, 10, 20, 50);
        private static readonly Dictionary<string, PackageSize> Boxes = BuildCatalog();

        private static Dictionary<string, PackageSize> BuildCatalog()
        {
            var boxes = new Dictionary<string, PackageSize>(StringComparer.Ordinal);
            foreach (Medicine medicine in Medicines)
                foreach (int capacity in medicine.Sizes)
                {
                    // Keep the original factory and exterior for boxes already in saves.
                    AddSizes(boxes, medicine, capacity, false);
                    if (capacity == 15 && (medicine.ItemId == "nightmare_dust" || medicine.ItemId == "zyanide_pill"))
                        AddSizes(boxes, medicine, capacity, false, "_wide");
                    string layout = ProductionLayoutSuffix(medicine);
                    if (layout.Length != 0)
                        AddSizes(boxes, medicine, capacity, false, layout);
                }
            foreach (int capacity in new[] { 10, 20, 50 })
                AddSizes(boxes, Medicines[0], capacity, true);
            // Always register the containers so saved boxes can still be opened with the other mod disabled.
            foreach (Medicine medicine in PatentMedicines)
                foreach (int capacity in medicine.Sizes)
                    AddSizes(boxes, medicine, capacity, false, ProductionLayoutSuffix(medicine));
            foreach (int capacity in LicensedPills.Sizes)
                AddSizes(boxes, LicensedPills, capacity, false, ProductionLayoutSuffix(LicensedPills));
            return boxes;
        }

        private static void AddSizes(Dictionary<string, PackageSize> boxes, Medicine medicine, int capacity, bool legacy,
            string layoutSuffix = "")
        {
            var regular = new PackageSize(medicine, capacity, false, legacy, layoutSuffix);
            var luxury = new PackageSize(medicine, capacity, true, legacy, layoutSuffix);
            boxes.Add(regular.Id, regular);
            boxes.Add(luxury.Id, luxury);
        }

        private static string ProductionLayoutSuffix(Medicine medicine)
        {
            return medicine.ItemId == "pink_alt_injector" ? "" : "_large";
        }

        internal static string ProductionBoxId(Medicine medicine, int capacity, bool luxury)
        {
            return new PackageSize(medicine, capacity, luxury, false, ProductionLayoutSuffix(medicine)).Id;
        }

        internal static Medicine FindMedicine(string id)
        {
            foreach (Medicine medicine in Medicines)
                if (medicine.ItemId == id)
                    return medicine;
            return null;
        }

        internal static Medicine FindRandomStockMedicine(string id)
        {
            Medicine original = FindMedicine(id);
            if (original != null)
                return original;
            if (!PackagingMod.PatentCompatibilityEnabled
                || !ModHelper.IsModRunning(PackagingMod.PatentMedicineId))
                return null;
            if (id == LicensedPills.ItemId)
                return LicensedPills;
            foreach (Medicine medicine in PatentMedicines)
                if (medicine.ItemId == id && id != UnlicensedPhagimycin && id != "PE_immunivax")
                    return medicine;
            return null;
        }

        internal static Medicine FindProductionMedicine(string id)
        {
            Medicine original = FindMedicine(id);
            if (original != null || !PackagingMod.PatentCompatibilityEnabled
                || !ModHelper.IsModRunning(PackagingMod.PatentMedicineId))
                return original;
            foreach (Medicine medicine in PatentMedicines)
                if (medicine.ProductionItemId == id && ChemFinisherRecipe.GetRecipeById(id) != null)
                    return medicine;
            return null;
        }

        internal static PackageSize FindBox(string id)
        {
            PackageSize box;
            return id != null && Boxes.TryGetValue(id, out box) ? box : null;
        }

        internal static PackagingInventory CaseInventory(GameItem item)
        {
            if (item == null || item.contentWindow == null || FindBox(item.identifier) == null)
                return null;
            return item.contentWindow.childElement as PackagingInventory;
        }

        // Only callers deciding on a whole case should inherit its contents' risk.
        // Giving the shell a criminal tag would count it again during inspection.
        internal static bool IsContrabandWithContents(GameItem item)
        {
            if (ContrabandHelper.IsContraband(item))
                return true;
            PackagingInventory inventory = CaseInventory(item);
            if (inventory != null)
                foreach (GameItem unit in inventory.childItems)
                    if (unit.unitCount > 0 && ContrabandHelper.IsContraband(unit))
                        return true;
            return false;
        }

        internal static GameInventory DreamDustBoxContents(GameItem item)
        {
            PackageSize box = item == null ? null : FindBox(item.identifier);
            if (box == null || box.Medicine.ItemId != DustId || item.contentWindow == null)
                return null;
            return item.contentWindow.childElement as GameInventory;
        }

        internal static void Register(ModItemDirectory directory)
        {
            foreach (PackageSize box in Boxes.Values)
                if (!DirectoryMaster.Has<GameItem>(box.Id))
                    directory.Add(box.Id, delegate { return CreateBox(box); });
        }

        private static GameItem CreateBox(PackageSize spec)
        {
            Medicine medicine = spec.Medicine;
            int capacity = spec.Capacity;
            int width = spec.InventoryWidth;
            var inventory = new PackagingInventory(width, capacity * medicine.CellsPerItem / width);
            inventory.SetMachineryStyle();
            var window = new PixelWindow(true, null, WindowStyle.Machinery);
            window.Attach(inventory);
            GameItem box = ItemDirectory.CreateEmptyItem(spec.Id);
            box.SetContentWindow(window)
                .SetSpriteAndShapeFromMod(PackagingMod.Id, spec.SpriteKey);
            Action localizeBox = delegate { LocalizeBox(box, FindBox(box.identifier) ?? spec); };
            localizeBox();
            box.unitValue = 0;
            ContainerHelper.InitContainerItemTagOnly(inventory, box);
            ContainerHelper.AddContainerTooltipTag(box);
            box.EnableTag(ContainerHelper.STORABLE_PACKAGE_TAG, false);
            AudioHelper.InitCartonBox(box);

            inventory.mayInventoryAddItemFunc = delegate(GameItem item, GameInventory target)
            {
                return (FindBox(box.identifier) ?? spec).Medicine.MatchesItem(item.identifier) && GeneralHelper.IsItemOwned(item)
                    && GeneralHelper.IsItemOwned(box);
            };
            inventory.mayInventoryRemoveItemFunc = delegate(GameItem item, GameInventory target)
            {
                return GeneralHelper.IsItemOwned(box);
            };
            inventory.maxSlotAddItemFunc = delegate(GameItem item, GameInventory target, SlotMarker slot)
            {
                return item.parentInventory == target ? item.unitCount : Math.Max(0, capacity - Count(target));
            };

            MachineryButton repackButton = null;
            if (spec.SupportsResealing)
            {
                repackButton = new MachineryButton(PackagingMod.Text("button_repack"), null, -1, -1);
                repackButton.Hide();
                window.AddHeaderButton(repackButton);
            }

            Action refresh = delegate
            {
                if (!IsLiveBox(box, window))
                    return;
                int units = Count(inventory);
                window.SetTitle(PackagingMod.Text("case_window_title", box.name, units, capacity));
                RefreshMedicineTypes(box, inventory);
                // The factory ID preserves four-module eligibility even if the contents are replaced.
                if (spec.Luxury && units > 0 && AveragePurity(inventory, units) >= ChemicalProductHelper.PURE_GRADE)
                    box.SetGameItemType("LUXURY_ITEM");
                else
                    box.RemoveGameItemType("LUXURY_ITEM");

                if (repackButton != null)
                {
                    if (HasClosedAppearance(box))
                    {
                        if (repackButton.Hide())
                            window.Validate();
                    }
                    else
                    {
                        string label = PackagingMod.Text("button_repack");
                        if (repackButton.text != label)
                            repackButton.SetText(label);
                        string reason = RepackBlockReason(box, inventory);
                        repackButton.SetDescription(reason ?? PackagingMod.Text("button_repack_description"));
                        repackButton.SetDisabled(reason != null);
                        if (repackButton.Show())
                            window.Validate();
                    }
                }
            };
            if (repackButton != null)
                repackButton.SetCallback(delegate
                {
                    if (IsLiveBox(box, window) && !HasClosedAppearance(box)
                        && RepackBlockReason(box, inventory) == null)
                        SetRepacked(box, true);
                    refresh();
                });

            WatchTransfers(box, inventory, capacity, refresh);
            box.onLoaded += delegate
            {
                localizeBox();
                if (Count(inventory) < capacity)
                    BreakSeal(box);
                refresh();
                RefreshPackageSprite(box);
            };
            window.openCallback += delegate
            {
                localizeBox();
                refresh();
            };
            refresh();
            return box;
        }

        private static void WatchTransfers(GameItem box, PackagingInventory inventory, int capacity, Action refresh)
        {
            PixelWindow window = box.contentWindow;
            bool checkingRemoval = false;
            HashSet<GameItem> detached = null;
            Action<GameItem, GameInventory, SlotMarker> observeDestination = (item, destination, slot) =>
            {
                // Direct Expel/UncheckedAccept moves may bypass SlotMarker entirely.
                if (destination != inventory && IsLiveBox(box, window))
                    BreakSeal(box);
            };
            Action refreshAfterRemoval = delegate
            {
                refresh();
                if (!IsLiveBox(box, window) || checkingRemoval || !HasClosedAppearance(box) || Count(inventory) >= capacity)
                    return;

                // The game temporarily expels items when moving or sorting them within the same box.
                Action confirmRemoval = delegate
                {
                    checkingRemoval = false;
                    bool replaced = false;
                    if (detached != null)
                    {
                        foreach (GameItem item in detached)
                        {
                            item.onSlotAddItemFunc -= observeDestination;
                            if (item.unitCount > 0 && item.parentInventory != inventory)
                                replaced = true;
                        }
                        detached = null;
                    }
                    if (IsLiveBox(box, window) && (replaced || Count(inventory) < capacity))
                        BreakSeal(box);
                    refresh();
                };
                checkingRemoval = true;
                ConfirmNextFrame(confirmRemoval);
            };
            inventory.onSlotAddItemEndFunc += delegate { refresh(); };
            inventory.onSlotRemoveItemEndFunc += (item, source, slot) =>
            {
                if (IsLiveBox(box, window) && HasClosedAppearance(box) && Count(inventory) < capacity)
                {
                    if (detached == null)
                        detached = new HashSet<GameItem>();
                    if (detached.Add(item))
                        item.onSlotAddItemFunc += observeDestination;
                }
                refreshAfterRemoval();
            };
            inventory.onSlotChangeAmountItemFunc += delegate { refreshAfterRemoval(); };
        }

        private static void ConfirmNextFrame(Action confirm)
        {
            if (ModHelper.StartCoroutine(PackagingMod.Id, AfterInventoryChange(confirm)) == null)
                confirm();
        }

        private static void LocalizeBox(GameItem box, PackageSize spec)
        {
            string name = spec.Medicine.Name;
            string quantity = spec.Medicine.Quantity(spec.Capacity);
            box.name = spec.Medicine.PackageName(name, quantity, spec.Capacity);
            box.shortDescription = PackagingMod.Text("case_description", name, quantity);
        }

        internal static PackageSize PhagimycinCounterpart(PackageSize spec, bool licensed)
        {
            if (spec == null || (spec.Medicine.ItemId != UnlicensedPhagimycin
                && spec.Medicine.ItemId != LicensedPhagimycin))
                return null;
            string drug = licensed ? LicensedPhagimycin : UnlicensedPhagimycin;
            return FindBox("pps_med_pack_" + drug + "_" + spec.Capacity + "_large"
                + (spec.Luxury ? "_luxury" : ""));
        }

        internal static void ChangePhagimycinCase(GameItem box, PackageSize spec, bool sealedCase)
        {
            box.identifier = spec.Id;
            box.identifierName = TagSystem.StringToDisplayString(spec.Id);
            box.SetSprite(PackagingMod.Id, spec.SpriteKey);
            LocalizeBox(box, spec);
            box.SetEnableDisableTag(FactorySealTag, sealedCase);
            RefreshPackageSprite(box);
        }

        private static bool IsLiveBox(GameItem box, PixelWindow window)
        {
            var element = box as GameItemElement;
            return box.contentWindow == window && (element == null || !element.IsDestroyed());
        }

        private static IEnumerator AfterInventoryChange(Action confirmRemoval)
        {
            yield return null;
            confirmRemoval();
        }

        internal static void RefreshMedicineTypes(GameItem box, GameInventory inventory)
        {
            foreach (string type in MedicineTypes)
            {
                bool containsType = false;
                foreach (GameItem medicine in inventory.childItems)
                {
                    if (medicine.unitCount > 0 && medicine.IsGameItemType(type))
                    {
                        containsType = true;
                        break;
                    }
                }

                if (containsType)
                {
                    if (!box.IsGameItemType(type) || !box.IsTag(type))
                        box.SetGameItemType(type);
                }
                else if (box.IsGameItemType(type) || box.IsTag(type))
                    box.RemoveGameItemType(type);
            }
        }

        internal static void BreakSeal(GameItem box)
        {
            if (box.IsTag(FactorySealTag))
                SetFactorySeal(box, false);
            if (box.IsTag(RepackedTag))
                SetRepacked(box, false);
        }

        internal static void SetFactorySeal(GameItem box, bool sealedCase)
        {
            if (box.SetEnableDisableTag(FactorySealTag, sealedCase))
                RefreshPackageSprite(box);
        }

        internal static void SetRepacked(GameItem box, bool repacked)
        {
            if (box.SetEnableDisableTag(RepackedTag, repacked))
                RefreshPackageSprite(box);
        }

        internal static bool HasClosedAppearance(GameItem box)
        {
            return box.IsTag(FactorySealTag) || box.IsTag(RepackedTag);
        }

        private static string RepackBlockReason(GameItem box, GameInventory inventory)
        {
            PackageSize spec = FindBox(box.identifier);
            if (spec == null || !spec.SupportsResealing
                || !GeneralHelper.IsItemOwned(box) || LockHelper.IsCurrentlyLocked(box))
                return PackagingMod.Text("button_repack_unavailable");

            int units = Count(inventory);
            if (units < spec.Capacity)
                return PackagingMod.Text("button_repack_missing", spec.Medicine.Quantity(spec.Capacity - units));
            if (units != spec.Capacity)
                return PackagingMod.Text("button_repack_contents");
            foreach (GameItem item in inventory.childItems)
                if (!spec.Medicine.MatchesItem(item.identifier) || !GeneralHelper.IsItemEffectivelyOwned(item))
                    return PackagingMod.Text("button_repack_contents");
            return null;
        }

        private static void RefreshPackageSprite(GameItem box)
        {
            var element = box as GameItemElement;
            if (element != null)
                element.ValidatePartialSprite();
        }

        internal static int Count(GameInventory inventory)
        {
            int count = 0;
            foreach (GameItem item in inventory.childItems)
                count += item.unitCount;
            return count;
        }

        internal static double AveragePurity(GameInventory inventory, int units)
        {
            double totalPurity = 0;
            foreach (GameItem item in inventory.childItems)
                totalPurity += ChemicalProductHelper.GetPurity(item) * item.unitCount;
            return totalPurity / units;
        }
    }

    [HarmonyPatch(typeof(GameItemElement), "ResolveSpriteByName")]
    internal static class PackageDisplaySprites
    {
        private static readonly Dictionary<UnityEngine.Sprite, UnityEngine.Sprite> RenderSprites =
            new Dictionary<UnityEngine.Sprite, UnityEngine.Sprite>();

        private static void Postfix(GameItemElement __instance, string __0, ref UnityEngine.Sprite __result)
        {
            if (__instance.spriteAtlasPath != PackagingMod.Id || !__instance.useSpriteFromMod || __result == null)
                return;

            if (__0 == __instance.spritePath && !Package.HasClosedAppearance(__instance))
            {
                PackageSize spec = Package.FindBox(__instance.identifier);
                string openedKey = spec == null ? null : spec.OpenedSpriteKey;
                if (openedKey != null && __0 == spec.SpriteKey)
                {
                    // The sealed sprite key still controls the saved shape and inventory footprint.
                    UnityEngine.Sprite opened = __instance.ResolveSpriteByName(openedKey);
                    if (opened != null && opened.rect.size == __result.rect.size)
                        __result = opened;
                    return;
                }
            }

            if (__0 != "caffeine_pill_case_10" && __0 != "phanta_pill_case_10"
                && __0 != "birth_control_pill_case_10")
                return;

            UnityEngine.Sprite detailAsset = __instance.ResolveSpriteByName(__0 + "_detail");
            if (detailAsset == null || detailAsset.rect.width != __result.rect.width * 2
                || detailAsset.rect.height != __result.rect.height * 2)
                return;

            // The stock factory still derives the saved grid shape from the 16px base sprite.
            // Unity's native UI size uses pixels per unit, so the detailed sprite draws at the same size.
            UnityEngine.Sprite detailed;
            if (!RenderSprites.TryGetValue(detailAsset, out detailed) || detailed == null)
            {
                detailed = UnityEngine.Sprite.Create(detailAsset.texture, detailAsset.rect,
                    new UnityEngine.Vector2(0.5f, 0.5f), __result.pixelsPerUnit * 2);
                RenderSprites[detailAsset] = detailed;
            }
            if (detailed != null)
                __result = detailed;
        }
    }

    [HarmonyPatch(typeof(ContrabandHelper), "CreateContrabandItemTooltip")]
    internal static class PackageContrabandTooltip
    {
        private static void Postfix(RichTextBuilder __0, GameItem __1)
        {
            if (Package.FindBox(__1.identifier) == null || __1.contentWindow == null
                || ContrabandHelper.IsContraband(__1))
                return;
            var contents = __1.contentWindow.childElement as GameInventory;
            if (contents == null)
                return;

            // Report the contents through the original tooltip without treating the case as an extra seized item.
            GameItem highest = null;
            int highestLevel = 0;
            foreach (GameItem medicine in contents.childItems)
            {
                if (medicine.unitCount <= 0)
                    continue;
                int level = ContrabandHelper.GetContrabandLevelInInt(medicine);
                if (level > highestLevel)
                {
                    highest = medicine;
                    highestLevel = level;
                }
            }
            if (highest != null)
                ContrabandHelper.CreateContrabandItemTooltip(__0, highest);
        }
    }

    [HarmonyPatch(typeof(ContrabandHelper), "ApplyContrabandFeature")]
    internal static class PackageVendorContrabandMarkup
    {
        private static void Postfix(GameItem __0)
        {
            // Player-owned cases already price their contents in OnAddedToWeightedArea.
            // A merchant charging contraband markup applies that feature only to the outer item.
            if (!GeneralHelper.IsItemOwned(__0) && Package.FindBox(__0.identifier) != null)
                __0.ApplyContrabandFeatureToChildren();
        }
    }

    [HarmonyPatch(typeof(GameItemElement), "GetTooltipBasic")]
    internal static class PackageSealTooltip
    {
        private static void Postfix(GameItemElement __instance, RichTextBuilder __result)
        {
            PackageSize spec = Package.FindBox(__instance.identifier);
            if (spec == null || __instance.contentWindow == null)
                return;
            var contents = __instance.contentWindow.childElement as GameInventory;
            if (contents == null)
                return;

            int units = Package.Count(contents);
            __result.AddLine(PackagingMod.Text("tooltip_quantity", units, spec.Capacity));
            if (units > 0)
            {
                __result.AddLine(PackagingMod.Text("tooltip_purity", Package.AveragePurity(contents, units)));
                if (spec.SupportsResealing)
                {
                    double minimum = double.PositiveInfinity;
                    double maximum = double.NegativeInfinity;
                    foreach (GameItem item in contents.childItems)
                    {
                        if (item.unitCount <= 0)
                            continue;
                        double purity = ChemicalProductHelper.GetPurity(item);
                        minimum = Math.Min(minimum, purity);
                        maximum = Math.Max(maximum, purity);
                    }
                    if (Math.Round(minimum, 2) < Math.Round(maximum, 2))
                        __result.AddLine(PackagingMod.Text("tooltip_purity_range", minimum, maximum));
                }
            }
            bool sealedCase = __instance.IsTag(Package.FactorySealTag);
            string sealStatus = sealedCase ? "tooltip_sealed" : "tooltip_opened";
            if (!sealedCase && __instance.IsTag(Package.RepackedTag))
                sealStatus = "tooltip_repacked";
            __result.AddLine(PackagingMod.Text(sealStatus), bold: true);
            if (sealedCase)
                __result.AddLine(PackagingMod.Text("tooltip_seal_bonus"));
        }
    }

    [HarmonyPatch]
    internal static class PackageSealTradePrice
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.DeclaredMethod(typeof(PlayerStore), "CanBuyItemFromTable");
            yield return AccessTools.DeclaredMethod(typeof(PlayerStore), "BuyItem");
            yield return AccessTools.DeclaredMethod(typeof(PlayerStore), "BuyAllItemFromTable");
            yield return AccessTools.DeclaredMethod(typeof(PlayerStore), "SellItem");
            yield return AccessTools.DeclaredMethod(typeof(PlayerStore), "SellAllItemFromTable");
            yield return AccessTools.DeclaredMethod(typeof(PlayerStore), "OnItemsSold");
            yield return AccessTools.DeclaredMethod(typeof(PlayerStore), "GetWholesalePrice");
            yield return AccessTools.DeclaredMethod(typeof(StoreClient), "HasBudgetLeftToBuy");
            yield return AccessTools.DeclaredMethod(typeof(NegociationUIManager), "GetFinalOfferValue");
            yield return AccessTools.DeclaredMethod(typeof(NegociationUIManager), "SumNegociatedValue");
            yield return AccessTools.DeclaredMethod(typeof(NegociationUIManager), "BuildSignature");
            yield return AccessTools.DeclaredMethod(typeof(NegociationUIManager), "BuildBuying");
            yield return AccessTools.DeclaredMethod(typeof(NegociationUIManager), "BuildSelling");
            yield return AccessTools.DeclaredMethod(typeof(NegociationUIManager), "OnWholesaleClick");
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo original = AccessTools.DeclaredMethod(typeof(GameItem), "GetNegociatedValue");
            MethodInfo tradePrice = AccessTools.DeclaredMethod(typeof(PackageSealTradePrice), "GetTradePrice");
            foreach (CodeInstruction instruction in instructions)
            {
                // Only the shop uses the premium. Other price readers still call the original method.
                if ((instruction.opcode == OpCodes.Call || instruction.opcode == OpCodes.Callvirt)
                    && Equals(instruction.operand, original))
                {
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = tradePrice;
                }
                yield return instruction;
            }
        }

        internal static long GetTradePrice(GameItem item)
        {
            return AddSealPremium(item, item.GetNegociatedValue());
        }

        internal static long AddSealPremium(GameItem item, long price)
        {
            if (!item.IsTag(Package.FactorySealTag) || Package.FindBox(item.identifier) == null)
                return price;
            long premium = price / 20;
            return price > long.MaxValue - premium ? long.MaxValue : price + premium;
        }
    }

    [HarmonyPatch]
    internal static class PackageChemicalFeedback
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.DeclaredMethod(typeof(SoldItem), "HandleSoldItem");
            yield return AccessTools.DeclaredMethod(typeof(SoldItem), "SelectEligibleChemicalItem");
            yield return AccessTools.Method("SoldItem+<>c:<SelectEligibleChemicalItem>b__18_0");
            yield return AccessTools.DeclaredMethod(typeof(StoreClientListSpec), "CreateChemicalReturningClient");
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo original = AccessTools.DeclaredMethod(typeof(SoldItem), "GetGameItem");
            MethodInfo representative = AccessTools.DeclaredMethod(typeof(PackageChemicalFeedback), "GetFeedbackItem");
            foreach (CodeInstruction instruction in instructions)
            {
                if ((instruction.opcode == OpCodes.Call || instruction.opcode == OpCodes.Callvirt)
                    && Equals(instruction.operand, original))
                {
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = representative;
                }
                yield return instruction;
            }
        }

        private static GameItem GetFeedbackItem(SoldItem sale)
        {
            return SelectMedicine(sale.GetGameItem());
        }

        private static GameItem SelectMedicine(GameItem item)
        {
            PackageSize box = item == null ? null : Package.FindBox(item.identifier);
            if (box == null || item.contentWindow == null || LockHelper.IsCurrentlyLocked(item))
                return item;
            var contents = item.contentWindow.childElement as GameInventory;
            if (contents == null)
                return item;

            // Vanilla picks the strongest feedback among a customer's purchases.
            // Use the same rule inside a case while keeping the single sale and its actual price.
            GameItem representative = null;
            int highestFeedback = int.MinValue;
            foreach (GameItem medicine in contents.childItems)
            {
                if (!box.Medicine.MatchesItem(medicine.identifier) || medicine.unitCount <= 0
                    || medicine.IsTag("ITEM_BEHIND_LOCK_TAG") || !medicine.IsTag("CHEMICAL_INTENT_TAG"))
                    continue;
                int feedback = ChemicalFeedbackHelper.GetItemFeedbackLevel(medicine);
                if (feedback > highestFeedback)
                {
                    representative = medicine;
                    highestFeedback = feedback;
                }
            }
            return representative ?? item;
        }
    }

    [HarmonyPatch(typeof(PlayerStore), "OnItemsSold")]
    internal static class PackageBarterContraband
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo original = AccessTools.DeclaredMethod(typeof(SecData), "CheckSoldContraband");
            MethodInfo withContents = AccessTools.DeclaredMethod(typeof(PackageBarterContraband), "CheckSoldContraband");
            foreach (CodeInstruction instruction in instructions)
            {
                if ((instruction.opcode == OpCodes.Call || instruction.opcode == OpCodes.Callvirt)
                    && Equals(instruction.operand, original))
                {
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = withContents;
                }
                yield return instruction;
            }
        }

        private static void CheckSoldContraband(SecData security, GameItem item, StoreClient client)
        {
            security.CheckSoldContraband(item, client);
            if (Package.FindBox(item.identifier) == null)
                return;

            // Cash sales already walk the contents in PerformOnSoldCheck.
            foreach (GameItem medicine in item.FindAllChildItems())
                if (medicine.unitCount > 0 && !medicine.IsTag("ITEM_BEHIND_LOCK_TAG"))
                    security.CheckSoldContraband(medicine, client);
        }
    }

    [HarmonyPatch(typeof(NegociationUIManager), "AddFeatureSection")]
    internal static class PackageQuoteFeatures
    {
        private static void Postfix(GameItem __0, ItemFeature.ValueStage __1, string __2,
            List<ValueTuple<string, List<ItemFeature>>> __3)
        {
            PackageSize box = Package.FindBox(__0.identifier);
            if (box == null)
                return;

            List<ItemFeature> features = __3.Count > 0 && __3[__3.Count - 1].Item1 == __2
                ? __3[__3.Count - 1].Item2 : null;
            var shown = new HashSet<string>();
            if (features != null)
            {
                foreach (ItemFeature feature in features)
                    shown.Add(DisplayText(feature));
            }

            if (__1 == ItemFeature.ValueStage.Final && __0.IsTag(Package.FactorySealTag))
            {
                ItemFeature sealFeature = CreateSealDisplayFeature();
                if (shown.Add(DisplayText(sealFeature)))
                {
                    if (features == null)
                    {
                        features = new List<ItemFeature>();
                        __3.Add(new ValueTuple<string, List<ItemFeature>>(__2, features));
                    }
                    features.Add(sealFeature);
                }
            }

            if (__0.IsTag("IGNORE_CHILD_VALUE")
                || (__1 == ItemFeature.ValueStage.Final
                    && (!box.Medicine.PatentMedicine || !PackagingMod.PatentCompatibilityEnabled)))
                return;

            string category = __1 == ItemFeature.ValueStage.Innate
                ? "CATEGORY_CHEMICAL_PURITY"
                : __1 == ItemFeature.ValueStage.Market ? "contrabandMarkUp" : "PE_PHARMA_BRAND_AUTHENTICITY";

            foreach (GameItem item in __0.FindAllChildItems())
            {
                if (item.unitCount <= 0 || item.IsTag("ITEM_BEHIND_LOCK_TAG"))
                    continue;

                foreach (ItemFeature feature in item.itemFeatures)
                {
                    if (feature.category != category || feature.GetValueStage() != __1
                        || feature.isDisabled || !feature.IsInitiallyShown()
                        || (feature.GetPublicHidden() && !feature.IsExposed())
                        || !shown.Add(DisplayText(feature)))
                        continue;

                    if (features == null)
                    {
                        features = new List<ItemFeature>();
                        __3.Add(new ValueTuple<string, List<ItemFeature>>(__2, features));
                    }
                    features.Add(feature);
                }
            }
        }

        private static ItemFeature CreateSealDisplayFeature()
        {
            string label = PackagingMod.Text("quote_sealed_bonus");
            var feature = new ItemFeature("PPS_FACTORY_SEAL");
            feature.identifier = "pps_factory_seal_bonus";
            feature.SetValueStage(ItemFeature.ValueStage.Final);
            feature.SetPublicDisplay(label);
            feature.SetActualDisplay(label);
            feature.SetValueModifier(5);
            feature.SetPreExposedValueMod(5, false);
            feature.isExposable = false;
            return feature;
        }

        private static string DisplayText(ItemFeature feature)
        {
            return feature.IsExposed() ? feature.GetExposedString() : feature.GetPublicDisplay();
        }
    }

    [HarmonyPatch(typeof(StoreClient), "IsClientBuyingThisItem", new[] { typeof(GameItem), typeof(bool) })]
    internal static class PackagePurchaseInterest
    {
        private static void Postfix(StoreClient __instance, GameItem __0, bool __1, ref bool __result)
        {
            if (__0 == null)
                return;

            bool isReturning = __instance.identifier == "chemical_returning_client";
            PackageSize box = Package.FindBox(__0.identifier);
            bool matchesLuxury = box != null && box.Luxury && __0.IsTag("LUXURY_ITEM")
                && __instance.clientBuyingTagList.Contains("LUXURY_ITEM");
            if (box != null && box.Medicine.PatentMedicine)
            {
                if (PackagingMod.PatentCompatibilityEnabled)
                    __result = CanBuyPatentPackage(__instance, __0, box.Medicine, matchesLuxury);
                return;
            }
            string medicineId = box == null ? __0.identifier : box.Medicine.ItemId;
            bool matchesMedicine = isReturning && RequestsMedicine(__instance, medicineId);
            if (box == null)
            {
                if (!__result && matchesMedicine)
                    __result = !__instance.IsClientRefusingItem(__0, __1);
                return;
            }

            bool buysSubstance = __instance.clientBuyingTagList.Contains("SUBSTANCE");
            bool buysContraband = __instance.clientBuyingTagList.Contains("CONTRABAND");
            if (!isReturning && !matchesLuxury
                && ((!buysSubstance && !buysContraband)
                    || (__result && !MatchesCategory(__0, buysSubstance, buysContraband))))
                return;

            __result = false;
            if ((!matchesMedicine && !buysSubstance && !buysContraband && !matchesLuxury)
                || __instance.IsClientRefusingItem(__0, true)
                || LockHelper.IsCurrentlyLocked(__0) || __0.contentWindow == null)
                return;

            var contents = __0.contentWindow.childElement as GameInventory;
            if (contents == null)
                return;
            List<GameItem> items = contents.childItems;
            if (items.Count == 0)
                return;

            // Luxury applies to the whole case. Other category buyers assess the actual drugs.
            foreach (GameItem item in items)
            {
                if (item.identifier != medicineId || item.unitCount <= 0
                    || (!matchesMedicine && !matchesLuxury
                        && !MatchesCategory(item, buysSubstance, buysContraband))
                    || (!__1 && __instance.IsClientRefusingItem(item, false)))
                    return;
            }
            __result = true;
        }

        private static bool CanBuyPatentPackage(StoreClient client, GameItem box, Medicine medicine, bool matchesLuxury)
        {
            if (!ModHelper.IsModRunning(PackagingMod.PatentMedicineId)
                || LockHelper.IsCurrentlyLocked(box) || box.contentWindow == null
                || (matchesLuxury && client.IsClientRefusingItem(box, true)))
                return false;
            var contents = box.contentWindow.childElement as GameInventory;
            if (contents == null || contents.childItems.Count == 0)
                return false;
            // The luxury tag supplies buying interest for the case. Each dose still faces refusal rules.
            foreach (GameItem item in contents.childItems)
                if (!medicine.MatchesItem(item.identifier) || item.unitCount <= 0
                    || (matchesLuxury ? client.IsClientRefusingItem(item, false)
                        : !client.IsClientBuyingThisItem(item, false)))
                    return false;
            return true;
        }

        private static bool MatchesCategory(GameItem item, bool buysSubstance, bool buysContraband)
        {
            return (buysSubstance && item.IsTag("SUBSTANCE"))
                || (buysContraband && item.IsTag("CONTRABAND"));
        }

        private static bool RequestsMedicine(StoreClient client, string medicineId)
        {
            // Vanilla records the ID of the item sold, which can be a package of any size.
            foreach (string requestedId in client.clientBuyingIdList)
            {
                PackageSize requestedBox = Package.FindBox(requestedId);
                if ((requestedBox == null ? requestedId : requestedBox.Medicine.ItemId) == medicineId)
                    return true;
            }
            return false;
        }
    }

    [HarmonyPatch("StoreClientListCartel+<>c__DisplayClass5_1", "<CreateCartelHandlerWeekly>b__3", MethodType.Normal)]
    internal static class CartelWeeklyCollectBoxes
    {
        private static void Postfix(GameItem __0, List<GameItem> ___handedDust)
        {
            GameInventory contents = Package.DreamDustBoxContents(__0);
            if (contents == null || LockHelper.IsCurrentlyLocked(__0))
                return;

            // Dream Dust vials are unstackable. Vanilla counts each submitted vial and reads its purity.
            foreach (GameItem vial in contents.childItems)
            {
                if (vial.identifier != Package.DustId || vial.unitCount <= 0 || vial.parentInventory != contents)
                    continue;
                ___handedDust.Add(vial);
                GeneralHelper.SetItemOwned(vial, false);
            }
        }
    }

    [HarmonyPatch(typeof(StoreClientListCartel), "ConsumeDust")]
    internal static class CartelWeeklyConsumeBoxes
    {
        private static void Prefix(List<GameItem> __0, out HashSet<GameItem> __state)
        {
            __state = null;
            foreach (GameItem vial in __0)
            {
                if (vial == null || vial.parentInventory == null)
                    continue;
                GameItem box = GraphUtils.FindParentType<GameItem>(vial.parentInventory, null, null);
                if (Package.DreamDustBoxContents(box) != vial.parentInventory)
                    continue;
                if (__state == null)
                    __state = new HashSet<GameItem>();
                __state.Add(box);
            }
        }

        private static void Postfix(HashSet<GameItem> __state)
        {
            if (__state == null)
                return;
            foreach (GameItem box in __state)
            {
                GameInventory contents = Package.DreamDustBoxContents(box);
                if (box.parentInventory == null || contents == null || contents.childItems.Count != 0)
                    continue;
                GeneralHelper.SetItemOwned(box, false);
                box.Destroy();
            }
        }
    }

    [HarmonyPatch(typeof(SaveManager), "DecodeNodes")]
    internal static class ShrinkSavedBoxes
    {
        private static void Prefix(List<SaveItemNode> __0)
        {
            if (__0 == null)
                return;

            Dictionary<long, SaveItemNode> items = null;
            foreach (SaveItemNode node in __0)
            {
                PackageSize spec = node == null ? null : Package.FindBox(node.identifier);
                if (spec == null || !spec.Legacy)
                    continue;

                ShrinkLegacyExterior(node, spec);
                if (node.childItems == null || node.childItems.Count == 0)
                    continue;
                if (items == null)
                {
                    items = new Dictionary<long, SaveItemNode>();
                    foreach (SaveItemNode child in __0)
                        if (child != null)
                            items[child.uuid] = child;
                }
                RepositionVials(node, spec, items);
            }
        }

        private static void ShrinkLegacyExterior(SaveItemNode node, PackageSize spec)
        {
            if (node.spriteAtlasPath != "Items/items_container" || node.spritePath != "med_box")
                return;

            int size = spec.Capacity;
            int width = size == 50 ? 2 : 1;
            int height = size == 10 ? 1 : 2;
            // Preserve the saved transform before the game places the case in its parent inventory.
            if (node.itemShape != null)
                node.itemShape = new GridShapeBuilder(node.itemShape).SetDataFill(width, height, 1);
            if (node.itemModifiedShape != null)
                node.itemModifiedShape = new GridShapeBuilder(node.itemModifiedShape).SetDataFill(width, height, 1);
            node.spriteAtlasPath = PackagingMod.Id;
            node.spritePath = spec.SpriteKey;
        }

        private static void RepositionVials(SaveItemNode box, PackageSize spec, Dictionary<long, SaveItemNode> items)
        {
            int capacity = spec.Capacity;
            int width = spec.InventoryWidth;
            int height = capacity / width;
            if (box.childItems.Count > capacity)
                return;

            var occupied = new bool[capacity];
            var displaced = new List<SaveItemNode>();
            foreach (long id in box.childItems)
            {
                SaveItemNode vial;
                if (!items.TryGetValue(id, out vial) || vial.identifier != Package.DustId)
                    return;
                GridShapeBuilder shape = vial.itemModifiedShape;
                if (shape == null || shape.width != 1 || shape.height != 1)
                    return;
                int x = shape.minX;
                int y = shape.minY;
                if (x >= 0 && x < width && y >= 0 && y < height && !occupied[y * width + x])
                    occupied[y * width + x] = true;
                else
                    displaced.Add(vial);
            }

            int cell = 0;
            foreach (SaveItemNode vial in displaced)
            {
                while (occupied[cell])
                    cell++;
                vial.itemModifiedShape = new GridShapeBuilder(vial.itemModifiedShape)
                    .SetPosition(cell % width, cell / width);
                occupied[cell] = true;
                cell++;
            }
        }
    }

    [HarmonyPatch(typeof(MachineChemFinisher), "ChemFinisher")]
    internal static class AddPackagingPanel
    {
        private static void Postfix(GameItem __result)
        {
            try
            {
                if (__result == null || __result.contentWindow == null)
                    return;
                MachineryPanelRow panels = __result.contentWindow.childElement as MachineryPanelRow;
                if (panels == null || panels.GetPanel("pps_packaging") != null)
                    return;

                GameSlotInventory input = panels.GetStorage(1) as GameSlotInventory;
                GameGridInventory output = panels.GetStorage(2) as GameGridInventory;
                if (input == null || output == null)
                    throw new InvalidOperationException("The original input and output slots could not be located.");

                var packaging = new PackagingPanel(__result, input, output);
                MachineryPanel panel = MachineHelper.Panel(PackagingMod.Text("panel_title"),
                    packaging.Controls, "pps_packaging", true);
                panels.Add(panel);
                __result.contentWindow.openCallback += delegate { panel.SetLabel(PackagingMod.Text("panel_title")); };
            }
            catch (Exception e)
            {
                PackagingMod.LogError("Could not attach packaging controls: " + e);
            }
        }
    }

    internal sealed class PackagingPanel
    {
        private readonly GameItem machine;
        private readonly GameSlotInventory input;
        private readonly GameGridInventory output;
        private readonly GameGridInventory modules = new PackagingInventory(4, 4);
        private readonly MachineryText status;
        private readonly MachineryButton[] buttons;
        private Medicine displayedMedicine;
        private bool producing;
        internal readonly MachineryStack Controls;

        internal PackagingPanel(GameItem machine, GameSlotInventory input, GameGridInventory output)
        {
            this.machine = machine;
            this.input = input;
            this.output = output;
            modules.SetMachineryStyle();
            ContainerHelper.AllowOnlyTaggedItemsOr(modules, new[] { "MODULE_TYPE_CHEM" }, true);
            modules.maxSlotAddItemFunc = delegate(GameItem item, GameInventory target, SlotMarker slot)
            {
                return item.parentInventory == target ? item.unitCount : Math.Max(0, 4 - Package.Count(target));
            };
            modules.onSlotAddItemEndFunc += delegate { ShowTier(); };
            modules.onSlotRemoveItemEndFunc += delegate { ShowTier(); };
            modules.onSlotChangeAmountItemFunc += delegate { ShowTier(); };

            status = new MachineryText("", 6, TMPro.HorizontalAlignmentOptions.Center, false);
            buttons = new[] { Button(0), Button(1), Button(2) };
            Controls = MachineryStack.Vertical(new PixelElement[]
            {
                modules, status, buttons[0], buttons[1], buttons[2]
            });
            machine.contentWindow.openCallback += Refresh;
            machine.onOneSecondItemFunc += delegate
            {
                if (SelectedMedicine() != displayedMedicine)
                    Refresh();
            };

            // The standard output filter rejects containers. Allow our cases, including on reload.
            Func<GameItem, GameInventory, bool> originalFilter = output.mayInventoryAddItemFunc;
            output.mayInventoryAddItemFunc = delegate(GameItem item, GameInventory target)
            {
                return (Package.FindBox(item.identifier) != null && GeneralHelper.IsItemOwned(item) && GeneralHelper.IsItemOwned(machine))
                    || originalFilter == null || originalFilter(item, target);
            };
            Refresh();
        }

        private Medicine SelectedMedicine()
        {
            TagState selection = machine.GetTagReadonly(MachineChemFinisher.SELECTED_CHEM_ID_TAG);
            return selection == null ? null : Package.FindProductionMedicine(selection.GetString());
        }

        private void Refresh()
        {
            displayedMedicine = SelectedMedicine();
            for (int index = 0; index < buttons.Length; index++)
            {
                buttons[index].SetDescription(PackagingMod.Text("button_pack_description",
                    index + 1, ChemicalProductHelper.PURE_GRADE));
                if (displayedMedicine != null && index < displayedMedicine.Sizes.Length)
                {
                    int size = displayedMedicine.Sizes[index];
                    buttons[index].SetText(PackagingMod.Text("button_pack", displayedMedicine.Quantity(size)));
                    buttons[index].Enable();
                }
                else
                {
                    buttons[index].SetText("—");
                    buttons[index].Disable();
                }
            }
            ShowTier();
        }

        private void ShowTier()
        {
            int installed = Package.Count(modules);
            status.SetText(installed == 4
                ? PackagingMod.Text("panel_modules_full", ChemicalProductHelper.PURE_GRADE)
                : PackagingMod.Text("panel_module_count", installed));
        }

        private MachineryButton Button(int index)
        {
            return new MachineryButton("—", delegate { Produce(index); }, -1, -1);
        }

        private void Produce(int index)
        {
            if (producing)
                return;

            producing = true;
            try
            {
                Medicine medicine = SelectedMedicine();
                if (medicine == null || index >= medicine.Sizes.Length)
                {
                    status.SetText(PackagingMod.Text("status_no_size"));
                    return;
                }
                ProduceBatch(medicine, medicine.Sizes[index], index + 1);
            }
            catch (Exception e)
            {
                status.SetText(PackagingMod.Text("status_failed"));
                PackagingMod.LogError("Batch production failed: " + e);
            }
            finally
            {
                producing = false;
            }
        }

        private void ProduceBatch(Medicine medicine, int size, int needed)
        {
            int installed = Package.Count(modules);
            if (installed < needed)
            {
                status.SetText(PackagingMod.Text("status_need_modules", needed));
                return;
            }
            GameItem source = input.childItem;
            string itemId = medicine.ProductionItemId;
            ChemFinisherRecipe recipe = ChemFinisherRecipe.GetRecipeById(itemId);
            if (recipe == null || recipe.requiredVolume <= 0)
                throw new InvalidOperationException("The original recipe is unavailable: " + itemId);
            int volume = checked(recipe.requiredVolume * size);
            if (source == null || !GeneralHelper.IsItemOwned(source)
                || !MachineChemFinisher.CanOutput(machine, input) || WaterHelper.GetTotalVolume(source) < volume)
            {
                status.SetText(PackagingMod.Text("status_bad_input"));
                return;
            }

            // Work on a detached box, then place it and consume the source in the same action.
            int[] before = WaterHelper.GetLiquidParts(source);
            int[] consumed = medicine.PatentMedicine
                ? new int[before.Length] : WaterHelper.SplitProportionally(before, volume);
            string boxId = Package.ProductionBoxId(medicine, size, installed == 4);
            if (!DirectoryMaster.Has<GameItem>(boxId))
                throw new InvalidOperationException("Packaging item factory has not been registered: " + boxId);

            GameItem box = DirectoryMaster.Item(boxId, true);
            var vials = new List<GameItem>(size);
            bool debitStarted = false;
            bool committed = false;
            try
            {
                SlotMarker destination = output.TryFindOneValidInventorySlot(box);
                if (destination == null || destination.inventory != output || destination.numTransfer < 1)
                {
                    status.SetText(PackagingMod.Text("status_no_space"));
                    return;
                }
                var contents = (GameInventory)box.contentWindow.childElement;
                int loss = MachineChemFinisher.GetLoss(machine);
                bool stolen = StolenHelper.IsStolenItem(source);
                int heat = stolen ? source.GetTagReadonly(StolenHelper.STOLEN_VALUE_INT).GetInt() : 0;
                // Match repeated loose production's per-dose rounding for patent recipes.
                int[] remaining = (int[])(medicine.PatentMedicine ? before : consumed).Clone();
                for (int n = 0; n < size; n++)
                {
                    GameItem vial = DirectoryMaster.Item(itemId, true);
                    vials.Add(vial);
                    ChemicalHelper.RemoveAllLiquid(vial);
                    int[] portion = WaterHelper.SplitProportionally(remaining, recipe.requiredVolume);
                    for (int i = 0; i < portion.Length; i++)
                    {
                        if (portion[i] == 0)
                            continue;
                        ChemicalHelper.SetChemContentUL(vial, Liquid.Liquids[i].identifier, portion[i]);
                        remaining[i] -= portion[i];
                        if (medicine.PatentMedicine)
                            consumed[i] += portion[i];
                    }
                    MachineChemFinisher.IntroduceImpurity(vial, loss);
                    ChemicalProductHelper.GradeProduct(vial);
                    if (stolen)
                        StolenHelper.InitStolenItem(vial, heat);
                    if (GraphUtils.TryAcceptAll(contents, vial, 1) != 0)
                        throw new InvalidOperationException("A vial could not be placed in the new case.");
                }
                if (Package.Count(contents) != size || destination.TryAcceptOnce(1) != 1
                    || box.parentInventory != output)
                    throw new InvalidOperationException("The complete case could not be placed in the output grid.");

                debitStarted = true;
                SetSourceParts(source, before, consumed, true);
                Package.SetFactorySeal(box, true);
                committed = true;
                WaterFeatureHelper.OnLiquidContainerPourOutOf(source);
                AchievementTracker tracker = AchievementTracker.Instance;
                if (tracker != null)
                    tracker.CheckLabPure(contents.childItems[0]);
                status.SetText(PackagingMod.Text("status_packed", medicine.Quantity(size)));
            }
            finally
            {
                if (!committed)
                {
                    try
                    {
                        if (debitStarted)
                            SetSourceParts(source, before, consumed, false);
                    }
                    finally
                    {
                        // A failed batch must not leave a box or loose vials behind.
                        foreach (GameItem vial in vials)
                            if (vial.unitCount > 0)
                                vial.Destroy();
                        box.Destroy();
                    }
                }
            }
        }

        private static void SetSourceParts(GameItem source, int[] before, int[] consumed, bool debit)
        {
            for (int i = 0; i < consumed.Length; i++)
            {
                if (consumed[i] == 0)
                    continue;
                int amount = debit ? before[i] - consumed[i] : before[i];
                source.ModifyTag(Liquid.Liquids[i].currentPart, delegate(TagState tag)
                {
                    tag.Enable().SetInt(amount);
                }, false);
            }
        }
    }
}
