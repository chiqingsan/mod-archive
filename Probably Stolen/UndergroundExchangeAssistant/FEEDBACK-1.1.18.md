# 工坊反馈修改方案（目标版本 1.1.18）

反馈来源：工坊 3832460122 评论（本次可读取到最新 10 条，共 20 条；其余 10 条为好评，评论分页接口需登录未能抓取）。
当前工坊版本 1.1.17（2026-11-09），本地 `UndergroundExchangeAssistant` 与之一致。

| 优先级 | 问题 | 反馈人 |
| --- | --- | --- |
| P0 | 从需要钥匙卡解锁的补给箱（工程箱、医疗箱、治安箱等）里取材料 | Van、遗憾是常有吧、盖欧露易丝、米斯特睡醒 |
| P0 | 4 梦尘促销与 2 梦尘常驻共享材料，只投 4 个、凑不出 6 个 | Shine_Zero |
| P1 | ESC 关闭窗口后按空格会再次弹出菜单 | 九零羽 |
| P2 | 材料单位置可调（下移），与「交易所预览」Mod 错开 | 天湛 |
| P2 | 单子上只列本周 3 笔促销交易 | 咸鱼 |

---

## 1（P0）锁定补给箱内容被当材料取走

### 现象
- 「会取出锁定物资箱里的东西」（Van 11-11、遗憾是常有吧）
- 「有一个模组和一个没开过的工程箱子，他会直接把工程箱子里面的模组提出来参与交易，导致我在第八天直接拿了个 ai 模组」（米斯特睡醒 11-11）

两者同根因：所有需要钥匙卡的补给箱都属于「上锁容器」。

### 根因（证据在反编译源码）
- `LockHelper`：`LOCKED_CONTAINER_TAG` + `LOCK_STATUS=true` 表示上锁；箱内物品由 `SetChildBehindLock` 打上 `ITEM_BEHIND_LOCK_TAG`；判定入口是 `LockHelper.IsCurrentlyLocked(item)`。
- `PreBuiltItemHelper.CreateLootCrate(...)` 生成 `eng_box` / `med_box` / `sec_box` / `service_box` 后直接 `LockHelper.LockUpContainer(gameItem)` —— 即工程箱/医疗箱/治安箱/服务箱默认就是上锁容器；`AmmoBoxHelper` 的弹药箱同源。
- `GameMaterials.Candidates()` 目前只过滤**物品自身**的锁：`SafeKeep()` 里 `GeneralHelper.IsItemLocked`（`LOCKED_TAG`）、`ItemPinHelper.IsPinned`。它没有判断「容器处于上锁状态」，所以：
  - 箱子本身被 `MayMove()`（容器内有内容）挡在候选外 ✅
  - 但 `foreach (var nested in GraphUtils.FindChildrenType<GameInventory>(item))` 仍然递归进箱内网格，箱内预置战利品被当作候选 ❌

### 改动
`GameMaterials.cs`

1. `Candidates()` 内层循环，在 `if (!OwnedByPlayer(item))` 之后加：
   ```csharp
   if (IsLockedContainer(item) || item.IsTag(LockHelper.ITEM_BEHIND_LOCK_TAG))
   {
       lockedSkipped++;
       continue;   // 不加入候选，也不再向下递归
   }
   ```
2. 新增私有辅助（异常时按「已锁」处理，宁可不取）：
   ```csharp
   private static bool IsLockedContainer(GameItem item)
   {
       try { return LockHelper.IsCurrentlyLocked(item); }
       catch { return true; }
   }
   ```
3. `SafeKeep()` 兜底并入 `!IsLockedContainer(item)`，覆盖后续新增的调用路径。
4. 新增 `InLockedContainer(item)`（仿 `InMachine`：沿 `parentInventory` 找任一 `IsCurrentlyLocked` 祖先），并入 `SafeKeep()`。用于锁状态与子物品 tag 不同步的存档。
5. 诊断日志 `summary` 增加 `锁定箱 N` 计数，玩家日志里能直接看到被跳过多少件。

