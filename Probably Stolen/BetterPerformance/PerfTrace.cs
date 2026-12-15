using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using HarmonyLib;

namespace BetterPerformance;

// 临时计时诊断（1.3.16）：只读测量开门结算各环节耗时，不改变任何行为。
// 开门结束后打印一行汇总：[计时] ...
internal static class PerfTrace
{
    internal static bool Enabled => Core.PerfTraceEnabled?.Value == true;

    private const string OnShutterOpened = "OnShutterOpened";
    private const string HandleSoldItem = "HandleSoldItem";
    private const string CheckCrime = "CheckCrime";
    private const string GenerateClient = "GenerateClient";
    private const string RefreshCounterItem = "RefreshCounterItem";
    private const string CreateHandnote = "CreateHandnote";
    private const string AddDirectSellingItemToTable = "AddDirectSellingItemToTable";
    private const string SoldLookup = "SoldLookup";
    private const string SoldSelect = "SoldSelect";
    private const string SoldCheck = "SoldCheck";
    private const string SoldDestroy = "SoldDestroy";
    private const string SoldExpel = "SoldExpel";
    private static int soldDepth;

    private static readonly Dictionary<string, Stat> Stats = new Dictionary<string, Stat>();

    private sealed class Stat
    {
        internal int Count;
        internal double TotalMs;
        internal double MaxMs;
    }

    internal static void Reset()
    {
        Stats.Clear();
        soldDepth = 0;
    }

