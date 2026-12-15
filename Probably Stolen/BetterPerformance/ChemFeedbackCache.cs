using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace BetterPerformance;

/// <summary>
/// 开门结算中的化学反馈检测缓存。
///
/// 原版 SoldItem.HandleSoldItem 会对每一件已售化学品反复调用
/// ChemicalFeedbackHelper.GetItemFeedbackLevel / IsLethal / IsToxic / IsNarcotic /
/// GetEuphoriaLevel / GetPurityGradeDifference。其中四个液体检测函数各自遍历
/// Liquid.Liquids（36 种液体），每次读取都走 GameItem.GetTagReadonly → TagState.Clone()
/// 产生一次对象分配；一件物品累计可达数百次克隆，卖得多时开门会明显卡顿。
///
/// 这里在一次 HandleSoldItem 调用作用域内：
/// 1. 每个物品只遍历一次液体列表，同时缓存 lethality / euphoria 两个加权和；
/// 2. 缓存 GetItemFeedbackLevel 与 GetPurityGradeDifference 的结果，消除重复计算；
/// 3. 作用域结束（含异常）立即清空缓存。
/// 所有补丁都是纯函数缓存，不改变结算逻辑；任一异常都会回退原版。
/// </summary>
internal static class ChemFeedbackCache
{
    private static readonly Dictionary<GameItem, ItemChems> Cache = new Dictionary<GameItem, ItemChems>();

    internal static bool Enabled => Core.ChemFeedbackCacheEnabled?.Value == true;

    private sealed class ItemChems
    {
        public double Lethality;
        public double Euphoria;
        public bool LiquidsComputed;
        public int FeedbackLevel = int.MinValue;
        public int PurityGradeDiff = int.MinValue;
    }

    internal static void Install(Harmony harmony)
    {
        var ok = 0;

        void Try(string label, MethodBase? target, string? prefix = null, string? postfix = null,
            string? finalizer = null)
        {
            if (target == null)
            {
                Core.Log?.Log($"[兼容] 未找到 {label}，跳过该项");
                return;
            }

            try
            {
                harmony.Patch(target,
                    prefix == null ? null : new HarmonyMethod(AccessTools.Method(typeof(ChemFeedbackCache), prefix)),
                    postfix == null ? null : new HarmonyMethod(AccessTools.Method(typeof(ChemFeedbackCache), postfix)),
                    finalizer: finalizer == null
                        ? null
                        : new HarmonyMethod(AccessTools.Method(typeof(ChemFeedbackCache), finalizer)));
                ok++;
            }
            catch (Exception ex)
            {
                Core.Log?.Warning($"{label} 补丁失败: {ex.Message}");
            }
        }

        // 作用域：一次开门结算内有效，异常/结束都清理。
        Try("开门结算作用域",
            AccessTools.Method(typeof(SoldItem), nameof(SoldItem.HandleSoldItem), Type.EmptyTypes),
            nameof(HandleSoldItemPrefix), nameof(HandleSoldItemPostfix), nameof(HandleSoldItemFinalizer));

        // 液体检测合并：四个函数共用一次 36 种液体的遍历结果。
        Try("致死判定缓存",
            AccessTools.Method(typeof(ChemicalFeedbackHelper), nameof(ChemicalFeedbackHelper.IsLethal),
                new[] { typeof(GameItem) }),
            nameof(IsLethalPrefix));
        Try("毒性判定缓存",
            AccessTools.Method(typeof(ChemicalFeedbackHelper), nameof(ChemicalFeedbackHelper.IsToxic),
                new[] { typeof(GameItem) }),
            nameof(IsToxicPrefix));
        Try("麻醉判定缓存",
            AccessTools.Method(typeof(ChemicalFeedbackHelper), nameof(ChemicalFeedbackHelper.IsNarcotic),
                new[] { typeof(GameItem) }),
            nameof(IsNarcoticPrefix));
        Try("兴奋等级缓存",
            AccessTools.Method(typeof(ChemicalFeedbackHelper), nameof(ChemicalFeedbackHelper.GetEuphoriaLevel),
                new[] { typeof(GameItem) }),
            nameof(GetEuphoriaLevelPrefix));

        // 反馈等级/纯度差缓存：消除 CheckSoldChem、SelectEligible 和 GenerateReaction 的重复计算。
        Try("反馈等级缓存",
            AccessTools.Method(typeof(ChemicalFeedbackHelper), nameof(ChemicalFeedbackHelper.GetItemFeedbackLevel),
                new[] { typeof(GameItem) }),
            nameof(GetItemFeedbackLevelPrefix));
        Try("纯度差缓存",
            AccessTools.Method(typeof(ChemicalFeedbackHelper), nameof(ChemicalFeedbackHelper.GetPurityGradeDifference),
                new[] { typeof(GameItem) }),
            nameof(GetPurityGradeDifferencePrefix));

        Core.Log?.Log($"[优化] 化学反馈检测缓存已挂接 {ok} 项");
    }

