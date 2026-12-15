using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;

namespace QuickSell;

public sealed partial class QuickSellMod
{
    private void StartDiscovery()
    {
        if (IsRestocking) { if (page == 0) pageStatus.text = "上货中，稍后刷新"; return; }
        ReplaceJob(0, Discover());
        if (page == 0) pageStatus.text = "正在扫描…";
    }

    private IEnumerator Discover()
    {
        var store = PlayerStore.Instance;
        var entry = EmporiumEntry.Instance;
        if (store == null || entry == null) yield break;
        knownItems.Clear(); containers.Clear();
        var queue = new Queue<(GameInventory Inventory, string Path)>();
        queue.Enqueue((entry.invElement, "库存"));
        queue.Enqueue((entry.backInvinvElement, "台面"));
        queue.Enqueue((entry.frontInvinvElement, "前台"));
        queue.Enqueue((entry.showcaseElement, "展示柜"));
        queue.Enqueue((entry.hiddenElement, "暗格"));
        var visited = new HashSet<GameInventory>();
        while (queue.Count > 0)
        {
            if (store != PlayerStore.Instance || entry != EmporiumEntry.Instance) yield break;
            var source = queue.Dequeue();
            if (source.Inventory == null || !visited.Add(source.Inventory)) continue;
            var items = source.Inventory.childItems;
            yield return null;
            foreach (var item in items)
            {
                if (store != PlayerStore.Instance || entry != EmporiumEntry.Instance) yield break;
                if (item.parentInventory != source.Inventory || !GeneralHelper.IsItemOwned(item)) { yield return null; continue; }
                int id = item.GetUniqueID(); knownItems[id] = item;
                if (item.contentWindow != null && !item.IsGameItemType("MACHINE") && !item.IsGameItemType("MODULE") && !item.IsGameItemType("NODE") && !item.IsTag("ADV_GUN_TAG") && !IsToolbox(item))
                {
                    var inventories = GraphUtils.FindChildrenType<GameInventory>(item.contentWindow);
                    string position = source.Inventory is GameGridInventory grid
                        ? $"[第 {item.modifiedShape.minY - grid.inventoryShape.minY + 1} 行、第 {item.modifiedShape.minX - grid.inventoryShape.minX + 1} 列]" : "";
                    string path = source.Path + position + " → " + item.GetDisplayName(true);
                    if (inventories.Any(value => value is GameGridInventory)) containers.Add((item, path));
                    foreach (var inventory in inventories) queue.Enqueue((inventory, path));
                }
                yield return null;
            }
        }
        if (settings != null && settings.IsAlive && (page == 0 || page == 1))
        {
            RefreshPage();
            if (page == 0) pageStatus.text = $"找到 {containers.Count} 个自有容器";
        }
    }

    private void BeginRestock()
    {
        if (IsRestocking) { ReplaceJob(1, null); SetStatus("已取消；已摆上的商品保留。", true); return; }
        if (!SelectionRules.HasSource(mainInventory.Value, zoneIds.Count)) { SetStatus("请启用主物品栏上货或加入供货区。", true); OpenWindow(); return; }
        ReplaceJob(0, null);
        SetStatus("正在检索供货区…");
        ReplaceJob(1, Restock());
    }

    private bool Allowed(GameItem item, StoreClient client)
    {
        if (item.parentInventory == null || item.parentInventory.IsRemoveLocked() || !GeneralHelper.IsItemOwned(item) || !item.MayRemove()) return false;
        if (IsProtected(item)) return false;
        if (GraphUtils.FindParentsType<GameItem>(item).Any(IsProtected)) return false;
        if (!client.IsClientBuyingThisItem(item) || client.CanClientExposeAnyFeatureDeep(item)) return false;
        if ((client.isSecurity || client.IsFaction(StoreClient.FACTION_SECURITY)) && StolenHelper.IsStolenItem(item)) return false;
        if (client.isRequireVariety && client.IsItemInVarietyList(item)) return false;
        return !HasProtectedContent(item);
    }

    // 诊断用：Allowed 返回 false 时，指出到底卡在哪一条（日志里按这个原因计数）。
    private string RejectReason(GameItem item, StoreClient client)
    {
        if (item.parentInventory == null) return "顾客不买：已脱离库存";
        if (!GeneralHelper.IsItemOwned(item)) return "顾客不买：不是本人所有";
        if (item.parentInventory.IsRemoveLocked()) return "顾客不买：所在库存被锁定";
        if (!item.MayRemove()) return "顾客不买：取不出来";
        if (IsProtected(item)) return "顾客不买：受保护";
        if (GraphUtils.FindParentsType<GameItem>(item).Any(IsProtected)) return "顾客不买：所在容器受保护";
        if (!client.IsClientBuyingThisItem(item)) return "顾客不买：顾客不感兴趣";
        if (client.CanClientExposeAnyFeatureDeep(item)) return "顾客不买：顾客会暴露物品特征";
        if ((client.isSecurity || client.IsFaction(StoreClient.FACTION_SECURITY)) && StolenHelper.IsStolenItem(item)) return "顾客不买：安保不收赃物";
        if (client.isRequireVariety && client.IsItemInVarietyList(item)) return "顾客不买：多样化列表已含同类";
        if (HasProtectedContent(item)) return "顾客不买：内含受保护物品";
        return "顾客不买：其它规则";
    }

    // 证据用：把这位顾客的身份与兴趣列表原文打出来，用来核对「同一件物品
    // 前后两次判定不同」到底是顾客换了，还是这一位顾客的列表变了。
    private static string DescribeClient(StoreClient client)
    {
        if (client == null) return "无顾客";
        string tags = string.Join(",", client.clientBuyingTagList.Take(12));
        string ids = string.Join(",", client.clientBuyingIdList.Take(12));
        string black = string.Join(",", client.clientBlackTagList.Take(6));
        return $"{client.displayName}｜id={client.identifier}｜意图={client.clientIntent}｜预算={client.GetBudget()}"
            + $"｜收标签{client.clientBuyingTagList.Count}[{tags}]｜收物品{client.clientBuyingIdList.Count}[{ids}]"
            + $"｜黑标签[{black}]｜多样化={client.isRequireVariety}｜仅一件={client.isMultiBuyDisabled}"
            + $"｜多样化清单{client.varietyTrackingList.Count}";
    }