    internal static void Install(Harmony harmony)
    {
        int ok = 0;
        int failed = 0;

        void Try(string label, MethodBase? target, HarmonyMethod? prefix, HarmonyMethod? postfix, HarmonyMethod? finalizer = null)
        {
            if (target == null)
            {
                Core.Log?.Log($"[兼容] 未找到计时目标 {label}，跳过该项");
                return;
            }
            try
            {
                harmony.Patch(target, prefix: prefix, postfix: postfix, finalizer: finalizer);
                ok++;
            }
            catch (Exception ex)
            {
                failed++;
                Core.Log?.Warning($"{label} 计时挂接失败: {ex.Message}");
            }
        }

        Try("开门结算", AccessTools.Method(typeof(PlayerStore), OnShutterOpened, Type.EmptyTypes),
            new HarmonyMethod(typeof(PerfTrace), nameof(BeginOnShutterOpened)), new HarmonyMethod(typeof(PerfTrace), nameof(EndOnShutterOpened)));
        Try("售出结算", AccessTools.Method(typeof(SoldItem), HandleSoldItem, Type.EmptyTypes),
            new HarmonyMethod(typeof(PerfTrace), nameof(BeginHandleSoldItem)), null, new HarmonyMethod(typeof(PerfTrace), nameof(EndHandleSoldItem)));
        Try("售出物品查找", AccessTools.Method(typeof(SoldItem), nameof(SoldItem.GetGameItem), Type.EmptyTypes),
            new HarmonyMethod(typeof(PerfTrace), nameof(BeginSoldLookup)), new HarmonyMethod(typeof(PerfTrace), nameof(EndSoldLookup)));
        Try("化学反馈筛选", AccessTools.Method(typeof(SoldItem), nameof(SoldItem.SelectEligibleChemicalItem), Type.EmptyTypes),
            new HarmonyMethod(typeof(PerfTrace), nameof(BeginSoldSelect)), new HarmonyMethod(typeof(PerfTrace), nameof(EndSoldSelect)));
        Try("化学售出检查", AccessTools.Method(typeof(SecData), nameof(SecData.CheckSoldChem), new[] { typeof(GameItem), typeof(SoldItem) }),
            new HarmonyMethod(typeof(PerfTrace), nameof(BeginSoldCheck)), new HarmonyMethod(typeof(PerfTrace), nameof(EndSoldCheck)));
        Try("售出物品销毁", AccessTools.Method(typeof(GameItemElement), nameof(GameItemElement.Destroy), Type.EmptyTypes),
            new HarmonyMethod(typeof(PerfTrace), nameof(BeginSoldDestroy)), new HarmonyMethod(typeof(PerfTrace), nameof(EndSoldDestroy)));
        Try("售出库存移除", AccessTools.Method(typeof(GameGridInventory), nameof(GameGridInventory.Expel), new[] { typeof(GameItem) }),
            new HarmonyMethod(typeof(PerfTrace), nameof(BeginSoldExpel)), new HarmonyMethod(typeof(PerfTrace), nameof(EndSoldExpel)));
        Try("批量拖放", AccessTools.Method(typeof(ItemMultiSelectHandler), "EndGroupDrag", Type.EmptyTypes),
            new HarmonyMethod(typeof(PerfTrace), nameof(BeginGroupDrop)), new HarmonyMethod(typeof(PerfTrace), nameof(EndGroupDrop)));
        Try("纸条创建", AccessTools.Method(typeof(PreBuiltItemHelper), CreateHandnote, new[] { typeof(string), typeof(string), typeof(string), typeof(int) }),
            new HarmonyMethod(typeof(PerfTrace), nameof(BeginCreateHandnote)), new HarmonyMethod(typeof(PerfTrace), nameof(EndCreateHandnote)));
        Try("顾客生成", AccessTools.Method(typeof(StoreClientManager), GenerateClient, Type.EmptyTypes),
            new HarmonyMethod(typeof(PerfTrace), nameof(BeginGenerateClient)), new HarmonyMethod(typeof(PerfTrace), nameof(EndGenerateClient)));
        Try("柜台刷新", AccessTools.Method(typeof(PlayerStore), RefreshCounterItem, Type.EmptyTypes),
            new HarmonyMethod(typeof(PerfTrace), nameof(BeginRefreshCounterItem)), new HarmonyMethod(typeof(PerfTrace), nameof(EndRefreshCounterItem)));
        Try("犯罪检查", AccessTools.Method(typeof(PlayerStore), CheckCrime, Type.EmptyTypes),
            new HarmonyMethod(typeof(PerfTrace), nameof(BeginCheckCrime)), new HarmonyMethod(typeof(PerfTrace), nameof(EndCheckCrime)));
        Try("纸条入柜台", AccessTools.Method(typeof(PlayerStore), AddDirectSellingItemToTable,
                new[] { typeof(GameItem), typeof(bool), typeof(bool), typeof(bool), typeof(int) }),
            new HarmonyMethod(typeof(PerfTrace), nameof(BeginAddDirectSellingItem)), new HarmonyMethod(typeof(PerfTrace), nameof(EndAddDirectSellingItem)));

        Core.Log?.Log($"[计时] 临时计时诊断已挂接 {ok} 项" + (failed > 0 ? $"，失败 {failed} 项" : string.Empty));
    }

    // ---------- 作用域计时 ----------

    private static void Begin(string key, out long __state)
    {
        __state = Enabled ? Stopwatch.GetTimestamp() + 1 : 0;
    }

    private static void End(string key, long __state)
    {
        if (!Enabled || __state <= 0)
        {
            return;
        }
        double ms = (Stopwatch.GetTimestamp() - __state + 1) * 1000.0 / Stopwatch.Frequency;
        if (!Stats.TryGetValue(key, out Stat stat))
        {
            stat = new Stat();
            Stats[key] = stat;
        }
        stat.Count++;
        stat.TotalMs += ms;
        if (ms > stat.MaxMs)
        {
            stat.MaxMs = ms;
        }
    }

    // ---------- 开门结算 ----------

    private static void BeginOnShutterOpened(out long __state)
    {
        Reset();
        Begin(OnShutterOpened, out __state);
    }

