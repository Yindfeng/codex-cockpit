---
name: context-card
description: 在 Windows 本地电脑打开 Codex Cockpit 上下文状态条，或将它固定到本次会话。仅当用户明确要求打开状态条或固定会话时使用。
---

在 Windows 上，依据此文件的真实位置确定插件根目录，位于 `skills/context-card` 上两级。检查该目录下的 `CodexCockpit.exe` 存在。使用 PowerShell 的 `Start-Process -FilePath` 打开这个独立的图形程序。用户要求固定当前对话时，先验证 `$env:CODEX_THREAD_ID` 是有效 GUID，再传入 `-ArgumentList @('--thread', $env:CODEX_THREAD_ID)`。未指定固定时不带参数。程序已运行时会唤起现有窗口。

如果未找到程序，提示用户从完整 Windows 发行包打开，或运行源码根目录下的 `build.ps1`。不要自动更改 Codex 配置、压缩会话或接受钩子信任。
