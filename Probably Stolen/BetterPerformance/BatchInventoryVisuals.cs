using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;

namespace BetterPerformance;

// Only the parent-inventory visual refresh inside ValidateShapeState is batched.
// Item state computation, per-item validation and all inventory callbacks remain synchronous.
internal static class BatchInventoryVisuals
{
    internal sealed class Scope
    {
        internal GameInventory Table = null!;
        internal GameInventory Sold = null!;
        internal readonly List<GameInventory> Pending = new();
        internal int Requests;
        internal string Label = "";
        internal int ItemCount;
        internal long Started;
        internal bool Batch;
    }

    private static Scope? active;
    internal static Action<GameInventory> FlushVisual = inventory => inventory.Validate();

    internal static void Install(Harmony harmony)
    {
        harmony.Patch(AccessTools.Method(typeof(GameItem), nameof(GameItem.ValidateShapeState)),
            transpiler: new HarmonyMethod(typeof(BatchInventoryVisuals), nameof(Rewrite)));
        harmony.Patch(AccessTools.Method(typeof(ItemMultiSelectHandler), "EndGroupDrag"),
            prefix: new HarmonyMethod(typeof(BatchInventoryVisuals), nameof(BeginDrag)),
            finalizer: new HarmonyMethod(typeof(BatchInventoryVisuals), nameof(End)));
        harmony.Patch(AccessTools.Method(typeof(NegociationUIManager), nameof(NegociationUIManager.SellMultiple)),
            prefix: new HarmonyMethod(typeof(BatchInventoryVisuals), nameof(BeginSale)),
            finalizer: new HarmonyMethod(typeof(BatchInventoryVisuals), nameof(End)));
        Core.Log?.Log("[优化] 批量操作台面/售出库存视觉刷新合并已挂接");
    }

    private static Scope? Begin(string label, int itemCount)
    {
        if (active != null || (Core.BatchInventoryVisualsEnabled?.Value != true && !PerfTrace.Enabled)) return null;
        var entry = EmporiumEntry.Instance;
        return active = new Scope
        {
            Table = entry.backInvinvElement, Sold = entry.soldElement,
            Label = label, ItemCount = itemCount,
            Batch = Core.BatchInventoryVisualsEnabled?.Value == true,
            Started = PerfTrace.Enabled ? Stopwatch.GetTimestamp() : 0
        };
    }

    private static void BeginDrag(out Scope? __state) => __state = Begin("批量拖放", -1);
    private static void BeginSale(List<GameItem> items, out Scope? __state) => __state = Begin("批量出售", items.Count);

    internal static bool TryDefer(GameInventory inventory)
    {
        var scope = active;
        if (scope == null || inventory.GetType() != typeof(GameGridInventory)) return false;
        scope.Requests++;
        if (!scope.Batch) return false;
        if (!scope.Pending.Contains(inventory)) scope.Pending.Add(inventory);
        return true;
    }

    private static void RefreshParent(GameInventory inventory)
    {
        if (!TryDefer(inventory)) inventory.Validate();
    }

    private static void End(Scope? __state, Exception? __exception)
    {
        if (__state == null) return;
        active = null; // Flush runs with normal synchronous behavior, including on failure.
        long flushStart = __state.Started != 0 ? Stopwatch.GetTimestamp() : 0;
        bool failed = __exception != null;
        try
        {
            foreach (var inventory in __state.Pending) FlushVisual(inventory);
        }
        catch (Exception error)
        {
            failed = true;
            // 视觉刷新只是收尾补刷；失败不应把异常抛回拖放/开门调用链。
            Core.Log?.Warning($"批量操作视觉刷新失败: {error.Message}");
        }
        finally
        {
            if (__state.Started != 0)
            {
                long now = Stopwatch.GetTimestamp();
                double factor = 1000.0 / Stopwatch.Frequency;
                string count = __state.ItemCount >= 0 ? $" | 出售输入={__state.ItemCount}" : "";
                Core.Log?.Log($"[批量探针] {__state.Label} 总计={(now - __state.Started) * factor:F1}ms{count} | 库存视觉请求={__state.Requests} | 合并刷新={__state.Pending.Count} | 刷新={(now - flushStart) * factor:F1}ms | 异常={failed}（包含其他模组）");
            }
            __state.Pending.Clear();
        }
    }

    internal static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        var method = AccessTools.Method(typeof(GameInventory), nameof(GameInventory.Validate), Type.EmptyTypes);
        var matches = code.Where(i => i.Calls(method)).ToList();
        if (matches.Count != 1) throw new InvalidOperationException($"父库存视觉刷新 IL 已变化：期望 1 处，实际 {matches.Count} 处");
        matches[0].opcode = OpCodes.Call;
        matches[0].operand = AccessTools.Method(typeof(BatchInventoryVisuals), nameof(RefreshParent));
        return code;
    }
}