    private static void EndOnShutterOpened(long __state)
    {
        if (!Enabled || __state <= 0)
        {
            return;
        }
        double totalMs = (Stopwatch.GetTimestamp() - __state + 1) * 1000.0 / Stopwatch.Frequency;
        string SoldFormat()
        {
            if (!Stats.TryGetValue(HandleSoldItem, out Stat s))
            {
                return "结算=0";
            }
            return $"结算={s.TotalMs:F1}ms({s.Count})";
        }
        string Format(string key)
        {
            if (!Stats.TryGetValue(key, out Stat s))
            {
                return "0";
            }
            return $"{s.TotalMs:F1}ms({s.Count})";
        }
        int noteCount = Stats.TryGetValue(CreateHandnote, out Stat note) ? note.Count : 0;
        double noteMs = note != null ? note.TotalMs : 0;
        Core.Log?.Log(
            $"[计时] 开门结算 {totalMs:F1}ms | {SoldFormat()} | 纸条={noteMs:F1}ms({noteCount}张) | 纸条入柜台={Format(AddDirectSellingItemToTable)} | 顾客生成={Format(GenerateClient)} | 柜台刷新={Format(RefreshCounterItem)} | 犯罪检查={Format(CheckCrime)}");
        Core.Log?.Log($"[计时] 售出结算细分（含嵌套，不可相加） | 查找={Format(SoldLookup)} | 化学检查={Format(SoldCheck)} | 反馈筛选={Format(SoldSelect)} | 销毁={Format(SoldDestroy)} | 库存移除={Format(SoldExpel)}");
        Reset();
    }

    // ---------- 各环节 ----------

    private static void BeginHandleSoldItem(out long __state)
    {
        soldDepth++;
        Begin(HandleSoldItem, out __state);
    }
    private static void EndHandleSoldItem(long __state)
    {
        End(HandleSoldItem, __state);
        soldDepth--;
    }

    private static void BeginSold(out long state) => state = Enabled && soldDepth > 0 ? Stopwatch.GetTimestamp() + 1 : 0;
    private static void BeginSoldLookup(out long __state) => BeginSold(out __state);
    private static void EndSoldLookup(long __state) => End(SoldLookup, __state);
    private static void BeginSoldSelect(out long __state) => BeginSold(out __state);
    private static void EndSoldSelect(long __state) => End(SoldSelect, __state);
    private static void BeginSoldCheck(out long __state) => BeginSold(out __state);
    private static void EndSoldCheck(long __state) => End(SoldCheck, __state);
    private static void BeginSoldDestroy(out long __state) => BeginSold(out __state);
    private static void EndSoldDestroy(long __state) => End(SoldDestroy, __state);
    private static void BeginSoldExpel(out long __state) => BeginSold(out __state);
    private static void EndSoldExpel(long __state) => End(SoldExpel, __state);

    private static void BeginGroupDrop(out long __state) => __state = Enabled ? Stopwatch.GetTimestamp() + 1 : 0;
    private static void EndGroupDrop(long __state)
    {
        if (Enabled && __state > 0)
        {
            double ms = (Stopwatch.GetTimestamp() - __state + 1) * 1000.0 / Stopwatch.Frequency;
            Core.Log?.Log($"[计时] 批量拖放 {ms:F1}ms（含原版及其他模组）");
        }
    }

    private static void BeginCreateHandnote(out long __state) => Begin(CreateHandnote, out __state);
    private static void EndCreateHandnote(long __state) => End(CreateHandnote, __state);

    private static void BeginGenerateClient(out long __state) => Begin(GenerateClient, out __state);
    private static void EndGenerateClient(long __state) => End(GenerateClient, __state);

    private static void BeginRefreshCounterItem(out long __state) => Begin(RefreshCounterItem, out __state);
    private static void EndRefreshCounterItem(long __state) => End(RefreshCounterItem, __state);

    private static void BeginCheckCrime(out long __state) => Begin(CheckCrime, out __state);
    private static void EndCheckCrime(long __state) => End(CheckCrime, __state);

    private static void BeginAddDirectSellingItem(out long __state) => Begin(AddDirectSellingItemToTable, out __state);
    private static void EndAddDirectSellingItem(long __state) => End(AddDirectSellingItemToTable, __state);
}
