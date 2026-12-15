# Dave QoL Pack 修改注意事项

面向后续维护者（人或模型）。改功能前先读本文，尤其是“硬性规则”和“历史事故”。

## 1. 模块与关键入口

| 模块 | 文件 | 依赖的原生入口 |
| --- | --- | --- |
| 潜水进度/承重 | `DiveProgress.cs`、`ProgressStore.cs` | `SaveSystem.LoadGameDataFromSlot`、`LoadAllData`、`SaveGameData`、`SaveAllData`、`SaveGameDataInSlot`、`InGameManager.GotoInGame/GoToLobby`、`LootBox.Load`、`LobbyPostRoutine.StartDiveResultProcess`、`LootBox.CheckOverloadedState` |
| 捕鱼升星 | `FishCapture.cs` | `FishAISystem.AddDropItem_Impl`、`LootBox.Add`、`LootBox.AddIgnoreOverloaded` |
| 捕鱼提示 | `NoticeBar.cs` | 无（由 `DiveProgress.Capture` 调用） |
| 鱼类血条 | `FishHealth.cs` | `FishAISystem.SetHP`、`OnDamage`、`OnTakeDamage`、`OnReflectProjectile`、`SetDamagedByWeakPointHarpoon` |
| 自动拾取 | `AutoPickup.cs` | `PickupInstanceItem.OnEnable/OnDisable` + 手动调用 `SuccessInteract` |
| 一键料理升级 | `RecipeUpgrade.cs` | `SushiBarResultAnimManager.Play`、`CookingStudyStartPanel` |
| 一键自动供应 | `AutoSupply.cs` | `SushiBarMenuManager.SaveMenuAll` |
| 原生按钮 | `NativeButtons.cs` | `ManagementPanel.ShowSheet/HideSheet/ShowItemPanel/HideItemPanel` |
| 游泳加速 | `SwimSpeed.cs` | `PlayerCharacter.DetermineMoveSpeed` |
| 鱼群多样性 | FishSchools.cs | `PlayerCharacter.Update`（扫描鱼群点位，按层借用场景内已加载的预制体） |

### 鱼群规则（0.3.54）

- 分层：场景名 A??_=浅海、B??_=中层、C??_=深层；夜间（Evening/Mortgage 等）优先判为 Night。
- 规则：浅海可引入中层/深层（及开启后的夜行）；中层可引入深层（及夜行）；深层只可引入夜行；夜间不额外生成。
- 只使用当前场景已加载的鱼群预制体，不预加载、不改原生候选列表。
- 每个点位每次潜水最多处理一次；潜水开始弹一次提示（ShowNotice）。
- 晚间/夜行映射、深层场景前缀都要靠 schools scene=... layer=... 探针确认。

| 诊断 | `Diagnostics.cs` | `PlayerCharacter.Freeze_Die`；`DiveProbe` 开关 |

**修改任何模块时，先确认上表对应的 Harmony 补丁仍然存在。** 历史事故：清理诊断日志时误删了 `SetHP` / `OnDamage` 两个血条钩子，导致鱼叉伤害不出血条。

## 2. 硬性规则

1. **提交先于清理**：任何“本次潜水产生的数据”（捕获、承重、游泳加成）必须在结算时立即 `CommitDive()` 写盘；`BeginDive` 的 `ClearDive()` 不得早于提交发生。
2. **不要在 `ClearBinding` 里丢弃有效进度**：读档预览（槽位列表、存读档界面）会调用 `LoadGameDataFromSlot`，游戏内预览其他槽位时禁止切换当前绑定；只有真实切档才 `Bind`。
3. **读档失败不得静默归零**：`ProgressStore.ReadSlot` 解析失败必须抛异常，由 `TryBind` 重试；不允许返回空快照。
4. **进度按槽位、单调合并**：`progress.json` 每个槽位一份，写入前与旧文件取最大值；不允许覆盖成更小的值。
5. **新功能默认关闭**，除非是修复类改动；配置项只放玩家能看懂的开关/滑条/键位，内部状态不要注册成配置。
6. **数值用整数**：百分比类成长用整数（避免 1.9%、2.8% 这种小数）；滑条若为 float，显示与累计都要四舍五入。
7. **不碰时间缩放**：不修改 `Time.timeScale`；游戏内置 CodeStage 反作弊含 `SpeedHackDetector`（检测时钟跳变），移动速度只允许通过 `DetermineMoveSpeed` 后置乘算。
8. **Release 构建通过且游戏已退出时自动部署到本机**。先备份已安装的主 DLL 和简体中文资源 DLL，再部署新版并核对两者的版本与 SHA-256。游戏运行时等它退出，不强退或覆盖运行中的插件。用户当次要求跳过部署时按其要求执行。Nexus 等对外发布仍需当次明确授权。
9. **氧气采样只读 `PlayerBreathHandler.m_HP`**。原版 `HP` getter 遇到负值会写回当前 `MaxHP`。遇到 `m_HP < 0` 或 `MaxHP <= 0` 时，将氧气状态视为未就绪，并跳过原生死亡状态查询。

