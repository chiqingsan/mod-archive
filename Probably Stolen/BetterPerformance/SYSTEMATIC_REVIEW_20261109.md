# AdvancedOptimization / AudioLoadFix 系统性反编译对照

分析日期：2026-11-09。结论针对下载到的 DLL 和本机当前游戏，不代表作者后续版本。

本轮没有修改、构建或部署 BetterPerformance。工作包括：两个模组的托管 DLL 反编译、当前游戏 Assembly-CSharp 全程序集反编译、Unity 音频托管接口反编译、当前 UnityPlayer 音频钩子及其邻接配置函数的局部反汇编，以及两个离线分配微基准。工具为 ILSpy / Python pefile + Capstone；不是 REA 运行时结果。

## 结论与证据边界

AdvancedOptimization 确实命中了若干真实的原版开销，尤其是父容器全量刷新、物品显示节点创建、格子查找、重复估价与标签克隆。它同时包含大量玩法扩展、边界修复、跨帧调度和物品系统替换，不能把所有补丁统称为无副作用的性能优化。

AudioLoadFix 修改的字段确实参与当前引擎音频初始化分支，定位到的虚表候选也与三个入口签名吻合；因此不是只改一个无效参数。但没有对同一存档做开关 A/B，无法确认它在你的声音资产上节省多少加载时间、内存，或者是否改善低帧。

下表“高/中/低”评的是特定条件下的静态收益空间，不是已经测得的整机收益。**本轮没有任何 Unity 游戏内百分比收益结论，也没有证明整包默认开启后一定更快。** 原版存在浪费、模组能消除其中一部分、该部分是你的当前瓶颈，是三个不同的问题。

## 样本

| 样本 | 核验结果 |
|---|---|
| 工坊 3835905140 | manifest 名 AdvancedOptimization；实际 DLL 为 AdvancedGameplay.dll；版本 0.1.1-preview；作者 Tinyblack |
| AdvancedGameplay.dll SHA256 | A0C1BCA6DD269C03C425AF1113FE6031BA7AB4A44B98D546BCDED63DD1E77055 |
| 其 manifest 权限 | reflection-external、dynamic-code、files |
| 工坊 3835901926 | AudioLoadFix.dll；版本 0.1.0-preview；作者 Tinyblack |
| AudioLoadFix.dll SHA256 | 7FBDB2B45E61717A9FFFA2D77C3912380EFED7FACE5186BC04D8E6640AC1FAAA |
| 其 manifest 权限 | native、reflection-external |
| 游戏 | 当前本机 Rev13 / build 26525552；Assembly-CSharp.dll SHA256：725CB999D019DFF1FF31BED353C7F9BB8D81A7605A15DE1F80F5A3A6CF7B1D05 |
| UnityPlayer | 2021.3.45f2；SHA256：FAE6C04F23916263879196211ED241AEE5F1F1B53BA4566BB99D4DF8526CC105 |

## AdvancedOptimization：性能实现逐项对照

配置为开启不等于所有快路径运行：多个功能检查原版方法签名/IL结构、其他Harmony补丁拥有者、对象与prefab形态，不符合时会回退或停止启用。兼容检查和缓存失效也有成本。

按可独立判断收益的功能族归组；辅助类型、补丁安装器、翻译和配置类型不单独算作优化。

