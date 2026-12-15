using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace UndergroundExchangeAssistant;

// Plans one night's exchange for a single barter row and moves the missing
// material into the trashcan when the player confirms.
internal sealed class ExchangeTransfer : IDisposable
{
    internal string Reason { get; private set; } = "";
    // One entry per unit to move; a stack appears once per split-off unit.
    internal IReadOnlyList<GameItem> Materials { get; private set; } = Array.Empty<GameItem>();
    // One slot per unit, in the same order as Materials.
    internal IReadOnlyList<SlotMarker> Placements { get; private set; } = Array.Empty<SlotMarker>();
    // How many items inside a smuggler bay would be lost to this exchange.
    internal int LostBayContents { get; private set; }
    internal int Available { get; private set; }
    internal int Required { get; private set; }

    private readonly string offerId = "";
    private readonly List<Move> moves = new();

    private sealed class Move
    {
        internal GameItem Material = null!;
        internal GameItem Placed = null!;
        internal GameInventory Source = null!;
        internal GridShape SourceShape = null!;
        internal int SourceCount;
        internal int Amount;
    }

    internal ExchangeTransfer(string id) : this(id, BuildContext()) { }

    internal ExchangeTransfer(string id, ExchangeContext context)
    {
        offerId = id;
        var entry = EmporiumEntry.Instance;
        if (entry == null || entry.trashcan == null || entry.trashcanInvElement == null)
        {
            Reason = "垃圾桶尚未就绪";
            return;
        }
        var manager = PlayerStore.Instance?.exchangeManager;
        if (manager == null)
        {
            Reason = "交易尚未就绪";
            return;
        }
        if (!manager.isExchangeUnlocked)
        {
            Reason = "地下交易尚未解锁";
            return;
        }
        if (StoreReputation.IsPerkUnlocked("BM_DISTRUSTED"))
        {
            Reason = "地下交易当前不可用";
            return;
        }
        var janitor = StoreService.GetJanitorialService();
        if (janitor == null || !janitor.isUsing)
        {
            Reason = "请先启用清洁服务";
            return;
        }
        if (ItemMouseDragHandler.current != null && ItemMouseDragHandler.current.IsDraggingItem)
        {
            Reason = "请先放下手中物品";
            return;
        }
        var target = context.Offers.FirstOrDefault(offer => offer.Id == id);
        if (target == null)
        {
            Reason = "交易已刷新";
            return;
        }
        var atTarget = ExchangeSimulation.Run(context.Offers, context.Trash, target.Id);
        Available = atTarget.Matched.Count;
        Required = target.Conditions.Length;
        var plan = MaterialPlan.Create(context.Offers, target, context.Trash, context.Candidates);
        Materials = plan.Materials;
        Placements = plan.Placements;
        LostBayContents = plan.LostBayContents;
        Reason = plan.Status switch
        {
            PlanStatus.Ready => "",
            PlanStatus.AlreadyPrepared => "垃圾桶已备齐",
            PlanStatus.MissingMaterials => "库存材料不足",
            PlanStatus.NoSpace => "垃圾桶空间不足",
            _ => "材料与其他交易冲突",
        };
    }

    // The exchange window asks for every row's state on each refresh. Walking
    // the player's inventories once and reusing the offers/trash/candidates
    // keeps that refresh linear instead of ten full scans per second.
    internal sealed class ExchangeContext
    {
        internal List<GameMaterials.Offer> Offers = null!;
        internal List<GameMaterials.TrashEntry> Trash = null!;
        internal List<GameItem> Candidates = null!;
    }

    private static ExchangeContext BuildContext() => CreateContext();

    internal static ExchangeContext CreateContext()
    {
        var manager = PlayerStore.Instance?.exchangeManager;
        var entry = EmporiumEntry.Instance;
        return new ExchangeContext
        {
            Offers = manager == null ? new List<GameMaterials.Offer>() : GameMaterials.ActiveOffers(manager),
            Trash = entry?.trashcan == null
                ? new List<GameMaterials.TrashEntry>()
                : GameMaterials.TrashEntries(entry.trashcan),
            Candidates = entry == null ? new List<GameItem>() : GameMaterials.Candidates(entry),
        };
    }