### 边界
- 已用钥匙卡解锁的箱子（`LOCK_STATUS=false`）：`IsCurrentlyLocked` 为 false，箱内物品照常可当材料（玩家已经开箱看见，符合预期）。
- 走私者暗格 `smuggler_bay` 无 `LOCKED_CONTAINER_TAG`，二次确认逻辑不受影响。
- 不需要声明任何新能力：`LockHelper` 是 Assembly-CSharp 公开静态 API。

### 验收
- 游戏内：库存放 1 个未开工程箱（含模组）+ 1 个散装模组 → 模组交易应只取散装；散装用完后按钮「不可用（库存材料不足）」，不再动箱子。
- 用 `eng_keycard` 开箱后再试 → 箱内模组进入候选。
- 替身测试新增 `LockedContainerShielded`：`GameStubs` 加带 `LOCKED_CONTAINER_TAG`/`LOCK_STATUS`/`ITEM_BEHIND_LOCK_TAG` 的容器，断言 `Candidates()` 不含箱内物品；`LOCK_STATUS=false` 时包含。

---

## 2（P0）共享材料的交易凑不齐（4 梦尘 + 2 梦尘）

### 现象
「4 个梦尘换药的配方跟 2 个梦尘换合法商品的配方有冲突，会只放 4 个放不了 6 个」（Shine_Zero 11-12）

### 根因
- 常驻 `dream_dust_barter`：`priority = 2`，条件 2 × `dream_dust`。
- 促销 `improved_dream_dust_barter`：`priority = 4`，条件 4 × `dream_dust`。
- 夜结算 `ExchangeManager.HandleExchange` 按 priority 降序、`Accept()` 内 `GetRequiredItems()` 后 `Destroy()` 材料 —— 两笔都要成交共需 **6 个梦尘**，且升级梦尘先吃 4 个。
- `MaterialPlan.Create` 只保证「target 本身成交」+「原本能成交的交易不消失」，一旦投放让原本成交的那笔被抢走材料，直接返回 `PlanStatus.ConflictingOffer`（界面显示「材料与其他交易冲突」）：
  ```csharp
  if (before.Accepted.Keys.Any(id => !after.Accepted.ContainsKey(id)))
      return new MaterialPlan(PlanStatus.ConflictingOffer);
  ```
  于是桶里已有 2 个梦尘（常驻待成交）时点促销行 → 被判冲突，投不进去；桶里已有 4 个点常驻行，某些顺序同样被吃。玩家无论如何凑不到 6 个。

### 改动
`MaterialPlan.cs`，把「满足单笔」改成「满足目标集合」：

1. 目标集合：
   ```csharp
   var required = new HashSet<string>(before.Accepted.Keys) { target.Id };
   ```
2. 用统一循环替换现有 `initial` / `atTarget` 两段式，每轮：
   ```csharp
   var after = ExchangeSimulation.Run(offers, WithAdditions(trash, additions));
   var missing = required.Where(id => !after.Accepted.ContainsKey(id)).ToList();
   if (missing.Count == 0) { /* ConsumedOnly 修剪 → FindPlacements → Ready */ }
   // 取 missing 中 priority 最高的一笔，Choose 补它缺的一个 condition
   ```
   `Choose` 复用现有实现，只是把「目标 offer」换成该笔、把「剩余池」换成该轮 `after` 里它可用的池。
3. 删除 `before.Accepted` 丢失即冲突的判定，改由补料消化；只有循环 64 轮仍无法满足才 `ConflictingOffer`。
4. `MissingMaterials` 的 reason 带缺口明细（如「库存材料不足：还缺 2 个梦尘」），tooltip 直接可见。
5. `Choose` 里「同堆拆多份」的 `planned` / `MaxNumRemove` 逻辑保持不变（4 份梦尘要逐份拆）。

