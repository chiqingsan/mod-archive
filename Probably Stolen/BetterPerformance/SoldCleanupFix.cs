using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace BetterPerformance;

// UncheckedAccept prevents duplicates. HandleSoldItem clears the sold bag from
// the end, but Expel still uses two forward scans for each item.
internal static class SoldCleanupFix
{
    private static List<GameItem>? activeItems;

    internal static void Install(Harmony harmony)
    {
        harmony.Patch(AccessTools.Method(typeof(SoldItem), nameof(SoldItem.HandleSoldItem)),
            prefix: new HarmonyMethod(typeof(SoldCleanupFix), nameof(Begin)),
            finalizer: new HarmonyMethod(typeof(SoldCleanupFix), nameof(End)));
        harmony.Patch(AccessTools.Method(typeof(GameGridInventory), nameof(GameGridInventory.Expel)),
            transpiler: new HarmonyMethod(typeof(SoldCleanupFix), nameof(Rewrite)));
        Core.Log?.Log("[优化] 售出库存尾部清理加速已挂接");
    }

    private static void Begin(out List<GameItem>? __state)
    {
        __state = activeItems;
        activeItems = InventoryReadFix.ReadItems(EmporiumEntry.Instance.soldElement);
    }

    private static void End(List<GameItem>? __state) => activeItems = __state;

    private static bool IsTail(List<GameItem> items, GameItem item) =>
        ReferenceEquals(items, activeItems) && items.Count > 0 &&
        ReferenceEquals(items[items.Count - 1], item) && item.GetType() == typeof(GameItemElement);

    internal static bool Contains(List<GameItem> items, GameItem item) => IsTail(items, item) || items.Contains(item);

    internal static bool Remove(List<GameItem> items, GameItem item)
    {
        if (!IsTail(items, item))
        {
            return items.Remove(item);
        }
        items.RemoveAt(items.Count - 1);
        return true;
    }

    internal static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        foreach (string name in new[] { nameof(Contains), nameof(Remove) })
        {
            var matches = code.Where(i =>
                (i.opcode == OpCodes.Call || i.opcode == OpCodes.Callvirt) &&
                i.operand is MethodInfo method && method.DeclaringType == typeof(List<GameItem>) && method.Name == name).ToList();
            if (matches.Count != 1)
            {
                throw new InvalidOperationException($"售出清理 IL 已变化：{name} 期望 1 处，实际 {matches.Count} 处");
            }
            matches[0].opcode = OpCodes.Call;
            matches[0].operand = AccessTools.Method(typeof(SoldCleanupFix), name);
        }
        return code;
    }
}
