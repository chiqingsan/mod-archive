# 深空当铺 · 更好的性能优化

> 2026-11-12：工程已从 XGDragFixer 更名为 BetterPerformance（目录、csproj、namespace、测试工程）；程序集名与工坊 ID 不变。

《深空当铺》(Probably Stolen) 的社区模组，适配正式版 **0.46D**（Mono/ModLoader）。

本模组包含拖拽修复、容器打开、提示框缓存、陈化结算折叠、模块效果去重和空位位图。
离线测试覆盖部分托管逻辑；Unity 内的补丁兼容性仍需实机验证。
全店物品查询、物品视觉刷新和遮罩通知均保持原版处理。
安装后需要重开游戏生效。

## 功能（7 组，默认全开）

1. **拖拽沾手修复**（`ItemMouseDragHandler.StartDrag` 前缀）
   鼠标左键未按下时，原版会把 `ItemMouseDragHandler` 标记为拖拽中且不再复位，导致点击物品后偶发“粘住”、
   拖拽漂移。命中时直接复位该状态并跳过原版开始拖拽逻辑；左键按住时完全走原版。

2. **大容器空位搜索加速**（`GameGridInventory.TryFindOneValidInventorySlot` 前缀）
   先尝试堆叠到已有同类物品；否则把容器内所有物品的占位格烘成一张位图，用它预筛拖拽物品的候选位置，
   只把可能放得下的位置交给原版 `TryInventorySlot` 做权威判定（槽位、旋转、形状检查仍全部由原版完成）。
   库存准入检查、堆叠顺序与优先级保持原版；带子容器穿透回调的库存和滚动库存保持原版搜索；占位图每次查询按当前物品位置与形状重建，不跨调用缓存。

3. **容器冷启动加速 + 打开后布局抑制**（`PixelWindow.Show(Vector2,Vector2,bool)` 前缀/finalizer）
   首次打开容器时，窗口画布尚未挂到 UI 层，原版会先在默认位置构建、再重新布局一次。
   前缀在构建前把画布预挂到 UI 层（含窗口/遮罩/家族层级），finalizer 结束抑制作用域，异常也会清理。

4. **布局刷新抑制**（`LayoutRebuilder.MarkLayoutForRebuild` 前缀）
   容器打开期间只抑制该窗口子树的布局通知；打开后 N 帧内只抑制该子树中隐藏对象的布局重算。异常时通过 finalizer 结束作用域。

5. **中键悬浮预览**（`ItemContextHandler` 中键路径）
   按住鼠标中键扫过容器时直接显示容器预览，不需要打开；预览可见期间可屏蔽提示框（`PreviewHideTooltip`）。

6. **提示框缓存**（`GameItemElement.GetTooltip()` / `GetTooltipAdvanced()` 前缀+后缀）
   鼠标静止时同一物品的提示框 30 帧内复用（帧数可调），拖动/切换物品立即失效。

7. **性能优化**（3 项独立开关，见配置表）
   陈化机按天循环折叠成一次结算、模块动作效果重算去重、
   容器空位位图。物品视觉刷新保持原版同步执行。
   陈化与模块结算开始后如发生异常，保留异常，不再重复执行原版结算。
   全店物品查询不再挂接补丁；空位位图设置关闭时不挂接空位判断方法，修改后需重启游戏。


## 配置

设置 → 模组设置 → 本模组。功能开关默认开启，改动需重启游戏；诊断默认关闭，保存设置后立即生效。

| 配置项 | 分区 | 默认 | 说明 |
| --- | --- | --- | --- |
| `FixGhostDrag` | 拖拽 | 开 | 修复点击后偶发粘住拖拽 |
| `Fix4Enabled` | 拖拽 | 开 | 大容器空位搜索加速 |
| `FastContainerOpen` | 容器 | 开 | 容器冷启动预挂载 + 打开后布局抑制 |
| `SkipLayoutMark` | 容器 | 开 | 打开容器后跳过重复布局标记 |
| `StickyLayoutFrames` | 容器 | 2 | 打开后抑制布局的帧数（0–8） |
| `MiddleClickPreview` | 中键预览 | 开 | 中键悬浮预览容器 |
| `PreviewHideTooltip` | 中键预览 | 开 | 预览期间不弹提示框 |
| `TooltipCache` | 提示框 | 开 | 复用静止鼠标下的提示框结果 |
| `TooltipCacheFrames` | 提示框 | 30 | 缓存帧数（1–120） |
| `AgingCollapse` | 性能优化 | 开 | 陈化机按天循环折叠为一次结算 |
| `ModuleRecomputeDedup` | 性能优化 | 开 | 模块动作触发时效果只结算一次 |
| `GridOccupancyShortcut` | 性能优化 | 开 | 用占用位图加速容器空位判断 |
| `OptimizeSaveLoading` | 性能优化 | 开 | 读档时省去无父修饰器的普通物品槽位查询；下一次读档开始读取开关 |
| `DiagnosticsEnabled` | 诊断 | 关 | 性能与异常诊断，每 10 秒汇总，开关立即生效 |