## 3. 状态生命周期

```
LoadAllData / LoadGameDataFromSlot（真实读档）
  → Bind（读槽位快照，loadedSlotPath/loadedIsAuto）
GotoInGame → ClearDive（本次潜水计数清零）
LootBox.Load → InitializeCargo（dive = true，应用承重/阈值）
捕获 → DiveProgress.Capture（pending++）
GoToLobby(alive) → returnedAlive = true
结算动画结束 → readyToCommit = true → CommitDive()
  → 合并 pending + 承重/游泳成长 → 写槽位 → ClearDive
```

- `dive` 只在 `InitializeCargo` 置位；如果未走 `LootBox.Load`，`IsTracking` 为 false，捕获不会计数。
- `suspended` 在回标题时置位，Continue 或 Bind 成功时清除；suspended 期间不计数。
- `CommitDive` 失败（IO 异常）时 pending 仍在，下一次 `OnSave` 会兜底；若下一次 `BeginDive` 先到，会丢一次结算——改动时注意保留重试。

## 4. Harmony / IL2CPP 注意事项

- 补丁方法的**参数签名必须与原生完全一致**。历史事故：`JDLC.JungleHoldCommand_SO.HoldExecute()` 无参数，Postfix 却声明了 `float duration`，Harmony 编译失败并留下半成品 detour，导致启动崩溃。
- 不要一次性给大量虚方法挂钩子。先挂 1 个验证稳定，再逐个增加；Il2CppInterop 对某些虚拟方法的 detour 会在打补丁阶段原生崩溃（无托管日志）。
- 避免 Patch 带 `Nullable<T>` 参数的方法（`FishAISystem.OnDamaged` 曾导致 `AccessViolationException` 启动崩溃）。
- `transform.parent as RectTransform` 不可靠，用 `TryCast<RectTransform>()`。
- 接口类型（如 `IInteractionObject`）与具体类型（`FishInteractionBody`）在 il2cpp 里是不同类型，不能直接强转。
- `Il2CppArrayBase<T>` 用 `.Length` 和索引器，不要用 LINQ。

## 5. 配置与界面

- 配置分组：`Controls / Pickup / HealthBars / Fishing / FishSchools / Cargo / Restaurant / Swim / Diagnostics`。
- 新增配置必须同时补 `Resources/Settings.resx` 与 `Settings.zh-Hans.resx`，键数量保持一致。
- 新页面要同时加：`Page` 枚举、`Nav(...)` 按钮、`case` 分支、`Header`、footer 判断；历史事故：页面画好了但 `Nav` 没加，F6 里看不到入口。
- 只读状态用 `Label` 显示，不要做成可编辑配置。

## 6. 历史事故速查

| 版本 | 现象 | 根因 | 修复 |
| --- | --- | --- | --- |
| 0.3.25 | 启动崩溃 | Patch `OnDamaged(Nullable)` 读取 HP 触发访问违例 | 移除该钩子 |
| 0.3.29 | 血条缺失 | 清理日志时误删 `SetHP`/`OnDamage` 钩子 | 0.3.51 恢复 |
| 0.3.33 | 关闭自动拾取仍卡交互 | 合成 `SuccessInteract` 残留 `isInteracting` | 关闭后 0.3 秒检测并释放 |
| 0.3.42 | 承重上限提高但仍在旧阈值被拒 | 原生每次重量变化重算 `overloadedThreshold` | `CheckOverloadedState` Prefix 临时抬高阈值 |
| 0.3.49 | 捕鱼进度偶发“清空” | `LoadGameDataFromSlot` 预览也清空并切换绑定 | 游戏内预览空槽位不切换 |
| 0.3.50 | 游泳/承重一直不涨 | 结算只置标志，等原生存档；下次下水先清空 | 结算时立即 `CommitDive()` |
| 0.3.51 | 鱼叉不出血条 | 见 0.3.29 误删 | 恢复钩子 |
| 0.3.75–0.3.77 | 偶发入水即零氧死亡，0.3.77 探针捕获了完整过程 | 入场诊断过早读取 `PlayerBreathHandler.HP`，把尚未初始化的氧气上限 0 写回当前氧气 | 0.3.78 改用原始氧气字段采样，并统一鱼群、承重和自动拾取的存活检查 |