| 编号 / 实现 | 当前原版代码实际做什么 | 模组改变什么 | 真实收益判断 | 条件、代价与参考建议 |
|---|---|---|---|---|
| A01 RuntimeDisplayBatch：容器刷新 | UncheckedAccept → item.ValidateShapeState → parentInventory.Validate；GameGridInventory.Validate 遍历全部 items 并逐个 Validate | 在入库/出库作用域内区分父刷新，对已接管物品跳过多余 resident sweep；显示请求按物品合并，在绘制前刷新，外部读有 barrier | **高，重复工作确定存在**。向空容器逐件放入 80 件，仅这一路父刷新便可能访问 1+…+80=3240 个 resident；这是条件模型，不是你的日志计数 | 与台面批量移动最直接。依赖其运行时接管体系；不宜整段照搬。现有 BatchInventoryVisuals 处理同一类问题，不能将二者收益简单相加 |
| A02 RuntimeChemicalDisplay：液体操作显示 | BlendInto、TransferLiquidToChem 等操作内的多次状态写入会不断请求验证/显示 | 针对同一操作的一个或两个物品合并视图请求，结束及读取边界发布 | **中至高，取决于每次操作写入数** | 与配液/混合相关；不是开门售后评分算法。不能把状态计算和所有回调一并延后 |
| A03 RuntimeItem / LegacyItemHost：显示系统替换 | GameItemElement.ValidateSelectLocked 多处写 Transform、文本、标记，处理子容器 sprite modifiers 和动画 | 自建 ItemWorld、快照/显示视图、兼容旧字段与外部消费者的桥接 | **有较大空间，但整包净收益未证实** | 替换范围大，兼容成本也大。原版已有 spriteChanged 判断，不能声称每次都重建精灵。应抽取局部去重原则，不直接迁移整套物品系统 |
| A04 ItemLabels：文字节点按需创建 | GameItemElement 构造时创建本体/预览各两层文字，共四个文字节点，即使文本为空 | 保存未物化的文字状态，有显示需要或外部读取时才创建 | **高：大量无数量/标签文字物品的冷创建与存档加载** | N 件符合条件且都无需文字时，最多可避免先创建 4N 个文字节点；不是每件必省四个，也不是等量 DrawCall。需覆盖字体、语言、外部字段读和销毁 |
| A05 ItemPreview / PreviewService：隐藏预览延迟创建 | 构造时已创建 fakeMiddle/fakeRotator/fakeBackground/fakeInner 等拖拽预览结构 | 预览按需物化并由服务复用/维护；兼容外部旧字段读取 | **高：物品数多而同时预览数很少时** | 有利于加载对象数/内存，首次使用预览可能支付延迟成本。自定义物品、读节点的其他模组需要专门兼容 |
| A06 ItemCreation / UnityItemNodes：节点创建路径 | TreeNodeRender.Instantiate 再 SetParent，构造多个 UI 组件层级 | 对已验证标准 prefab/组件契约使用专用节点创建与字段接入路径 | **中，冷创建收益真实，未单独计时** | 与 A03–A05 高度重叠，不能分别求百分比再相加。非标准 prefab 会失去这条快路径 |
| A07 ContainerAttachment：读档连接阶段 | DecodeNodesInternal 逐件 UncheckedAccept；ComputeModifiedShapeState 对子物品各取形状/状态修饰，取槽位又会取列表与 IndexOf | 在加载作用域、无父修饰器且调用契约可确认时，跳过无效的修饰查询/槽位构造 | **高：大容器、很多普通物品的加载** | 这是减少重算，不是修复所有读档异常；带自定义修饰器或其他补丁的路径必须保留。适合继续研究，不能靠跳过所有 Validate 实现 |
| A08 GridReads / FrameSort.Index：局部库存读取 | GameGridInventory.childItems 每次 new List<GameItem>(items)；槽位 getter 随后 IndexOf | 在选定原版读点使用已识别内部 resident list，保留不兼容调用 | **高：高频重复读取与大容器；离线分配已证实** | 内部列表只适用于不修改、不逃逸的读取；不能全局把公共 getter 改成内部列表。本地 InventoryReadFix 已覆盖部分点位 |
| A09 InventoryReadCache / InventoryGraphSites：库存图查询缓存 | FindAllChildrenType / FindParentsType 等会遍历图并创建中间集合，多个查询重复发生 | 有界缓存，监听拓扑/所有权等写入；容量512、保留元素上限65536、最长100ms | **中至高：短时间重复只读查询** | **命中的列表结果仍 new List 返回，未消除结果复制**；未命中还要存一份副本。频繁写入或只查询一次可能无益，需命中率和总耗时 |
| A10 GridCache / CounterSpace：找空位 | 原版尝试旋转/翻转/位置候选，再校验形状、物品碰撞等 | 增量占用图、空格数量/矩形早拒绝；不可能的位置先过滤，最终有效候选仍调用原版校验 | **高：大而拥挤、无处可放的台面/容器** | 初次 Demand 仍可能同步建图。复杂形状、越界物品、同容器移动有回退。很适合研究批量放入，但必须保留原版首次可用位置语义 |
| A11 GridBackground：非矩形背景合批 | 动态背景冷创建/变形时，每个外围含边界格创建填充+四角五个节点；已有形状 hash/尺寸缓存 | 用自定义 Graphic 与 mesh 批次表示背景及命中区域 | **高：大型非矩形背景的节点数/加载；持续收益取决于 UI 规模** | 20×20 动态背景冷路径可创建 5×22×22=2420 个节点。**原版相同形状早返回，并非每帧重新生成**；普通矩形背景收益小 |
| A12 PriceEvaluation：单次估价去重 | GetCurrentValue 多级辅助读取事件/所有权/子项；GetActiveEvents 每次排序再复制；tooltip 有重复估价 | 单次 Context 复用事件、父链、所有权、子项，并重写分阶段计算 | **高：复杂容器/反复 tooltip 与交易估价** | 原版子项估价带 withChild:false，不能称为指数递归。公式重写必须检验舍入、溢出、买卖差异与事件，尚未证明所有输入等价 |
| A13 ValuationCache / ValuationEpoch：跨调用价格缓存 | 对相同物品及参数反复执行整套价格计算 | 容量256，按物品/参数/商人及 epoch 复用，多类写入失效；交易入口主动 Reset | **中至高，缓存有效且重复求值时** | 价格可能依赖事件、零售加价、客户、物品/子项状态；不能只按物品 ID 缓存。频繁失效时需比较维护成本 |
| A14 EventOrder / MarketReadCache：事件排序查询 | SortEventByPriority 用 OrderByDescending.ToList；多种事件查询线性扫描 | 已有序则不重新分配排序结果；缓存事件布尔/计数查询，监听列表和状态，最长100ms | **中；估价热路径可放大** | 有序检查仍 O(E)，事件很少时绝对耗时有限。其收益与 A12/A13 重叠 |
| A15 ChemicalOptimization / ChemicalReadPatch：标量标签读取 | GetTagReadonly 总是 modifiedState.GetTag(...).Clone；许多 ChemicalHelper/WaterHelper 方法随后只读 GetInt/GetDouble | 对相邻的只读标量调用改为直接读取内部 TagState 数值，先检查补丁契约 | **中至高：化工/液体量大时；克隆分配已证实** | 不允许把可写 TagState 暴露给外部。**它的目标发现只枚举 ChemicalHelper/WaterHelper，不含 ChemicalFeedbackHelper**，不能冒充售后评分专用优化 |
| A16 ChemicalReactionPatch：反应分发 | HandleTemperatureReaction 固定顺序调用22种反应 | 同样顺序执行22个委托，汇总变化后通知 | **单看分发收益低/未证明** | 没有减少22类反应；主要收益来自 A15/A17 及显示合并。委托循环本身不应作为显著优化宣传 |
| A17 LiquidReadCache：容量、体积、液体组成 | GetLiquidParts 新建 int[L] 并逐液体读取克隆标签，容量/体积等反复累加 | 缓存11类读取，检查状态及注册表版本、失效与兼容性 | **中至高：相同容器短期反复查询** | **GetLiquidParts 命中仍 Clone int[]**，只减少遍历和标签克隆，不是零分配。状态持续变化会降低命中率 |
| A18 NativeTooltipSegments：tooltip 片段 | machinery/module/progress/power/container/water/durability 片段会重复查询与构造展示参数 | 缓存七类片段的发射调用；含语言、文化、宽度、缩放、物品/world/liquid版本；最长250ms，容量384 | **中：悬停复杂机器/液体物品时** | 不是整段 tooltip 字符串永远复用，重放仍有生成/显示成本；未覆盖的自定义 tooltip 无收益 |
| A19 ItemReadCache / FeatureInfoReadCache：特征、类型、尺寸及格式文本 | FindItemFeatureByID/Category、HaveType 等遍历列表；特征显示格式反复计算 | 物品查询/尺寸缓存、特征显示缓存，监听元数据与状态写入 | **中：大量相同查询时；小列表单次收益低** | 需考虑常量时间的字典、版本检查与写入维护成本，不能将所有 getter 都视为热点 |
| A20 PlantRuleCache：植物特征规则 | GetTraits 每次扫全 PlantTraitRegistry，GetStatMultiplier/GetComplexity 及展示/钩子重复使用 | 按种子/查询缓存；种子标签、traits/plants/innates版本与依赖失效；最长250ms | **中至高：复杂基因/多机器农场** | 原版循环真实；监听状态与第三方 trait 变化复杂。与水培调度收益重叠 |
| A21 FishRuleCache：鱼类热量/体重规则 | 原版已缓存 fullyFedCurves；体重反查和期望计算仍有遍历/计算 | 对期望值、体重结果及依赖做短期缓存 | **低至中，鱼多且反复读取时才可能明显** | 不能宣称原版每次重建整条生长曲线。场景内没有大量养鱼时优先级低 |
| A22 ReputationReadCache / StoreListReads：阵营、perk、商店表查找 | IsPerkUnlocked 嵌套遍历阵营/perks；商店列表、健康/起始perk查询多次扫描 | 建立索引/缓存，并随成员/数据写入失效 | **低至中：调用密度决定** | GetReputation 本身只是取 amount，并非昂贵算法；不能按类别推断所有读取都慢 |
| A23 SecDataReadCache：罪行汇总 | GetCrimeCount / TotalCrimeValue / CrimeIndex 等反复线性扫描列表 | 对六类汇总/索引缓存，检查类型/金额列表变化并监听写入 | **低至中：罪行多、UI反复读取时** | 没有证据它是常态低帧主因。列表小或每次都变时未必值得加缓存 |
| A24 StationRoomCache：房间拓扑 | 每次 GetAllRooms 用 HashSet+Stack 遍历，连接 Values.ToList，最终再 ToList | 缓存站点房间结果并追踪连接变化 | **中：复杂站点重复查询** | 命中仍复制 List<Room>；仅缓存4至256房间结果，不能说所有地图都受益 |
| A25 TagReadCache / TextReadCache：字符串与彩票解析 | 标签枚举/显示字符串、GetFillString 重复构造；CountMatches 每次 Split/Parse 两串并数组匹配 | 有界字符串缓存、重复彩票/中奖号码组合结果缓存 | **一般场景低；大量彩票重复核对时中至高** | 属于局部 CPU/GC 改善，不能据此推导常态 FPS 变化 |
| A26 ItemTextureComposition：纹理生成 | PaperSpriteEffects 读像素、洪泛/轮廓计算、写纹理；原版已有按 sprite/color 的结果缓存 | 把可分离像素任务交给工作线程；主线程捕获/上传有每帧配额2，候选配额8 | **中至高：大量不同纹理首次合成** | Unity 读回/上传仍主线程；每图 MaxPixels16384 等预算，超出走其他路径。暖缓存相同纹理收益有限，完成时机可能延后 |
| A27 MachineSafetyWine：超多天陈酿 | MachineWineRack.AgeWell 对每瓶、每天调用 OnAgeWine，逐天写标签/验证 | days>256 且兼容时，用聚合年龄/价值替代逐天循环，数值饱和 | **高：极端陈酿天数；普通天数不触发** | 改变溢出边界及可观察中间状态；其他补丁/回调存在时可能回退，不宜泛化成每日常态优化 |
| A28 HydroponicGrowth / Harvest：水培跨帧 | ContinueGrowing 按 progress 循环营养/污染处理，收获同步创建并交付物品 | 生长阶段队列、每轮最多64点及约1.5ms截止检查；收获分步建物、暂存及恢复记录 | **高：高速度/大产量尖峰；主要是摊平单帧** | **没有消除全部总工作**，跨帧改变完成时机；保存自有状态，有异常暂停、1024产物边界及溢出保留，不是可直接移植的无状态缓存 |
| A29 FrameSort / SortWorker / InventoryPacking：整理 | 原版同步计算布局、逐件放置 | 捕获快照、后台布局、取消失效任务并分阶段落地，附带新布局策略 | **中至高：主动整理大型容器** | replaceContainerSorting 和 smartContainerPlacement 默认false；不能算默认生效的常态提速。布局策略/结果可能不同 |
| A30 GroupDropFeedback：多选悬停 | 原版 hover 目标不变且非精确放置时已早返回；目标变更才检查/绘制提示 | 更精确的 CanInsertAny/CanUseAny 搜索，加100ms dirty/250ms刷新节流并只在颜色变时重绘 | **收益不确定，不能直接列为节省大量放置计算** | 它新增周期性 TryFindOneValidInventorySlot 等工作，不能说原版此处每帧重算而它消除了重算；提示更准确但有延迟，净收益待测 |
| A31 QuitCleanup：退出清理 | ModLoader.OnApplicationQuit 逐模组 UnpatchSelf | 仅确认退出时跳过自身 Harmony ID 的部分卸载重建 | **可能改善退出耗时；对常态FPS、台面、开门无收益** | 不能用来解释平时的掉帧，不应扩展为跳过其他模组清理 |