    // 成交价就是 item.GetNegociatedValue()（PlayerStore.SellItem:2738、NegociationUIManager.GetMultiSellValue:434）。
    // 但议价结果（bargainMarkup / bargainDiscount / blackmailMarkup / threatenMarkup）是 ClientTemporary 特征：
    // BargainUIManager.ApplyOwnedItemFeature（:1425-1442）只把特征加到“此刻在台面上”的物品，
    // 再用 storeClient.onItemAddedToWeighted 在“上台那一刻”补给后来的物品。
    // 所以库存里的物品还没有这些特征，直接取 GetNegociatedValue 得到的是上台前价：
    // 实测同一支奥克莫吸注射器 上台前 118、上台后成交 34（接受加价 +15%、议价折扣 -75%）。
    // 这里按 BargainUIManager 的百分比预估“上台后价”，并且和原版一样按“是否已有该特征”防重复计算。
    // 议价状态属于“当前这位顾客”，换客瞬间会变：开工时取一份快照，整轮都用它，
    // 否则前半程按旧折扣、后半程按新折扣，会出现“上一半又退回”（R-3）。
    private double bargainMarkupFactor = 1.0, bargainDiscountFactor = 1.0, blackmailFactor = 1.0, threatenFactor = 1.0;

    private void SnapshotClientValueFactors()
    {
        bargainMarkupFactor = 1.0;
        bargainDiscountFactor = 1.0;
        blackmailFactor = 1.0;
        threatenFactor = 1.0;
        var bargain = BargainUIManager.Instance;
        if (bargain == null) return;
        if (bargain.MarkupOffered) bargainMarkupFactor = 1.0 + bargain.MarkupPercent / 100.0;
        if (bargain.DiscountOffered) bargainDiscountFactor = 1.0 - bargain.DiscountPercent / 100.0;
        if (bargain.BlackmailOffered) blackmailFactor = 1.2;
        if (bargain.ThreatenOffered) threatenFactor = 1.2;
    }

    private double ClientValueFactor(GameItem item)
    {
        double factor = 1.0;
        if (bargainMarkupFactor != 1.0 && item.FindItemFeatureByID("bargainMarkup") == null)
            factor *= bargainMarkupFactor;
        if (bargainDiscountFactor != 1.0 && item.FindItemFeatureByID("bargainDiscount") == null)
            factor *= bargainDiscountFactor;
        if (blackmailFactor != 1.0 && item.FindItemFeatureByID("blackmailMarkup") == null)
            factor *= blackmailFactor;
        if (threatenFactor != 1.0 && item.FindItemFeatureByID("threatenMarkup") == null)
            factor *= threatenFactor;
        return factor;
    }

    private long GetStagedQuote(GameItem item, StoreClient client)
    {
        if (item == null) return 0;
        long value = item.GetNegociatedValue();
        double factor = ClientValueFactor(item);
        return factor == 1.0 ? value : (long)System.Math.Round(value * factor);
    }

    // 商品包装容器：原版用它装试纸、净水片、营养片、啤酒等，卖出后内容物随盒成交。
    private static bool IsPackagingContainer(GameItem item)
        => item != null && item.contentWindow != null && item.IsTag(ContainerHelper.PRE_CONTAINER_TAG);

    // 工具箱是玩家随身工具容器（原版 TOOLBOX_TAG、IMPORTANT_TAG）：里面的工具默认不参与上货，
    // 工具箱本身也不作为商品，避免把要用到的工具或箱子误卖。
    private static bool IsToolbox(GameItem item)
        => item != null && item.IsTag(ToolboxHelper.TOOLBOX_TAG);

    // 物品上台瞬间原版会触发顾客对话；物品被回滚、台面没有可售物品时，
    // 这条对话会残留，看起来像上货成功了。只清理“放置物品”类对话。
    private static void ClearStalePlacementDialog(GameGridInventory table, StoreClient client)
    {
        if (table == null || client == null) return;
        if (table.childItems.Any(value => GeneralHelper.IsItemOwned(value) && client.IsClientBuyingThisItem(value))) return;
        var dialogs = DialogUIManager.Instance;
        if (dialogs == null) return;
        Dialogue? current = dialogs.GetCurrentDialog();
        if (current != null && current.priority == 4 && current.choices.Count == 0) dialogs.InterruptDialog();
    }

    private sealed class RestockPassResult
    {
        internal int Moved;
        internal bool Completed, NewlyEmpty;
        internal string Summary = "";
        // 诊断用：一次点击后能看出停在哪一步（候选不够、台面放不下、预算、保留、风险）。
        internal int Candidates, Selected, Space, BudgetHits, Reserve, Risk, Protected;
        internal string ClientNote = "";
        // 诊断用：候选池为什么是空的——货源范围、扫描到的库存数、被过滤掉的样本。
        internal int ScannedInventories, ScannedItems, LockedInventories, RepeatInventories, ZoneSkipped;
        internal string SkipNote = "";
        // 详细诊断：成交 0 件时整份打印——每个库存扫到什么、每件为什么被过滤（带 uniqueId）。
        internal readonly List<string> InventoryDetail = new List<string>();
        internal readonly List<string> ItemDetail = new List<string>();
        internal int ItemDetailSkipped;
        internal int TableItems;
        internal long TableValue, ClientBudget, Allowance;
        // 证据用：这位顾客是谁（兴趣列表）、哪些物品进了候选、最终选中哪些。
        internal string CustomerNote = "";
        internal readonly List<string> CandidateDetail = new List<string>();
        internal readonly List<string> SelectedDetail = new List<string>();
    }

    private sealed class CounterSlotSearch
    {
        internal SlotMarker? Slot;
    }

    // R-1：搬运前和扫描格子后要跑同一套资格校验，用同一个返回值区分处理方式。
    private enum MoveCheck { Ok, Skip, Break, Stop }

    // R-7：连续搬同一批货时朝向通常不变，先按上次成功的朝向扫一遍，命中就省掉 3/4 的格子检查。
    private static int lastPlacementFlip = -1, lastPlacementRotation = -1;

    // The native search prefers merging into an existing stack or an inner
    // container. Search actual counter cells when that is its first result.
    // 台面整块被占满（按物品形状面积算）。逐格扫描在这种状态下必然全部失败，
    // 而且每次失败要试完 8 种朝向 × 全部格子，代价极高，所以先整体判一次。
    private static bool TableIsFull(GameGridInventory table)
    {
        if (table == null || table.inventoryShape == null) return false;
        int cells = table.inventoryShape.width * table.inventoryShape.height;
        if (cells <= 0) return false;
        int occupied = 0;
        foreach (var value in table.childItems) occupied += value.modifiedShape.width * value.modifiedShape.height;
        return occupied >= cells;
    }

