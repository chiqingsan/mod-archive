using System;
using System.Collections.Generic;
using System.Linq;
using UndergroundExchangeAssistant;

internal static class TransferTests
{
    internal static void Run(Action<bool, string> check)
    {
        Console.WriteLine("ExchangeTransfer");
        PreparedStack(check);
        PartialTopUp(check);
        RollbackOnReceivingFailure(check);
        RollbackOfSeparateItems(check);
        NoSpace(check);
        DurabilityOrder(check);
        MachineModules(check);
        BayConfirmation(check);
        Unavailable(check);
        MissingMaterials(check);
        AllInventories(check);
        InstalledFilterShielded(check);
        LockedSupplyCrate(check);
        EmptySeedPacket(check);
        SharedDreamDust(check);
        AuditRegressions(check);
    }

    // 需要钥匙卡解锁的补给箱（工程箱、医疗箱、治安箱、服务箱、证据箱、弹药箱）
    // 里是玩家还没打开的战利品，绝对不能当作交换材料。
    private static void LockedSupplyCrate(Action<bool, string> check)
    {
        static GameItem Crate(string id, out GameItem inner)
        {
            var box = World.AddItem(id);
            box.EnableTag(LockHelper.LOCKED_CONTAINER_TAG);
            var grid = new GameGridInventory { owner = box };
            box.contentWindow = new PixelWindow { child = grid };
            box.contents = grid;
            inner = new GameItem { identifier = "system_module_ruined" };
            grid.UncheckedAccept(inner);
            return box;
        }

        World.Reset();
        var locked = Crate("eng_box", out var hidden);
        locked.modifiedState.dict["LOCK_STATUS"] = new TagState { Bool = true };
        locked.contentWindow!.isLocked = true;
        var loose = World.AddItem("system_module_ruined");
        var candidates = GameMaterials.Candidates(EmporiumEntry.Instance);
        check(candidates.Contains(loose), "loose material stays selectable next to a locked crate");
        check(!candidates.Contains(hidden), "locked crate contents are never taken");

        // 老存档可能没有 LOCK_STATUS：靠内容窗口的锁定状态兜底。
        World.Reset();
        var legacy = Crate("med_box", out var legacyHidden);
        legacy.contentWindow!.isLocked = true;
        check(!GameMaterials.Candidates(EmporiumEntry.Instance).Contains(legacyHidden),
            "legacy crate without LOCK_STATUS is still shielded by its locked window");
        // 扫描只读：补一个默认 false 的 LOCK_STATUS 会让读档把还锁着的箱子当成已解锁。
        check(!legacy.modifiedState.dict.ContainsKey(LockHelper.LOCK_STATUS),
            "scanning never writes a default LOCK_STATUS onto a locked crate");

        // 箱内物品带 ITEM_BEHIND_LOCK_TAG 时同样按锁着处理。
        World.Reset();
        _ = Crate("service_box", out var tagged);
        tagged.EnableTag(LockHelper.ITEM_BEHIND_LOCK_TAG);
        check(!GameMaterials.Candidates(EmporiumEntry.Instance).Contains(tagged),
            "crate contents behind the lock tag are skipped");

        // 用钥匙卡打开后，箱内物品是玩家自己的东西，照常可以取材。
        World.Reset();
        var opened = Crate("sec_box", out var visible);
        opened.modifiedState.dict["LOCK_STATUS"] = new TagState { Bool = false };
        opened.contentWindow!.isLocked = false;
        check(GameMaterials.Candidates(EmporiumEntry.Instance).Contains(visible),
            "a crate opened with a keycard keeps its contents selectable");
    }

