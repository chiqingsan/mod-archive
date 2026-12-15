using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;

namespace BetterPerformance;

// Only replace immediate index/count reads. The public childItems getter must
// continue returning a snapshot to all other callers.
internal static class InventoryReadFix
{
    private static readonly System.Reflection.FieldInfo Items = AccessTools.Field(typeof(GameGridInventory), "items");

    internal static List<GameItem> ReadItems(GameGridInventory inventory) => inventory.GetType() == typeof(GameGridInventory)
        ? (List<GameItem>)Items.GetValue(inventory)
        : inventory.childItems;

    internal static void Install(Harmony harmony)
    {
        var getter = AccessTools.PropertyGetter(typeof(GameGridInventory), "childItems");
        var baseGetter = AccessTools.PropertyGetter(typeof(GameInventory), "childItems");
        if (Harmony.GetPatchInfo(getter)?.Owners.Any() == true || Harmony.GetPatchInfo(baseGetter)?.Owners.Any() == true)
        {
            Core.Log?.Log("[兼容] 库存列表 getter 已被其他补丁修改，跳过局部读取优化");
            return;
        }
        harmony.Patch(AccessTools.Method(typeof(SoldItem), nameof(SoldItem.HandleSoldItem)),
            transpiler: new HarmonyMethod(typeof(InventoryReadFix), nameof(SoldReads)));
        Core.Log?.Log("[优化] 库存局部读取仅挂接售出清理；公共槽位查询保持原版");
    }

    private static IEnumerable<CodeInstruction> SoldReads(IEnumerable<CodeInstruction> instructions) => Rewrite(instructions, 2);

    internal static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> instructions, int expected)
    {
        var code = instructions.ToList();
        var getter = AccessTools.PropertyGetter(typeof(GameInventory), "childItems");
        var matches = code.Where(i => i.Calls(getter)).ToList();
        if (matches.Count != expected)
        {
            throw new InvalidOperationException($"库存局部读取 IL 已变化：期望 {expected} 处，实际 {matches.Count} 处");
        }
        foreach (var instruction in matches)
        {
            instruction.opcode = OpCodes.Call;
            instruction.operand = AccessTools.Method(typeof(InventoryReadFix), nameof(ReadItems));
        }
        return code;
    }
}