    private static IEnumerator FindCounterSlot(GameGridInventory table, GameItem item, int quantity, CounterSlotSearch result)
    {
        // 原版只要求一格能接 numTransfer > 0 件；这里也按同样标准找格子，只是优先返回
        // 一次能放下整叠的那个。放不下整叠时把能放的数量交给调用方按需拆分。
        if (TableIsFull(table)) { result.Slot = null; yield break; }
        SlotMarker? best = null;
        int bestFlip = -1, bestRotation = -1;
        var first = table.TryFindOneValidInventorySlot(item);
        if (first != null && first.inventory == table && first.targetItem == null && first.numTransfer > 0)
        {
            if (first.numTransfer >= quantity) { result.Slot = first; yield break; }
            best = first;
        }
        var transforms = new List<(int Flip, int Rotation)>(8);
        if (lastPlacementFlip >= 0) transforms.Add((lastPlacementFlip, lastPlacementRotation));
        for (int flip = 0; flip < 2; flip++)
            for (int rotation = 0; rotation < 4; rotation++)
                if (flip != lastPlacementFlip || rotation != lastPlacementRotation) transforms.Add((flip, rotation));
        var shape = new GridShapeBuilder(item.modifiedShape);
        // 每试 N 个格子让出一帧即可：一格一帧时，一次失败的搜索（8 朝向 × 72 格 = 576 次）
        // 会占掉几百帧，期间按钮一直是灰的。整批试完再看是否命中，结果不变。
        const int cellsPerYield = 24;
        int tried = 0;
        foreach (var (flip, rotation) in transforms)
        {
            for (int y = 0; y < table.inventoryShape.height; y++)
            for (int x = 0; x < table.inventoryShape.width; x++)
            {
                shape.SetTransform(x, y, flip != 0, 4 - rotation);
                var slot = table.TryInventorySlot(item, quantity, shape);
                if (slot != null && slot.inventory == table && slot.targetItem == null && slot.numTransfer > 0)
                {
                    if (slot.numTransfer >= quantity)
                    {
                        lastPlacementFlip = flip;
                        lastPlacementRotation = rotation;
                        result.Slot = slot;
                        yield break;
                    }
                    if (best == null || slot.numTransfer > best.numTransfer)
                    {
                        best = slot;
                        bestFlip = flip;
                        bestRotation = rotation;
                    }
                }
                if (++tried % cellsPerYield == 0) yield return null;
            }
        }
        if (best != null && bestFlip >= 0)
        {
            lastPlacementFlip = bestFlip;
            lastPlacementRotation = bestRotation;
        }
        result.Slot = best;
    }

    private IEnumerator Restock()
    {
        const int maxPasses = 8;
        var customer = PlayerStore.Instance?.currentClientInstance;
        bool initialMainInventory = mainInventory.Value, initialNested = nested.Value;
        var initialZones = zoneIds.ToArray();
        int totalMoved = 0;
        for (int pass = 0; pass < maxPasses; pass++)
        {
            if (customer == null || PlayerStore.Instance?.currentClientInstance != customer) yield break;
            var result = new RestockPassResult();
            var work = RestockPass(result, initialMainInventory, initialNested, initialZones);
            try { while (work.MoveNext()) yield return null; }
            finally { (work as IDisposable)?.Dispose(); }
            if (!result.Completed) yield break;
            totalMoved += result.Moved;
            Debug.Log($"[QuickSell] 上货诊断 第{pass + 1}轮：成交 {result.Moved} 件／规划选中 {result.Selected}／候选 {result.Candidates}；"
                + $"{result.ClientNote}；无法放置 {result.Space}、超预算 {result.BudgetHits}、保留库存 {result.Reserve}、风险排除 {result.Risk}、受保护 {result.Protected}；"
                + $"扫描库存 {result.ScannedInventories} 个／物品 {result.ScannedItems} 件，货源 主物品栏 {initialMainInventory}、嵌套 {initialNested}、指定区 {initialZones.Length} 个；跳过的库存 {result.LockedInventories} 个（锁定）、{result.RepeatInventories} 个（重复）、指定区跳过 {result.ZoneSkipped} 个。"
                + result.SkipNote);
            // 详细证据可能几十行，按配置开关决定要不要写进 Player.log（R-6）。
            if (verboseLog.Value)
            {
                var evidence = new StringBuilder();
                evidence.AppendLine($"[QuickSell] 上货证据 第{pass + 1}轮：");
                evidence.AppendLine($"  顾客 {result.CustomerNote}");
                evidence.AppendLine($"  台面 {result.TableItems} 件、合计 {result.TableValue}；顾客预算 {result.ClientBudget}、允许超 {result.Allowance}；本次可用 {result.ClientBudget + result.Allowance - result.TableValue}");
                evidence.AppendLine($"  进入候选 {result.CandidateDetail.Count} 件：{string.Join("；", result.CandidateDetail.Take(40))}");
                evidence.AppendLine($"  选中 {result.SelectedDetail.Count} 件：{string.Join("；", result.SelectedDetail.Take(40))}");
                if (result.Moved == 0)
                {
                    evidence.AppendLine($"  扫描到 {result.ScannedInventories} 个库存：");
                    foreach (string line in result.InventoryDetail) evidence.AppendLine("    " + line);
                    evidence.AppendLine($"  被过滤 {result.ItemDetail.Count + result.ItemDetailSkipped} 件：");
                    foreach (string line in result.ItemDetail) evidence.AppendLine("    " + line);
                    if (result.ItemDetailSkipped > 0) evidence.AppendLine($"    其余 {result.ItemDetailSkipped} 件省略");
                }
                Debug.Log(evidence.ToString());
            }
            if (!SelectionRules.RetryAfterEmptyContainer(result.Moved, result.NewlyEmpty, pass, maxPasses))
            {
                string suffix = result.NewlyEmpty && result.Moved > 0 && pass == maxPasses - 1 ? " 还有新空出的容器，请再次上货。" : "";
                string reasons = result.Summary.Length > 0 ? $"（{result.Summary}）" : "";
                string status = (totalMoved == 0 ? "没有可上的商品" + reasons + "。" : $"已上货 {totalMoved} 件，请检查后手动出售。" + reasons) + suffix;
                var client = customer.GetClientBlueprint();
                var table = EmporiumEntry.Instance?.backInvinvElement;
                if (table != null && client.useClientBudget)
                {
                    long tableLimit = client.GetBudget() + (long)AllowanceAmount;
                    long tableTotal = table.childItems.Where(value => GeneralHelper.IsItemOwned(value) && client.IsClientBuyingThisItem(value)).Sum(value => value.GetNegociatedValue());
                    // 台面价值可能在个别物品上台后因顾客临时特征继续上涨，
                    // 最后再核对一次总额，超预算时明确提示，避免悄悄卖出。
                    if (tableTotal > tableLimit) status = (totalMoved > 0 ? $"已上货 {totalMoved} 件，但台面总额" : "台面总额") + $" {tableTotal} 超出预算 {tableLimit}，请检查后再出售。";
                }
                SetStatus(status, true);
                yield break;
            }
            SetStatus($"已上货 {totalMoved} 件，正在检查新空出的容器…");
            yield return null;
        }
    }