    private static void EmptySeedPacket(Action<bool, string> check)
    {
        World.Reset();
        var empty = World.AddItem("nutrifruit_seed_packet");
        check(!GameMaterials.Candidates(EmporiumEntry.Instance).Contains(empty),
            "an empty seed packet is not offered as exchange material");

        World.Reset();
        var packet = World.AddItem("nutrifruit_seed_packet");
        packet.contents = new GameInventory { owner = packet };
        var seed = new GameItem { identifier = "nutrifruit_seed" };
        packet.contents.UncheckedAccept(seed);
        check(GameMaterials.Candidates(EmporiumEntry.Instance).Contains(seed),
            "actual seeds inside a packet remain selectable");
    }

    // 常驻 2 梦尘与促销 4 梦尘共享材料：一次点击要让两笔同时成立。
    private static void SharedDreamDust(Action<bool, string> check)
    {
        static void Setup(int stock, int inTrash)
        {
            World.Reset();
            World.Register(World.Barter("dream_dust_barter", 2, "dream_dust", "dream_dust"));
            World.RegisterPromotional(World.Barter("improved_dream_dust_barter", 4,
                "dream_dust", "dream_dust", "dream_dust", "dream_dust"));
            for (int i = 0; i < inTrash; i++) World.TrashItem("dream_dust");
            for (int i = 0; i < stock; i++) World.AddItem("dream_dust");
        }

        static List<GameMaterials.TrashEntry> WithPlan(MaterialPlan plan)
            => World.Trash().Concat(plan.Materials.SelectMany(GameMaterials.EntriesFor)).ToList();

        // 先备好常驻那笔，再点促销：一次补到 6 份，两笔都成交。
        Setup(6, 2);
        var plan = World.Plan("improved_dream_dust_barter");
        check(plan.Status == PlanStatus.Ready, "promo barter over a prepared resident one is ready");
        check(plan.Materials.Count == 4, "one click covers both dream dust bars");
        var settlement = ExchangeSimulation.Run(World.Offers(), WithPlan(plan));
        check(settlement.Accepted.ContainsKey("dream_dust_barter")
              && settlement.Accepted.ContainsKey("improved_dream_dust_barter"),
            "resident and promo dream dust bars both settle");

        // 桶里已有促销的 4 份，点常驻只补 2 份。
        Setup(6, 4);
        var topUp = World.Plan("dream_dust_barter");
        check(topUp.Status == PlanStatus.Ready && topUp.Materials.Count == 2,
            "resident barter tops up only the missing two");

        // 桶里备好常驻那笔后只剩 3 份库存：促销要补 4 份，缺料。
        Setup(3, 2);
        var shortfall = World.Plan("improved_dream_dust_barter");
        check(shortfall.Status == PlanStatus.MissingMaterials,
            "three spare dust cannot cover the promo bar (got " + shortfall.Status + ")");

        // 不相干的已备齐交易不受影响。
        Setup(6, 0);
        World.Register(World.Barter("filter", 1, "water_filter", "water_filter", "water_filter"));
        for (int i = 0; i < 3; i++) World.TrashItem("water_filter");
        var mixed = World.Plan("improved_dream_dust_barter");
        check(mixed.Status == PlanStatus.Ready && mixed.Materials.Count == 4,
            "an unrelated prepared barter adds no material");
        var mixedSettlement = ExchangeSimulation.Run(World.Offers(), WithPlan(mixed));
        check(mixedSettlement.Accepted.ContainsKey("filter"), "the unrelated barter still settles");

        // 先活动后常驻：计划出的 2 份必须真的能投进去（1.1.19 在 Commit 里抛"垃圾桶已备齐"）。
        Setup(6, 4);
        using (var transfer = new ExchangeTransfer("dream_dust_barter"))
        {
            check(transfer.Reason == "", "resident barter is ready over a prepared promo");
            transfer.Commit();
        }
        check(EmporiumEntry.Instance.trashcanInvElement.items.Count == 6, "trash ends up with six dust");
        var settled = ExchangeSimulation.Run(World.Offers(), World.Trash());
        check(settled.Accepted.ContainsKey("dream_dust_barter")
              && settled.Accepted.ContainsKey("improved_dream_dust_barter"),
            "both bars settle after the top-up commit");

        // 先常驻后活动：反向顺序仍是一次投 4 份。
        Setup(6, 2);
        using (var reverse = new ExchangeTransfer("improved_dream_dust_barter"))
        {
            check(reverse.Reason == "", "promo barter is ready over a prepared resident one");
            reverse.Commit();
        }
        check(EmporiumEntry.Instance.trashcanInvElement.items.Count == 6, "reverse order also reaches six dust");
    }

