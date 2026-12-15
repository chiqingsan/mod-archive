using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace BetterPerformance;

// Loading repeatedly asks children for parent modifiers. With no modifier callbacks,
// vanilla returns an empty result; constructing a slot first serves no purpose.
internal static class SaveLoadFix
{
    internal sealed class Scope
    {
        internal bool Optimize;
        internal long Started;
        internal int Items;
        internal int ShapeSlotsSkipped;
        internal int StateSlotsSkipped;
        internal int SlotsKept;
    }

    [ThreadStatic] private static Scope? active;

    private static readonly MethodInfo Compute = AccessTools.Method(typeof(GameItem), nameof(GameItem.ComputeModifiedShapeState));
    private static readonly MethodInfo ShapeModifier = AccessTools.Method(typeof(GameItem), nameof(GameItem.GetParentShapeModifier));
    private static readonly MethodInfo StateModifier = AccessTools.Method(typeof(GameItem), nameof(GameItem.GetParentStateModifier));
    private static readonly MethodInfo GridSlot = AccessTools.Method(typeof(GameGridInventory), nameof(GameGridInventory.GetIncompleteItemInventorySlot));
    private static readonly MethodInfo BaseSlot = AccessTools.Method(typeof(GameInventory), nameof(GameInventory.GetIncompleteItemInventorySlot));

    internal static void Install(Harmony harmony)
    {
        harmony.Patch(Compute, transpiler: new HarmonyMethod(typeof(SaveLoadFix), nameof(Rewrite)));
        harmony.Patch(AccessTools.Method(typeof(PlayerStore), nameof(PlayerStore.LoadGame)),
            prefix: new HarmonyMethod(typeof(SaveLoadFix), nameof(BeginLoad)),
            finalizer: new HarmonyMethod(typeof(SaveLoadFix), nameof(End)));
        harmony.Patch(AccessTools.Method(typeof(SaveManager), nameof(SaveManager.DecodeNodes)),
            prefix: new HarmonyMethod(typeof(SaveLoadFix), nameof(BeginDecode)),
            finalizer: new HarmonyMethod(typeof(SaveLoadFix), nameof(End)));
        Core.Log?.Log("[优化] 读档无效槽位查询优化已提前挂接（覆盖首次读档）");
    }

    // Recheck at each load: other mods can be enabled after this mod was installed.
    internal static bool Compatible() => new MethodBase[] { Compute, ShapeModifier, StateModifier, GridSlot, BaseSlot }
        .All(method => Harmony.GetPatchInfo(method)?.Owners.Any(owner => owner != Core.HarmonyId) != true);

    private static Scope? Begin()
    {
        if (active != null || (Core.OptimizeSaveLoading?.Value != true && !PerfTrace.Enabled)) return null;
        return active = new Scope
        {
            Optimize = Core.OptimizeSaveLoading?.Value == true && Compatible(),
            Started = PerfTrace.Enabled ? Stopwatch.GetTimestamp() : 0
        };
    }

    private static void BeginLoad(out Scope? __state) => __state = Begin();

    private static void BeginDecode(List<SaveItemNode> savedItems, out Scope? __state)
    {
        __state = Begin();
        if (active != null) active.Items += savedItems.Count;
    }

    internal static void Reset() => active = null;

    private static void End(Scope? __state, Exception? __exception)
    {
        if (__state == null) return;
        active = null;
        if (__state.Started != 0)
        {
            double ms = (Stopwatch.GetTimestamp() - __state.Started) * 1000.0 / Stopwatch.Frequency;
            Core.Log?.Log($"[读档探针] 同步恢复={ms:F1}ms | 解码物品={__state.Items} | 省去形状槽位={__state.ShapeSlotsSkipped} | 省去状态槽位={__state.StateSlotsSkipped} | 保留槽位={__state.SlotsKept} | 优化={__state.Optimize} | 异常={__exception != null}（包含其他模组；非完整加载时间）");
        }
    }

    private static SlotMarker? ShapeSlot(GameInventory inventory, GameItem item) => ModifierSlot(inventory, item, true);
    private static SlotMarker? StateSlot(GameInventory inventory, GameItem item) => ModifierSlot(inventory, item, false);

    private static SlotMarker? ModifierSlot(GameInventory inventory, GameItem item, bool shape)
    {
        var scope = active;
        if (scope?.Optimize == true && inventory.GetType() == typeof(GameGridInventory) && item.GetType() == typeof(GameItemElement) &&
            (shape
                ? inventory.parentItemShapeModifierForItemFunc == null && item.parentItemShapeModifierForItemFunc == null
                : inventory.parentItemStateModifierForItemFunc == null && item.parentItemStateModifierForItemFunc == null))
        {
            if (shape) scope.ShapeSlotsSkipped++;
            else scope.StateSlotsSkipped++;
            // Keep the original modifier method: its null-slot branch returns (null, null).
            return null;
        }
        if (scope != null) scope.SlotsKept++;
        return inventory.GetIncompleteItemInventorySlot(item);
    }

    internal static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> instructions)
    {
        try
        {
            var code = instructions.ToList();
            var sites = code.Select((instruction, index) => (instruction, index)).Where(pair => pair.instruction.Calls(BaseSlot)).ToList();
            if (sites.Count != 2) throw new InvalidOperationException($"读档修饰槽位 IL 已变化：期望 2 处，实际 {sites.Count} 处");
            var shapeGetter = AccessTools.PropertyGetter(typeof(GameItem), nameof(GameItem.modifiedShape));
            var stateGetter = AccessTools.PropertyGetter(typeof(GameItem), nameof(GameItem.state));
            for (int index = 0; index < sites.Count; index++)
            {
                int at = sites[index].index;
                if (at + 5 >= code.Count || !code[at + 2].Calls(shapeGetter) || !code[at + 4].Calls(stateGetter) ||
                    !code[at + 5].Calls(index == 0 ? ShapeModifier : StateModifier))
                    throw new InvalidOperationException("读档修饰槽位 IL 已变化：调用结果不再直接用于原版父修饰查询");
            }
            var shapeSlot = AccessTools.Method(typeof(SaveLoadFix), nameof(ShapeSlot));
            var stateSlot = AccessTools.Method(typeof(SaveLoadFix), nameof(StateSlot));
            for (int index = 0; index < sites.Count; index++)
            {
                sites[index].instruction.opcode = OpCodes.Call;
                sites[index].instruction.operand = index == 0 ? shapeSlot : stateSlot;
            }
            return code;
        }
        catch (Exception ex)
        {
            // 游戏 IL 变化时退回原版槽位查询，避免 transpiler 异常打断读档。
            Core.Log?.Warning($"读档修饰槽位 IL 已变化，跳过该优化: {ex.Message}");
            return instructions;
        }
    }
}