    private bool SourcesChanged(bool initialMainInventory, bool initialNested, int[] initialZones)
        => mainInventory.Value != initialMainInventory || nested.Value != initialNested || !zoneIds.SetEquals(initialZones);

    private IEnumerator RestockPass(RestockPassResult result, bool initialMainInventory, bool initialNested, int[] initialZones)
    {
        var store = PlayerStore.Instance;
        var entry = EmporiumEntry.Instance;
        if (store == null || entry == null || store.currentClientInstance == null) yield break;
        var customer = store.currentClientInstance;
        var client = customer.GetClientBlueprint();
        if (!client.IsClientBuying() || !client.useClientBudget || client.isBusinessComplete || NegociationUIManager.IsTradeLocked())
        { SetStatus("当前顾客不适用自动上货。", true); yield break; }
        result.CustomerNote = DescribeClient(client);
        // 本轮所有报价都用同一份议价快照，避免中途换客/议价变化导致前后口径不一致（R-3）。
        SnapshotClientValueFactors();
        if (initialZones.Any(id => !knownItems.TryGetValue(id, out var item) || item.parentInventory == null || !GeneralHelper.IsItemOwned(item)))
        {
            var discovery = Discover();
            try { while (discovery.MoveNext()) yield return null; }
            finally { (discovery as IDisposable)?.Dispose(); }
        }
        if (store != PlayerStore.Instance || customer != store.currentClientInstance) yield break;
        var queue = new Queue<(GameInventory Inventory, bool Main)>();
        var sourceContainers = new HashSet<GameItem>();
        int zoneSkipped = 0;
        foreach (int id in initialZones)
        {
            if (knownItems.TryGetValue(id, out var container) && container.contentWindow != null && !IsProtected(container) && !IsToolbox(container))
            {
                sourceContainers.Add(container);
                foreach (var inventory in GraphUtils.FindChildrenType<GameInventory>(container.contentWindow)) queue.Enqueue((inventory, false));
            }
            else zoneSkipped++;
            yield return null;
        }
        if (initialMainInventory) queue.Enqueue((entry.invElement, true));
        var protectedContainers = new HashSet<GameItem>(sourceContainers);
        foreach (var container in sourceContainers)
            foreach (var parent in GraphUtils.FindParentsType<GameItem>(container)) protectedContainers.Add(parent);
        var candidates = new List<GameItem>();
        var candidateHeat = new List<int>();
        var seen = new HashSet<GameItem>();
        var groups = new List<List<SelectionPlanner.Option>>();
        var types = new List<string>();
        var keepers = new Dictionary<string, GameItem>();
        var available = new SortedDictionary<(int Rank, int Heat), List<GameItem>>();
        var previouslyNonEmpty = new List<GameItem>();
        bool orderedSelection = false;
        string initialStolenRule = stolenRule.Value, initialContrabandRule = contrabandRule.Value;
        bool initialKeepOne = keepOne.Value;
        int protectedCount = 0, riskCount = 0, spaceCount = 0, budgetCount = 0, reserveCount = 0;
        var visited = new HashSet<GameInventory>();
        // 诊断用：候选池为空时，按原因统计被过滤掉的物品，并记录前几件样本。
        var skips = new List<string>();
        var skipCounts = new Dictionary<string, int>();
        // 诊断用：超预算与保留库存的样本单独收，否则会被「顾客不感兴趣」的样本挤掉。
        var budgetSkips = new List<string>();
        void Note(GameItem item, string reason, string? key = null)
        {
            string bucket = key ?? reason;
            skipCounts[bucket] = skipCounts.TryGetValue(bucket, out int seenCount) ? seenCount + 1 : 1;
            if (skips.Count < 10) skips.Add(item.GetDisplayName() + "×" + item.unitCount + "：" + reason);
            // 逐件明细：带 uniqueId，便于对比两次点击之间同一件物品的判定是否变化。
            if (result.ItemDetail.Count < 80)
                result.ItemDetail.Add($"{item.GetDisplayName()}×{item.unitCount}#{item.uniqueId}：{reason}");
            else result.ItemDetailSkipped++;
        }
        var table = entry.backInvinvElement;
        var existing = table.childItems.Where(item => GeneralHelper.IsItemOwned(item) && client.IsClientBuyingThisItem(item)).ToList();
        result.TableItems = existing.Count;
        result.TableValue = existing.Sum(item => item.GetNegociatedValue());
        result.ClientBudget = client.GetBudget();
        result.Allowance = AllowanceAmount;
        long budget = Math.Max(0, client.GetBudget() + (long)AllowanceAmount - existing.Sum(item => item.GetNegociatedValue()));
        if (client.isMultiBuyDisabled && existing.Count > 0) { SetStatus("顾客仅接受一件，台面已有商品。", true); yield break; }
        while (queue.Count > 0)
        {
            if (store != PlayerStore.Instance || customer != store.currentClientInstance || NegociationUIManager.IsTradeLocked()) yield break;
            if (SourcesChanged(initialMainInventory, initialNested, initialZones)) { SetStatus("货源设置已变化，请重新上货。", true); yield break; }
            var source = queue.Dequeue();
            var inventory = source.Inventory;
            if (!visited.Add(inventory)) { result.RepeatInventories++; continue; }
            if (inventory.IsRemoveLocked()) { result.LockedInventories++; continue; }
            var items = inventory.childItems;
            result.ScannedInventories++;
            result.InventoryDetail.Add($"{result.InventoryDetail.Count + 1}. {(source.Main ? "主物品栏" : "供货区")} {inventory.GetType().Name} 件 {items.Count}{(inventory.IsRemoveLocked() ? " 已锁定" : "")}");
            yield return null;
            foreach (var item in items)
            {
                if (store != PlayerStore.Instance || customer != store.currentClientInstance) yield break;
                if (item.parentInventory != inventory) { Note(item, "父库存不是当前库存（未被遍历）", "父库存不同"); yield return null; continue; }
                if (!GeneralHelper.IsItemOwned(item)) { Note(item, "非本人所有"); yield return null; continue; }
                if (!seen.Add(item)) { yield return null; continue; }
                result.ScannedItems++;
                if (!SelectionRules.IsSourceCandidate(source.Main, item.contentWindow != null, IsPackagingContainer(item)))
                {
                    Note(item, source.Main ? $"主物品栏里的容器（内含 {item.FindAllChildItems().Count} 件）" : "嵌套检索未开启", source.Main ? "主物品栏里的容器" : "嵌套检索未开启");
                    yield return null;
                    continue;
                }
                // 工具箱里的工具默认不参与计算；工具箱本身也不上货。
                if (IsToolbox(item)) { Note(item, "工具箱"); yield return null; continue; }
                if (keepOne.Value && (!keepers.TryGetValue(item.identifier, out var keeper)
                    || (!IsProtected(keeper) && IsProtected(item))))
                    keepers[item.identifier] = item;
                bool container = item.contentWindow != null && !item.IsTag("ADV_GUN_TAG");
                bool machineContainer = container && (item.IsGameItemType("MACHINE") || item.IsGameItemType("MODULE") || item.IsGameItemType("NODE"));
                bool packagingContainer = container && item.IsTag(ContainerHelper.PRE_CONTAINER_TAG);
                if (IsProtected(item))
                {
                    Note(item, "受保护");
                    // Count only items that could otherwise be candidates for this customer.
                    // Do not traverse protected containers to count their contents.
                    if (!protectedContainers.Contains(item) && (!container || (!machineContainer && item.FindAllChildItems().Count == 0))
                        && client.IsClientBuyingThisItem(item) && !client.CanClientExposeAnyFeatureDeep(item)
                        && (!client.isRequireVariety || !existing.Any(value => value.identifier == item.identifier))
                        && SelectionRules.RiskRank(StolenHelper.IsStolenItem(item), ContrabandHelper.IsContraband(item),
                            client.isSecurity || client.IsFaction(StoreClient.FACTION_SECURITY), stolenRule.Value, contrabandRule.Value) >= 0)
                        protectedCount++;
                    yield return null;
                    continue;
                }
                if (container && !machineContainer)
                {
                    // 商品包装容器不看嵌套检索开关、也不管是否在主物品栏，内容物都参与计算。
                    if (packagingContainer || (!source.Main && initialNested))
                        foreach (var child in GraphUtils.FindChildrenType<GameInventory>(item.contentWindow)) queue.Enqueue((child, false));
                }
                bool emptyContainer = false;
                if (container && !machineContainer && (!protectedContainers.Contains(item) || packagingContainer))
                {
                    emptyContainer = item.FindAllChildItems().Count == 0;
                    if (!emptyContainer) previouslyNonEmpty.Add(item);
                }
                if ((!protectedContainers.Contains(item) || (packagingContainer && emptyContainer)) && (!container || emptyContainer) && Allowed(item, client)
                    && (!client.isRequireVariety || !existing.Any(value => value.identifier == item.identifier)))
                {
                    bool isStolen = StolenHelper.IsStolenItem(item), isContraband = ContrabandHelper.IsContraband(item);
                    int rank = SelectionRules.RiskRank(isStolen, isContraband, client.isSecurity || client.IsFaction(StoreClient.FACTION_SECURITY), stolenRule.Value, contrabandRule.Value);
                    if (rank < 0) { riskCount++; Note(item, "风险规则排除"); yield return null; continue; }
                    int heat = isStolen ? StolenHelper.GetFoundChance(item) : -1;
                    var key = (rank, heat);
                    if (!available.TryGetValue(key, out var ordered)) available[key] = ordered = new List<GameItem>();
                    ordered.Add(item);
                    orderedSelection |= rank != 0 || isStolen;
                }
                else
                {
                    if (protectedContainers.Contains(item) && !(packagingContainer && emptyContainer)) Note(item, "所在容器受保护");
                    else if (container && !emptyContainer) Note(item, "容器内有物品");
                    else if (!Allowed(item, client)) { string why = RejectReason(item, client); Note(item, why, why); }
                    else if (client.isRequireVariety && existing.Any(value => value.identifier == item.identifier)) Note(item, "多样化已收同类");
                    else Note(item, "未知过滤");
                }
                yield return null;
            }
        }
        if (SourcesChanged(initialMainInventory, initialNested, initialZones)) { SetStatus("货源设置已变化，请重新上货。", true); yield break; }
        bool tableFull = TableIsFull(table);
        foreach (var bucket in available)
        foreach (var item in bucket.Value)
        {
            int maxQuantity = (int)SelectionRules.Available(item.unitCount, keepOne.Value && keepers[item.identifier] == item);
            if (maxQuantity <= 0) { reserveCount++; yield return null; continue; }
            long price = GetStagedQuote(item, client);
            (int Quantity, long Price)? partial = null;
            if (maxQuantity < item.unitCount || price > budget)
                partial = split.Value ? CheckedSplitQuote(item, client, budget, maxQuantity) : null;
            int quantity = partial?.Quantity ?? ((maxQuantity == item.unitCount && price <= budget) ? item.unitCount : 0);
            long quote = partial?.Price ?? price;
            if (quantity > 0 && quote > 0 && quote <= budget)
            {
                // 台面剩余空间只在整块被占满时才算「无法放置」；逐件预检会把
                // 「这一件放不下、后面更小的候选放得下」的情况全部误杀。
                // 真正能不能放下、能放几件，由搬运时的 FindCounterSlot 与 take 决定。
                if (tableFull)
                {
                    spaceCount++;
                    Note(item, "台面已满");
                    yield return null;
                    continue;
                }
                int index = candidates.Count;
                candidates.Add(item); candidateHeat.Add(bucket.Key.Heat); types.Add(item.identifier);
                result.CandidateDetail.Add($"{item.GetDisplayName()}×{quantity}#{item.uniqueId} 报价{quote}");
                groups.Add(new List<SelectionPlanner.Option> { new(index, quantity, quote, quantity == item.unitCount ? item.modifiedShape.width * item.modifiedShape.height : 0) });
            }
            else if (maxQuantity < item.unitCount)
            {
                reserveCount++;
                if (budgetSkips.Count < 10) budgetSkips.Add($"[保留库存]{item.GetDisplayName()}×{item.unitCount}#{item.uniqueId} 可取 {maxQuantity}");
            }
            else if (price > budget)
            {
                budgetCount++;
                if (budgetSkips.Count < 10) budgetSkips.Add($"[超预算]{item.GetDisplayName()}×{item.unitCount}#{item.uniqueId} 报价{price}（可用{budget}）");
            }
            yield return null;
        }
        SetStatus("正在计算选货组合…");
        var planner = new SelectionPlanner();
        var selected = new List<SelectionPlanner.Option>();
        if (orderedSelection)
        {
            long planned = 0; var plannedTypes = new HashSet<string>();
            foreach (var group in groups)
            {
                var choice = group[0];
                if (choice.Price <= budget - planned && (!client.isMultiBuyDisabled || selected.Count == 0)
                    && (!client.isRequireVariety || plannedTypes.Add(types[choice.Item]))) { selected.Add(choice); planned += choice.Price; }
                yield return null;
            }
        }
        else
        {
            foreach (var step in planner.Build(groups, budget, priority.Value == "优先腾空间", client.isMultiBuyDisabled, client.isRequireVariety, types)) yield return null;
            selected = planner.Result;
        }
        int moved = 0, lastMoveFrame = -1;
        foreach (var pick in selected)
            result.SelectedDetail.Add($"{candidates[pick.Item].GetDisplayName()}×{pick.Quantity}#{candidates[pick.Item].uniqueId} 报价{pick.Price}");
        var selectedIds = new HashSet<int>(selected.Select(value => value.Item));
        bool alternativesAdded = false;
        // 搬运前与扫描格子后各跑一遍，避免两处校验手工同步（R-1）。
        MoveCheck CheckMove(GameItem item, SelectionPlanner.Option choice, out long remaining, out string stopText)
        {
            remaining = 0;
            stopText = "";
            if (store != PlayerStore.Instance || customer != store.currentClientInstance || client.isBusinessComplete
                || NegociationUIManager.IsTradeLocked() || table.IsInsertLocked()) return MoveCheck.Break;
            if (SourcesChanged(initialMainInventory, initialNested, initialZones)) { stopText = "货源设置已变化，请重新上货。"; return MoveCheck.Stop; }
            if (keepOne.Value != initialKeepOne || stolenRule.Value != initialStolenRule || contrabandRule.Value != initialContrabandRule)
            { stopText = "选货规则已变化，请重新上货。"; return MoveCheck.Stop; }
            if (item.parentInventory == null || !visited.Contains(item.parentInventory) || !Allowed(item, client)) return MoveCheck.Skip;
            if (item.parentInventory == entry.invElement && !SelectionRules.IsSourceCandidate(true, item.contentWindow != null, IsPackagingContainer(item))) return MoveCheck.Skip;
            if (choice.Quantity > item.unitCount) return MoveCheck.Skip;
            // A container selected while empty may have received contents while
            // the cooperative task was yielding. Never move it in that case.
            if (item.contentWindow != null && !item.IsTag("ADV_GUN_TAG") && item.FindAllChildItems().Count != 0) return MoveCheck.Skip;
            int heat = StolenHelper.IsStolenItem(item) ? StolenHelper.GetFoundChance(item) : -1;
            if (heat != candidateHeat[choice.Item]) { stopText = "物品赃物状态或热度已变化，请重新上货。"; return MoveCheck.Stop; }
            if (keepOne.Value)
            {
                var keeper = keepers[item.identifier];
                if (keeper.parentInventory == null || !visited.Contains(keeper.parentInventory) || !GeneralHelper.IsItemOwned(keeper)
                    || keeper.unitCount < 1 || (keeper == item && item.unitCount - choice.Quantity < 1)) { reserveCount++; return MoveCheck.Skip; }
            }
            if (SelectionRules.RiskRank(StolenHelper.IsStolenItem(item), ContrabandHelper.IsContraband(item), client.isSecurity || client.IsFaction(StoreClient.FACTION_SECURITY), stolenRule.Value, contrabandRule.Value) < 0)
            { riskCount++; return MoveCheck.Skip; }
            var onTable = table.childItems.Where(value => GeneralHelper.IsItemOwned(value) && client.IsClientBuyingThisItem(value)).ToList();
            if (client.isMultiBuyDisabled && onTable.Count > 0) return MoveCheck.Break;
            if (client.isRequireVariety && onTable.Any(value => value.identifier == item.identifier)) return MoveCheck.Skip;
            remaining = client.GetBudget() + (long)AllowanceAmount - onTable.Sum(value => value.GetNegociatedValue());
            return MoveCheck.Ok;
        }

        for (int selectedIndex = 0; selectedIndex < selected.Count; selectedIndex++)
        {
            var choice = selected[selectedIndex];
            while (lastMoveFrame == Time.frameCount) yield return null;
            var item = candidates[choice.Item];
            var verdict = CheckMove(item, choice, out long remaining, out string stopText);
            if (verdict == MoveCheck.Break) break;
            if (verdict == MoveCheck.Stop) { SetStatus(stopText, true); yield break; }
            if (verdict == MoveCheck.Skip) continue;
            // 搬运前先按此刻的可用额度卡一次：规划时的预算到搬这一件时可能已经变了
            // （前面几件的上台价与规划价不完全一致）。不截断的话会先放上台面、再判定超预算、
            // 再放回原处，既触发一次顾客反应，又白扫一遍格子。
            if (choice.Price > remaining)
            {
                budgetCount++;
                Note(item, $"超预算（报价 {choice.Price}，可用 {remaining}）", "超预算（搬运前）");
                continue;
            }
            var search = new CounterSlotSearch();
            var scan = FindCounterSlot(table, item, choice.Quantity, search);
            try { while (scan.MoveNext()) yield return null; }
            finally { (scan as IDisposable)?.Dispose(); }
            // 扫描期间可能过了好几帧：同一套校验重跑一遍，状态变了就当场收手。
            verdict = CheckMove(item, choice, out remaining, out stopText);
            if (verdict == MoveCheck.Break) yield break;
            if (verdict == MoveCheck.Stop) { SetStatus(stopText, true); yield break; }
            if (verdict == MoveCheck.Skip) continue;
            int take = search.Slot == null ? 0 : (int)Math.Min(choice.Quantity, search.Slot.numTransfer);
            if (take <= 0)
            {
                spaceCount++;
                Note(item, "台面没有能放下的格子");
                // 台面整块占满后，剩下的选中项必然也放不下；直接收工，别再逐件重扫。
                if (TableIsFull(table)) break;
                if (!alternativesAdded) { alternativesAdded = true; SelectionPlanner.AppendAlternatives(groups, selected, selectedIds, selectedIndex, priority.Value == "优先腾空间"); }
                continue;
            }
            GameItem moving = item;
            bool partial = take < item.unitCount;
            if (partial)
            {
                if (CheckedSplitQuote(item, client, remaining, take) == null)
                {
                    budgetCount++;
                    Note(item, $"超预算（{item.unitCount} 件报价 {GetStagedQuote(item, client)}，可用 {remaining}）", "超预算（上台前复核）");
                    if (!alternativesAdded) { alternativesAdded = true; SelectionPlanner.AppendAlternatives(groups, selected, selectedIds, selectedIndex, priority.Value == "优先腾空间"); }
                    continue;
                }
                moving = SplitCandidate(item, take);
            }
            var slot = search.Slot == null ? null : table.TryInventorySlot(moving, moving.unitCount, search.Slot.itemGridShape);
            long stagedQuote = GetStagedQuote(moving, client);
            bool overBudget = stagedQuote > remaining;
            if (slot == null || slot.targetItem != null || slot.numTransfer < moving.unitCount || overBudget)
            {
                if (partial) moving.Destroy();
                if (overBudget)
                {
                    budgetCount++;
                    Note(item, $"超预算（上台后价 {stagedQuote}，可用 {remaining}）", "超预算（上台后复核）");
                }
                else
                {
                    spaceCount++;
                    Note(item, "台面没有能放下的格子（搬上台前复核）");
                }
                if (!alternativesAdded) { alternativesAdded = true; SelectionPlanner.AppendAlternatives(groups, selected, selectedIds, selectedIndex, priority.Value == "优先腾空间"); }
                continue;
            }
            var source = item.parentInventory;
            int originalCount = item.unitCount;
            try
            {
                if (partial) ChangeStackAmount(item, -take);
                slot.TryAcceptOnce(moving.unitCount);
            }
            catch (Exception error)
            {
                string name = moving.GetDisplayName();
                int id = moving.uniqueId;
                // Only recover when the split copy is still detached and the
                // source stack is exactly in the state created by this attempt.
                if (partial && moving.parentInventory == null && !source.childItems.Contains(moving)
                    && !table.childItems.Contains(moving) && item.parentInventory == source)
                {
                    if (item.unitCount == originalCount - take) ChangeStackAmount(item, take);
                    if (item.unitCount == originalCount) moving.Destroy();
                }
                throw new InvalidOperationException($"上货转移异常：物品 {name} #{id}，来源 {source.identifier}，来源仍含物品 {source.childItems.Contains(moving)}，台面含物品 {table.childItems.Contains(moving)}，有父库存 {moving.parentInventory != null}。已停止上货。", error);
            }
            lastMoveFrame = Time.frameCount;
            if (moving.parentInventory != table)
            {
                if (table.childItems.Contains(moving))
                    throw new InvalidOperationException("原版接收后物品父库存与台面列表不一致，已停止上货，请重新读档。");
                if (partial && moving.parentInventory == null) { ChangeStackAmount(item, moving.unitCount); moving.Destroy(); }
                ClearStalePlacementDialog(table, client);
                continue;
            }
            bool budgetExceeded = moving.GetNegociatedValue() > remaining;
            bool tableExceeded = false;
            if (!budgetExceeded)
            {
                long tableLimit = client.GetBudget() + (long)AllowanceAmount;
                tableExceeded = table.childItems.Where(value => GeneralHelper.IsItemOwned(value) && client.IsClientBuyingThisItem(value))
                    .Sum(value => value.GetNegociatedValue()) > tableLimit;
            }
            if (budgetExceeded || tableExceeded || !store.CanSellThisItem(moving, ignoreBudget: true))
            {
                var restore = source.TryFindOneValidInventorySlot(moving);
                if (restore != null && restore.targetItem == null && restore.numTransfer >= moving.unitCount) restore.TryAcceptOnce(moving.unitCount);
                if (moving.parentInventory == table) { SetStatus("商品无法放回原容器，已停止，请检查台面。", true); yield break; }
                if (budgetExceeded || tableExceeded) budgetCount++;
                if (budgetExceeded) Note(item, $"超预算（上台后价 {moving.GetNegociatedValue()}，可用 {remaining}），已回滚", "超预算（上台后回滚）");
                else if (tableExceeded) Note(item, $"台面总额已超预算（台面限制 {client.GetBudget() + (long)AllowanceAmount}），已回滚", "超预算（台面总额）");
                else Note(item, "上台后商店不再收这件，已回滚", "上台后不收");
                ClearStalePlacementDialog(table, client);
                // 顾客临时特征（多样化、零售加价等）会在上台后抬高价值，规划价可能偏低；
                // 回滚这一件后回填其它候选，避免整次上货没有进度。
                if (!alternativesAdded) { alternativesAdded = true; SelectionPlanner.AppendAlternatives(groups, selected, selectedIds, selectedIndex, priority.Value == "优先腾空间"); }
                continue;
            }
            moved++;
            // 原版台面一格只接收 1 件（GameItem.MaxNumAdd：库存与物品都没有堆叠上限函数时返回 1），
            // 所以规划里的一叠要分多次搬运。剩下的件数插回队列，否则一次只搬走 1 件，
            // 台面价值永远追不上预算，用户得连点好几次。
            if (take < choice.Quantity && take > 0)
            {
                int rest = choice.Quantity - take;
                long sharePrice = choice.Price / Math.Max(1, choice.Quantity);
                long restPrice = Math.Max(1, choice.Price - take * sharePrice);
                selected.Insert(selectedIndex + 1, new SelectionPlanner.Option(choice.Item, rest, restPrice, 0));
            }
            SetStatus($"已上货 {moved} 件，继续选货中…");
            NegociationUIManager.Instance.RefreshUI();
            yield return null;
        }
        result.Moved = moved;
        result.Candidates = candidates.Count;
        result.Selected = selected.Count;
        result.Space = spaceCount;
        result.BudgetHits = budgetCount;
        result.Reserve = reserveCount;
        result.Risk = riskCount;
        result.Protected = protectedCount;
        // 台面已占要按“此刻的台面”算：existing 是本轮开工时的快照，搬了几件后就不准了（R-4）。
        long tableValue = table.childItems.Where(value => GeneralHelper.IsItemOwned(value) && client.IsClientBuyingThisItem(value))
            .Sum(value => value.GetNegociatedValue());
        result.TableItems = table.childItems.Count(value => GeneralHelper.IsItemOwned(value) && client.IsClientBuyingThisItem(value));
        result.TableValue = tableValue;
        result.ClientNote = $"顾客预算 {client.GetBudget()}＋允许超 {AllowanceAmount}，台面已占 {tableValue}，本次可用 {client.GetBudget() + (long)AllowanceAmount - tableValue}"
            + $"；多样化 {client.isRequireVariety}、仅收一件 {client.isMultiBuyDisabled}、接受零售加价 {PlayerStore.Instance.IsCurrentClientAcceptMarkup()}({PlayerStore.Instance.retailMarkup}%)";
        // 面板提示只用一行：把计数器和过滤原因合并成「原因 数量」，按数量排序取前 4 个。
        var reasons = new Dictionary<string, int>();
        void AddReason(string label, int count)
        {
            if (count <= 0) return;
            reasons[label] = reasons.TryGetValue(label, out int seen) ? seen + count : count;
        }
        AddReason("放不下", spaceCount);
        AddReason("超预算", budgetCount);
        AddReason("保留库存", reserveCount);
        AddReason("风险规则", riskCount);
        AddReason("受保护", protectedCount);
        if (moved == 0)
            foreach (var pair in skipCounts)
            {
                // 「顾客不收」是常态过滤（这类货顾客本来就不经营），面板上不显示，只留在日志里。
                string label = ShortReason(pair.Key);
                if (label == NotInterestedLabel) continue;
                AddReason(label, pair.Value);
            }
        result.Summary = string.Join(" · ", reasons.OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key, StringComparer.Ordinal)
            .Take(4).Select(pair => pair.Key + " " + pair.Value));
        result.SkipNote = BuildSkipNote(skipCounts, skips);
        if (budgetSkips.Count > 0) result.SkipNote += " 预算/保留样本：" + string.Join("；", budgetSkips);
        result.ZoneSkipped = zoneSkipped;
        if (moved > 0 && !client.isMultiBuyDisabled)
        {
            foreach (var item in previouslyNonEmpty)
            {
                if (item.parentInventory != null && visited.Contains(item.parentInventory) && item.FindAllChildItems().Count == 0
                    && Allowed(item, client)) { result.NewlyEmpty = true; break; }
                yield return null;
            }
        }
        result.Completed = true;
    }

    // 面板提示用的短标签：日志里保留完整原因，面板只留四个字以内。
    private const string NotInterestedLabel = "顾客不收";

    private static string ShortReason(string reason)
    {
        if (reason.Contains("顾客不感兴趣")) return NotInterestedLabel;
        if (reason.StartsWith("顾客不买：", StringComparison.Ordinal)) return reason.Substring("顾客不买：".Length);
        if (reason.Contains("主物品栏里的容器")) return "容器";
        if (reason == "容器内有物品") return "容器有货";
        if (reason.Contains("受保护")) return "受保护";
        if (reason.Contains("超预算")) return "超预算";
        if (reason.Contains("台面")) return "放不下";
        if (reason == "风险规则排除") return "风险规则";
        if (reason == "多样化已收同类") return "多样化";
        if (reason == "嵌套检索未开启") return "嵌套未开";
        if (reason == "父库存不同") return "父库存不同";
        return reason;
    }

    // 诊断：按原因汇总被过滤掉的物品数量，再附前 10 条样本。
    private static string BuildSkipNote(Dictionary<string, int> counts, List<string> samples)
    {
        if (counts.Count == 0) return "";
        var text = new StringBuilder(" 过滤统计：");
        bool first = true;
        foreach (var pair in counts.OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (!first) text.Append('；');
            first = false;
            text.Append(pair.Key).Append(' ').Append(pair.Value);
        }
        if (samples.Count > 0) text.Append("。样本：").Append(string.Join("；", samples));
        return text.ToString();
    }

    // 整叠报价可能超过剩余预算，但其中一部分买得起（顾客预算 88、一叠 6 支报价 204
    // 这种情况）。这里按件均单价估算可拆出的件数，而不是先造副本再复核——副本不含
    // 特征与购买价标签，复核会一直失败，导致只能整叠丢弃、每次只上得了一件。
    // 真正的超预算仍由上台前的 GetStagedQuote 复核拦截。
    private (int Quantity, long Price)? CheckedSplitQuote(GameItem item, StoreClient client, long budget, int maxQuantity = int.MaxValue)
    {
        if (item.unitCount <= 1 || item.contentWindow != null || item.examineWindow != null) return null;
        long total = GetStagedQuote(item, client);
        if (total <= 0) return null;
        long unit = (total + item.unitCount - 1) / item.unitCount;
        int quantity = (int)Math.Min(Math.Min(maxQuantity, item.unitCount - 1L), budget / unit);
        if (quantity <= 0) return null;
        long quote = unit * quantity;
        return quote > 0 && quote <= budget ? (quantity, quote) : null;
    }

    private static GameItem SplitCandidate(GameItem item, int quantity)
    {
        // Limited to items with no feature/window/cost metadata by CheckedSplitQuote.
        // The native tag clone preserves ownership and risk tags instead of reinitialising them.
        var copy = DirectoryMaster.Item(item.identifier);
        copy.state = item.state.Clone(); copy.modifiedState = item.modifiedState.Clone();
        copy.unitValue = item.unitValue; copy.unitBaseValue = item.unitBaseValue;
        copy.lateUnitValue = item.lateUnitValue; copy.backupUnitValue = item.backupUnitValue;
        copy.name = item.name; copy.customText = item.customText;
        copy.shape = item.shape.Clone(); copy.modifiedShape = item.modifiedShape.Clone();
        copy.unitCount = quantity;
        copy.onChangeAmountItemFunc?.Invoke(copy);
        return copy;
    }

    private static void ChangeStackAmount(GameItem item, int delta)
    {
        item.unitCount += delta;
        item.Validate();
        item.onChangeAmountItemFunc?.Invoke(item);
        if (item.parentInventory != null)
        {
            var source = item.parentInventory;
            var slot = source.GetIncompleteItemInventorySlot(item);
            item.onSlotChangeAmountItemFunc?.Invoke(item, source, slot);
            source.onSlotChangeAmountItemFunc?.Invoke(item, source, slot);
        }
        OverlayHandler.current.UpdateInventoryStateUI();
    }
}