## 诊断

在“诊断”分区开启 `DiagnosticsEnabled` 后，现有游戏日志中会出现 `[诊断]` 行：

- `FindSlot`：网格找位；`WindowShow`：窗口打开；`Aging`：陈化结算；`Module`：模块动作结算；`Occupancy`：空位判断。
- 每 10 秒按探针汇总调用次数、平均/最大耗时、传播到 finalizer 的异常数量及本周期首次异常堆栈；空闲周期不输出统计。
- 同时统计找位准入拒绝、子容器穿透回原版、找位和空位位图异常回退次数。
- 补丁安装后输出一次 `GameItem.ModifyTag` 与 `ModuleEffectHelper.ResetAllTempStat` 的 Harmony owner 快照；若之后才开启诊断，则在开启后输出，重新开关可刷新。`none` 表示快照中没有 Harmony owner，不代表已验证 Mono 原生入口健康。
- 测量范围从本模组 prefix 到 finalizer，包含执行到的原版方法和其他模组补丁；陈化可能包含模块结算，不能把这些耗时相加。
- 关闭诊断或禁用模组时输出剩余统计；关闭后不读取诊断计时器、不累计样本。诊断不开新文件、不增加权限或新的游戏方法挂接点。

日志由游戏写入 `%USERPROFILE%/AppData/LocalLow/Questing Goose Studio/Probably Stolen/Player.log`。
只覆盖已挂接的上述路径，不能单凭这些统计判断其他方法的故障根因，也不能替代 Unity/Mono 实机验证。

## 安装 / 卸载

- 安装：把 `BetterPerformance.dll`、`manifest.xml`、`preview.png` 放到
  `游戏目录/Mods/BetterPerformance/`，启动游戏。
- 卸载：删除该目录，重启游戏。

## 说明

- 只改运行时行为，不自行写盘或创建诊断文件，不修改存档格式；诊断通过现有游戏日志输出，存档与官方版本互通。
- 优化条件不满足时放行原版；有状态的结算开始后不使用重跑原版作为异常回退。
- 与其它模组兼容性未做穷举；如果和某个模组冲突，可在设置中逐项关闭定位。
- 版本 1.1.0 移除了 v1.0.x 里自创的优化项（找位加速缓存、射线缓存、结算批处理、化学标签缓存等），
  原因见仓库内 `OPTIMOD_RESEARCH.md`：它们缺少运行时等价验证，且多次引发异常与物品异常。

## 构建

```
dotnet build -c Release
dotnet run -c Release --project ../BetterPerformance.Tests/BetterPerformance.Tests.csproj
```

## 版本与部署记录

- **1.3.31**（已上传工坊，2026-11-12 19:27，ManifestID `1150390873260346506`）：修复框选多选拖放失败。1.3.26 的 `BatchValidateSkip` 在 `ItemMultiSelectHandler.EndGroupDrag` 作用域内跳过所有 `ValidateShapeState`，包括 `Expel` 里更新 `modifiedShape` 的那次；`GraphUtils.TryAcceptAll` 随后用旧 `modifiedShape` 找位/放置校验，导致多选物品（如鱼）拖不进自动屠宰机，单件拖拽不受影响。现移除框选作用域的挂接与 `BatchDragSkipValidate` 配置，只保留开门清理 `SoldCleanupSkipValidate` 的校验合并。DLL `b23a7cce…`（80,896 B，AssemblyVersion 1.3.31.0）。
- **1.3.30**（已本地部署，未上传工坊；2026-11-12；部署备份 `deploy-backups/20261112-1456-before-1.3.30/`）：修复 1.3.29 的 SoldVisualSkip 挂接失败——Harmony.Patch 的第 4 个位置参数是 transpiler，之前把 finalizer 传成了 transpiler，导致 DecodeSaveItem 作用域补丁抛 NRE、视觉跳过实际未生效；改为命名参数 inalizer: 后挂接正常。DLL `abf037c1…`（81,408 B，AssemblyVersion 1.3.30.0），manifest 1.3.30（1,165 B，Capability 空）。
- **1.3.29**（已本地部署，未上传工坊；2026-11-12；部署备份 `deploy-backups/20261112-1355-before-1.3.29/`）：读档时跳过售出库存的视觉刷新。PlayerStore.DecodeSaveItem 解码 soldElement（50×50 隐藏库存，最多 2500 件）时，每个子物品仍会走 SpriteHelper.UpdateWaterContainerSprite，但这些物品不可见、开门即销毁，视觉刷新是纯浪费；作用域内跳过该项，其他读档逻辑不变。配置 SoldVisualSkip（默认开）。DLL 96ab2d7a…（81,408 B，AssemblyVersion 1.3.29.0），manifest 1.3.29（1,163 B，Capability 空）。
- **1.3.28**（已上传工坊，2026-11-11 23:17，ManifestID `6897930668165662761`）：`PerfTraceEnabled` 默认关闭。此前默认开启，工坊用户每次开门/批量操作/读档都会看到 `[计时]`、`[批量探针]`、`[读档探针]` 日志；改为默认关，需要定位卡顿时在设置中打开即可。功能与 1.3.27 一致。DLL `cf693b82…`（79,872 B，AssemblyVersion 1.3.28.0），manifest 1.3.28（1,163 B，Capability 空）。

