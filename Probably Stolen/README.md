# 深空当铺（Probably Stolen）模组

这里收录正式版内置 ModLoader 项目、Demo 时期的 MelonLoader 项目和开发文档。各项目使用的游戏版本和 API 以对应项目文件为准。

## 快速入口

- **开发文档库**：[docs/README.md](docs/README.md) —— 环境、生命周期、UI/物品/交易 API、验证配方，以及 API 签名快照。
- **签名快照**：[docs/api-snapshot-2026-09-22.txt](docs/api-snapshot-2026-09-22.txt)（对应游戏 0.46D / `Assembly-CSharp` SHA-256 `C1A0CA0F…`）。
- **验证清单**：[docs/06-recipes-and-verification.md](docs/06-recipes-and-verification.md)。
- **创意工坊文案、配置与发布记录**：[WorkshopUpload/README.md](WorkshopUpload/README.md)。

## 目录结构

正式版使用游戏内置 ModLoader。以下为本地正式版源码项目：

- [更好的水商操作体验（AquaSense）](AquaSense-Final/README.md)
- [标签机批量打标签（BatchLabel）](BatchLabel-Final/README.md)
- [按键拖拽多选框（BatchSelect）](BatchSelect-Final/README.md)
- [极速读档（FastLoad）](FastLoad/)
- [回来吧，水商！](WaterMerchant-Demo/README.md)
- [伪人数量保持](AugPresenceGuard-Final/README.md)
- [CustomerCreditBoost](CustomerCreditBoost-Final/README.md)
- [QuickCounter](QuickCounter-Final/README.md)
- [QuickSell](QuickSell/README.md)
- [更好的库存排序](SmartInventoryArrange-Final/README.md)
- [地下交易材料单](UndergroundExchangeAssistant/README.md)
- [水箱液位显示](WaterTankLevel/README.md)

各项目的清单与说明记载对应版本；本地源码可能包含尚未部署或尚未完成实机验证的更新。

| 目录 | 说明 |
| --- | --- |
| [`docs/`](docs/README.md) | 通用开发资料，含 API 签名快照。 |
| [`QuickCounter/`](QuickCounter/README.md) | Demo 版柜台快捷键项目与发布记录。 |
| [`BlackMarketRescue/`](BlackMarketRescue/README.md) | **BlackMarketRescue** 源码，黑市交换后自动把垃圾桶物品搬回柜台。 |
| [`AquaSense/`](AquaSense/AquaSense.cs) | Demo 版 AquaSense 源码。 |
| [`release/`](release/) | Demo 版 AquaSense 和 BlackMarketRescue 的历史发布资料。 |

正式版项目可从各 `.csproj` 查看依赖与游戏安装路径参数。历史反编译参考快照的查阅方式见[仓库 README](../README.md#工作区文件)。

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
