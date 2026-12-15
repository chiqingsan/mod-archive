using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace BetterPerformance;

// 开门清理期间跳过逐件全店形状校验，作用域结束后对涉及物品统一校验一次。
// 框选拖放不参与：物品从原库存 Expel 时的校验会更新 modifiedShape，跳过它会导致 TryAcceptAll 用旧形状放置失败。
internal static class BatchValidateSkip
{
    internal static bool SoldEnabled => Core.SoldCleanupSkipValidate?.Value == true;

    private static int _depth;
    private static readonly HashSet<GameItem> Targets = new HashSet<GameItem>();

    internal static void Reset()
    {
        _depth = 0;
        Targets.Clear();
    }

    internal static void Install(Harmony harmony)
    {
        int ok = 0;
        int failed = 0;

        void Try(string label, MethodBase? target, HarmonyMethod? prefix, HarmonyMethod? finalizer)
        {
            if (target == null)
            {
                Core.Log?.Log($"[兼容] 未找到 {label} 目标，跳过该项");
                return;
            }
            try
            {
                harmony.Patch(target, prefix: prefix, finalizer: finalizer);
                ok++;
            }
            catch (Exception ex)
            {
                failed++;
                Core.Log?.Warning($"{label} 挂接失败: {ex.Message}");
            }
        }

        Try("形状校验跳过", ModReflect.Target(typeof(GameItem), nameof(GameItem.ValidateShapeState)),
            new HarmonyMethod(typeof(BatchValidateSkip), nameof(ValidatePrefix)), null);
        Try("开门清理作用域", ModReflect.Target(typeof(SoldItem), nameof(SoldItem.HandleSoldItem)),
            new HarmonyMethod(typeof(BatchValidateSkip), nameof(BeginSold)), new HarmonyMethod(typeof(BatchValidateSkip), nameof(EndSold)));

        Core.Log?.Log($"[优化] 批量形状校验合并已挂接 {ok} 项" + (failed > 0 ? $"，失败 {failed} 项" : string.Empty));
    }

    private static bool ValidatePrefix(GameItem __instance)
    {
        if (_depth <= 0)
        {
            return true;
        }
        Targets.Add(__instance);
        return false;
    }

    private static void BeginSold(out int __state)
    {
        if (!SoldEnabled)
        {
            __state = -1;
            return;
        }
        _depth++;
        __state = _depth;
    }

    private static Exception? EndSold(int __state, Exception? __exception)
    {
        return EndScope(__state, __exception);
    }

    private static Exception? EndScope(int __state, Exception? __exception)
    {
        if (__state > 0)
        {
            if (_depth > 0)
            {
                _depth--;
            }
            if (_depth == 0)
            {
                Flush();
            }
        }
        return __exception;
    }

    private static void Flush()
    {
        if (Targets.Count == 0)
        {
            return;
        }
        var items = new List<GameItem>(Targets);
        Targets.Clear();
        foreach (GameItem item in items)
        {
            try
            {
                item.ValidateShapeState();
            }
            catch (Exception ex)
            {
                Core.Log?.Warning($"批量校验收尾失败: {ex.Message}");
            }
        }
        try
        {
            OverlayHandler.current.UpdateInventoryStateUI();
        }
        catch
        {
            // 场景切换中 OverlayHandler 可能为空，视觉刷新交给下一次帧。
        }
    }
}