    private static void AuditRegressions(Action<bool, string> check)
    {
        World.Reset();
        var plain = World.AddItem("plain");
        plain.modifiedState.dict.Clear();
        var loading = World.AddItem("loading_item");
        loading.modifiedState = null!;
        var candidates = GameMaterials.Candidates(EmporiumEntry.Instance);
        check(candidates.Contains(plain) && !candidates.Contains(loading), "partially deserialized items are excluded");
        check(plain.modifiedState.dict.Count == 0, "inventory scanning does not initialise durability tags on ordinary items");

        World.Reset();
        World.Register(World.Barter("bay", 10, "smuggler_bay", "injector"));
        var bay = World.AddItem("smuggler_bay");
        bay.contents = new GameInventory { owner = bay };
        var valuable = new GameItem { identifier = "valuable" };
        bay.contents.UncheckedAccept(valuable);
        World.AddItem("injector");
        EmporiumEntry.Instance.trashcanInvElement.FailAt = 2;
        bool threw = false;
        try { using var transfer = new ExchangeTransfer("bay"); transfer.Commit(); }
        catch (InvalidOperationException) { threw = true; }
        check(threw, "receiving failure after bay transfer is reported");
        check(bay.parentInventory == EmporiumEntry.Instance.invElement && valuable.parentInventory == bay.contents,
            "rollback returns the bay intact without extracting its contents");
        check(EmporiumEntry.Instance.trashcanInvElement.items.Count == 0, "failed bay transfer leaves no material in trash");

        World.Reset();
        World.Register(World.Barter("filter", 1, "water_filter"));
        World.AddItem("water_filter");
        using (var transfer = new ExchangeTransfer("filter"))
        {
            check(transfer.Reason == "", "a free trash slot plans a ready transfer");
            // Fill the trash after planning: commit must go through the live
            // native placement path and refuse instead of silently picking
            // another slot that no longer exists.
            EmporiumEntry.Instance.trashcanInvElement.inventoryShape = new GridShape { width = 1, height = 1 };
            var blocker = new GameItem { identifier = "blocker", modifiedShape = new GridShape { width = 1, height = 1 } };
            EmporiumEntry.Instance.trashcanInvElement.UncheckedAccept(blocker);
            threw = false;
            try { transfer.Commit(); } catch (InvalidOperationException) { threw = true; }
            check(threw, "commit refuses when the trash has no room left");
            check(EmporiumEntry.Instance.invElement.items.Single().identifier == "water_filter",
                "refused commit leaves the source material in the inventory");
            check(EmporiumEntry.Instance.trashcanInvElement.items.Count == 1,
                "refused commit leaves only the blocker in the trash");
        }
    }

    private static void InstalledFilterShielded(Action<bool, string> check)
    {
        World.Reset();
        World.Register(World.Barter("filter", 1, "water_filter", "water_filter", "water_filter"));
        var entry = EmporiumEntry.Instance;
        var pitcher = new GameItem { identifier = "water_pitcher" };
        pitcher.EnableTag("FILTER_CONTAINER_TAG");
        pitcher.contents = new GameInventory { owner = pitcher };
        entry.invElement.UncheckedAccept(pitcher);
        var installed = new GameItem { identifier = "water_filter" };
        installed.EnableTag("WATER_FILTER");
        pitcher.contents.UncheckedAccept(installed);
        check(!GameMaterials.Candidates(entry).Any(item => ReferenceEquals(item, installed)),
            "an installed filter inside a water container is shielded");
        using var transfer = new ExchangeTransfer("filter");
        check(transfer.Reason.StartsWith("库存材料不足"),
            "the installed filter is not offered as barter material");
    }

