**简体中文** · [English](README.en.md)

# Codex Cockpit

Codex Cockpit 是我自己为 Windows 版 Codex 做的一款状态条。写代码时，我想一眼看清当前会话用了多少上下文、账户额度什么时候重置，又不想让工具一直占着屏幕。

状态条与输入框等宽，跟随 Codex 切换深浅外观。左侧显示上下文占用和短进度条，右侧显示已用额度和重置倒计时。点开可查看两档额度，也可以隐藏到系统托盘，不占底部任务栏。

**[下载 Windows x64 版](https://github.com/Yindfeng/codex-cockpit/releases/latest)** · [操作演示](#操作演示) · [开始使用](#开始使用) · [反馈问题](https://github.com/Yindfeng/codex-cockpit/issues)

![深色状态条](docs/dark.png)

图中两个数字都是**已用比例**。左边的 27% 属于当前会话，右边的 20% 是整个账户本周已用的额度。

## 操作演示

https://github.com/user-attachments/assets/4271f51c-bd87-459e-8d9a-d6e456c826fe

## 开始使用

1. 下载 [Windows x64 发行包](https://github.com/Yindfeng/codex-cockpit/releases/latest)，解压到固定位置。
2. 打开 Codex 桌面端，再双击 `CodexCockpit.exe`。状态条会出现在输入框上方，系统托盘中的数字代表上下文占用百分比。找不到图标时可查看右下角的 **∧**。
3. 想让它以后跟着 Codex 一起打开，在状态条的 **设置** 菜单或托盘图标的右键菜单打开 **随 Codex 启动**。默认关闭，随时可以在同一处取消。

需要 Windows x64、[.NET 10 桌面运行时](https://dotnet.microsoft.com/download/dotnet/10.0) 和有本地会话记录的 Codex 桌面端。账户查询和配置需要桌面版附带的 CLI 或 PATH 中的 `codex.exe`。可直接运行，无需安装插件。

## 随 Codex 启动

开启后，Windows 在当前用户成功打开 Codex 时启动状态条。这个功能不添加开机或登录启动项。关闭最后一个 Codex 窗口后，状态条和图标立即隐藏，约 3 秒后程序退出。正在操作时会等待操作结束。单独运行状态条时，若 25 秒内没有检测到 Codex 窗口，程序也会退出。

- 适用于从开始菜单等入口激活的 Windows 打包版 Codex。启用时会检查当前用户已有的 Codex 激活记录，并创建名为 `Codex Cockpit - <用户 SID>` 的[事件触发任务](https://learn.microsoft.com/en-us/windows/win32/taskschd/eventtrigger-subscription)。仅匹配 `Microsoft-Windows-TWinUI/Operational` 中应用 ID 为 `OpenAI.Codex_2p2nqsd0c76g0!App`、结果成功的 1621 事件。任务以当前登录用户的普通权限运行。关闭开关会删除该任务。
- 直接运行应用内部的可执行文件、从后台恢复或其他安装渠道可能不产生这个事件。若系统没有对应事件或禁止创建任务，可按提示自行选择创建 **Codex + Cockpit** 桌面快捷方式，之后从这个快捷方式同时打开两者。该方式需要已安装上述打包版。也可使用下方的会话插件。
- 移动或删除程序前，请先关闭开关并退出。如果曾用 v1.1.0 开启过「登录后自动运行」，请在旧版中先取消，或在 `shell:startup` 里删除旧的 `Codex Cockpit.lnk`。新版不接管旧快捷方式。

## 收起、归位和锁定

![浅色状态条](docs/light.png)

- 点击状态条最右侧的下箭头，收起后仅显示上下文百分比。点一下数字即可展开。也可以右键选择 **收起为小标签** 或 **隐藏到托盘**。
- 分屏或缩小窗口时，输入框宽度低于 350 个逻辑像素会自动收起，恢复到 362 及以上会自动展开。手动收起后，拉宽窗口仍会保留小标签。
- 解锁后拖动状态条中间的空白处可临时移动。双击空白处或在设置中选择 **一键对齐输入框** 即可归位。
- 选择 **锁定位置** 可防止误拖，再点一次即可解锁。锁定状态会保留，收起、归位和窗口自适应仍可用。
- 检测到切换聊天、打开分屏、改变侧栏宽度、移动窗口或更换显示器时，会重新对齐。输入框只因换行而变高时保留拖动位置。重启后按当前窗口重新定位，不沿用旧版保存的坐标。

![收起后的上下文百分比](docs/tab.png)

## 显示规则

- Codex 回到前台时自动展开，切到其他程序时默认收起状态条。最小化后隐藏状态条和图标，暂停会话和额度轮询，恢复窗口时自动显示。
- 检测到 Codex 的提问卡片时，长条、小标签和详情面板会暂时隐藏，留出回答区和发送按钮。提问结束后恢复原来的显示模式。识别依赖 Windows 辅助功能提供的控件和输入框位置。
- 打开 Codex 的模型选择器后，状态条临时隐藏，方便调整推理强度或切换模型。关闭面板后恢复到原位置。托盘图标仍可用，手动隐藏的状态条不会自动展开。该功能依赖桌面端通过 Windows 辅助功能报告模型按钮的展开状态。
- 选择 **隐藏到托盘** 后，左键单击托盘里的数字图标即可恢复。若选择了 **本次隐藏图标**，再双击一次程序即可恢复。选择 **退出** 会结束本次运行，保留「随 Codex 启动」的设置。
- 默认使用 Codex 窗口上报的深浅外观，读不到时跟随 Windows。若自定义配色和窗口边框不同，可在 **设置 → 外观** 手动选择浅色或深色。
- 窗口大小、侧边栏或显示器缩放变化后，按输入框的实际边缘重新定位。宽度不足时缩短进度条、隐藏倒计时和次要操作，窄窗口里保留两个指标的名称与读数。输入框上方没有足够空间时暂时隐藏。

以下为示例数据。左边的托盘数字代表 27%，右侧是窄窗口模式。

<img src="docs/badge27.png" width="44" alt="托盘图标">　<img src="docs/width350.png" width="350" alt="窄窗口模式">

<img src="docs/menu.png" width="250" alt="托盘菜单">

## 状态条

| 位置 | 操作和读数 |
| --- | --- |
| 上下文 | 显示上下文占比、已用 token 数与窗口容量。点容量旁的箭头可查看自动压缩配置。详情进度条上的竖线表示已保存的阈值，当前会话可能仍在使用旧值。 |
| 额度已用 | weekly 表示每周已用，没有周额度时显示短周期已用。双环外圈是额度占比，内圈是周期已过时间。点开可查看两档额度及重置时间。 |
| 填入 /compact | 上下文低于 60% 时，点进度条末端的双箭头后，3 秒内再点一次勾号。达到 60% 后点一次即可。详情中的按钮始终单击填入。 |
| 切换会话 | 默认跟随窗口，在用量详情或右键菜单中可以固定要查看的会话。固定只影响用量显示，命令始终填入当前窗口。 |
| 设置 | 可调整自动压缩阈值、收起状态条、锁定位置、切换外观或隐藏到托盘。 |

![用量详情](docs/expanded.png)

状态条是独立的浮动窗口，不修改 Codex 的应用文件。它通过 Windows 辅助功能查找编辑器边界、模型选择按钮和工具栏会话标题。桌面端布局变化或多窗口可能影响匹配。无法定位输入框时按窗口位置估算，可能覆盖少量聊天区域，可拖动或收起。

## 用量与操作边界

- 从 `CODEX_HOME` 或 `%USERPROFILE%\.codex` 读取会话索引和本地 `sessions` 下的 JSONL。会话列表最多显示 80 个近期主会话，排除归档、子代理和压缩存档。每两秒检查变化，缺失时显示「无数据」。
- 上下文估算取 `last_token_usage.total_tokens / model_context_window`。这是最近一次请求的快照，和客户端实时估计可能略有差异。模型窗口始终是分母。
- 优先使用本地额度事件，必要时通过 [Codex App Server](https://developers.openai.com/codex/app-server/) 查询账户额度。旧数据会变灰。应用不读取登录令牌，不把会话发往第三方，不另设统计服务。
- 点 **填入 /compact** 后，请在 Codex 内确认压缩命令。工具只填入文字，不会自动发送、选择菜单或调用压缩接口。执行压缩会用摘要替代部分上下文，可能消耗额度。
- 输入框已有草稿或附件时会保留原内容。如果 Codex 没有提供可写的辅助功能接口，请手动输入 `/compact`。
- 阈值需确认后才会调用 Codex 的配置接口更改用户级 [model_auto_compact_token_limit](https://developers.openai.com/codex/config-reference/)，可能影响其他模型。已加载的会话可能要重新打开。项目覆盖、计数范围和模型策略会影响实际压缩时机。没有提供强制关闭压缩的选项。
- 本地显示偏好保存在 `%LOCALAPPDATA%\CodexCockpit\preferences.json`。退出程序即可停止读取。删除程序不会自动撤销你主动保存的 Codex 阈值。

## 可选的 Codex 插件

这个可选插件在本地 Codex 会话启动或恢复时运行，和「随 Codex 启动」开关相互独立。只需打开桌面端时联动的用户可以跳过本节。下载完整源码并构建，或使用发行包内的 `marketplace` 目录。将市场目录放在固定位置，在包含 `.agents` 和 `plugins` 的目录执行以下命令。

```powershell
codex plugin marketplace add .
codex plugin add context-card@codex-cockpit-local
```

在桌面端的「设置 → Hooks」或 CLI 的 `/hooks` 审核 [SessionStart 钩子](https://developers.openai.com/codex/hooks/)。只有你信任后，它才会尝试启动托盘程序。重复启动不会打开多个实例。也可用插件的 `context-card` 技能固定当前会话。卸载插件可执行 `codex plugin remove context-card@codex-cockpit-local`。

## 本地开发

需要 Windows x64 与 .NET 10 SDK。在项目根目录运行以下命令。

```powershell
.\build.ps1
.\artifacts\bin\Cockpit.Tests\release\Cockpit.Tests.exe --tray-test --picker-test --menu-test
.\plugins\context-card\CodexCockpit.exe
```

构建脚本执行合成会话、RPC 协议、界面渲染及托盘图标测试，并发布依赖桌面运行时的单文件程序。`--tray-test` 额外验证 Windows 原生窗口标志、连续缩放、自动显示、手动隐藏、恢复及退出。`--picker-test` 在屏幕外用模拟控件检查 Windows 辅助功能是否报告模型菜单的开合。`--menu-test` 使用离屏文本框检查命令只填入一次且不触发发送。测试使用模拟数据，不改写真实 Codex 配置或会话。

附加参数 `--validate-launch` 会让测试程序调用 Windows [只验证任务定义](https://learn.microsoft.com/en-us/windows/win32/taskschd/taskfolder-registertaskdefinition)，并检查本机能否匹配 Codex 激活记录。测试不会安装任务。

主程序的 `--status` 输出本机诊断信息，`--quit` 请求已有实例退出，`--open-codex` 同时打开打包版 Codex 与状态条。更新前请先退出旧版。

## 许可证

本项目采用 [MIT 许可证](LICENSE)。第三方内容的版权和许可见[第三方声明](THIRD_PARTY_NOTICES.txt)。
