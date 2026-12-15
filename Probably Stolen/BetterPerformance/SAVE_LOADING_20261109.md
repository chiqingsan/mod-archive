# 读档优化第一版：1.3.23

状态：已构建、离线回归及权限扫描通过；未部署、未上传，Unity实测待完成。

## 值得借鉴的顺序

| 顺序 | 参考实现 | 本地处理 |
|---|---|---|
| 1 | 加载作用域内过滤无用槽位与父修饰查询 | 本版实现；不修改存档，不跳过原版状态计算和回调 |
| 2 | 空文字标签、隐藏拖拽预览按需创建 | 读档第二阶段候选；需先量化节点创建耗时，再覆盖文字、预览、外部字段访问、销毁生命周期 |
| 3 | 非矩形容器背景合批 | 大型非矩形容器的冷创建候选；原版已有形状缓存，普通矩形容器不能套用收益 |
| 4 | 批量视觉刷新、单次估价/市场事件去重 | 与台面/出售直接相关；前者本地已有窄范围实现，后者应在探针指向它时再做 |

AO的完整物品系统替换、音频原生钩子、跨帧水培/经济回调不直接移植。其多个优化有共享依赖，不能把单个函数复制过来就假设行为等价。

## 原版与本版的差异

原版 `PlayerStore.LoadGame` 会调用多个 `DecodeSaveItem`，内部使用 `SaveManager.DecodeNodes` 创建物品并逐件接入库存，随后迁移到实际库存并执行加载回调。

`GameItem.ComputeModifiedShapeState` 遍历子物品时，无论有没有父形状/状态修饰器，都会分别构造一次 `GetIncompleteItemInventorySlot`，随后原版 `GetParentShapeModifier` / `GetParentStateModifier` 在没有回调时返回空结果。槽位构造会创建 `SlotMarker`、取 `childItems` 的副本并 `IndexOf`。本地1.3.22的局部读取补丁可消除部分副本，但仍需要槽位对象和索引扫描；且它在世界就绪后安装，不能假设第一次读档已经受益。

本版在同一加载作用域内，只对普通 `GameGridInventory` 和普通 `GameItemElement` 检查对应父修饰回调。双方均没有该类回调时，把该处槽位参数置空，继续调用原版父修饰方法，使用其原有的空槽位分支。形状/状态仍使用原版计算，所有验证、库存接入/移出、物品加载回调继续执行。

带回调的形状和状态分别判断：例如有状态修饰器但没有形状修饰器时，状态槽位保留，形状槽位可省。派生物品/库存、非加载阶段、关闭优化时保留原版槽位。每次加载检查Compute、父修饰方法和槽位方法的Harmony owner，存在其他模组补丁则停用此快路径；这是一份加载开始时的兼容快照，不是对全部模组组合的验证。

此组纯托管补丁提前在 `Core.OnEnable` 安装，覆盖第一次加载。原有UI相关补丁继续延迟安装。没有挂接 `EnableTag`、`ModifyTag`，没有修改Rev13的 `SaveManager.IsDecoding` 标志及其供料器/机器保护逻辑。

## 探针与对照

`OptimizeSaveLoading` 默认开启，下一次同步加载开始时读取。`PerfTraceEnabled` 开启时输出一条外层汇总：

```text
[读档探针] 同步恢复=...ms | 解码物品=... | 省去形状槽位=... | 省去状态槽位=... | 保留槽位=... | 优化=True/False | 异常=True/False
```

嵌套DecodeNodes计入外层，不提前释放加载作用域；独立DecodeNodes拥有自己的作用域；正常与异常finalizer均释放作用域。原有异常继续传播，不重跑原版加载。探针包含同步范围内其他模组成本，不是完整场景/音频加载时间，也不能证明偶现读档异常已修复。

部署后的验证方式：使用同一存档，分别关闭/开启优化并保持探针开启，分别进行首次读档与后续读档对照，比较同步恢复耗时和命中数；同时核对容器内容、设备模块、物品状态和原有异常。若 `优化=False`，需先检查目标方法是否被其他模组接管；若命中为0，不能把耗时变化归因于本优化。第一次加载与热加载、不同存档之间的耗时不能混在一起比较。

## 离线验证结果与限制

Release构建零警告、零错误。现有回归全部通过；新增检查包括原版父修饰结果、物品/库存有无回调的四种组合、调用次数与槽位索引、派生类型、关闭设置、嵌套/独立解码、失败清理、当前Rev13 IL绑定及结构变化拒绝。兼容测试通过填充Harmony真实补丁注册信息验证owner判定，没有生成实际detour。游戏附带MonoMod在.NET6测试宿主中生成detour会缺少 `ILGenerator.MarkSequencePoint`，所以Unity中的补丁挂接、加载等价性仍待实测。

游戏实际 `ModScanner` 检查构建产物：无拒绝、待审项0、权限0。manifest仍为 `<Capabilities />`。

局部微基准：.NET6 x64 Release，3次预热、5次记录；分别调用当前游戏的两个父修饰方法，普通容器内所有子物品各查两次槽位。优化路径使用本版真实helper；“已有本地路径”以1.3.22槽位IL的等价代码调用现有 `InventoryReadFix.ReadItems`，不是Harmony detour实测。

| 子物品数 | 原版分配 / 中位耗时 | 已有本地槽位路径分配 / 中位耗时 | 新快路径分配 / 中位耗时 |
|---:|---:|---:|---:|
| 100 | 184000 B / 0.107ms | 12800 B / 0.045ms | 0 B / 0.005ms |
| 500 | 4120000 B / 1.292ms | 64000 B / 0.817ms | 0 B / 0.033ms |
| 1000 | 16240000 B / 5.161ms | 128000 B / 3.505ms | 0 B / 0.061ms |

结果只覆盖无回调父修饰查询片段，不含物品/UI创建、状态克隆、完整形状计算、读盘、其他模组或声音加载；.NET JIT/GC也不同于Unity Mono，**不能把时间比例用于宣称整次读档提速**。这里只证明目标无用查询被消除，不证明所有读档瓶颈已经处理。

源码：[SaveLoadFix.cs](<D:/code/mod/Probably Stolen/BetterPerformance/SaveLoadFix.cs>)；[回归测试](<D:/code/mod/Probably Stolen/XGDragFixer.Tests/RuntimeRegressionTests.cs>)；[局部微基准源码](<D:/code/mod/tmp/performance-reference-20261109/save-load-bench/Program.cs>)；[五次原始结果](<D:/code/mod/tmp/performance-reference-20261109/save-load-bench/results.txt>)。
