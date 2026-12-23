# 构建与测试 · Build and test

[简体中文](../README.md) · [English](../README.en.md)

## 项目结构

| 目录 | 内容 |
| --- | --- |
| `src/` | WPF 应用入口、程序集配置和项目文件 |
| `src/UI/` | 主窗口、状态条、用量面板、压缩交互和托盘 |
| `src/Codex/` | 本地会话读取、账户查询、配置和命令填入 |
| `src/Windows/` | 窗口识别、缩放、定位、面板避让和启动联动 |
| `src/Assets/` | 应用图标和 Windows 清单 |
| `tests/` | 测试入口和与源码对应的 UI、Codex、Windows 测试 |
| `.agents/plugins/`、`plugins/context-card/` | 可选插件的市场索引、清单、启动钩子和技能 |
| `docs/` | 使用指南、随包说明和 `images/` 下的截图 |
| `scripts/` | 发行包文件清单和 ZIP 生成脚本 |
| `artifacts/` | 本地生成的程序、测试文件和发行包，Git 忽略该目录 |

## 本地运行 · Run locally

在 Windows x64 安装 .NET 10 SDK，从仓库根目录执行以下命令。更新前先从托盘退出运行中的同路径程序。

Run these commands from the repository root on Windows x64 with the .NET 10 SDK. Quit any running copy at the same path before rebuilding.

```powershell
.\build.ps1
.\artifacts\app\CodexCockpit.exe
```

默认构建运行会话、RPC、状态条和缩放测试，生成依赖 .NET 10 桌面运行时的单文件程序。可用 `-Artifacts` 指定独立输出目录。主程序支持 `--status` 查看状态、`--quit` 退出以及 `--open-codex` 联合启动。

The default build runs the core tests and produces a single executable that requires the .NET 10 Desktop Runtime. Use `-Artifacts` for a separate output directory. The app accepts `--status`, `--quit` and `--open-codex`.

## 发行包 · Packages

```powershell
.\build.ps1 -Package
```

打包时额外运行托盘、提问卡、模型选择器及离屏输入测试。测试使用模拟数据，不改写真实 Codex 会话或设置。可单独运行测试程序并传入 `--validate-launch`，只验证启动任务定义和本机激活记录，不安装任务。

Packaging also tests the Windows tray, question panels, model picker and command insertion using fixtures. The optional `--validate-launch` test checks the task definition and activation records without installing a task.

| `artifacts/packages/` | 用途 · Purpose |
| --- | --- |
| `CodexCockpit-v<VERSION>-win-x64.zip` | 桌面主程序、使用说明和许可证。Desktop executable, instructions and licenses. |
| `CodexCockpit-v<VERSION>-plugin.zip` | 完整本地插件市场，包含插件自己的程序。Standalone local marketplace with its own copy of the executable. |

版本号来自 `src/CodexCockpit.csproj`。发布前同步插件清单和中英文首页的下载链接。脚本会核对程序、项目、插件的版本和许可证副本。

Before releasing, update the version in `src/CodexCockpit.csproj`, the plugin manifest and the download links in both READMEs. Packaging checks the executable, project and plugin versions and verifies the license copies.
