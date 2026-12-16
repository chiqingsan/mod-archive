# 游戏模组源码归档

这里收录各游戏的模组源码、开发文档、预览图和发布记录。构建、安装和兼容版本见对应项目说明。

| 游戏 | 项目入口 |
| --- | --- |
| 深空当铺（Probably Stolen） | [模组目录与开发文档](Probably%20Stolen/README.md) |
| 潜水员戴夫（Dave the Diver） | [Dave QoL Pack](Dave%20the%20Diver/README.md) |
| 逃离鸭科夫（Escape from Duckov） | [更好的搜索显示](Escape%20from%20Duckov/LootRarityMarker/README.md)、[爆头回弹](Escape%20from%20Duckov/HeadshotBulletRefund/README.md) |
| 觅长生 | [地图增强修复](觅长生/MapEnhanced-Fixed/README.md)、[声望商店](觅长生/ShengWangShop/README.md)、[自然悟道](觅长生/ZiranWuDao/README.md)、[NextMoreCommands 闪退修复](觅长生/NmcFungusFix/README.md)、[交易修复](觅长生/TradeFix/) |
| 天国：拯救 II（Kingdom Come Deliverance II） | [Loot Beacon HUD](Kingdom%20Come%20Deliverance%20II/LootBeacon%20HUD/) |
| World Apart | [Infinite Needle 模组](world%20apart/infinite_needle/)、[开发笔记](world%20apart/NOTES.md) |

## 构建和验证

- **C# 项目**：按项目说明准备游戏或加载器依赖，用对应的 `.csproj` 构建 Release。游戏目录与程序集路径的参数以各项目为准。深空当铺的 `*.Tests` 离线测试通常可用 `dotnet run --project <测试项目路径> -c Release` 执行。
- **Loot Beacon HUD**：用 Python 将 Lua 脚本打包。`build.py` 和 `build_classic.py` 接收原模组目录和输出 ZIP 路径；`build_living.py` 还需要 `--tables` 指向游戏的 `Data/Tables.pak`。各脚本会核对输入包版本。
- **Infinite Needle**：由 `mod.json` 和 `tables/*.patch.json` 组成，无需编译 DLL。

开发和发布流程见 [Mod 开发要求](MOD_DEVELOPMENT.md) 与 [Steam 创意工坊流程](Probably%20Stolen/WorkshopUpload/README.md)。源码仓库中的发布记录可用于追溯版本。安装时按项目说明准备完整文件，包括所需的清单和资源。

## 工作区文件

- 源码、测试、模组清单和发布资料跟随对应项目。
- 构建输出、临时分析文件、存档和部署备份适合保存在本机。清理前先确认有需要的备份和发布包仍可恢复。
- 2026-11-24 整理前的反编译参考快照可从 Git 历史中的 `833a191` 查阅。水塔实验项目仍随工程提供构建所需资源。
