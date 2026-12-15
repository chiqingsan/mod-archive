# 1.1.19 方案：共享材料的两笔交易同时成交

对应反馈：梦尘常驻（2 份）与促销（4 份）共享材料，先点一笔后另一笔显示不可用（11-18，2 人）。
目标：一次点击把两笔都准备到位；玩家不需要手动补第二笔。

## 复现路径与根因

两笔交易（`ExchangeList.cs`）：

- `dream_dust_barter`：priority 2，条件 2 × `dream_dust`
- `improved_dream_dust_barter`：priority 4，条件 4 × `dream_dust`

夜结算 `ExchangeManager.HandleExchange` 按 priority 降序，`Accept()` 内 `Destroy()` 材料 → 两笔都成交需要 6 份，且促销先吃 4 份。

`MaterialPlan.Create` 现在的判定（`MaterialPlan.cs:31-72`）：

1. 只保证 target 自己能成交；
2. 投放后再完整模拟一次，若 `before.Accepted` 里有交易在 `after` 中消失，直接 `PlanStatus.ConflictingOffer`。

于是：

- **顺序 A**：先点常驻（桶里 2 份，常驻成交）→ 点促销：补 2 份后促销吃满 4 份、常驻被挤掉 → `before` 有常驻、`after` 没有 → 判冲突，按钮「不可用」。这就是玩家反馈的“另一个点不了”。
- **顺序 B**：先点促销（桶里 4 份）→ 点常驻：补 2 份后两笔都成交，能过。

结果与点击顺序有关，A 顺序永远卡住。

## 方案：把“满足 target”改成“满足目标集合”

`MaterialPlan.Create` 重写为集合模型：

```csharp
var before = ExchangeSimulation.Run(offers, trash);
if (before.Accepted.TryGetValue(target.Id, out var already))
    return new MaterialPlan(PlanStatus.AlreadyPrepared,
        lostBayContents: GameMaterials.LostBayContents(already));

var required = new HashSet<string>(before.Accepted.Keys) { target.Id };
var additions = new List<GameItem>();
for (int guard = 0; guard <= 64; guard++)
{
    var entries = WithAdditions(trash, additions);
    var settled = ExchangeSimulation.Run(offers, entries);
    var missing = required.Where(id => !settled.Accepted.ContainsKey(id)).ToList();
    if (missing.Count == 0)
    {
        var consumed = settled.Accepted.Values.SelectMany(matched => matched).ToList();
        var trimmed = ConsumedOnly(consumed, additions);
        if (trimmed.Count != additions.Count) { additions = trimmed; continue; }
        if (additions.Count == 0) return new MaterialPlan(PlanStatus.AlreadyPrepared,
            lostBayContents: GameMaterials.LostBayContents(consumed));
        var placements = FindPlacements(additions);
        if (placements == null) return new MaterialPlan(PlanStatus.NoSpace);
        return new MaterialPlan(PlanStatus.Ready, additions, placements,
            GameMaterials.LostBayContents(consumed), required);
    }
    var chosen = ChooseFor(offers, missing, entries, trash, candidates, additions);
    if (chosen == null) return new MaterialPlan(PlanStatus.MissingMaterials, required: required);
    additions.Add(chosen);
}
return new MaterialPlan(PlanStatus.ConflictingOffer, required: required);
```

新增 `ChooseFor`，复用现有 `Choose`（它已经按 `atTarget.Remaining` 算出“这笔缺哪个条件”）：

```csharp
private static GameItem? ChooseFor(IReadOnlyList<Offer> offers, IReadOnlyList<string> missingIds,
    IReadOnlyList<Entry> entries, IReadOnlyList<Entry> trash, IReadOnlyList<GameItem> candidates,
    IReadOnlyList<GameItem> additions)
{
    foreach (var offer in offers.Where(o => missingIds.Contains(o.Id)).OrderByDescending(o => o.Priority))
    {
        // Run(stopAt) 的 Remaining 就是这笔处理前的池，正好是 Choose 需要的输入。
        var atOffer = ExchangeSimulation.Run(offers, entries, offer.Id);
        var chosen = Choose(additions, candidates, trash, atOffer, offer);
        if (chosen != null) return chosen;
    }
    return null;
}
```

要点：

