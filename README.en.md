[简体中文](README.md) · **English**

# Codex Cockpit

See how much context a conversation has used and when your account limits reset, even with the Codex sidebar closed. Cockpit sits just above the prompt on Windows and follows you when you switch chats.

**[Download for Windows x64](https://github.com/Yindfeng/codex-cockpit/releases/latest)** · [Setup](#get-started) · [Demo](#see-it-in-action) · [Report an issue](https://github.com/Yindfeng/codex-cockpit/issues)

![Dark status bar showing 27% of the context window and 20% of the weekly allowance used](docs/dark.png)

The two percentages measure different things. In this example, the current chat has used **27% of its context window**. Across chats, the account has used **20% of its weekly allowance**. Both numbers show usage. Click either one to see token counts, the five-hour and weekly limits when available, and the next reset times.

## Get started

You need **Windows x64**, the Codex desktop app with a local session, and the **[.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)** for x64. Account queries and configuration use the CLI bundled with Codex or `codex.exe` on your `PATH`. This independent tool has a Simplified Chinese interface.

1. Download the ZIP ending in `win-x64.zip` from the [latest release](https://github.com/Yindfeng/codex-cockpit/releases/latest) and extract it to a folder you plan to keep.
2. Open a chat in Codex, then run `CodexCockpit.exe`. The status bar appears above the prompt. The number in the Windows system tray shows context usage. Check the **∧** menu if the icon is hidden.
3. To start Cockpit whenever you open Codex, right-click the bar and turn on **随 Codex 启动** (Start with Codex). This is optional and off by default.

## See it in action

https://github.com/user-attachments/assets/4271f51c-bd87-459e-8d9a-d6e456c826fe

## Read the bar

<img src="docs/expanded.png" width="534" alt="Usage details showing context at 135,200 of 500,000 tokens, weekly usage at 20%, and five-hour usage at 46%">

| Control | What it does |
| --- | --- |
| **上下文** · Context | Shows the share of the model's context window used by the last request. Click the capacity dropdown to choose an auto-compaction threshold. The vertical mark in the details panel shows the saved setting. An open session may still use the previous value. |
| **weekly** · Weekly usage | The outer ring shows how much of the allowance you’ve used. The inner ring shows how much of the period has elapsed. If weekly data is unavailable, the bar shows the shorter usage window. Click to see reset times. |
| **切换会话** · Switch session | Pins the display to a session. By default, Cockpit follows the active Codex window. |
| **填入 /compact** · Insert command | Below 60% context usage, click the arrows at the end of the bar, then click the check mark within three seconds. At 60% or above, click once. The details panel always takes one click. Review and send `/compact` in Codex yourself. |

**Pinning only changes the displayed session.** The command always goes to the active Codex window. Existing drafts and attachments stay in place. If Windows cannot write to the prompt, type `/compact` yourself. Compaction summarizes earlier context and can consume account allowance.

### Make room for your conversation

![Light theme](docs/light.png)

- Click the down arrow on the right to keep only the context percentage. Click the number to expand. Right-click and choose **隐藏到托盘** to hide the bar. Click the tray number to bring it back.
- When the prompt becomes narrow, the bar folds automatically. Widening the prompt restores the bar unless you folded it manually.
- Cockpit hides the bar, tab and details while it detects a question panel above the prompt. It restores your previous display mode when the question closes.
- Unlock the bar and drag the empty space in the middle to move it. Double-click that space to realign it with the prompt. **锁定位置** locks it in place.
- Cockpit follows the app's light or dark theme. It hides while the model picker is open when Windows reports that state. Minimizing Codex pauses polling.
- The overlay uses Windows accessibility information to find the prompt. If a layout change or a second window puts it in the wrong place, drag it back or use **一键对齐输入框** (Align to prompt).

### Missing or unexpected numbers?

Cockpit checks local session records every two seconds while active. **无数据** means the data is unavailable. Older account readings turn gray. If the wrong conversation appears, use **切换会话** to select it from up to 80 recent top-level sessions.

The context estimate uses `last_token_usage.total_tokens / model_context_window`. It reflects the last recorded request, so it can differ from the app's live estimate. For account limits, Cockpit prefers local events and can query the [Codex app server](https://developers.openai.com/codex/app-server/).

## Local data and settings

Cockpit runs as a separate window and leaves the Codex application files untouched. It reads the session index and JSONL files in `sessions` under `CODEX_HOME` or `%USERPROFILE%\.codex`. It has no analytics service, does not read login tokens, and does not send conversations to third parties.

Display preferences live in `%LOCALAPPDATA%\CodexCockpit\preferences.json`. Adjusting the auto-compaction threshold is a separate, confirmed change to the Codex user setting [`model_auto_compact_token_limit`](https://developers.openai.com/codex/config-reference/). This can affect other models. You may need to reopen a session. Removing Cockpit leaves that setting in place.

## Startup options

**Start with Codex** uses a Windows scheduled task triggered by activation of the packaged Codex app. The task runs as the current user. Closing the last Codex window hides Cockpit, which normally exits about three seconds later. To move or remove Cockpit, turn off **随 Codex 启动** first, then quit from the tray.

<details>
<summary>Startup troubleshooting and the optional session plugin</summary>

Launching an internal executable, restoring a background window, or using another distribution may bypass the activation event. If setup cannot find an event, launch Codex from the Start menu and try again. The optional **Codex + Cockpit** shortcut launches both apps together. If you previously enabled sign-in startup in v1.1.0, disable that option in the old version or remove the old `Codex Cockpit.lnk` from `shell:startup`.

To start on session creation or resume, use the optional plugin. From the release's `marketplace` folder or a built checkout containing `.agents` and `plugins`, run the following commands.

```powershell
codex plugin marketplace add .
codex plugin add context-card@codex-cockpit-local
```

Review the [SessionStart hook](https://developers.openai.com/codex/hooks/) in **Settings → Hooks** or with `/hooks` in the CLI. It runs only after you trust it. The plugin's `context-card` skill can pin the current session. Remove the plugin with `codex plugin remove context-card@codex-cockpit-local`.

</details>

## Build and test

Install the .NET 10 SDK on Windows x64. Run these commands from the repository root.

```powershell
.\build.ps1
.\artifacts\bin\Cockpit.Tests\release\Cockpit.Tests.exe --tray-test --picker-test --menu-test
.\plugins\context-card\CodexCockpit.exe
```

The build tests synthetic sessions, RPC, rendering, and tray icons. The additional tests cover window behavior, the model picker, and command insertion. Add `--validate-launch` to check the task definition without installing it.

The app accepts `--status` for diagnostics, `--quit` to stop the running instance, and `--open-codex` to open the packaged app alongside Cockpit. Quit Cockpit before replacing the executable.

[MIT license](LICENSE) · [Third-party notices](THIRD_PARTY_NOTICES.txt)
