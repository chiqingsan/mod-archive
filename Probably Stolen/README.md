# 深空当铺（Probably Stolen）模组

这里收录正式版内置 ModLoader 项目、Demo 时期的 MelonLoader 项目和开发文档。各项目使用的游戏版本和 API 以对应项目文件为准。

## 快速入口

- **正式版**：先看项目的 `manifest.xml` 和 `.csproj`，确认游戏版本声明、加载入口及程序集引用。示例：[AquaSense 清单](AquaSense-Final/manifest.xml)和[工程](AquaSense-Final/AquaSense.csproj)。
- **Demo 开发资料**：[docs/README.md](docs/README.md) 收录 MelonLoader / IL2CPP 环境、生命周期、UI、物品与交易 API。
- **Demo 签名快照**：[docs/api-snapshot-2026-09-22.txt](docs/api-snapshot-2026-09-22.txt)（对应游戏 0.46D / `Assembly-CSharp` SHA-256 `C1A0CA0F…`）。
- **Demo 验证清单**：[docs/06-recipes-and-verification.md](docs/06-recipes-and-verification.md)。
- **创意工坊文案、配置与发布记录**：[WorkshopUpload/README.md](WorkshopUpload/README.md)。

## 目录结构

正式版使用游戏内置 ModLoader。以下为本地正式版源码项目：

- [更好的水商操作体验（AquaSense）](AquaSense-Final/README.md)
- [标签机批量打标签（BatchLabel）](BatchLabel-Final/README.md)
- [按键拖拽多选框（BatchSelect）](BatchSelect-Final/README.md)
- [更好的自动更换电池](AutoBatterySwap-Final/)
- [更好的性能优化](BetterPerformance/README.md)
- [点击推进对话](ClickToAdvance-Final/README.md)
- [极速读档（FastLoad）](FastLoad/)
- [回来吧，水商！](WaterMerchant-Demo/README.md)（沿用旧目录名，已适配正式版原生加载器）
- [伪人数量保持](AugPresenceGuard-Final/README.md)
- [CustomerCreditBoost](CustomerCreditBoost-Final/README.md)
- [QuickCounter](QuickCounter-Final/README.md)
- [QuickSell](QuickSell/README.md)
- [更好的库存排序](SmartInventoryArrange-Final/README.md)
- [地下交易材料单](UndergroundExchangeAssistant/README.md)
- [储水罐贴图优化](WaterTankLevel/README.md)
- [海德拉净水箱](PurifierTower/README.md)（原型）

各项目的清单与说明记载对应版本；本地源码可能包含尚未部署或尚未完成实机验证的更新。

| 目录 | 说明 |
| --- | --- |
| [`WaterTower-Final/`](WaterTower-Final/) | 正式版水塔结算实验工程，尚非完整发布包。 |
| [`docs/`](docs/README.md) | Demo 开发资料，含 API 签名快照。 |
| [`DragLagFix/`](DragLagFix/README.md) | Demo 版拖拽卡顿修复。 |
| [`QuickCounter/`](QuickCounter/README.md) | Demo 版柜台快捷键项目与发布记录。 |
| [`BlackMarketRescue/`](BlackMarketRescue/README.md) | **BlackMarketRescue** 源码，黑市交换后自动把垃圾桶物品搬回柜台。 |
| [`AquaSense/`](AquaSense/AquaSense.cs) | Demo 版 AquaSense 源码。 |
| [`release/`](release/) | Demo 版 AquaSense 和 BlackMarketRescue 的历史发布资料。 |

## 正式版构建与离线测试

在本目录下，以 AquaSense 为例。构建时将 `GameDirectory` 设为正式版游戏根目录；离线测试使用替代游戏对象，不需要启动游戏。

```powershell
dotnet build AquaSense-Final/AquaSense.csproj -c Release -p:GameDirectory="你的游戏目录"
dotnet run --project AquaSense-Final.Tests/AquaSense-Final.Tests.csproj -c Release
```

其他项目的依赖和路径参数以各自的 `.csproj` 为准。历史反编译参考快照的查阅方式见[仓库 README](../README.md#工作区文件)。

## Demo 历史环境

```text
Game:       Probably Stolen Demo 0.46D
Namespace:  Il2Cpp
Unity:      2021.3.45f2
Loader:     MelonLoader 0.7.3 Open-Beta / net6
Target:     net6.0 / x64
Snapshot:   2026-09-22
游戏路径:   D:\app\steam\steamapps\common\Probably Stolen Demo
```

## Demo 项目验证流程

1. 复制一个最小 Mod 项目，先只验证 `OnInitializeMelon()` 和日志输出。
2. 用 [docs/06](docs/06-recipes-and-verification.md) 中的 Cecil 脚本确认当前程序集签名。
3. 优先调用游戏已有 UI 控件的 `OnClick()` / `OpenUI()` / `CloseUI()`，不要直接改底层字段。
4. 涉及长按动作时同步 `ShouldRequireHold()`、`HoldDuration` 与 `CustomUIManager.ShowHoldRing()`。
5. 用独立存档实机验证后，再补配置、部署和发布包，并按 `docs/06` 的检查清单走完发布流程。
