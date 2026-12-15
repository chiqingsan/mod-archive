# 新开局无法交互：日志溯源记录

本轮只读取日志、已部署文件和原版反编译代码，并保存证据副本；没有修改功能代码、配置或部署。当前部署仍为1.3.23，DLL SHA256为7ECC3F1D6CCA0DDB9F2CFD1AA5AA714012C1C726148B36E89751E380103F8148。工作区1.3.24是此前未验证的恢复候选，不能当成当前运行版本。

## 当前证据

日志为 `GameLog_2026-11-09_23-35-24.txt`；slot22，新开局，WaterMerchant列出67件自有物品。23:35:26 BetterPerformance通用补丁安装完成，记录失败/缺失0项。23:35:27首次出现标签写入异常，23:35:29开始出现槽位查询异常。日志共4031个Exception，分为五条栈：

| 首次时间 | 次数 | 故障链 |
|---|---:|---|
| 23:35:27 | 30 | GameItem.ModifyTag → ChemicalHelper.HandleAmbientTempDrop → 化学秒tick → EmporiumEntry.Update |
| 23:35:29 | 3739 | GameGridInventory.GetIncompleteItemInventorySlot → GameItem.GetIncompleteSlotInInventory → ItemMouseHandler.OnEventUpdate → InputActionManager.Update |
| 23:35:38 | 26 | 同一槽位方法 → GameItem.MayActivateSlotItem → ItemDefaultActivateHandler.OnEventPress |
| 23:35:44 | 220 | 同一槽位方法 → GameItem.MaxNumRemove → ItemMultiSelectHandler.ComputeBandItems / UpdateBand |
| 23:35:50 | 16 | 同一槽位方法 → GameItem.MaySelectSlotItem → ItemContextHandler.UpdateConditions / OnEventPress |

四条槽位异常合计4001次。没有QuickSell异常栈，没有 `[读档探针]` 记录。不能用此前QuickSell的已确认清理缺陷解释本次主要故障。

## 已建立的症状链

原版InputActionManager.Update统一依次分发按键、鼠标移动及UpdateUpdate。异常没有在这些调用点隔离；槽位查询失败会中断本帧分发。右键、激活和框选本身也都有到槽位方法的失败栈，因而并非只根据“鼠标更新异常”推测右键为何失败。

ItemMouseHandler.OnEventUpdate在悬停目标改变时先查槽位，正常结束才更新previousItem。查询抛错后previousItem没有更新，同一目标在下一帧仍可能被当作变化，再次查询、再次抛错。这解释了为什么一个槽位故障可以持续刷屏；它不是最初引用失效的原因。

## 本模组关联与未证实部分

1. `InventoryReadFix`确实对 `GameGridInventory.GetIncompleteItemInventorySlot` 安装了transpiler，将 `childItems.IndexOf` 的快照读取替为内部列表读取。本次该方法是主要故障点，因此必须把本模组列为直接调查对象。不能因为栈没有显示helper就排除它，也不能因为目标被我们挂接就认定根因已经找到。
2. 日志的 `GameItem.ModifyTag` owner为 `chiqingsan.BetterPerformance`，本地对应HandnoteFix的纸条作用域prefix。化学降温不是正常纸条路径；需核对作用域状态和实际入口，而不是先把skipValidate、空标签或化学物品当成原因。
3. 原版 `GameGridInventory.items` 是字段初始化的readonly List，正常构造保证非null；`GetIncompleteSlotInInventory`也会先判断parentInventory。当前缺少故障瞬间的this/item/list引用，无法据栈证明“容器列表为空”或“物品为空”。
4. 新开局也触发，说明本次故障不以恢复旧存档为前提。没有读档探针意味着没有记录到加载快路径作用域；但1.3.23提前安装过ComputeModifiedShapeState补丁，安装层面的影响尚未排除。
5. 栈显示原方法地址及+0偏移，本身不能证明Mono/Harmony入口损坏，也不能证明原方法完全没被补丁接管。需要活进程证据。目前查询未发现Probably Stolen进程，无法从已经结束的运行补取故障实例或入口状态。

## 下一次需要捕获的证据

先捕获首个失败对象，而不是扩大异常吞噬或回滚范围：

- 槽位方法：this、item、实际类型、物品标识/uniqueId、父库存是否一致、内部items是否存在及数量、modifiedShape是否存在、物品是否已销毁。
- 标签方法：目标物品标识、state/modifiedState是否存在、tagName、skipValidate、纸条作用域状态、传入action的方法来源。
- 两方法的Harmony prefix/postfix/transpiler/finalizer明细；若声明的补丁与实际探针执行不符，再查入口与detour状态，不用栈显示形式代替证据。
- 只记录首个失败及有限汇总，保留原异常；不重建丢失的状态、不返回空槽位“修复”、不吞掉错误。
- 在确定数据条件后，再以同一新开局配置、同一模组集合、每轮完整重启做目标补丁的独立对照。可关闭功能的prefix不一定等于卸载detour，必须区分。

这些是待补的诊断信息，本轮没有实现或部署诊断补丁，也没有宣称故障已修复。

## 文件定位

- [故障日志证据副本](<D:/code/mod/tmp/load-bug-trace-20261109/new-game-233524/GameLog_2026-11-09_23-35-24.txt>)
- [已部署DLL及原版程序集哈希](<D:/code/mod/tmp/load-bug-trace-20261109/new-game-233524/binary-hashes.json>)
- [原版输入分发](<D:/code/mod/tmp/performance-reference-20261109/game-classes/InputActionManager.cs:76>)
- [原版鼠标悬停逻辑](<D:/code/mod/tmp/performance-reference-20261109/game-classes/ItemMouseHandler.cs:41>)
- [原版槽位方法](<D:/code/mod/tmp/performance-reference-20261109/game-classes/GameGridInventory.cs:689>)
- [本地槽位读取补丁](<D:/code/mod/Probably Stolen/BetterPerformance/InventoryReadFix.cs:12>)
- [本地标签写入prefix](<D:/code/mod/Probably Stolen/BetterPerformance/HandnoteFix.cs:84>)