结果：
- 桶里 2 个梦尘 → 点促销行，一次投 4 个（桶里共 6 个），两笔都成交。
- 桶里 4 个梦尘 → 点常驻行，投 2 个，两笔都成交。
- 库存不足 6 个 → 按钮「不可用」，提示缺几个。

### 风险与保护
- 一次点击可能比玩家预期多投材料。新增确认：当 `additions.Count` 大于「仅满足 target 所需」时，复用 `ConfirmBay` 那套 `CustomUIManager` 确认窗口，提示「会同时为【2 个梦尘交易】补 2 个材料，是否继续」，默认开启，可加 bool 配置项 `ConfirmSharedMaterials` 关闭。
- `ExchangeAssistantUI.Refresh` 里 `plan.Reason == "垃圾桶已备齐"` 的字面量分支不变；新增文案只出现在 else 分支。

### 验收
- 替身测试 `SharedMaterialTwoOffers`：桶空 / 2 个 / 4 个三种状态 × 两行，断言投料数为 4 / 4 / 2，且模拟里两笔同时 `Accepted`。
- 游戏内：促销与常驻同时在场时，任一行点交换后夜间两笔奖励都应到账。

---

## 3（P1）ESC 关闭后按空格重开菜单

### 现象
「打开菜单后直接用 ESC 关闭的话，摁一下空格就会弹出一次菜单；用鼠标在别的地方点一下就不会」（九零羽，最新一条）

### 根因
- 入口按钮是裸 `Button`（`BuildEntrance`），`navigation` 保持默认 `Automatic`；uGUI 在指针按下时由 `Selectable.OnPointerDown` 把该按钮设为 `EventSystem.currentSelectedGameObject`。
- 窗口用 `SetCloseOnEscape()` 关闭后没有任何代码清理选中对象，空格被 `StandaloneInputModule` 的 Submit（默认 Enter/Space）当作提交 → 触发该按钮 `onClick` → 重新打开。
- 鼠标点别处会改变/清掉选中对象，所以那条路径不复现。
- 游戏自己的按钮都走 `TabletUI.NoKeyboardFocus(...)`（`TabletUI.cs:351`，逐个设 `Navigation.Mode.None`），本模组的入口漏了这一步。

### 改动
`ExchangeMod.cs`
1. `BuildEntrance()` 里 `entrance = go.GetComponent<Button>();` 之后加：
   ```csharp
   TabletUI.NoKeyboardFocus(entrance);
   ```
2. `Open()` 成功后清空键盘焦点：
   ```csharp
   if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
   ```
3. `CloseWindow()` 同样清空（若 `currentSelectedGameObject == entrance.gameObject`），覆盖 ESC、× 按钮、点空白、切换存档等所有关闭路径。
4. 补 `using UnityEngine.EventSystems;`。

### 边界
- 只禁用键盘导航，不影响鼠标点击、悬停描边（`PaperHover` 走 `IPointerEnter/Exit`）。
- 纸张上空的 `TreeNodeRender` 只实现 pointer 接口，不受影响。

### 验收
游戏内：点纸张开窗 → ESC → 连按空格 3 次不重开；开窗后点窗口内「交换」再 ESC → 空格不重开；鼠标开窗后点桶外空白关闭 → 空格不重开。

---

## 4（P2）材料单位置可调（与「交易所预览」Mod 错开）

需求原话：「可以增加个调整垃圾桶上面的单子位置的选项吗？把单子往下移，想同时使用交易所预览 mod」（天湛，附 3829028450）。

### 改动
1. `ExchangeMod.Init(manifest)` 目前是空实现，改为注册配置（遵守设置界面规则：只暴露玩家能看懂的数字/开关）：
   ```csharp
   var config = ModConfig.For(manifest.ID);
   PaperOffset = config.Define("PaperOffset", 0, "材料单",
       () => "材料单垂直位置（%）", -30, 30,
       tooltip: () => "负数上移，正数下移；与其它在垃圾桶上叠加界面的 Mod 错开时使用。");
   ```
   可选同类项 `PaperScale`（25–60，默认 40，对应 `PaperArtwork.RelativeWidth`）。