## AdvancedOptimization：不可混入“等价性能优化”的项目

| 实现 | 原版对照与实际改变 | 性能评价 / 语义差异 |
|---|---|---|
| ChemicalSimulation / ChemicalSettings | 原版容器秒tick；自定义频率1–30、速度1–10，累积时间/反应余量并运行调度 | 默认 frequency=1、speed=1 时 Custom=false。提高刷新频率可能更耗CPU；改变步长/速度可能改变积分、取整和反应时序，不能一律称优化 |
| LotteryProbability | 原版按 luck 决定额外抽签数，每次生成号码、对全部票求总奖；模组按组合分组/概率分布取结果 | 极高luck可避免很长循环，但建模也有成本。超过8192叶/32768节点或64类票等预算可能降级为随机选一张票施加luck，再共享开奖结果；此分支改变原版多票总奖选择语义，随机数序列也不同 |
| FrameRateSettings | 接管 vSyncCount 与 targetFrameRate | 默认控制关闭。主动开启可能让显示FPS降低；限帧可降负载、帮助稳定，不是计算本身变快 |
| MachineSafety / MachineWork | 修正整型边界、非正速度、模块锁/恢复等 | 主要防溢出/卡死；正常数值无显著提速证据，边界结果改变 |
| HydroponicWork / Health / Refruit | 大数乘法、再结果进度、起始健康与健康上溢边界处理 | 修复异常状态，不应记为日常FPS收益；和水培分帧是不同功能 |
| ChlorinePurification | 把原版 (int)(total*0.007f) 阈值替为基于非氯/污染/微生物份量的稳定阈值公式 | 净化规则/阈值修复；没有可观性能依据 |
| CartelReputation | 对高纯度奖励曲线改为超过10后的递减增益并钳制极值 | 声望结果修复/调整，不是性能热点 |
| SellerStock / ReturnCargo / VendingDrop / ContainerSortMenu / BatchMenu / GroupDrag | 保留装不下的货物、返回货物、售货机直投、新菜单、多选旋转/翻转等 | 功能/物品生命周期改变；部分有队列帮助平滑，但还增加状态与工作，不能全部算性能收益 |
| VanillaOptionVisibility / 配置与翻译 | 隐藏被接管后不起作用的原版选项，注册新选项 | UI整理，不提升游戏计算速度 |