- **1.3.27**（已本地部署，未上传工坊；部署备份 `deploy-backups/20261111-195914-before-1.3.27/`）：审阅修复。批量库存视觉刷新收尾失败只记录日志，不再把异常抛回拖放/开门调用链；容器窗口销毁前检查窗口是否仍在显示，避免读档/换场景时因销毁显示中的 UI 造成重建闪动；读档修饰槽位 transpiler 遇到游戏 IL 变化时回退原版查询并记录警告，不再打断读档；交互首错诊断改为默认关闭的独立开关（`FaultTraceEnabled`），需要定位悬停/标签异常时再打开；批量形状校验作用域增加卸载清理。功能与 1.3.26 一致。

- **1.3.26**（已构建，未部署、未上传）：日常操作中逐件 `ValidateShapeState` 的全店形状校验改为作用域合并。开门售出清理（`SoldItem.HandleSoldItem`）与框选拖放（`ItemMultiSelectHandler.EndGroupDrag`）期间，首次触发的校验只登记涉及物品并跳过原方法；作用域正常或异常结束时，对登记物品各补一次完整校验并统一刷新库存 UI。`BatchInventoryVisuals` 的库存视觉刷新合并从台面/售出两个库存扩展到作用域内任意 `GameGridInventory`。逐件处理、销毁、定价、回调全部保持原版；单独配置 `SoldCleanupSkipValidate`、`BatchDragSkipValidate`，可即时关闭对照。离线回归覆盖形状/视觉/定价链与异常清理，Unity 实机收益待测。

- **1.3.25**（已构建，未部署、未上传）：针对新开局槽位查询及标签写入异常，收窄共享方法挂接：公共 `GameGridInventory.GetIncompleteItemInventorySlot` 不再安装本模组transpiler，免复制列表仅用于售出清理；纸条四次校验省略改在 `CreateHandnote` 的四个调用点完成，不再全局挂接 `GameItem.ModifyTag` 或维护纸条全局作用域；提示框缓存改在输入处理器的调用点完成，不再挂接 `GameItemElement.GetTooltip/GetTooltipAdvanced`。保留读档优化，撤回1.3.24尚未验证的整组停用方案。
  在鼠标槽位、提示框和化学降温调用点捕获真实实参，每场景每类仅输出一次 `[交互首错:槽位/提示框/标签]`，包含物品类型/ID、状态是否为空、销毁标记、父库存、居民列表数量及相关公共方法owner；原异常原样抛出，不返回空结果、不补造物品状态、不重试。诊断自身失败也不替换原异常。现有托管回归及游戏扫描通过，权限保持为空。另以游戏自带Mono隔离宿主实际安装四组Harmony补丁，检查公共目标不被本模组挂接，并运行相关回归通过；该宿主不包含Unity场景/输入内部调用，不能替代拖拽、右键与详情面板的游戏内验收。主交互故障的最终根因仍待首错实参或实机对照证明。

- **1.3.24**（未部署、未上传，候选方案已撤回）：曾尝试停用新增读档补丁，但没有因果验证。1.3.25恢复1.3.23的读档优化，不采用该候选。

- **1.3.23**（已构建，未部署、未上传）：参考 AdvancedOptimization 的加载作用域与无效修饰查询过滤，在 `PlayerStore.LoadGame` / 独立 `SaveManager.DecodeNodes` 同步作用域中，仅对普通 `GameGridInventory` 内的普通 `GameItemElement`，且物品和容器都没有对应父修饰回调时，省去 `ComputeModifiedShapeState` 中的槽位构造/列表复制/索引查询。仍调用原版父修饰方法的空槽位分支；保留其余形状/状态计算、验证、库存与加载回调。带修饰回调、派生类型、非加载阶段和关闭设置时保持原版槽位查询。每次加载检查目标方法的其他 Harmony owner，发现冲突则关闭此快路径。
  此组纯托管补丁在 `OnEnable` 安装以覆盖第一次读档，其余 UI 补丁保留原有延迟安装时机；不挂接 `EnableTag` / `ModifyTag`，不修改存档格式，不增加权限。`PerfTraceEnabled` 开启时，每个外层同步恢复结束输出 `[读档探针]`：同步耗时、解码物品数、省去的形状/状态槽位数、保留槽位数、是否启用优化和异常标记；不代表场景/音频等完整加载时间。关闭优化保留探针可用于同存档对照。
  离线回归覆盖原版父修饰结果、四种物品/容器回调组合、回调次数及槽位索引、独立解码/嵌套/异常作用域、关闭设置、派生类型、当前 Rev13 IL 绑定与变更拒绝、Harmony 补丁注册信息冲突和空权限扫描。游戏附带的 MonoMod 在 .NET 6 测试宿主中无法生成 detour，因此离线测试没有执行 Harmony 实际挂接或完整 Unity 读档；实际命中率、提速和兼容性仍待游戏内验证。隐藏预览/标签节点按需创建、非矩形背景合批尚未移植。