    // Moves the planned units with the same call the game itself uses to put
    // items into the trashcan (`GraphUtils.TryAcceptAllOrDestroy` ->
    // `TryAcceptAll` -> `SlotMarker.TryAcceptOnce`), without the destroy half.
    // If anything fails, every unit that already made it in is handed back.
    internal void Commit()
    {
        if (Reason.Length != 0) throw new InvalidOperationException(Reason);
        var entry = EmporiumEntry.Instance;
        if (entry?.trashcan == null) throw new InvalidOperationException("垃圾桶尚未就绪");
        var trashcan = entry.trashcan;
        var manager = PlayerStore.Instance?.exchangeManager;
        if (manager == null) throw new InvalidOperationException("交易尚未就绪");
        var grid = GameMaterials.TrashGrid();
        if (grid == null) throw new InvalidOperationException("垃圾桶尚未就绪");

        // Replan against the live inventory and trashcan immediately before
        // moving anything. A stale row must never use an old source or slot.
        var context = CreateContext();
        var targetOffer = context.Offers.FirstOrDefault(offer => offer.Id == offerId);
        if (targetOffer == null) throw new InvalidOperationException("交易已刷新");
        var plan = MaterialPlan.Create(context.Offers, targetOffer, context.Trash, context.Candidates);
        if (plan.Status != PlanStatus.Ready)
            throw new InvalidOperationException(plan.Status switch
            {
                PlanStatus.AlreadyPrepared => "垃圾桶已备齐",
                PlanStatus.MissingMaterials => "库存材料不足",
                PlanStatus.NoSpace => "垃圾桶空间不足",
                _ => "材料与其他交易冲突",
            });

        Materials = plan.Materials;
        Placements = plan.Placements;
        LostBayContents = plan.LostBayContents;
        var liveAtTarget = ExchangeSimulation.Run(context.Offers, context.Trash, targetOffer.Id);
        Available = liveAtTarget.Matched.Count;
        Required = targetOffer.Conditions.Length;
        if (Materials.Count != Placements.Count) throw new InvalidOperationException("投放计划已失效");

        var beforeSettlement = ExchangeSimulation.Run(context.Offers, context.Trash);
        var currentTrash = new HashSet<GameItem>(GameMaterials.TrashEntries(trashcan).Select(item => item.Item));
        ReportTrashGridOnce(entry, trashcan, currentTrash.Count);
        try
        {
            var markers = new List<SlotMarker>(Materials.Count);
            for (int i = 0; i < Materials.Count; i++)
            {
                var material = Materials[i];
                var source = material.parentInventory;
                var planned = Placements[i];
                if (source == null || planned.itemGridShape == null)
                    throw new InvalidOperationException("材料已不在库存中");
                var marker = grid.TryInventorySlot(material, 1, planned.itemGridShape);
                if (marker.targetItem != null || marker.numTransfer != 1)
                    throw new InvalidOperationException("垃圾桶空间已变化，请重新计算");
                markers.Add(marker);
            }

            for (int i = 0; i < Materials.Count; i++)
            {
                var material = Materials[i];
                var source = material.parentInventory;
                var sourceMarker = source.GetItemInventorySlot(material);
                var move = new Move
                {
                    Material = material,
                    Placed = material,
                    Source = source,
                    SourceShape = new GridShapeBuilder(sourceMarker.itemGridShape).Build(),
                    SourceCount = material.unitCount,
                    Amount = 1,
                };
                moves.Add(move);
                var marker = markers[i];
                int accepted;
                try
                {
                    accepted = marker.TryAcceptOnce(1);
                }
                catch
                {
                    move.Placed = marker.item;
                    throw;
                }
                move.Placed = marker.item;
                if (accepted != 1 || !ReferenceEquals(move.Placed.parentInventory, grid))
                    throw new InvalidOperationException("材料未能放入预留位置");
            }

            var afterEntries = GameMaterials.TrashEntries(trashcan);
            var afterSettlement = ExchangeSimulation.Run(context.Offers, afterEntries);
            bool retained = beforeSettlement.Accepted.Keys.All(id => afterSettlement.Accepted.ContainsKey(id));
            var consumedItems = new HashSet<GameItem>(afterSettlement.Accepted.Values
                .SelectMany(matched => matched).Select(item => item.Item));
            bool additionsConsumed = moves.All(move => consumedItems.Contains(move.Placed));
            if (!afterSettlement.Accepted.ContainsKey(offerId) || !retained || !additionsConsumed)
            {
                Debug.LogWarning($"[UndergroundExchange] 投放后校验失败 id={offerId} " +
                    $"retained={retained} additionsConsumed={additionsConsumed} " +
                    $"moves=[{string.Join(",", moves.Select(move => Describe(move.Placed)))}] " +
                    $"trash=[{string.Join(",", afterEntries.Select(item => Describe(item.Item)))}]");
                throw new InvalidOperationException("投放后交易匹配发生变化");
            }
        }
        catch (Exception error)
        {
            if (!ReturnMoves(trashcan, out string rollbackError))
                throw new InvalidOperationException("投放失败且无法确认全部材料已归还，请检查材料桶和来源库存。" + rollbackError, error);
            throw;
        }
        moves.Clear();
    }