## AudioLoadFix：原版与原生引擎对照

| 编号 / 项目 | 原版或引擎证据 | 模组实现 | 判断与代价 |
|---|---|---|---|
| B01 长音频后台加载 | 当前 AudioClip.loadInBackground 是 extern只读接口；当前 UnityPlayer 初始化配置函数确实读 offset0x5D 并据此设置标志位 | 长度>=30秒，或满足B02的片段，把后台标志改为1 | **机制真实，加载尖峰可能改善**；工作转移而非消失，声音未加载完的播放可能等待，不能断言总加载时长更短 |
| B02 大压缩音频保留压缩 | 当前引擎读取 offset0x4C 并区分mode0/1/2；初始化函数把mode转为不同底层声音标志 | 仅原mode0、内部format为1/2/3、估算16bit PCM>=16MiB时，改mode1 | **内存/预解码收益有合理且真实的机制**；mode1为CompressedInMemory，并非Streaming。播放解码转向混音线程，DSP CPU可能增加；已有mode2保持 |
| B03 原生入口接管 | 静态PE中，三个签名的匹配数为382/1/10；串联清理/唤醒/线程唤醒指针只找到一组候选虚表 | 校验内存区、入口字节、活AudioClip字段与托管API一致后，替换三个虚表入口 | 当前版本**存在匹配依据**，不是盲写固定绝对地址；但这仍是私有布局，静态匹配不等于运行成功或跨更新保证。native权限有实际用途 |
| B04 已加载声音迁移 | 当前 AudioClip.LoadAudioData/UnloadAudioData 最终是原生调用 | 找出已存在音频，必要时卸载后按新模式重载；每0.25秒重查，最长60秒，条件满足就停止 | 对晚启用有用，也可能产生一次重载开销；不是常驻每帧扫描。未证明播放中声音完全无干扰 |
| B05 对Mod声音加载的覆盖边界 | ModLoader.LoadSoundsCoroutine 顺序创建 GetAudioClip 请求，等待 SendWebRequest 后GetContent；没有设置handler.compressed/streamAudio | 模组主要拦原生AudioClip生命周期，不直接重写这段Coroutine | 不能仅因Mod加载过很多声音，就认定全都命中长音频/16MiB阈值或一定能加速。需实际clip时长/模式/命中数量 |
| B06 关闭恢复 | 原版没有本模组的记录与恢复流程 | 按指针+instanceID记录原设置，检测第三方改动，关闭后尝试恢复；不能拆除时保留委托并停用逻辑 | 属于生命周期安全措施。无法用这些检查证明零崩溃，也不应把native权限复制到本地优化模组来换取未经实测的收益 |

