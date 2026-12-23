# Codex Cockpit

[English](README.en.md) · [下载 Windows x64 版](https://github.com/Yindfeng/codex-cockpit/releases/download/v1.6.0/CodexCockpit-v1.6.0-win-x64.zip) · [操作演示](#操作演示) · [使用指南](docs/guide.md)

在 Windows 版 Codex 输入框上方，用一行看清当前对话占了多少上下文、本周额度用了多少、还要多久重置。

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/dark.png">
  <img src="docs/images/light.png" alt="上下文已用 27%，本周额度已用 20%，还有 4 天 21 小时重置">
</picture>

## 读懂这一行

| 状态条 | 含义与操作 |
| --- | --- |
| **27%** · `135.2k / 500k` | 当前对话已用 135.2k 个 token，占模型窗口的 27%。点容量旁的箭头可调整自动压缩阈值。 |
| 短进度条与双箭头 | 点双箭头在空输入框填入 `/compact`。用量低于 60% 时，需在 3 秒内再点一次勾号。命令由你确认发送。 |
| **weekly 20%** · `↻ 4d 21h` | 本周账户额度已用 20%，还有 4 天 21 小时重置。外环是已用额度，内环是已过时间。点开查看两档额度。 |
| **⌄** | 收起为一个上下文百分比。点数字展开。 |

<img src="docs/images/tab.png" width="70" alt="收起后只显示 27% 和展开箭头">

分屏变窄时自动收起。检测到提问卡片或模型选择器时，状态条会暂时让开。右键可隐藏到系统托盘，点托盘数字即可恢复。

## 安装

1. 准备 Windows x64、Codex 桌面版和 [.NET 10 桌面运行时](https://dotnet.microsoft.com/download/dotnet/10.0)。
2. 下载[主程序 ZIP](https://github.com/Yindfeng/codex-cockpit/releases/download/v1.6.0/CodexCockpit-v1.6.0-win-x64.zip)，解压到固定目录。打开 Codex，再双击 `CodexCockpit.exe`。
3. 想让它每次跟着 Codex 打开，右键状态条，勾选 **随 Codex 启动**。关闭最后一个 Codex 窗口后，程序会自动退出。

日常使用只需主程序。[会话插件](docs/guide.md#可选的-codex-插件)供需要在启动或恢复会话时运行的用户单独安装。

## 操作演示

https://github.com/user-attachments/assets/4271f51c-bd87-459e-8d9a-d6e456c826fe

## 数据与隐私

Cockpit 是独立的 Windows 工具。它读取本机 Codex 会话用量，必要时通过 Codex 查询账户额度。它不上传对话，也不修改 Codex 应用文件。[查看数据来源及配置说明](docs/guide.md#用量与操作边界)

[构建与测试](docs/development.md) · [反馈问题](https://github.com/Yindfeng/codex-cockpit/issues) · [MIT 许可证](LICENSE) · [第三方声明](THIRD_PARTY_NOTICES.txt)