    // Diagnostic: on loaded saves EmporiumEntry.trashcanInvElement and the grid
    // under the trashcan item's window can be different instances. Commit now
    // uses the window grid, so log the discrepancy once instead of guessing.
    private static bool reportedTrashGrid;

    private static void ReportTrashGridOnce(EmporiumEntry entry, GameItem trashcan, int scanned)
    {
        if (reportedTrashGrid) return;
        reportedTrashGrid = true;
        try
        {
            var windowGrid = trashcan.contentWindow?.child as GameGridInventory;
            bool mismatch = windowGrid != null && !ReferenceEquals(windowGrid, entry.trashcanInvElement);
            if (!mismatch) return;
            Debug.LogWarning("[UndergroundExchange] 垃圾桶网格不一致：以 item.contentWindow.child 为准 " +
                $"invCount={entry.trashcanInvElement?.childItems?.Count ?? -1} " +
                $"windowCount={windowGrid?.childItems?.Count ?? -1} scan={scanned}");
        }
        catch (Exception exception)
        {
            Debug.LogWarning("[UndergroundExchange] 垃圾桶网格核对失败：" + exception.Message);
        }
    }

    private static string Describe(GameItem? item)
    {
        if (item == null) return "null";
        string parent = item.parentInventory?.GetType().Name ?? "none";
        return item.identifier + "@" + parent;
    }

    private bool ReturnMoves(GameItem trashcan, out string error)
    {
        error = "";
        for (int i = moves.Count - 1; i >= 0; i--)
        {
            var move = moves[i];
            try
            {
                var placed = move.Placed;
                if (placed == null)
                {
                    error += "；有一项材料的接收状态无法确认";
                    continue;
                }

                if (!ReferenceEquals(placed.parentInventory, null))
                {
                    var trashEntries = GameMaterials.TrashEntries(trashcan);
                    bool stillInTrash = trashEntries.Any(entry => ReferenceEquals(entry.Item, placed));
                    if (!stillInTrash)
                    {
                        // The original reference can remain in its source after
                        // a failed split callback. It is safe to treat as unmoved
                        // only when its count also matches the pre-move snapshot.
                        if (ReferenceEquals(placed.parentInventory, move.Source)
                            && ReferenceEquals(placed, move.Material)
                            && placed.unitCount == move.SourceCount) continue;
                        error += "；材料已移动到未知库存或来源数量已变化：" + placed.identifier;
                        continue;
                    }
                    try { placed.parentInventory.Expel(placed); }
                    catch (Exception exception)
                    {
                        Debug.LogWarning("[UndergroundExchange] 回滚取回材料时出错：" + exception);
                    }
                    if (placed.parentInventory != null)
                    {
                        error += "；无法从垃圾桶取回：" + placed.identifier;
                        continue;
                    }
                }

                if (!ReferenceEquals(move.Material, placed)
                    && ReferenceEquals(move.Material.parentInventory, move.Source))
                {
                    SlotMarker.StackItemUnchecked(placed, move.Material, move.Amount);
                    if (placed.parentInventory == null && move.Material.unitCount == move.SourceCount)
                        continue;
                    error += "；无法合并回原物品：" + move.Material.identifier;
                    continue;
                }

                var restore = move.Source.TryInventorySlot(placed, move.Amount, move.SourceShape);
                if (restore.targetItem == null && restore.numTransfer >= move.Amount
                    && restore.TryAcceptOnce(move.Amount) == move.Amount
                    && ReferenceEquals(placed.parentInventory, move.Source))
                    continue;

                if (ReturnToPlayer(placed)) continue;
                error += "；无法放回来源库存：" + placed.identifier;
            }
            catch (Exception exception)
            {
                error += "；归还异常：" + exception.Message;
            }
        }
        moves.Clear();
        return error.Length == 0;
    }

    private static bool ReturnToPlayer(GameItem item)
    {
        var entry = EmporiumEntry.Instance;
        if (entry == null) return false;
        var nodes = new GraphNodeStorage?[]
        {
            entry.invElement, entry.backInvinvElement, entry.frontInvinvElement,
            entry.bazarLeftinvElement, entry.showcaseElement,
        };
        foreach (var node in nodes)
        {
            if (node == null) continue;
            int amount = item.unitCount;
            if (GraphUtils.CanAccept(node, item) && GraphUtils.TryAcceptAll(node, item, amount) == 0
                && item.parentInventory != null && item.unitCount == amount) return true;
        }
        return false;
    }

    public void Dispose() => moves.Clear();
}