原生证据：候选虚表 RVA **0x17ED6B0**；cleanup **0x9D8C90**、awake **0x9D6BF0**、threaded **0x9D6CC0**。邻接配置函数 **0x9D6D90** 在 RVA0x9D6DC0 读后台标志，在0x9D6E41读加载模式；后续分支区分0/1/2。此处完成的是局部反汇编与控制分支核对，**不是整个音频解码器/FMOD链的完整还原**。没有在用户游戏进程中执行钩子或改写内存。

Unity2021.3官方文档说明后台加载减少主线程阻塞；CompressedInMemory将解码成本留到播放，Streaming是另一种模式。因此这里不能把加载平滑、峰值内存下降和常态FPS提升混为一谈。文档：https://docs.unity3d.com/2021.3/Documentation/Manual/class-AudioClip.html

## 离线微基准：证明哪些浪费可以消除

宿主.NET6 x64 Release；三次预热、五次记录。TagState直接调用当前游戏Assembly-CSharp中的真实Clone/GetInt；没有调用第三方模组初始化，也没有Unity场景。列表实验只复现SoldItem循环中的getter复制模式，移除用RemoveAt替代Destroy，以隔离复制开销。

| 实验 | 原模式五次耗时中位数 | 对照耗时中位数 | 分配证据 | 能证明 / 不能证明 |
|---|---:|---:|---|---|
| 180000次TagState.Clone().GetInt vs GetInt | 4.770ms | 0.053ms | 稳态12960000字节 vs 操作本身零分配；计时器约40字节独立开销 | 该宿主下每次克隆72字节、克隆可消除。180000是合成负载，不是实测每瓶600个对象；未包含字典查找/模组守卫/状态计算，不能引用其时间比作为模组收益 |
| 984件递减列表，逐次复制后读取 vs 直接读取 | 0.426ms | 0.007ms | 原模式3947960字节，对照7968字节，均含共同初始副本/计时器；差值3939992字节 | 能证明getter循环分配浪费。没有执行Destroy/回调/渲染，无法解释整个开门数百毫秒或数秒耗时 |

所有每对checksum相同。微基准.NET JIT/GC与游戏Unity Mono不同，时间只作机制辅助；分配数字也仅属于此宿主布局。没有得到真实游戏GC暂停次数、1%low、平均FPS或模组整体收益率。

## 对你当前问题的实际含义