    private static void AllInventories(Action<bool, string> check)
    {
        World.Reset();
        World.Register(World.Barter("filter", 1, "water_filter", "water_filter", "water_filter"));
        var entry = EmporiumEntry.Instance;
        var front = new GameItem { identifier = "water_filter" };
        entry.frontInvinvElement.UncheckedAccept(front);
        var display = new GameItem { identifier = "water_filter" };
        entry.showcaseElement.UncheckedAccept(display);
        var back = new GameItem { identifier = "water_filter" };
        entry.backInvinvElement.UncheckedAccept(back);
        check(!GameMaterials.Candidates(entry).Any(item => ReferenceEquals(item, display)),
            "items on display in the showcase are shielded");
        var box = new GameItem { identifier = "box" };
        box.contents = new GameInventory { owner = box };
        entry.hiddenElement.UncheckedAccept(box);
        var nested = new GameItem { identifier = "water_filter" };
        box.contents.UncheckedAccept(nested);
        using (var transfer = new ExchangeTransfer("filter"))
        {
            check(transfer.Reason == "", "materials across front, back and nested hidden storage are found");
            transfer.Commit();
        }
        check(entry.trashcanInvElement.items.Count == 3, "cross-inventory transfer moves exactly one set");

        World.Reset(); entry = EmporiumEntry.Instance;
        var customer = new GameItem { identifier = "customer_box", owned = false };
        customer.contents = new GameInventory { owner = customer };
        customer.contents.UncheckedAccept(new GameItem { identifier = "water_filter", owned = true });
        entry.backInvinvElement.UncheckedAccept(customer);
        var trash = World.TrashItem("water_filter");
        check(GameMaterials.Candidates(entry).Count == 0, "customer container contents and trash are excluded");
        var material = new GameItem { identifier = "water_filter" };
        entry.docInvElement.UncheckedAccept(material);
        entry.frontInvinvElement = entry.docInvElement;
        check(GameMaterials.Candidates(entry).Count(item => ReferenceEquals(item, material)) == 1, "shared roots do not duplicate materials");

        World.Reset(); entry = EmporiumEntry.Instance;
        var ownedBox = new GameItem { identifier = "owned_box" };
        ownedBox.contents = new GameInventory { owner = ownedBox };
        entry.hiddenElement.UncheckedAccept(ownedBox);
        var stashed = new GameItem { identifier = "water_filter", owned = false };
        ownedBox.contents.UncheckedAccept(stashed);
        check(GameMaterials.Candidates(entry).Any(item => ReferenceEquals(item, stashed)),
            "materials inside a player container are found without their own owned tag");

        World.Reset(); entry = EmporiumEntry.Instance;
        var bay = new GameItem { identifier = "smuggler_bay_mod" };
        bay.contentWindow = new PixelWindow { style = WindowStyle.Machinery };
        bay.contents = new GameInventory { owner = bay };
        entry.invElement.UncheckedAccept(bay);
        var hidden = new GameItem { identifier = "water_filter" };
        bay.contents.UncheckedAccept(hidden);
        check(GameMaterials.Candidates(entry).Any(item => ReferenceEquals(item, hidden)),
            "item containers use the machinery window style but are still scanned");

        check(GameMaterials.IsExchangeVisible(PlayerStore.Instance), "unlocked save shows paper");
        PlayerStore.Instance.exchangeManager.isExchangeUnlocked = false;
        check(!GameMaterials.IsExchangeVisible(PlayerStore.Instance), "locked save hides paper");
        check(!GameMaterials.IsExchangeVisible(null), "no active save hides paper");
    }

