using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace DreamDustPackaging
{
    // Keep the warehouse's candidate selection, discounts, transfer and return logic.
    // Only change final shop quotes for cases on the table and cases just moved there.
    internal sealed class WarehouseSaleBudget
    {
        private const string Provider = "hyper_warehouse";
        private const string Budget = "HyperWarehouse.SaleBudget";
        private readonly List<MethodBase> targets = new List<MethodBase>();
        private Harmony harmony;

        internal void Enable() { ModHook.OnModAssetsLoaded += OnAssetsLoaded; }

        internal void Disable()
        {
            ModHook.OnModAssetsLoaded -= OnAssetsLoaded;
            for (int i = targets.Count - 1; i >= 0; i--)
                harmony.Unpatch(targets[i], HarmonyPatchType.Transpiler, harmony.Id);
            targets.Clear();
            harmony = null;
        }

        private void OnAssetsLoaded(LoadedMod mod)
        {
            if (mod.Manifest.ID != PackagingMod.Id)
                return;
            ModHook.OnModAssetsLoaded -= OnAssetsLoaded;
            if (!ModHelper.IsModRunning(Provider))
                return;
            try
            {
                var table = (MethodInfo)ModReflect.Target(Budget, "ReadTable", new[] { typeof(GameGridInventory) });
                var keep = (MethodInfo)ModReflect.Target(Budget, "Keep", new[] { typeof(GameItem) });
                if (table.IsStatic || keep.IsStatic || table.ReturnType != typeof(void) || keep.ReturnType != typeof(bool))
                    throw new InvalidOperationException("Unexpected warehouse budget signature.");
                harmony = mod.HarmonyInstance;
                foreach (MethodInfo method in new[] { table, keep })
                {
                    targets.Add(method);
                    harmony.Patch(method, transpiler: new HarmonyMethod(typeof(WarehouseSaleBudget), "RewriteBudget"));
                }
                PackagingMod.LogInfo("Hyper Warehouse whole-case sale budget ready.");
            }
            catch (Exception error)
            {
                Disable();
                PackagingMod.LogWarning("Hyper Warehouse sale budget unavailable: " + error.GetBaseException().Message);
            }
        }

        private static IEnumerable<CodeInstruction> RewriteBudget(IEnumerable<CodeInstruction> source, MethodBase original)
        {
            var code = new List<CodeInstruction>(source);
            MethodInfo price = AccessTools.DeclaredMethod(typeof(GameItem), "GetNegociatedValue");
            int index = code.FindIndex(i => i.Calls(price));
            int reserve = code.FindIndex(i => IsBudgetCall(i, "Reserve"));
            int fits = code.FindIndex(i => IsBudgetCall(i, "Fits"));
            if (index < 0 || code.FindLastIndex(i => i.Calls(price)) != index || reserve <= index
                || (original.Name == "Keep" && (fits <= index || fits >= reserve)))
                throw new InvalidOperationException("Unexpected warehouse quote sequence: " + original.Name);
            code[index].opcode = OpCodes.Call;
            code[index].operand = AccessTools.DeclaredMethod(typeof(PackageSealTradePrice), "GetTradePrice");
            return code;
        }

        private static bool IsBudgetCall(CodeInstruction instruction, string name)
        {
            var method = instruction.operand as MethodInfo;
            return method != null && method.Name == name && method.DeclaringType.FullName == Budget
                && (instruction.opcode == OpCodes.Call || instruction.opcode == OpCodes.Callvirt);
        }
    }
}
