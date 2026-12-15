using System;
using System.Reflection;
using HarmonyLib;

namespace BetterPerformance;

// Skip only the visual sprite refresh for the sold inventory while decoding a save.
// Sold items live in a hidden 50x50 inventory and are destroyed when the shutter opens;
// their sprites are never displayed, so rebuilding them on load is wasted work.
internal static class SoldVisualSkip
{
    internal static bool Enabled => Core.SoldVisualSkipEnabled?.Value == true;

    private static bool _loadingSold;

    internal static void Reset() => _loadingSold = false;

    internal static void Install(Harmony harmony)
    {
        int ok = 0;
        int failed = 0;
        Try(harmony, "售出库存解码作用域",
            ModReflect.Target(typeof(PlayerStore), "DecodeSaveItem", new[] { typeof(string), typeof(GameInventory) }),
            new HarmonyMethod(typeof(SoldVisualSkip), nameof(DecodeSaveItemPrefix)),
            new HarmonyMethod(typeof(SoldVisualSkip), nameof(DecodeSaveItemPostfix)),
            new HarmonyMethod(typeof(SoldVisualSkip), nameof(DecodeSaveItemFinalizer)),
            ref ok, ref failed);
        Try(harmony, "售出库存视觉刷新跳过",
            ModReflect.Target(typeof(SpriteHelper), "UpdateWaterContainerSprite", new[] { typeof(GameItem) }),
            new HarmonyMethod(typeof(SoldVisualSkip), nameof(UpdateWaterSpritePrefix)),
            null, null, ref ok, ref failed);
        Core.Log?.Log($"[优化] 售出库存视觉跳过已挂接 {ok} 项");
    }

    private static void Try(Harmony harmony, string label, MethodBase? target,
        HarmonyMethod? prefix, HarmonyMethod? postfix, HarmonyMethod? finalizer, ref int ok, ref int failed)
    {
        if (target == null)
        {
            Core.Log?.Warning($"[兼容] 未找到 {label}，跳过该项");
            failed++;
            return;
        }
        try
        {
            harmony.Patch(target, prefix, postfix, transpiler: null, finalizer: finalizer);
            ok++;
        }
        catch (Exception ex)
        {
            Core.Log?.Warning($"{label} 补丁失败: {ex.Message}");
            failed++;
        }
    }

    private static void DecodeSaveItemPrefix(GameInventory gameInventory)
    {
        if (!Enabled)
        {
            return;
        }

        if (gameInventory != null && ReferenceEquals(gameInventory, EmporiumEntry.Instance?.soldElement))
        {
            _loadingSold = true;
        }
    }

    private static void DecodeSaveItemPostfix() => _loadingSold = false;

    private static Exception? DecodeSaveItemFinalizer(Exception? __exception)
    {
        _loadingSold = false;
        return __exception;
    }

    private static bool UpdateWaterSpritePrefix() => !(Enabled && _loadingSold);
}
