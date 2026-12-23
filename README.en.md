# Codex Cockpit

[简体中文](README.md) · [Download for Windows x64](https://github.com/Yindfeng/codex-cockpit/releases/download/v1.6.0/CodexCockpit-v1.6.0-win-x64.zip) · [Demo](#demo) · [User guide](docs/guide.en.md)

One line above the Codex prompt shows how much context this chat uses, how much of your weekly allowance you’ve spent, and when it resets.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/dark.png">
  <img src="docs/images/light.png" alt="27% of the context window used, 20% of the weekly allowance used, reset in 4 days and 21 hours">
</picture>

## Read the bar

| On the bar | What it means |
| --- | --- |
| **27%** · `135.2k / 500k` | This conversation uses 135.2k tokens out of a 500k context window. Click the capacity dropdown to adjust the auto-compaction threshold. |
| Progress bar and arrows | Click the arrows to insert `/compact` into an empty prompt. Below 60%, click the check mark within three seconds to confirm insertion. You send the command yourself. |
| **weekly 20%** · `↻ 4d 21h` | You’ve used 20% of your weekly allowance. It resets in 4 days and 21 hours. The outer ring shows usage and the inner ring shows elapsed time. Click for both usage windows. |
| **⌄** | Fold the bar into a single context percentage. Click the number to expand. |

<img src="docs/images/tab.png" width="70" alt="Folded tab showing 27% and an up arrow">

The bar folds when the prompt gets narrow and hides when it detects a question panel or the model picker. Right-click to hide it in the system tray. Click the tray number to bring it back.

## Install

1. You need Windows x64, the Codex desktop app and the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0).
2. Extract the [desktop ZIP](https://github.com/Yindfeng/codex-cockpit/releases/download/v1.6.0/CodexCockpit-v1.6.0-win-x64.zip) to a permanent folder. Open Codex and run `CodexCockpit.exe`.
3. To launch Cockpit with Codex, right-click the bar and select **随 Codex 启动**. Cockpit exits after the last Codex window closes.

The interface is in Simplified Chinese. The desktop app works on its own. The separate [session plugin](docs/guide.en.md#startup-options) can launch it when a session starts or resumes.

## Demo

https://github.com/user-attachments/assets/4271f51c-bd87-459e-8d9a-d6e456c826fe

## Data and privacy

Cockpit is an independent Windows tool. It reads local session usage and can query account limits through Codex. It leaves Codex application files untouched and does not upload conversations. [Data and settings](docs/guide.en.md#local-data-and-settings)

[Build and test](docs/development.md) · [Report an issue](https://github.com/Yindfeng/codex-cockpit/issues) · [MIT license](LICENSE) · [Third-party notices](THIRD_PARTY_NOTICES.txt)