- **1.3.22**：批量拖放（`EndGroupDrag`）、批量出售（`SellMultiple`）同步作用域内，将 `ValidateShapeState` 发起的普通台面/售出库存视觉刷新合并到操作结束；每件物品状态计算、校验、定价、验货、交易与库存回调仍同步执行。其他库存及派生类型保持原版。`BatchInventoryVisuals` 默认开启，可即时关闭对照。正常/异常结束均退出作用域并尝试补刷；视觉刷新失败会传播，原操作已有异常时保留原异常并记录补刷失败。
  `PerfTraceEnabled` 控制日常探针：每次批量操作汇总总耗时、出售输入数量、库存视觉请求数、合并刷新数及补刷耗时；每30秒汇总帧耗时均值、最长帧及超16.7/33.3/50/100ms次数。帧样本包含加载、切后台和操作停顿，不是1% low；场景切换重置区间。仅写入现有游戏日志，无逐帧写盘、反射或库存扫描。保留原开门计时；旧“批量拖放”计时可能不含finalizer补刷，应以新“批量探针”总计作比较。离线测试覆盖160次请求合并为2次、无关/派生库存放行、开关关闭、嵌套和异常清理、当前IL与空权限扫描；实际收益需Unity实测。

- **1.3.21**：修复 1.3.20 新增 `AccessTools.Method(typeof(List<GameItem>), ...)` 被游戏扫描为未声明 `reflection-external` 导致不加载。改为匹配游戏现有 IL 中的方法元数据，优化逻辑不变；新增游戏扫描器回归，要求权限和待审项为空且无拒绝项。manifest 保持空权限。

- **1.3.20**（未部署、未上传）：继续优化售出库存清理。一次 `HandleSoldItem` 内，普通 `GameItemElement` 位于售出列表末尾时，`Expel` 的成员判断/移除走尾部快速路径，避免每件物品两次正向扫描；回调后顺序变化、非尾部物品、派生物品及其他库存保持原版扫描。保留原版 `Expel` 的其余全部代码和回调，finalizer 结束时释放作用域引用。沿用 1.3.19 的局部列表复制优化。增加售出结算内 `Expel` 计时，供实机判断剩余成本。离线回归覆盖 1000 件物品逐步移除对照、中途非尾部移除、缺失物品、无关库存、作用域清理及当前游戏 IL；尚未验证 Unity 实际提速。

- **1.3.19**（未部署）：在槽位索引即时查询和售出库存清理循环中省去 `childItems` 的整表复制；公共 getter 仍返回快照，派生库存继续走原版。当前游戏 IL 匹配数不符或已有 getter 补丁时跳过对应优化。保留逐件处理、销毁及回调；实际提速需同一存档实测，不代表售出销毁瓶颈已全部解决。

- **1.3.18**（诊断构建，未部署）：细分售出结算中的物品查找、化学检查、反馈筛选及物品销毁耗时，并记录批量拖放松手耗时。统计包含嵌套调用和其他模组补丁，各项不能相加；该版本用于定位卡顿，不宣称已经改善性能。售出结算异常时通过 finalizer 结束计时作用域。