| 问题 | 本轮能确认的原版链路 | 两模组覆盖程度 | 后续应优先验证什么 |
|---|---|---|---|
| 假药后第二天开门 | HandleSoldItem逐件反馈/安检；SelectEligibleChemicalItem逐件GetItemFeedbackLevel；评分多次遍历Liquid并GetTagReadonly；最后循环读soldElement.childItems并Destroy | AO的化学标量快读不直接覆盖ChemicalFeedbackHelper；图/显示缓存可能间接有益。未找到专用售后评分折叠或sold bag尾删优化；音频模组无直接覆盖 | 分开看评分、sold lookup、Destroy/Expel和父刷新。不要继续把所有开门延迟归到假药估算 |
| 80件放台面 | 查槽位/碰撞；子项复制与索引；逐件入库导致父容器遍历刷新；交易/重量/界面回调 | AO A01/A08/A10直接相关；显示体系替换和缓存不宜与本地补丁叠加假定有益 | 现有批量探针的parent请求/flush次数及耗时；然后看候选槽位搜索、状态计算和重量回调，按剩余成本决定下一刀 |
| 批量出售 | 每件价格/记录/库存迁移/Validate及回调；还要清理选择/界面 | AO A01/A12–A14有针对性，但没有证明原版全部回调可合并 | 检查总价是否重复求值、市场事件排序次数、sold bag迁移/刷新成本；保持逐件经济和犯罪回调语义 |
| 低帧/常态FPS下降 | 两个DLL源码不足以定位当前帧热点 | AO增加缓存命中检查/失效订阅、显示桥接及可能的后台任务；AudioLoadFix可能增加播放DSP解码 | 同场景同存档独立开关，记录主线程/渲染/DSP/GC；无法从“优化功能多”推断常态一定更快 |
| 读档偶现异常 | 原版解码连接与UI生成确实重，但性能和异常原因是不同问题 | A04–A07可少做工作，Audio可转移部分音频加载；水培又新增持久化/恢复状态 | 必须用异常栈定位具体失败点。不能把读档优化名称当成已修复所有异常 |

建议本地参考顺序：**批量父刷新和槽位搜索 → 单次交易估价/事件读取去重 → 读档无效槽位与修饰计算 → 标签/隐藏预览按需创建**。音频原生钩子、完整物品系统替换、跨帧经济/售后回调不适合作为当前本地模组的直接移植项。先依据已部署版本的探针确认剩余瓶颈，再选择其中一项做窄范围实现。

## 复核资料

下方证据索引由本轮实际反编译文件生成。所有“原版”均为本机当前版本；反编译器的Unknown IL注释不是游戏实际报错。静态审查覆盖上述功能族及其主要补丁、失效与回退路径，没有穷举所有输入，也没有对全部第三方模组组合做运行验证。