    private static void HandleSoldItemPrefix()
    {
        if (Enabled)
        {
            Cache.Clear();
        }
    }

    private static void HandleSoldItemPostfix()
    {
        Cache.Clear();
    }

    private static void HandleSoldItemFinalizer(Exception? __exception)
    {
        Cache.Clear();
    }

    private static ItemChems GetOrCreate(GameItem item)
    {
        if (!Cache.TryGetValue(item, out var chems))
        {
            chems = new ItemChems();
            Cache[item] = chems;
        }

        return chems;
    }

    private static void ComputeLiquidSums(GameItem item, ItemChems chems)
    {
        if (chems.LiquidsComputed)
        {
            return;
        }

        double lethality = 0.0;
        double euphoria = 0.0;
        foreach (Liquid liquid in Liquid.Liquids)
        {
            int amount = item.GetTagReadonly(liquid.currentPart).GetInt();
            if (amount == 0)
            {
                continue;
            }

            lethality += amount * liquid.lethality;
            euphoria += amount * liquid.euphoria;
        }

        chems.Lethality = lethality;
        chems.Euphoria = euphoria;
        chems.LiquidsComputed = true;
    }

    private static double GetLethalitySum(GameItem item)
    {
        ItemChems chems = GetOrCreate(item);
        ComputeLiquidSums(item, chems);
        return chems.Lethality;
    }

    private static double GetEuphoriaSum(GameItem item)
    {
        ItemChems chems = GetOrCreate(item);
        ComputeLiquidSums(item, chems);
        return chems.Euphoria;
    }

    private static bool IsLethalPrefix(GameItem item, ref bool __result)
    {
        if (!Enabled || item == null)
        {
            return true;
        }

        try
        {
            __result = GetLethalitySum(item) >= 1000.0;
            return false;
        }
        catch
        {
            return true;
        }
    }

    private static bool IsToxicPrefix(GameItem item, ref bool __result)
    {
        if (!Enabled || item == null)
        {
            return true;
        }

        try
        {
            __result = GetLethalitySum(item) >= 750.0;
            return false;
        }
        catch
        {
            return true;
        }
    }

    private static bool IsNarcoticPrefix(GameItem item, ref bool __result)
    {
        if (!Enabled || item == null)
        {
            return true;
        }

        try
        {
            __result = GetEuphoriaSum(item) >= 750.0;
            return false;
        }
        catch
        {
            return true;
        }
    }

    private static bool GetEuphoriaLevelPrefix(GameItem item, ref int __result)
    {
        if (!Enabled || item == null)
        {
            return true;
        }

        try
        {
            double euphoria = GetEuphoriaSum(item);
            if (euphoria >= 2200.0)
            {
                __result = 4;
            }
            else if (euphoria >= 1600.0)
            {
                __result = 3;
            }
            else if (euphoria >= 1000.0)
            {
                __result = 2;
            }
            else if (euphoria >= 750.0)
            {
                __result = 1;
            }
            else
            {
                __result = 0;
            }

            return false;
        }
        catch
        {
            return true;
        }
    }

    private static bool GetPurityGradeDifferencePrefix(GameItem gameItem, ref int __result)
    {
        if (!Enabled || gameItem == null)
        {
            return true;
        }

        try
        {
            if (Cache.TryGetValue(gameItem, out var chems) && chems.PurityGradeDiff != int.MinValue)
            {
                __result = chems.PurityGradeDiff;
                return false;
            }

            int diff = ComputePurityGradeDifference(gameItem);
            GetOrCreate(gameItem).PurityGradeDiff = diff;
            __result = diff;
            return false;
        }
        catch
        {
            return true;
        }
    }