- **1.3.16**（2026-11-08 构建，已本地部署、未上传工坊）：临时计时诊断（只读）。
  开门结算时聚合输出各环节耗时：`[计时] 开门结算 X ms | 结算=... | 纸条=...(N张) | 纸条入柜台=... | 顾客生成=... | 柜台刷新=... | 犯罪检查=...`。
  计时挂接：`PlayerStore.OnShutterOpened`、`SoldItem.HandleSoldItem`、`PreBuiltItemHelper.CreateHandnote`、
  `StoreClientManager.GenerateClient`、`PlayerStore.RefreshCounterItem`、`PlayerStore.CheckCrime`、
  `PlayerStore.AddDirectSellingItemToTable(GameItem, ...)`；不改变任何行为，配置项 `PerfTraceEnabled`
  （默认开，验证完可关）。
  DLL `e59a3dd6148950f0831b318e4f3556141bc8854d87e34239350b728141b61073`（`58880` B，AssemblyVersion 1.3.16.0），manifest 1.3.16，仅 `reflection-external`。
  已部署到本地 Mods（2026-11-08），旧 1.3.15 三件套备份在 `deploy-backups\20261108-170200-before-1.3.16\`（DLL 54272 B、manifest 991 B、preview 508096 B）。

- **1.3.15**（2026-11-08 构建，已本地部署、未上传工坊）：修复 1.3.14 的纯度差缓存挂接失败。
  1.3.14 实机日志显示 `化学反馈检测缓存已挂接 6 项`，其中
  `纯度差缓存 补丁失败: Parameter "item" not found in method static System.Int32 ChemicalFeedbackHelper::GetPurityGradeDifference(GameItem gameItem)`：
  该函数参数名是 `gameItem`（其余四个检测函数都是 `item`），前缀按名字注入失败，导致 `GetPurityGradeDifference` 的缓存未生效。
  本版把前缀参数名改为 `gameItem`，7 项全部挂接；检测逻辑与 1.3.14 相同。
  离线回归通过；需实机确认日志中 7 项挂接成功、开门卡顿进一步改善。
  DLL `6c04cadd4765536e226b61e33026bf48855711d788ac411b274a398c62fd2483`（`54272` B，AssemblyVersion 1.3.15.0），manifest 1.3.15，仅 `reflection-external`。
  已部署到本地 Mods（2026-11-08），旧 1.3.14 三件套备份在 `deploy-backups\20261108-032100-before-1.3.15\`。

- **1.3.14**（2026-11-08 构建，已本地部署、未上传工坊）：开门结算化学反馈检测缓存。
  1.3.13 实机反馈"有改善但仍卡、明明没生成纸条也会卡"：卡顿不只在纸条生成，而在 `SoldItem.HandleSoldItem` 的化学反馈检测——
  `SecData.CheckSoldChem`、`SoldItem.SelectEligibleChemicalItem`、`ChemicalFeedbackHelper.GenerateReaction` 会反复调用
  `GetItemFeedbackLevel`，其中 `IsLethal`/`IsToxic`/`IsNarcotic`/`GetEuphoriaLevel` 各自遍历 `Liquid.Liquids`（36 种液体），
  每次读取走 `GameItem.GetTagReadonly` → `TagState.Clone()` 分配对象；单件物品检测可达数百次克隆，卖出多件时开门明显卡顿。
  本版在一次 `HandleSoldItem` 调用作用域内：每件物品只遍历一次液体列表并同时缓存致死/兴奋加权和，
  缓存 `GetItemFeedbackLevel` 与 `GetPurityGradeDifference` 结果，作用域结束（含异常）即清空；`ChemFeedbackCache` 可关闭。
  赔率、纸条生成条件与声望扣除逻辑完全不变（纯函数缓存），任一异常回退原版。
  离线回归通过；需实机验证开门后反馈纸条、声望扣除与卡顿改善。
  DLL `fda5766f981ed09f96d99413a71f02293887fcad94daa2d81b43d1d330107fc7`（`54272` B，AssemblyVersion 1.3.14.0），manifest 1.3.14，仅 `reflection-external`。
  已部署到本地 Mods（2026-11-08），旧 1.3.13 三件套备份在 `deploy-backups\20261108-032100-before-1.3.14\`。

- **1.3.13**（2026-11-08 构建，已本地部署、未上传工坊）：开门结算优化。
  原版 `PlayerStore.OnShutterOpened` → `SoldItem.HandleSoldItem` 会对每件已售假标签化学物品生成一张手写纸条
  （`PreBuiltItemHelper.CreateHandnote` 连续写 4 个 `HANDNOTE_*` 标签，每次都走完整 `ValidateShapeState`），
  卖出大量假标签物品后开门会卡住数十秒。本版在 `CreateHandnote` 调用作用域内把 `ModifyTag` 的 `skipValidate` 置 true
  （纸条固定 1×1 非容器，形状校验无实际作用），作用域外行为完全不变；`HandnoteSkipValidate` 可关闭。
  注意：纸条由 `!flag || RNG.Roll(50)` 触发（普通假标签 50% 概率，致命毒药必生成），本项只覆盖实际生成纸条的路径。
  离线回归通过；需实机验证开门后纸条生成、柜台摆放与声望扣除正常。
  DLL `fdb6daa0ddeb90fe6c2bd43325d49d0569317afe02e24fff975ebefb69366604`（`49152` B，AssemblyVersion 1.3.13.0），manifest 1.3.13，仅 `reflection-external`。
  已部署到本地 Mods（2026-11-08），旧 1.3.12 三件套备份在 `deploy-backups\20261108-025300-before-1.3.13\`。

- **1.3.12**（2026-11-07 构建，发布候选）：去取证版本，用于本地部署验证与后续工坊更新。
  移除 1.3.10/1.3.11 的临时取证补丁与 `ForensicsEnabled` 配置（`Forensics.cs` 已从工程删除，备份在 `D:\code\mod\tmp\bp-forensics-20261106\`），
  保留 1.3.9 的三项修复（销毁容器物品时释放隐藏窗口、搅拌机混合液体合并批次、化学精炼机压片合并形状校验）与原有全部优化；
  离线回归通过。1.3.10/1.3.11 为临时诊断版本，未部署、未上传工坊。
  DLL `c039e964d59b0f6e429f2a02f097f6f756451671ac343639c74a05b0fd1e4920`（`47104` B，AssemblyVersion 1.3.12.0），manifest 1.3.12，仅 `reflection-external`。
  **已上传工坊**（2026-11-07 21:37，item 3831227725，ManifestID 2385146033649707942）；工坊简介（BBCode）需在工坊页面手动粘贴，文件为 `D:\code\mod\Probably Stolen\WorkshopUpload\BetterPerformance-1.3.12-Description.user-final.bbcode.txt`。

- **1.3.11**（2026-11-06 构建，取证诊断增强版，未部署、未上传工坊）：在 1.3.10 取证基础上补上读档链的异常捕获。
  1.3.10 实机复现发现：第一次读档正常，重进存档时 `SaveManager.DecodeNodes` 抛 NRE（`DecodeSaveItem` → `LoadGame_Patch7` → `EmporiumEntry.Start`），
  而旧取证只挂了 postfix，异常时不会执行，因此没抓到具体位置。本版新增：
  `GameItem.Destroy` 之外，为 `PlayerStore.LoadGame`、`SaveManager.DecodeNodes`、`SaveManager.DecodeNodesInternal`、
  `PlayerStore.DecodeSaveItem`、`DirectoryMaster.Item` 增加 finalizer（异常抛出时记录异常、参数与调用栈）；
  `DecodeNodesInternal` 前置检查统一扫描存档节点，报告 `itemState`/`itemShape`/`itemModifiedShape` 为 null 的节点标识与数量；
  重复目录警告改为拦截 `UnityEngine.Debug.LogWarning`（`AddDirectory` 为泛型方法无法挂接），抓取打警告时的调用栈。
  仍然只读、限流（前 20 条详情，之后每 10 秒汇总），不改变游戏行为。
  离线回归通过；Unity 内 finalizer 挂接数量与日志格式需实机确认。
  DLL `8281fc41…`（59,392 B，AssemblyVersion 1.3.11.0），manifest 1.3.11，仅 `reflection-external`；未部署到 Mods、未上传工坊。

- **1.3.10**（2026-11-06 构建，取证诊断版，未部署、未上传工坊）：临时取证版本，用于定位"偶现坏物品 / 营业卡住"的时序来源。
  在“诊断”分区新增 `ForensicsEnabled`（默认开，可即时关闭）。开启时在现有游戏日志中输出 `[取证]` 行，记录：
  读档完成与每个存档节点解码后的坏物品扫描（`state`/`modifiedState` 为 null、`TagSystem.dict` 为 null 或含 null 值，附物品标识）；
  `GameItem.state` / `modifiedState` 被赋 null 时的调用栈；`CustomEventHandler.Update`、`GameItemElement.GetTooltipBasic`、
  `StoreClientList.CreateThief`、`StoreClientListSupplier.CreateThiefMedSeller`、`WaterHelper.TransferLiquid` 的异常上下文
  （EventSystem 状态、场景、物品状态、调用栈）；`DirectoryMaster.AddDirectory` 重复注册时的目录类型与调用栈。
  取证只读取不写入、限流输出（前 20 条详情，之后每 10 秒一条累计汇总），不改变游戏行为；
  复现一次异常后把日志中 `[取证]` 开头的行发回即可定位来源。这是临时诊断版，不应长期使用，定位完成后应关闭开关或回退 1.3.9。
  离线回归通过；Unity 内取证补丁的挂接数量与日志格式需实机确认。
  DLL `3bbb9ddf…`（55,808 B，AssemblyVersion 1.3.10.0），manifest 1.3.10，仅 `reflection-external`；未部署到 Mods、未上传工坊。

- **1.3.9**（2026-11-05 23:40 构建，未部署、未上传工坊）：新增三项容器修复/优化——
  原版 `GameItemElement.Destroy()` 只对 `contentWindow` 调 `Hide()`，窗口 GameObject 及其子树从不释放
  （无 Mod 新开局实测：销毁 60 个空啤酒箱后界面对象 6177 → 7317，约 19 个/箱）；本版在 Destroy 后置补丁中
  确认窗口为空后销毁 `contentWindow.handler.gameObject`，窗口内仍有内容物时保持原版，只记诊断计数。
  搅拌机 `ChemicalHelper.BlendInto` 原版把每种液体分 10 批调用 `AddLiquid`（每批都做温度混合、水特征与
  sprite 刷新）；本版 prefix 按原版取整规则合并为每种液体 1 次写入，总量超过容器剩余容量时回退原版分批截断，
  写入异常时跳过原版避免重复添加。
  化学精炼机压片原版依次执行 `RemoveAllLiquid` / `TransferLiquidToChem` / `IntroduceImpurity`，
  内部每个标签写入都触发一次完整 `ValidateShapeState`；本版在这三个方法执行期间临时跳过形状校验、
  每个方法结束时补一次（压片一次约从 15 次校验降到 3 次），标签数据写入路径完全不变。
  三项均可在设置面板单独关闭，目标缺失或异常时保持原版行为。
  离线验证：分批/合并的总量与温度混合在 3000 组随机输入下等价（取整与线性混合公式对照）；
  压片校验合并为纯校验时序调整（未改数据写入），需实机压片流程验证；
  窗口释放依赖 Unity 对象生命周期，只能实机验证（用同一无 Mod 新开局对象数法对照 6177）。
  未部署到 Mods、未上传工坊；Mods 目录仍为 1.3.8。
  DLL `23f39baa…`（47,104 B，AssemblyVersion 1.3.9.0），manifest 1.3.9，仅 `reflection-external`。

- **1.3.8**（2026-11-05 20:10 本地部署，未上传工坊）：撤掉 `GameItem.ModifyTag` 和 `ModuleEffectHelper.ResetAllTempStat` 的两处挂接，
  删除临时属性跳过校验逻辑及 `TempStatSkip` 设置，恢复原版三次标签写入和中间校验。旧配置中残留的同名键不再读取，无需手工清理。
  此变更用于排除偶发标签入口异常中的本模组挂接因素，尚未证明读档故障根因或通过实机复测；其他结算与拖拽逻辑保持不变。
  诊断开启时只读取上述两处的 Harmony owner，不调用目标方法、不预热入口、不新增挂接或权限。
  离线回归覆盖原版三项临时属性重置及三次校验、诊断开关/快照去重/无新增挂接；仍需完整重启游戏后复测读档与营业。
  DLL、manifest、preview 三件套已同步并核对 SHA-256；DLL `290c2867…`，版本 1.3.8，仅 `reflection-external`。
  旧版三件套已备份至 `deploy-backups/20261105-201033-before-1.3.8/`，不在 Mods 扫描目录内。

- **1.3.7**（2026-11-05 13:50 本地部署，未上传工坊）：修复找位加速堆叠分支遗漏的库存准入检查，
  恢复原版空间排序和槽位优先级；带子容器穿透回调时交回原版完整搜索。
  找位候选坐标恢复原版范围，允许形状右侧/底部空白格越界；回归对照覆盖空白边缘与实际占位格越界拒绝。
  移除 SetTitle/Validate 补丁及其设置，保留原版计算标题前的尺寸校验。
  新增默认关闭、可即时切换的诊断开关，在已有补丁入口计时并汇总异常和回退原因；不新增游戏方法挂接点或文件权限。
  离线回归覆盖拒绝堆叠、堆叠顺序/数量/优先级的原版对照、两种穿透回调的原版放行、诊断开关/定时汇总/异常保留及已有回归；
  Unity 中标题显示、子容器转存与整体营业流程仍需实机验证。
  DLL、manifest、preview 三件套已同步并核对 SHA-256；DLL `27fc6abc…`，版本 1.3.7，仅 `reflection-external`。
  旧版三件套已备份至 `deploy-backups/20261105-135004-before-1.3.7/`，不在 Mods 扫描目录内。

- **1.3.6**（2026-11-05 04:01 本地部署）：移除 `PlayerStore.FindAllItem` / `EmporiumEntry.GetAllItems` 的查询替换补丁、
  遍历缓冲实现及对应设置，恢复原版全店物品查询，保留空位位图修复。
  1.3.5 的 03:51:17 会话出现 30 次 `EmporiumEntry.GetAllItems` 空引用，其中开店在顾客生成阶段中断。
  1.3.4 的设置门控没有移除默认开启的查询补丁；1.3.5 撤掉遮罩补丁也不能解决此查询路径的问题。
  本次移除可疑接管点用于缩小运行时故障范围，不宣称已找到 Harmony/Mono 异常的根因或已通过实机验证。
  DLL、manifest、preview 已同步并逐项核对 SHA-256；DLL `c62c3d68…`（37,888 B），适配 0.46D，仅 `reflection-external`。
  1.3.5 备份：`deploy-backups/20261105-040149-before-1.3.6/`。未上传工坊。
  验证限制：尝试在现有 .NET 6 离线测试中实际安装 Harmony 补丁时，游戏附带 MonoMod 因
  `ILGenerator.MarkSequencePoint` 缺失而失败。已移除不适用此环境的包装实验，保留托管逻辑回归；
  离线通过不能代表 Unity/Mono 的补丁入口通过。

- **1.3.5**（2026-11-05 03:50 本地部署）：撤掉 `MaskUtilities.Notify2DMaskStateChanged` 全局补丁及遮罩通知抑制设置，
  恢复原版遮罩生命周期。03:45:14 会话共 702 次空引用均位于该方法；03:47:24 呼叫下一位顾客时，
  `StoreClientInstance` 创建库存触发该异常，入场流程中断。移除补丁用于排除本模组对该方法的影响，
  仍需同一存档完整重启后复测，尚未证明运行时入口异常的根因。
  已同步 DLL、manifest、preview 并核对 SHA-256；DLL `355aa529…`（40,960 B），适配 0.46D，仅 `reflection-external`。
  1.3.4 备份：`deploy-backups/20261105-035025-before-1.3.5/`。未上传工坊。

- **1.3.4**（2026-11-05 03:42 本地部署）：修正空位位图端点、取消找位旧位图缓存；布局抑制限定在窗口子树，
  纠正隐藏状态判断并补充异常 finalizer；机器窗口设置标题保留唯一一次校验。移除帧末延迟刷新，
  物品视觉刷新恢复同步；陈化与模块结算失败不再重跑或吞掉异常。查询设置关闭时不再挂接对应方法。
  新增空位原版对照、移动后找位、嵌套标题/机器标题、窗口异常清理、模块异常与查询关闭回归测试。
  仍需游戏内验证同一存档的读档、开店、收摊，不能据离线测试宣称营业故障已解决。
  已同步 DLL、manifest、preview 并逐项核对 SHA-256；DLL `6bccb707…`（41,984 B），仅 `reflection-external`，适配 0.46D。
  上版备份：`deploy-backups/20261105-034207-before-1.3.4/`。未上传工坊。

- **1.3.3**（2026-11-04 19:58 本地部署）：修复“陈化结算折叠”从加入起一直未生效的问题。原因是我方扫描条件写成
  “0 参数、返回 `GameItem`”的方法，而游戏里该逻辑位于编译器闭包
  `MachineWineRack+<>c__DisplayClass3_0/<AgeWell>b__5`，签名是 `void(GameItem, GameInventory, SlotMarker)`；
  本版按参考实现硬定位该闭包（命名变化时退回按 IL 特征扫描，找不到仍 `[兼容]` 跳过），prefix 同步改为
  四个闭包字段注入签名。其余功能与 v1.3.2 完全一致。
  DLL `5f76e856…`（43,008 B）、manifest `8f3ff0f8…`（1.3.3，仅 reflection-external）、
  preview `d586868b…` 未变；上一版 v1.3.2 三件套备份在 `deploy-backups/20261104-195744-before-v1.3.3/`。
- **1.3.2**（2026-11-03 01:05 本地部署）：去掉面向玩家的“参考/移植”措辞——配置分区“参考优化”改为
  “性能优化”，功能名、配置说明、模组介绍与日志前缀不再标注来源；功能与行为不变。
  DLL `7c29dbec…`（43,520 B）、manifest `7a4ad05d…`（1.3.2，仅 reflection-external）、preview `d586868b…`
  未变；上一版 v1.3.1 三件套备份在 `deploy-backups/2026-11-03-before-v1.3.2/`。
- **1.3.1**（2026-11-03 00:55 本地部署）：撤掉 v1.3.0 的两项 transpiler（输入动作排序短路、射线结果
  排序短路）。这两项改写了 `InputActionManager.Update`/`EventSystem.RaycastAll` 的 IL，扫描器因此判定本模组
  需要 `dynamic-code`（运行时加载或生成代码）能力，而 manifest 未声明，游戏将其标为 `Changed` 并拒绝加载。
  本版回到只依赖 `reflection-external` 的权限面；其余 6 项优化保留。
  DLL `70a6517b…`（43,520 B）、manifest `ba13d655…`（1.3.1，仅 reflection-external）、preview `d586868b…`
  未变；被拒绝的 v1.3.0 三件套备份在 `deploy-backups/2026-11-03-before-v1.3.1/`。
- **1.3.0**（2026-11-03 00:45 本地部署）：新增 8 项逻辑优化——视觉刷新合并、陈化结算折叠、
  模块效果去重、临时属性跳过校验、空位占用位图、输入动作排序短路、射线结果排序短路、大规模物品列表
  遍历缓冲。全部独立开关、目标缺失或判定不成立时回退原版；本版不包含任何读档期跳过或异常吞并。
  DLL `c33bbdfa…`（47,104 B）、manifest `7fbd5bbf…`（1.3.0，仅 reflection-external）、
  preview `d586868b…` 未变；上一版 v1.2.0 备份在 `deploy-backups/2026-11-03-before-v1.3.0/`。
- **1.2.0**（2026-11-03 00:17 本地部署）：补上大容器空位搜索加速（Fix4），并修正三处
  与原版不一致的地方——SetTitle 作用域不再区分窗口类型；布局抑制在“显示期间”按原版无条件跳过、
  sticky 阶段只跳过隐藏窗口（此前方向相反）。DLL `e90800c2…`（30,720 B）、manifest `fedd31de…`（1.2.0，
  仅 reflection-external）、preview `d586868b…` 未变；v1.1.1 停用时的备份在
  `deploy-backups/2026-11-02-v1.1.1-disabled/`。
- **1.1.1**（2026-11-02 23:49 本地部署）：代码审查整改——拖拽复位反射失败改为记录并放行原版；
  容器冷启动反射缺失时记录并允许重试；布局抑制只作用于正在打开的窗口子树；提示框缓存（TooltipCache）
  增加离线回归测试；设置面板渲染补丁目标缺失时不再反复重试。
  DLL `0ffe4704…`、manifest `a1b960f0…`、preview 未变；上一版 v1.0.15 备份在
  `deploy-backups/2026-11-02-before-v1.1.1/`。
- **1.1.0**：删除无法验证的自创优化项，只保留 6 组补丁。
- **1.0.0**：工坊首发版本。