    private static void PreparedStack(Action<bool, string> check)
    {
        World.Reset();
        World.Register(World.Barter("filter", 1, "water_filter", "water_filter", "water_filter"));
        var stack = World.AddItem("water_filter", 6);
        using (var transfer = new ExchangeTransfer("filter"))
        {
            check(transfer.Reason == "", "stack transfer is ready");
            check(transfer.Materials.Count == 3, "stack transfer takes three units");
            transfer.Commit();
        }
        check(EmporiumEntry.Instance.trashcanInvElement.probes == 0, "commit uses the reserved slots without searching again");
        check(stack.unitCount == 3, "stack keeps its remaining units");
        var trash = EmporiumEntry.Instance.trashcanInvElement.items;
        check(trash.Count == 3 && trash.All(item => item.unitCount == 1), "trash holds three single filters");
        using var again = new ExchangeTransfer("filter");
        check(again.Reason == "垃圾桶已备齐", "second attempt is blocked");
    }

    private static void PartialTopUp(Action<bool, string> check)
    {
        World.Reset();
        World.Register(World.Barter("filter", 1, "water_filter", "water_filter", "water_filter"));
        World.TrashItem("water_filter");
        World.AddItem("water_filter");
        World.AddItem("water_filter");
        var plan = World.Plan("filter");
        check(plan.Status == PlanStatus.Ready, "partial trash is topped up");
        check(plan.Materials.Count == 2, "only the missing units are planned");
    }

    private static void RollbackOnReceivingFailure(Action<bool, string> check)
    {
        World.Reset();
        World.Register(World.Barter("filter", 1, "water_filter", "water_filter", "water_filter"));
        var stack = World.AddItem("water_filter", 6);
        EmporiumEntry.Instance.trashcanInvElement.FailAt = 2;
        bool threw = false;
        try
        {
            using var transfer = new ExchangeTransfer("filter");
            transfer.Commit();
        }
        catch (InvalidOperationException)
        {
            threw = true;
        }
        check(threw, "commit failure is reported");
        var inventory = EmporiumEntry.Instance.invElement.items;
        check(inventory.Sum(item => item.unitCount) == 6, "failed commit conserves every material unit");
        check(ReferenceEquals(inventory.Single(), stack) && stack.unitCount == 6, "partial-stack rollback restores the original stack exactly");
        check(inventory.All(item => ReferenceEquals(item.parentInventory, EmporiumEntry.Instance.invElement)),
            "conserved units sit back in the inventory");
        check(EmporiumEntry.Instance.trashcanInvElement.items.Count == 0, "failed commit leaves the trash empty");
    }

    private static void RollbackOfSeparateItems(Action<bool, string> check)
    {
        World.Reset();
        World.Register(World.Barter("filter", 1, "water_filter", "water_filter", "water_filter"));
        var items = new List<GameItem>
        {
            World.AddItem("water_filter"),
            World.AddItem("water_filter"),
            World.AddItem("water_filter"),
        };
        EmporiumEntry.Instance.trashcanInvElement.FailAt = 2;
        bool threw = false;
        try
        {
            using var transfer = new ExchangeTransfer("filter");
            transfer.Commit();
        }
        catch (InvalidOperationException)
        {
            threw = true;
        }
        check(threw, "separate item commit failure is reported");
        check(EmporiumEntry.Instance.invElement.items.Count == 3, "all separate items are back in the inventory");
        check(items.All(item => ReferenceEquals(item.parentInventory, EmporiumEntry.Instance.invElement)),
            "restored items sit in the inventory again");
        check(EmporiumEntry.Instance.trashcanInvElement.items.Count == 0, "trash is empty after rollback");
    }

