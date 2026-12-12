https://github.com/user-attachments/assets/4271f51c-bd87-459e-8d9a-d6e456c826fe

# Codex Cockpit

Codex Cockpit 是我自己为 Windows 版 Codex 做的一款状态条。写代码时，我想一眼看清当前会话用了多少上下文、账户额度什么时候重置，又不想让工具一直占着屏幕。

状态条贴在输入框上方，跟随 Codex 切换浅色和深色外观。点一下就能收成百分比小标签，也可以隐藏到系统托盘，不占底部任务栏。

![浅色状态条](docs/light.png)

![深色状态条](docs/dark.png)

## 开始使用

1. 下载 [Windows x64 发行包](https://github.com/Yindfeng/codex-cockpit/releases/latest)，解压到固定位置。
2. 打开 Codex 桌面端，再双击 `CodexCockpit.exe`。状态条会出现在输入框上方，系统托盘中的数字代表上下文占用百分比。找不到图标时可查看右下角的 **∧**。
3. 想让它以后跟着 Codex 一起打开，在状态条的 **…** 菜单或托盘图标的右键菜单打开 **随 Codex 启动**。默认关闭，随时可以在同一处取消。

需要 Windows x64、[.NET 10 桌面运行时](https://dotnet.microsoft.com/download/dotnet/10.0) 和有本地会话记录的 Codex 桌面端。账户查询、配置及手动压缩需要桌面版附带的 CLI 或 PATH 中的 `codex.exe`。可直接运行，无需安装插件。

## 随 Codex 启动

开启后，Windows 在当前用户成功打开 Codex 时启动状态条。这个功能不添加开机或登录启动项。关闭最后一个 Codex 窗口后，状态条和图标立即隐藏，约 3 秒后程序退出。正在操作时会等待操作结束。单独运行状态条时，若 25 秒内没有检测到 Codex 窗口，程序也会退出。

- 适用于从开始菜单等入口激活的 Windows 打包版 Codex。启用时会检查当前用户已有的 Codex 激活记录，并创建名为 `Codex Cockpit - <用户 SID>` 的[事件触发任务](https://learn.microsoft.com/en-us/windows/win32/taskschd/eventtrigger-subscription)。仅匹配 `Microsoft-Windows-TWinUI/Operational` 中应用 ID 为 `OpenAI.Codex_2p2nqsd0c76g0!App`、结果成功的 1621 事件。任务以当前登录用户的普通权限运行。关闭开关会删除该任务。
- 直接运行应用内部的可执行文件、从后台恢复或其他安装渠道可能不产生这个事件。若系统没有对应事件或禁止创建任务，可按提示自行选择创建 **Codex + Cockpit** 桌面快捷方式，之后从这个快捷方式同时打开两者。该方式需要已安装上述打包版。也可使用下方的会话插件。
- 移动或删除程序前，请先关闭开关并退出。如果曾用 v1.1.0 开启过「登录后自动运行」，请在旧版中先取消，或在 `shell:startup` 里删除旧的 `Codex Cockpit.lnk`。新版不接管旧快捷方式。

## 收起、归位和锁定

- 点右侧的 **⌄** 将状态条收成输入框右上方的小标签，保留上下文百分比。点小标签可展开。需要完全隐藏时，在 **…** 中选择 **隐藏到托盘**。
- 拖动空白处可临时移动状态条。拖动后右侧出现蓝色准星，点一下或双击空白处即可对齐输入框。窄窗口中也可右键选择 **一键对齐输入框**。
- 在 **… → 锁定位置** 可防止误拖，再点一次即可解锁。锁定状态会保留，收起、归位和窗口自适应仍可用。
- 检测到切换聊天、打开分屏、改变侧栏宽度、移动窗口或更换显示器时，会重新对齐。输入框只因换行而变高时保留拖动位置。重启后按当前窗口重新定位，不沿用旧版保存的坐标。

<img src="docs/tab.png" width="70" alt="收起后的用量标签">

![拖动后右侧出现一键对齐按钮](docs/dragged.png)

## 显示规则

- Codex 回到前台时自动展开，切到其他程序时默认收起状态条。最小化后隐藏状态条和图标，暂停会话和额度轮询，恢复窗口时自动显示。
- 打开 Codex 的模型选择器后，状态条临时隐藏，方便调整推理强度或切换模型。关闭面板后恢复到原位置。托盘图标仍可用，手动隐藏的状态条不会自动展开。该功能依赖桌面端通过 Windows 辅助功能报告模型按钮的展开状态。
- 选择 **隐藏到托盘** 后，左键单击托盘里的数字图标即可恢复。若选择了 **本次隐藏图标**，再双击一次程序即可恢复。选择 **退出** 会结束本次运行，保留「随 Codex 启动」的设置。
- 默认使用 Codex 窗口上报的深浅外观，读不到时跟随 Windows。若自定义配色和窗口边框不同，可在 **… → 外观** 手动选择浅色或深色。
- 窗口大小、侧边栏或显示器缩放变化后，按输入框的实际边缘重新定位。宽度不足时逐步收起倒计时、会话名称和 token 数值，仍可在更多菜单中查看。输入框上方没有足够空间时暂时隐藏。

以下为示例数据。左边的托盘数字代表 27%，窄窗口示例展示接近上限时的警告颜色。

<img src="docs/badge27.png" width="44" alt="托盘图标">　<img src="docs/width350.png" width="350" alt="窄窗口模式">

<img src="docs/menu.png" width="250" alt="托盘菜单">

## 状态条

| 位置 | 操作和读数 |
| --- | --- |
| 左侧百分比 | 显示最近一次会话上下文用量。点击查看模型、剩余 tokens，或固定一个会话。 |
| 模型窗口下拉框 | 查看和更改自动压缩阈值。窗口足够大时提供 400k、500k 和 600k，较小时按窗口的约 50%、70% 和 85% 计算。选「自动」可恢复默认值。 |
| 进度条和圆形按钮 | 竖线标记自定义阈值。单击即可压缩匹配或固定的空闲会话，可能消耗额度。若仅能按最近活动推断，会先请你确认目标。正在运行或压缩时按钮不可用。 |
| 中间状态 | 优先匹配当前窗口中唯一同名的本地会话。匹配不到时显示「最近活动」，压缩前另行核对会话。固定会话持续到关闭 Codex 或退出程序。 |
| 右侧双环 | 外环是额度用量，内环是周期已过时间。优先显示周额度，没有周额度时使用短周期。点击可刷新。 |
| 更多菜单 | 可收起、锁定位置、切换主题、设置始终置顶或隐藏到托盘。 |

状态条是独立的浮动窗口，不修改 Codex 的应用文件。它通过 Windows 辅助功能查找编辑器边界、模型选择按钮和工具栏会话标题。桌面端布局变化或多窗口可能影响匹配。无法定位输入框时按窗口位置估算，可能覆盖少量聊天区域，可拖动或收起。

## 用量与操作边界

- 从 `CODEX_HOME` 或 `%USERPROFILE%\.codex` 读取会话索引和本地 `sessions` 下的 JSONL。会话列表最多显示 80 个近期主会话，排除归档、子代理和压缩存档。每两秒检查变化，不可用时显示「—」。
- 上下文估算取 `last_token_usage.total_tokens / model_context_window`。这是最近一次请求的快照，和客户端实时估计可能略有差异。模型窗口始终是分母。
- 优先使用本地额度事件，必要时通过 [Codex App Server](https://developers.openai.com/codex/app-server/) 查询账户额度。旧数据会变灰。应用不读取登录令牌，不把会话发往第三方，不另设统计服务。
- 压缩会用摘要替代部分上下文，可能消耗额度。优先通过 [Codex App Server](https://learn.chatgpt.com/docs/app-server) 的 `thread/compact/start` 提交并等待完成事件。超时或已经提交的请求不会重复发送。
- 如果载入会话时 Codex 明确报告已有写入方，程序会核对当前窗口和唯一会话标题，再通过 Windows 辅助功能尝试在空输入框中筛选并调用「压缩」或 `/compact` 菜单项。此时输入框可能短暂显示筛选文字。程序不会模拟回车或点击发送，不会强行解锁会话。检测到草稿、附件或切换窗口时会停止。只有在对应会话出现新的压缩完成事件后才会报成功。
- 如果桌面版本未暴露命令菜单、没有该命令或要求额外确认，请在原会话中查看提示。切换焦点或菜单响应异常时可能留下未发送的筛选文字。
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

构建脚本执行合成会话、RPC 协议、界面渲染及托盘图标测试，并发布依赖桌面运行时的单文件程序。`--tray-test` 额外验证 Windows 原生窗口标志、连续缩放、自动显示、手动隐藏、恢复及退出。`--picker-test` 在屏幕外用模拟控件检查 Windows 辅助功能是否报告模型菜单的开合。`--menu-test` 使用离屏窗口检查原生压缩菜单的匹配与调用。测试使用模拟数据，不改写真实 Codex 配置或会话。

附加参数 `--validate-launch` 会让测试程序调用 Windows [只验证任务定义](https://learn.microsoft.com/en-us/windows/win32/taskschd/taskfolder-registertaskdefinition)，并检查本机能否匹配 Codex 激活记录。测试不会安装任务。

主程序的 `--status` 输出本机诊断信息，`--quit` 请求已有实例退出，`--open-codex` 同时打开打包版 Codex 与状态条。更新前请先退出旧版。

## 许可证

本项目采用 [MIT 许可证](LICENSE)。第三方内容的版权和许可见[第三方声明](THIRD_PARTY_NOTICES.txt)。