| 编号 | 原版定位 | 模组定位 |
|---|---|---|
| A01 | [GameGridInventory.Validate](<D:/code/mod/tmp/performance-reference-20261109/game-classes/GameGridInventory.cs:247>) | [RuntimeDisplayBatch.ParentValidation](<D:/code/mod/tmp/performance-reference-20261109/ao-classes/RuntimeDisplayBatch.cs:178>) |
| A02 | [ChemicalHelper.BlendInto](<D:/code/mod/tmp/performance-reference-20261109/game-classes/ChemicalHelper.cs:96>) | [RuntimeChemicalDisplay.Start](<D:/code/mod/tmp/performance-reference-20261109/ao-classes/RuntimeChemicalDisplay.cs:36>) |
| A03 | [GameItemElement.ValidateSelectLocked](<D:/code/mod/tmp/performance-reference-20261109/game-classes/GameItemElement.cs:280>) | [LegacyItemHost.Install](<D:/code/mod/tmp/performance-reference-20261109/ao-classes/LegacyItemHost.cs:749>) |
| A04 | [GameItemElement.GameItemElement](<D:/code/mod/tmp/performance-reference-20261109/game-classes/GameItemElement.cs:81>) | [ItemLabels.Body](<D:/code/mod/tmp/performance-reference-20261109/ao-classes/ItemLabels.cs:163>) |
| A05 | [GameItemElement.GameItemElement](<D:/code/mod/tmp/performance-reference-20261109/game-classes/GameItemElement.cs:81>) | [ItemPreview.Register](<D:/code/mod/tmp/performance-reference-20261109/ao-classes/ItemPreview.cs:113>) |
| A06 | [TreeNodeRender.Instantiate](<D:/code/mod/tmp/performance-reference-20261109/game-classes/TreeNodeRender.cs:41>) | [ItemCreation.Compatible](<D:/code/mod/tmp/performance-reference-20261109/ao-classes/ItemCreation.cs:165>) |
| A07 | [SaveManager.DecodeNodesInternal](<D:/code/mod/tmp/performance-reference-20261109/game-classes/SaveManager.cs:150>) | [ContainerAttachment.ParentShape](<D:/code/mod/tmp/performance-reference-20261109/ao-classes/ContainerAttachment.cs:262>) |
| A08 | [GameGridInventory.GetIncompleteItemInventorySlot](<D:/code/mod/tmp/performance-reference-20261109/game-classes/GameGridInventory.cs:689>) | [GridReads.Residents](<D:/code/mod/tmp/performance-reference-20261109/ao-classes/GridReads.cs:20>) |
| A09 | [GraphUtils.FindAllChildrenType](<D:/code/mod/tmp/performance-reference-20261109/game-classes/GraphUtils.cs:588>) | [InventoryReadCache.ListPrefix](<D:/code/mod/tmp/performance-reference-20261109/ao-classes/InventoryReadCache.cs:313>) |
| A10 | [GameGridInventory.TryFindOneValidInventorySlot](<D:/code/mod/tmp/performance-reference-20261109/game-classes/GameGridInventory.cs:813>) | [CounterSpace.CheckCandidate](<D:/code/mod/tmp/performance-reference-20261109/ao-classes/CounterSpace.cs:176>) |
| A11 | [GameGridInventory.ValidateBackground](<D:/code/mod/tmp/performance-reference-20261109/game-classes/GameGridInventory.cs:312>) | [GridBackground](<D:/code/mod/tmp/performance-reference-20261109/ao-classes/GridBackground.cs:1>) |
| A12 | [GameItem.GetCurrentValue](<D:/code/mod/tmp/performance-reference-20261109/game-classes/GameItem.cs:1766>) | [PriceEvaluation.Market](<D:/code/mod/tmp/performance-reference-20261109/ao-classes/PriceEvaluation.cs:35>) |
| A13 | [GameItem.GetCurrentValue](<D:/code/mod/tmp/performance-reference-20261109/game-classes/GameItem.cs:1766>) | [ValuationCache](<D:/code/mod/tmp/performance-reference-20261109/ao-classes/ValuationCache.cs:1>) |
| A14 | [StoreEventManager.SortEventByPriority](<D:/code/mod/tmp/performance-reference-20261109/game-classes/StoreEventManager.cs:73>) | [EventOrder.Ordered](<D:/code/mod/tmp/performance-reference-20261109/ao-classes/EventOrder.cs:35>) |
| A15 | [GameItem.GetTagReadonly](<D:/code/mod/tmp/performance-reference-20261109/game-classes/GameItem.cs:685>) | [ChemicalReadPatch.TargetMethods](<D:/code/mod/tmp/performance-reference-20261109/ao-classes/ChemicalReadPatch.cs:10>) |
| A16 | [ChemicalHelper.HandleTemperatureReaction](<D:/code/mod/tmp/performance-reference-20261109/game-classes/ChemicalHelper.cs:239>) | [ChemicalOptimization.RunRound](<D:/code/mod/tmp/performance-reference-20261109/ao-classes/ChemicalOptimization.cs:128>) |
| A17 | [WaterHelper.GetLiquidParts](<D:/code/mod/tmp/performance-reference-20261109/game-classes/WaterHelper.cs:252>) | [LiquidReadCache.BeginParts](<D:/code/mod/tmp/performance-reference-20261109/ao-classes/LiquidReadCache.cs:376>) |
| A18 | [WaterHelper.CreateWaterContainerTooltip](<D:/code/mod/tmp/performance-reference-20261109/game-classes/WaterHelper.cs:512>) | [NativeTooltipSegments](<D:/code/mod/tmp/performance-reference-20261109/ao-classes/NativeTooltipSegments.cs:1>) |
| A19 | [GameItem.FindItemFeatureByID](<D:/code/mod/tmp/performance-reference-20261109/game-classes/GameItem.cs:1978>) | [ItemReadCache](<D:/code/mod/tmp/performance-reference-20261109/ao-classes/ItemReadCache.cs:1>) |
| A20 | [PlantGeneticsHelper.GetTraits](<D:/code/mod/tmp/performance-reference-20261109/game-classes/PlantGeneticsHelper.cs:149>) | [PlantRuleCache](<D:/code/mod/tmp/performance-reference-20261109/ao-classes/PlantRuleCache.cs:1>) |
| A21 | [AquacultureHelper.GetFullyFedCurve](<D:/code/mod/tmp/performance-reference-20261109/game-classes/AquacultureHelper.cs:278>) | [FishRuleCache](<D:/code/mod/tmp/performance-reference-20261109/ao-classes/FishRuleCache.cs:1>) |
| A22 | [StoreReputation.IsPerkUnlocked](<D:/code/mod/tmp/performance-reference-20261109/game-classes/StoreReputation.cs:120>) | [ReputationReadCache](<D:/code/mod/tmp/performance-reference-20261109/ao-classes/ReputationReadCache.cs:1>) |
| A23 | [SecData.GetTotalCrimeValue](<D:/code/mod/tmp/performance-reference-20261109/game-classes/SecData.cs:340>) | [SecDataReadCache](<D:/code/mod/tmp/performance-reference-20261109/ao-classes/SecDataReadCache.cs:1>) |
| A24 | [Station.GetAllRooms](<D:/code/mod/tmp/performance-reference-20261109/game-classes/Station.cs:16>) | [StationRoomCache.CachePrefix](<D:/code/mod/tmp/performance-reference-20261109/ao-classes/StationRoomCache.cs:104>) |
| A25 | [LotteryHelper.CountMatches](<D:/code/mod/tmp/performance-reference-20261109/game-classes/LotteryHelper.cs:416>) | [TextReadCache.Lottery](<D:/code/mod/tmp/performance-reference-20261109/ao-classes/TextReadCache.cs:135>) |
| A26 | [PaperSpriteEffects.FillEnclosed](<D:/code/mod/tmp/performance-reference-20261109/game-classes/PaperSpriteEffects.cs:7>) | [ItemTextureComposition](<D:/code/mod/tmp/performance-reference-20261109/ao-classes/ItemTextureComposition.cs:1>) |
| A27 | [MachineWineRack.AgeWell](<D:/code/mod/tmp/performance-reference-20261109/game-classes/MachineWineRack.cs:17>) | [MachineSafetyWine.Age](<D:/code/mod/tmp/performance-reference-20261109/ao-classes/MachineSafetyWine.cs:7>) |
| A28 | [HydroponicHelper.ContinueGrowing](<D:/code/mod/tmp/performance-reference-20261109/game-classes/HydroponicHelper.cs:271>) | [HydroponicGrowth.Tick](<D:/code/mod/tmp/performance-reference-20261109/ao-classes/HydroponicGrowth.cs:221>) |
| A29 | [InventorySortHelper.Sort](<D:/code/mod/tmp/performance-reference-20261109/game-classes/InventorySortHelper.cs:78>) | [SortWorker.Execute](<D:/code/mod/tmp/performance-reference-20261109/ao-classes/SortWorker.cs:55>) |
| A30 | [ItemMultiSelectHandler.UpdateDropTarget](<D:/code/mod/tmp/performance-reference-20261109/game-classes/ItemMultiSelectHandler.cs:617>) | [GroupDropFeedback.RefreshDue](<D:/code/mod/tmp/performance-reference-20261109/ao-classes/GroupDropFeedback.cs:39>) |
| A31 | [ModLoader.OnApplicationQuit](<D:/code/mod/tmp/performance-reference-20261109/game-classes/ModLoader.cs:1865>) | [QuitCleanup](<D:/code/mod/tmp/performance-reference-20261109/ao-classes/QuitCleanup.cs:1>) |

