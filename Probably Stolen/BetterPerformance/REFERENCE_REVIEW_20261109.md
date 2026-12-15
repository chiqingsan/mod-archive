# 两个性能模组的静态参考分析

日期：2026-11-09。只下载、静态反编译与阅读，未安装或执行这两个模组。反编译代码不等于作者原始源码，不能用静态检查声称实际收益或完整兼容。未确认代码复用许可，因此本次不复制实现。

## 文件身份

- AdvancedOptimization，0.1.1-preview，作者 Tinyblack，工坊 https://steamcommunity.com/sharedfiles/filedetails/?id=3835905140 。DLL：AdvancedGameplay.dll，SHA256 `A0C1BCA6DD269C03C425AF1113FE6031BA7AB4A44B98D546BCDED63DD1E77055`。
- AudioLoadFix，0.1.0-preview，同一作者，工坊 https://steamcommunity.com/sharedfiles/filedetails/?id=3835901926 。DLL：AudioLoadFix.dll，SHA256 `7FBDB2B45E61717A9FFFA2D77C3912380EFED7FACE5186BC04D8E6640AC1FAAA`。
- 本机反编译文件：`D:\code\mod\tmp\performance-reference-20261109\3835905140\AdvancedGameplay.decompiled.cs` 和相邻 `3835901926\AudioLoadFix.decompiled.cs`。

## AdvancedOptimization：直接相关的实现

### RuntimeDisplayBatch（反编译文件约35586行起）

- 在 UncheckedAccept/Expel 前后建立作用域，匹配并改写 GameItem.ValidateShapeState 对父库存 Validate 的调用。
- 父库存仍执行 Validate，但通过 ResidentTargets 在符合条件时返回空居民列表，避免重新验证整个库存的物品；依赖该模组自己的 runtime item / LegacyItemHost 所有权与显示调度。
- 逐件显示请求进入字典去重，正常情况下在 Canvas.preWillRenderCanvases 发布，另有 ReadBarrier/FlushItem，在读取尚未发布的显示状态前补刷。
- 有队列上限、代次和场景卸载清理；只处理主线程、已由其 runtime 管理的物品。不是可单独复制的几十行视觉补丁。
- 与 BetterPerformance 1.3.22 命中同一个父库存 Validate 调用点，未经组合测试不要叠加启用。匹配失败/安装顺序可能让其中一个功能失效。

可参考：区分父库存自身布局与其全体物品显示刷新，以及读取显示状态前补刷的边界。当前1.3.22只在批量拖放/出售内合并普通台面和售出库存的父刷新，每件物品自己的校验仍同步，并在操作返回前补刷，暂不扩展为跨帧调度或自建物品运行时。

### InventoryReadCache / InventoryTopologyWrites（约18069、19430行起）

- 库存/图查询结果缓存带代次，写操作进入/离开时失效。
- 写边界覆盖 AddParent/RemoveParent、UncheckedAccept/Expel、状态/拓扑 setter、所有权、配方等大量入口；缓存条目及保留元素有上限。
- 可参考失效边界和容量控制；不能只复制读缓存而漏掉写端。当前收益证据尚不支持为本项目引入如此广泛的挂接。

### FrameSort（约11809行起）

- 捕获排序快照，区分求解与发布；有取消和库存 revision 检查。
- 使用原生快速路径前检查准入相关 Harmony owner 和额外回调，否则运行原版判断。
- 可作为将来处理长排序任务的参考；与当前台面移入/出售问题不是同一个直接入口。

## AudioLoadFix：音频加载方向

- Windows x64 原生适配，读取 UnityEngine.Object.m_CachedPtr，定位 UnityPlayer 音频初始化表并替换回调，使用 VirtualProtect 和原生指针读写。
- Desired：长于或等于30秒的音频允许后台加载；对特定格式、原本解压加载且估算PCM16大小至少16MiB的音频改为压缩驻留模式。原本Streaming模式保留；并非将所有音频一律改为磁盘流式读取。
- 场景加载前后对既有 AudioClip 做协调；尚在加载的资源通过协程每0.25秒重试，最多60秒。有原状态记录和回调安装契约检查。
- 声明 native、reflection-external 权限。这些权限与其实际实现相关，不能靠改manifest省略。

可参考：把读档长停顿拆分为音频加载/解码、物品解码、UI构建等阶段。此前本机语音播报加载209个clip，但目前没有证据证明音频是长停顿根因。下一步若探针确认该方向，再测单个clip长度、加载状态、模式和内存；不把原生内存补丁混入台面性能优化。

## 本次落地状态

BetterPerformance 1.3.22 已在阅读这些实现之前完成并部署：批量父库存视觉刷新合并、批量操作探针和30秒帧耗时汇总。构建及离线回归（含当前游戏扫描器空权限检查）通过。两个参考模组仅作为后续研究证据，实际性能和组合兼容性仍未验证。