### 入水零氧诊断（2026-11-21）

- 0.3.77 日志第 20–21 行记录了同一帧、同一角色及氧气组件。初始化入口先读到 `rawHP=-1`，接着旧日志显示 `0/0`。原版初始化退出后为 `rawHP=0`、`0/425`，此时尚未进入 `LootBox.Load`。
- 原版 `PlayerBreathHandler.get_HP` 在原始氧气为负时会读取 `MaxHP` 并写回 `m_HP`。过早读取使 `-1` 初始化标记变成真实的 0，后续设置上限时不会重新触发首次填充。第 29 行的 `SetHP(0)` 出现在初始化退出之后，第 31–32 行记录了死亡确认。
- 复验时保持 `DiveProbe=true`，从主菜单继续游戏或连续返航后再次下潜。检查初始化前的 `-1` 原样出现在日志里，原生入场完成后氧气恢复正常，并确认真实的水下耗尽仍按原版处理。

## 7. 发布前检查清单

- [ ] 构建 0 警告 0 错误
- [ ] 相关模块的关键 Harmony 入口仍在（对照第 1 节）
- [ ] 版本号已 bump（`Plugin.cs` + `csproj`）
- [ ] 资源键中英文数量一致
- [ ] 新配置有默认值，且默认关闭（新功能）
- [ ] 手动验证：读档 → 下潜 → 捕获 → 返航结算 → 再读档，进度不回退
- [ ] 自动拾取：开/关两种状态各测一次长按交互
- [ ] 血条：鱼叉、枪、弱点鱼叉各打一次
- [ ] 部署前备份，部署后核对哈希

## 8. 测试清单（按功能）

| 功能 | 最小验证 |
| --- | --- |
| 捕鱼升星 | 同一鱼种累计到阈值（默认 8/24，可配），确认升星与提示 |
| 血条 | 鱼叉/枪/弱点命中，确认 8 秒内条出现并随伤害下降 |
| 自动拾取 | 矿石/材料/食材入包；任务物品、装备、长按对象不被捡 |
| 承重 | 成功返航后上限 +2，超重阈值同步抬高 |
| 游泳 | 成功返航后加成 +1%，上限 50%；F6 可调 |
| 一键升级 | 寿司店菜单一键升级，失败即停并提示 |
| 自动供应 | 一键开启自动烹饪，菜单刷新 |
| 鱼群 | 开启多样性后下潜可见新鱼群，关闭后恢复原版 |


## 9. 设置面板布局约束（硬性）

- 面板固定 1080×684，内容区从 `ContentX=320` 开始，`FirstRow=190`，`RowHeight=56`，底部按钮区从 `y≈598` 开始。
- 每页最多放 **6 行控件**（`FirstRow + RowHeight * 5` 最后一行结束约 `y=501`），第 7 行开始会压到底部按钮。
- 行与行之间不要手工压 `RowHeight`；需要更多选项时优先 **新增分页** 或改用列表/滚动形式，而不是缩小行高。
- 说明文字（`Label`）必须放在最后一行控件之后，且 `y ≥ 最后一行 y + RowHeight`；带按钮的页面还要给按钮留出空间。
- 餐厅页固定按钮在 `y=466`，说明文字不得低于 `y=424`、高度不超过 28，否则会与按钮或滑条重叠。
- 左侧导航按列表顺序排布，新增页面时只添加列表项。超出可视区后使用滚轮或滚动条浏览。
- 每次调整布局后必须在游戏内截图检查：文字不压控件、控件不超出面板、悬停/点击不跳动、切换页面不残留。

反面案例（0.3.87）：餐厅页把「打开寿司店菜单后使用下方按钮」放在 `y=400`，与鱼塘容量滑条重叠；0.3.88 已移到 `y=424`。