    private static void NoSpace(Action<bool, string> check)
    {
        World.Reset();
        World.Register(World.Barter("filter", 1, "water_filter", "water_filter", "water_filter"));
        World.AddItem("water_filter", 6);
        EmporiumEntry.Instance.trashcanInvElement.inventoryShape = new GridShape { width = 1, height = 1 };
        using var transfer = new ExchangeTransfer("filter");
        check(transfer.Reason == "垃圾桶空间不足", "full trashcan is reported");
    }

    private static void DurabilityOrder(Action<bool, string> check)
    {
        World.Reset();
        World.Register(World.Barter("filter", 1, "water_filter", "water_filter", "water_filter"));
        World.AddItem("water_filter", 1, 100);
        World.AddItem("water_filter", 1, 0);
        World.AddItem("water_filter", 1, 20);
        World.AddItem("water_filter", 1, 30);
        var plan = World.Plan("filter");
        check(plan.Status == PlanStatus.Ready, "four filters cover the barter");
        check(plan.Materials[0].durability == 0, "drained filter is taken first");
        check(plan.Materials.All(item => item.durability != 100), "healthy filter is kept");
    }

    private static void MachineModules(Action<bool, string> check)
    {
        World.Reset();
        World.Register(World.Barter("module", 1, "system_module_ruined", "system_module_ruined"));
        var machine = World.AddItem("machine");
        machine.machine = true;
        machine.contents = new GameInventory { owner = machine };
        machine.contents.UncheckedAccept(new GameItem { identifier = "system_module_ruined" });
        machine.contents.UncheckedAccept(new GameItem { identifier = "system_module_ruined" });
        using var transfer = new ExchangeTransfer("module");
        check(transfer.Reason == "库存材料不足", "modules inside machines are not taken");
    }

    private static void BayConfirmation(Action<bool, string> check)
    {
        World.Reset();
        World.Register(World.Barter("bay", 10, "smuggler_bay"));
        var bay = World.AddItem("smuggler_bay");
        bay.contents = new GameInventory { owner = bay };
        bay.contents.UncheckedAccept(new GameItem { identifier = "valuable" });
        using var transfer = new ExchangeTransfer("bay");
        check(transfer.Reason == "", "bay trade is ready");
        check(transfer.LostBayContents == 1, "bay contents loss is counted");
        transfer.Commit();
        check(EmporiumEntry.Instance.trashcanInvElement.items.Any(item => ReferenceEquals(item, bay)),
            "bay moved into the trash");
        check(bay.contents.items.Count == 1, "bay contents are untouched before the night exchange");
    }

    private static void Unavailable(Action<bool, string> check)
    {
        World.Reset();
        World.Register(World.Barter("filter", 1, "water_filter", "water_filter", "water_filter"));
        World.AddItem("water_filter", 3);
        PlayerStore.Instance.exchangeManager.isExchangeUnlocked = false;
        using (var transfer = new ExchangeTransfer("filter"))
            check(transfer.Reason == "地下交易尚未解锁", "locked exchange is reported");

        World.Reset();
        World.Register(World.Barter("filter", 1, "water_filter", "water_filter", "water_filter"));
        World.AddItem("water_filter", 3);
        StoreService.Service.isUsing = false;
        using (var transfer = new ExchangeTransfer("filter"))
            check(transfer.Reason == "请先启用清洁服务", "inactive janitor is reported");

        World.Reset();
        World.Register(World.Barter("filter", 1, "water_filter", "water_filter", "water_filter"));
        World.AddItem("water_filter", 3);
        StoreReputation.Blocked = true;
        using (var transfer = new ExchangeTransfer("filter"))
            check(transfer.Reason == "地下交易当前不可用", "blocked reputation is reported");
    }

    private static void MissingMaterials(Action<bool, string> check)
    {
        World.Reset();
        World.Register(World.Barter("filter", 1, "water_filter", "water_filter", "water_filter"));
        World.AddItem("water_filter");
        using var transfer = new ExchangeTransfer("filter");
        check(transfer.Reason == "库存材料不足", "missing materials are reported");
    }
}