    private static int ComputePurityGradeDifference(GameItem item)
    {
        if (!item.IsTag("CHEMICAL_PRODUCT_TAG"))
        {
            return 0;
        }

        string identifier = item.FindItemFeatureByCategory("CATEGORY_CHEMICAL_PURITY").GetCurrentItemCondition().identifier;
        string identifier2 = item.FindItemFeatureByCategory("CATEGORY_CHEMICAL_PURITY").realCondition.identifier;
        return ChemicalProductHelper.GetGradeDifference(identifier, identifier2);
    }

    private static bool GetItemFeedbackLevelPrefix(GameItem item, ref int __result)
    {
        if (!Enabled || item == null)
        {
            return true;
        }

        try
        {
            if (Cache.TryGetValue(item, out var chems) && chems.FeedbackLevel != int.MinValue)
            {
                __result = chems.FeedbackLevel;
                return false;
            }

            int level = ComputeFeedbackLevel(item);
            GetOrCreate(item).FeedbackLevel = level;
            __result = level;
            return false;
        }
        catch
        {
            return true;
        }
    }

    /// <summary>与 ChemicalFeedbackHelper.GetItemFeedbackLevel 原版逻辑一致。</summary>
    private static int ComputeFeedbackLevel(GameItem item)
    {
        int num = 0;
        ChemicalFeedbackHelper.ChemicalIntent chemicalIntent = ChemicalFeedbackHelper.GetChemicalIntent(item);
        if (chemicalIntent == ChemicalFeedbackHelper.ChemicalIntent.NONE)
        {
            return 0;
        }

        int num2 = 0;
        int purityGradeDifference = GetPurityGradeDifferenceForLevel(item);
        num2 += purityGradeDifference;
        if (chemicalIntent != ChemicalFeedbackHelper.ChemicalIntent.POISON)
        {
            if (ChemicalFeedbackHelper.IsLethal(item))
            {
                num += 5;
            }
            else if (ChemicalFeedbackHelper.IsToxic(item))
            {
                num += 4;
            }

            if (chemicalIntent != ChemicalFeedbackHelper.ChemicalIntent.BIRTH_CONTROL)
            {
                if (ChemicalFeedbackHelper.IsBirthControl(item))
                {
                    num += 2;
                }
            }
            else if (!ChemicalFeedbackHelper.IsBirthControl(item))
            {
                num += 2;
            }

            if (chemicalIntent != ChemicalFeedbackHelper.ChemicalIntent.SYNAPREST)
            {
                if (!ChemicalFeedbackHelper.IsSynaprest(item))
                {
                }
            }
            else if (!ChemicalFeedbackHelper.IsSynaprest(item))
            {
                num += 2;
            }

            if (chemicalIntent != ChemicalFeedbackHelper.ChemicalIntent.NARCOTIC)
            {
                if (ChemicalFeedbackHelper.IsNarcotic(item))
                {
                    num += 2;
                }
            }
            else if (!ChemicalFeedbackHelper.IsNarcotic(item))
            {
                num += 4;
            }

            int num3 = ChemicalFeedbackHelper.GetEuphoriaLevel(item);
            if (num3 >= 3)
            {
                num3++;
            }

            if (num3 >= 4)
            {
                num3++;
            }

            double purity = ChemicalProductHelper.GetPurity(item);
            if (item.IsTag("CHEMICAL_PRODUCT_TAG") && purity < 30.0 &&
                chemicalIntent != ChemicalFeedbackHelper.ChemicalIntent.NARCOTIC)
            {
                num2 += 2;
            }
            else if (item.IsTag("CHEMICAL_PRODUCT_TAG") && purity < 45.0 &&
                     chemicalIntent != ChemicalFeedbackHelper.ChemicalIntent.NARCOTIC)
            {
                num2++;
            }

            num += Math.Max(num3, num2);
        }

        if (chemicalIntent == ChemicalFeedbackHelper.ChemicalIntent.POISON)
        {
            if (!ChemicalFeedbackHelper.IsLethal(item))
            {
                num += 2;
            }

            if (!ChemicalFeedbackHelper.IsToxic(item))
            {
                num += 2;
            }
        }

        return num;
    }

    /// <summary>计算纯度差，但优先走已缓存的结果（避免递归回补丁）。</summary>
    private static int GetPurityGradeDifferenceForLevel(GameItem item)
    {
        if (Cache.TryGetValue(item, out var chems) && chems.PurityGradeDiff != int.MinValue)
        {
            return chems.PurityGradeDiff;
        }

        int diff = ComputePurityGradeDifference(item);
        GetOrCreate(item).PurityGradeDiff = diff;
        return diff;
    }
}
