# 工作区记忆

## 模组设置界面（硬性）

- 设置窗口只暴露玩家看得懂、改得对的选项：开关、滑条、下拉、明确的键值。
- **内部状态不得做成配置条目**（序列化数据、缓存、哈希、原始 blob 等）。ModConfig 只有 bool / 数字 / 字符串 / 枚举四种渲染方式，字符串条目一律渲染成可编辑输入框工具 → 把内部数据注册成条目，等于把一段没人看得懂的原始串摆给玩家改。
- 需要让玩家操作内部状态时，只提供受控动作：例如 bool 型「清除已记住的标签」，勾选后点「应用」即清空并自动复位；不要给编辑入口。
- 需要持久化但不该暴露的内部数据，写进 ModConfig 的原始键值表（`rawValues` 里的未注册键，经 `ModReflect.Get` 取到表再 `Save()`），不注册成条目就不会出现在设置窗口；仍然不新增文件权限。
- 评审检查项：新增配置项前先问「玩家能不能看懂并安全修改它」。不能 → 改成清除/重置开关，或者干脆不暴露。

## 上传与发布（硬性）

- 上传 Steam 工坊（`workshop_build_item`）或任何对外发布，必须由用户在当次对话中明确许可（例如“上传吧”）。
- 不得因为此前授权过、任务描述里提到“重传/更新工坊”、或用户同意了某项改动，就推断为上传授权。
- 改完代码后默认构建、测试并报告结果。地下交易材料单和戴夫便利功能包的本机部署遵循下方自动部署规则。对外上传仍需当次明确许可。
- **地下交易材料单（UndergroundExchangeAssistant）本机自动部署**：修改完成且 Release 构建和回归测试通过后，游戏已退出就按下方本地更新规则自动备份、部署并核验，无需再次确认。游戏运行时等它退出，不强退或覆盖。用户明确要求跳过部署时按其要求执行。仅限本机 Mods 目录。
- 上传前先说明待上传内容（版本号、DLL 哈希、manifest 权限、VDF 是否只含 appid/publishedfileid/contentfolder），等用户确认后再执行。
- 其他模组的本机部署仍需用户明确授权。
- **戴夫便利功能包（Dave QoL Pack）本机自动部署**：修改完成且 Release 构建通过后，只要游戏已退出，就直接备份并部署主 DLL 和简体中文资源 DLL，再核对版本与 SHA-256。游戏运行时等它退出，不强退或覆盖运行中的插件。用户当次明确要求跳过部署时按其要求执行。此授权仅适用于本机 BepInEx 安装。
- 反面案例：2026-10-31 用户只选择了“移除诊断写盘和 files 权限”，未授权发布，却自行上传了 1.2.1 到工坊。此类推断一律不允许。

## 本地更新（硬性）

- 本地 Mods 目录更新时，除 DLL 外还要同步更新 manifest.xml、preview.png 等随包文件，保持与项目/发布内容一致；不要只替换 DLL。
- 更新前备份被覆盖的文件；更新后核对：DLL 哈希、manifest 的 `<ModVersion>` 与 `<Capability>`、preview.png 哈希。
- 本地目录结构参照其他 mod：`DLL + manifest.xml + preview.png` 三件套，不额外放置无关文件（备份文件除外）。
- 备份文件不要留在 Mods 模组目录内：游戏模组扫描会把目录里的 `.dll.bak` 等可执行内容判为未声明 payload 并弹出“未通过模组扫描检查”。备份统一放到 Mods 之外的目录，例如 `D:\code\mod\Probably Stolen\SmartInventoryArrange-Final\deploy-backups\`。

## 反射与能力声明（硬性）

- **禁止外部反射**：不要对游戏/引擎/其它模组的类型调用 `System.Reflection`、`AccessTools`、`Traverse`、`Type.GetMethod/GetField`、`Activator` 等。模组扫描器会把这类调用判为 `reflection-external`：manifest 不声明就被拒绝加载，声明了就是多要一项越权能力。
- 访问游戏内部成员、定位 Harmony 补丁目标，一律用游戏官方 `ModReflect`（`Target` / `Get` / `Set` / `Call` / `CallStatic` / `StaticMethod` / `FindType` 等）。它由游戏提供、扫描规则放行，不需要声明任何能力。
- 自己程序集内部的反射（读本 mod 自己类型上的成员）不受限制。
- manifest 默认保持 `<Capabilities />` 为空；不得为了省事补 `reflection-external` 或其它能力。
- 某个功能确实只能用外部反射完成时：先停下说明原因、影响和替代方案，得到明确同意后再写代码；禁止先写后报，也禁止"部署时再说"。
- 收尾检查：搜索源码确认没有 `AccessTools|Traverse|System.Reflection|GetMethod(|GetField(|Invoke(` 的外部调用；构建后确认 manifest 没有能力声明。参考实现：`BatchLabel-Final/README.md` 的 1.0.4 说明。
