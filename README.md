# Codex Cockpit

在 Windows 系统托盘查看 Codex 当前会话的上下文占用。深紫色图标里的数字是百分比，外环表示占用进度。默认只显示图标，展开状态条也不会占用底部任务栏。

<img src="docs/badge27.png" width="44" alt="托盘图标示例，已用 27%">

## 开始使用

1. 下载 [Windows x64 发行包](https://github.com/Yindfeng/codex-cockpit/releases/latest)，解压后双击 `CodexCockpit.exe`。
2. 在右下角通知区域或 **∧** 里找到紫色数字图标。没有会话数据时显示短横线。
3. 悬停查看上下文、额度和重置倒计时。单击展开状态条，再点一次收起。右键选择 **隐藏图标** 或 **退出**。隐藏图标后，重新运行同一个程序即可恢复。

需要 Windows x64、[.NET 10 桌面运行时](https://dotnet.microsoft.com/download/dotnet/10.0) 和有本地会话记录的 Codex。使用账户查询、配置和手动压缩功能时需要 Codex 桌面版附带的 CLI 或 PATH 中的 `codex.exe`。可直接运行，无需安装插件，没有注册开机启动。

以下预览使用示例数据。

<img src="docs/menu.png" width="250" alt="深紫色托盘菜单，含显示状态条、隐藏图标、退出">

![深紫色状态条](docs/dark.png)

![浅紫色状态条](docs/light.png)

## 状态条

| 位置 | 操作和读数 |
| --- | --- |
| 左侧百分比 | 显示最近一次会话上下文用量。点击查看模型、剩余 tokens，或固定一个会话。 |
| 模型窗口下拉框 | 查看和更改自动压缩阈值。窗口足够大时提供 400k、500k 和 600k，较小时按窗口的约 50%、70% 和 85% 计算。选「自动」可恢复默认值。 |
| 进度条和圆形按钮 | 竖线标记自定义阈值。占用低于 60% 时在 3 秒内再次点击确认，达到 60% 后单击即可压缩。正在运行的会话会禁用按钮。 |
| 中间状态 | 优先匹配当前窗口中唯一同名的本地会话。匹配不到时显示「最近活动」，压缩前另行核对会话。固定会话仅在本次运行有效。 |
| 右侧双环 | 外环是额度用量，内环是周期已过时间。优先显示周额度，没有周额度时使用短周期。点击可刷新。 |
| 更多菜单 | 可切换深浅主题、跟随输入框、始终置顶或隐藏到托盘。拖动空白处自由摆放，双击空白处恢复跟随。 |

状态条是独立的浮动窗口，不修改 Codex 的应用文件。它通过 Windows 辅助功能查找编辑器边界和工具栏会话标题。桌面端布局变化或多窗口可能影响匹配。无法定位输入框时按窗口位置估算，可能覆盖少量聊天区域，可拖动或收起。

## 用量与操作边界

- 从 `CODEX_HOME` 或 `%USERPROFILE%\.codex` 读取会话索引和本地 `sessions` 下的 JSONL。会话列表最多显示 80 个近期主会话，排除归档、子代理和压缩存档。每两秒检查变化，不可用时显示「—」。
- 上下文估算取 `last_token_usage.total_tokens / model_context_window`。这是最近一次请求的快照，和客户端实时估计可能略有差异。模型窗口始终是分母。
- 优先使用本地额度事件，必要时通过 [Codex App Server](https://developers.openai.com/codex/app-server/) 查询账户额度。旧数据会变灰。应用不读取登录令牌，不把会话发往第三方，不另设统计服务。
- 压缩通过 `thread/compact/start` 提交，会用到模型并可能消耗额度。仅在收到成功事件后提示完成。桌面版独占会话时，可点「复制 /compact」并在原会话中发送。程序不会强制解锁或替你发送消息。
- 阈值需确认后才会调用 Codex 的配置接口更改用户级 [model_auto_compact_token_limit](https://developers.openai.com/codex/config-reference/)，可能影响其他模型。已加载的会话可能要重新打开。项目覆盖、计数范围和模型策略会影响实际压缩时机。没有提供强制关闭压缩的选项。
- 本地显示偏好保存在 `%LOCALAPPDATA%\CodexCockpit\preferences.json`。退出程序即可停止读取。删除程序不会自动撤销你主动保存的 Codex 阈值。

## 可选的 Codex 插件

仅想手动打开托盘图标时，跳过本节。若希望在本地 Codex 会话启动或恢复时自动打开，可下载下方完整源码并构建，或使用发行包内的 `marketplace` 目录。将市场目录放在固定位置，在包含 `.agents` 和 `plugins` 的目录执行以下命令。

```powershell
codex plugin marketplace add .
codex plugin add context-card@codex-cockpit-local
```

在桌面端的「设置 → Hooks」或 CLI 的 `/hooks` 审核 [SessionStart 钩子](https://developers.openai.com/codex/hooks/)。只有你信任后，它才会尝试启动托盘程序。重复启动不会打开多个实例。也可用插件的 `context-card` 技能固定当前会话。卸载插件可执行 `codex plugin remove context-card@codex-cockpit-local`。

## 本地开发

需要 Windows x64 与 .NET 10 SDK。在项目根目录运行以下命令。

```powershell
.\build.ps1
.\artifacts\bin\Cockpit.Tests\release\Cockpit.Tests.exe --tray-test
.\plugins\context-card\CodexCockpit.exe
```

构建脚本执行合成会话、RPC 协议、界面渲染及托盘图标测试，并发布依赖桌面运行时的单文件程序。`--tray-test` 额外验证 Windows 原生窗口标志、显示、隐藏、恢复及退出。测试使用模拟数据，不改写真实 Codex 配置或会话。

## 来源

参考 [Nongfsq/frank-claude-cockpit](https://github.com/Nongfsq/frank-claude-cockpit/tree/0a8eeb4bd98f413b9ddd3a9accfbfedc78b6c67e) 的上下文卡片交互和图形设计，用 C# 与 WPF 为 Codex 重新实现。保留原项目 [MIT 许可](LICENSE)。独立开发，与 OpenAI 和 Anthropic 均无官方关联。