- `required = before.Accepted ∪ {target}`：只维持“原本就能成交、且会被我们挤掉”的交易。不相干的交易在 `after` 中依然 accepted，不会被补料。
- 每轮只对一个（优先级最高的）缺失交易补一份材料；`Choose` 返回 null 才试下一个。轮数上限仍是 64。
- `ConsumedOnly` 保留：把最终没人消费的材料剔掉，避免多投。
- `ConflictingOffer` 变成兜底（循环耗尽），正常场景不再出现；缺料时走 `MissingMaterials`。

### 梦尘场景推演（顺序 A：桶里已有 2 份，点促销行）

| 轮 | 桶内梦尘 | 促销(4) | 常驻(2) | 补料 |
| --- | --- | --- | --- | --- |
| 1 | 2 | 拿 2 | 0 | +1 |
| 2 | 3 | 拿 3 | 0 | +1 |
| 3 | 4 | 成交 | 0 | +1 |
| 4 | 5 | 成交 | 拿 1 | +1 |
| 5 | 6 | 成交 | 成交 | 完成，投 4 份 |

最终桶里 6 份，夜间两笔都成交。顺序 B（桶里 4 份点常驻）仍只需补 2 份，行为不变。

## 行为变化

- 一次点击可能投入多于单笔所需的材料，多出来的部分都会被夜间结算消费（不会滞留、不会被清洁服务清掉），并额外成交一笔。
- 按钮文案：`ConflictingOffer` 基本不再出现；缺料仍是「不可用」，tooltip 改为带缺口明细（见下）。
- 交易数值、结算、取材范围（锁箱/机器/展示柜）都不变。

## 提示（可选，建议做）

1. `MaterialPlan` 暴露 `Required`（本次要维持的交易 id 集合）。`ExchangeAssistantUI` 在投放成功后提示：
   「已投入 4 份材料，同时满足【常驻 2 梦尘】与【促销 4 梦尘】」。
   名字从 `ExchangeTransfer`/`ExchangeWindow` 现有的行标题取，或直接用 `BarterCondition.requiredDisplay`。
2. `MissingMaterials` 的 reason 附缺口：
   「库存材料不足：还缺 2 个梦尘」。需要 `GameMaterials.Offer` 增加 `ConditionLabels`（读 `BarterCondition.requiredDisplay`），只用于文案。
3. 不弹二次确认：多投的材料全部被消耗、且多成交一笔，弹框只会增加点击。若你更看重“绝不意外多投”，可以复用 `ConfirmBay` 那套确认窗口改成通用确认，我再加。

## 测试（替身，离线）

`UndergroundExchangeAssistant.Tests` 新增 4 例，全部不需要进游戏：

| 用例 | 构造 | 断言 |
| --- | --- | --- |
| `SharedDreamDustFirstLeg` | 两笔 barter（2/4 份），库存 6 | 点常驻行：投 2 份；两笔都 accepted |
| `SharedDreamDustTopUp` | 桶里已有 2 份，库存 6 | 点促销行：投 4 份；两笔都 accepted（核心回归） |
| `SharedDreamDustInsufficient` | 库存 5 份，桶空 | 点促销行：`MissingMaterials`；不投料 |
| `SharedDreamDustBystander` | 另加一笔已备齐的 `water_filter` 交易 | 点梦尘行后 filter 交易仍 accepted，材料数不受影响 |

断言“两笔都成交”用 `ExchangeSimulation.Run(World.Offers(), World.Trash())` 检查 `Accepted`。

同时保留现有 85 条断言，重点确认 `PreparedStack` / `PartialTopUp` / `MissingMaterials` / `NoSpace` 的 reason 文案未变（UI 里 `plan.Reason == "垃圾桶已备齐"` 按字面量分支）。

## 影响面

- 改动文件：`MaterialPlan.cs`（主要，+约 35 行）、`ExchangeMod.cs`（`Exchange` 成功提示，+约 10 行，可选）、`GameMaterials.cs`（`Offer.ConditionLabels`，+约 8 行，可选）。
- 性能：每轮从 2 次 `ExchangeSimulation.Run` 变为 2–3 次（`settled` 1 次 + `ChooseFor` 1 次，多缺失才多）。梦尘场景 5 轮，总调用比现在多 1 倍以内；窗口每秒刷新 1 次 × 10 行，仍在微秒级。`Candidates()` 扫描不受影响。
- 版本：1.1.19，`<Capabilities />` 仍为空，无新增反射。
- 不改封面、不改简介。

## 待你拍板

1. 投料后的提示文案要不要做（第 1 项）？
2. 缺口明细要不要做（第 2 项，需要给 `Offer` 加 `requiredDisplay`）？
3. 是否需要二次确认（第 3 项，默认不做）。