2. `ExchangeAssistantUI.LayoutEntrance()`：锚点仍用 `PaperArtwork.AnchorX/AnchorY`，位置改为叠加偏移：
   ```csharp
   float offset = item.background.rectTransform.rect.height * Settings.PaperOffset / 100f;
   rect.anchoredPosition = new Vector2(0, offset);
   ```
   hover 描边同样叠加，保持与纸单同心。
3. 重排判断纳入偏移：新增 `lastOffset`/`lastScale` 缓存字段，`if (rect.sizeDelta != size || rect.anchorMin.x != AnchorX || rect.anchoredPosition.y != offset)` 才重排，否则改设置不刷新。
4. 配置值每帧读 `ConfigEntry<int>.Value`（`int` 读取无分配），不需要监听 `OnModConfigApplied`。

### 边界
- 偏移过大时纸单会移出垃圾桶背景矩形，仍能正常显示/点击（父节点无 Mask）；tooltip 已说明方向。
- 不加新的持久化文件，走游戏自带 `ModConfigs/<modid>.json`。

### 验收
设置 0 / +15 / -15 各一档：纸单与 hover 描边同步移动；重进存档保持；与「交易所预览」Mod 叠加时可视区域不重叠。

---

## 5（P2）单子上只列本周 3 笔促销交易

需求原话：「其实垃圾桶上面可以只显示每周重置的那 3 个，在放大清晰点，还能当个显示屏用」（咸鱼 11-11）。

### 改动
1. `ExchangeMod.Init` 增加：
   ```csharp
   OnlyPromotional = config.Define("OnlyPromotional", false, "材料单",
       () => "只列本周促销交易",
       tooltip: () => "单子上隐藏 7 项常驻交易，只留每周重置的 3 笔；常驻交易仍可在游戏原生交易所里交换。");
   ```
2. `ExchangeAssistantUI.BuildOffers()`：开关开启时跳过 `permanent` 行的 `result.Add`（保留 `NativeOfferRows.PermanentIds.Length` 的原生结构断言，避免掩盖原版改动），只加 `promotional` 中激活的 3 笔。
3. 窗口高度由 `ExchangeWindow.SheetHeight` 自适应，3 行时自动变矮，无需改动。
4. 「放大清晰」由第 4 项的 `PaperScale` 承担；位图放大只到 `RelativeWidth` 上限 60%，不额外做超采样。

### 边界
隐藏常驻行只影响本模组窗口，游戏原生 8 项交易界面与夜间结算不变。

---

## 版本、验证与发布

- 目标版本 **1.1.18**，`manifest.xml` 的 `<ModVersion>` 同步；`<Description>` 补一句「不取需要钥匙卡解锁的补给箱内容」；`<Capabilities />` 保持为空。
- 不新增外部反射：`LockHelper`、`TabletUI.NoKeyboardFocus`、`ModConfig` 均为游戏公开 API。
- 构建与测试：
  ```
  dotnet build UndergroundExchangeAssistant.csproj -c Release
  dotnet run --project ../UndergroundExchangeAssistant.Tests/UndergroundExchangeAssistant.Tests.csproj
  ```
  新增替身用例：`LockedContainerShielded`、`SharedMaterialTwoOffers`、`LockedAfterUnlock`（解锁后可取）。
- 部署到本机 Mods 目录与上传工坊都等你的单独指示，不在本轮自动执行。

## 建议的实施顺序

1. 第 1 项（锁箱）→ 2. 第 2 项（共享材料）→ 3. 第 3 项（空格）→ 4. 第 4 项（位置）→ 5. 第 5 项（只列促销）。
前两项是数据正确性问题（会白拿/白丢物资），先修；后三项是交互与体验。