其他关键证据：

- [SoldItem.HandleSoldItem](<D:/code/mod/tmp/performance-reference-20261109/game-classes/SoldItem.cs:102>)
- [ChemicalFeedbackHelper.GetItemFeedbackLevel](<D:/code/mod/tmp/performance-reference-20261109/game-classes/ChemicalFeedbackHelper.cs:170>)
- [HydroponicHarvest.Step](<D:/code/mod/tmp/performance-reference-20261109/ao-classes/HydroponicHarvest.cs:362>)
- [LotteryProbability.Draw](<D:/code/mod/tmp/performance-reference-20261109/ao-classes/LotteryProbability.cs:302>)
- [ChemicalSimulation.Step](<D:/code/mod/tmp/performance-reference-20261109/ao-classes/ChemicalSimulation.cs:298>)
- [OptimizationSettings](<D:/code/mod/tmp/performance-reference-20261109/ao-classes/OptimizationSettings.cs:1>)
- [RuntimeItemSettings](<D:/code/mod/tmp/performance-reference-20261109/ao-classes/RuntimeItemSettings.cs:1>)
- [FeatureCompatibility](<D:/code/mod/tmp/performance-reference-20261109/ao-classes/FeatureCompatibility.cs:1>)
- [AudioLoadFix完整反编译](<D:/code/mod/tmp/performance-reference-20261109/3835901926/AudioLoadFix.decompiled.cs:1>)
- [当前AudioClip托管接口](<D:/code/mod/tmp/performance-reference-20261109/game-build26525552/UnityEngine.AudioClip.cs:1>)
- [当前DownloadHandlerAudioClip托管接口](<D:/code/mod/tmp/performance-reference-20261109/game-build26525552/DownloadHandlerAudioClip.cs:1>)
- [当前UnityPlayer音频局部反汇编](<D:/code/mod/tmp/performance-reference-20261109/UnityPlayer.AudioClip.hooks.asm.txt:1>)
- [原生签名与虚表候选核验](<D:/code/mod/tmp/performance-reference-20261109/native-contract.json:1>)
- [微基准源码](<D:/code/mod/tmp/performance-reference-20261109/managed-bench/Program.cs:1>)
- [微基准五次原始结果](<D:/code/mod/tmp/performance-reference-20261109/managed-bench/results.txt:1>)

工坊来源：[AdvancedOptimization](https://steamcommunity.com/sharedfiles/filedetails/?id=3835905140)、[AudioLoadFix](https://steamcommunity.com/sharedfiles/filedetails/?id=3835901926)。页面抓取失败，模组名称/版本/权限以实际下载manifest与DLL为准。
