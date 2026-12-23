# Codex Cockpit user guide

[Home](../README.en.md) · [简体中文](guide.md) · [Build and test](development.md)

## Install and update

Follow the [setup instructions](../README.en.md#install) for your first installation. To update, quit Cockpit from its tray menu and extract the new package to the same location. Keeping the executable path unchanged preserves existing launch shortcuts.

## Read the bar

<img src="images/expanded.png" width="534" alt="Usage details showing context at 135,200 of 500,000 tokens, weekly usage at 20%, and five-hour usage at 46%">

| Control | What it does |
| --- | --- |
| **上下文** · Context | Shows the share of the model's context window used by the last request. Click the capacity dropdown to choose an auto-compaction threshold. The vertical mark in the details panel shows the saved setting. An open session may still use the previous value. |
| **weekly** · Weekly usage | The outer ring shows how much of the allowance you’ve used. The inner ring shows how much of the period has elapsed. If weekly data is unavailable, the bar shows the shorter usage window. Click to see reset times. |
| **切换会话** · Switch session | Pins the display to a session. By default, Cockpit follows the active Codex window. |
| **填入 /compact** · Insert command | Below 60% context usage, click the arrows at the end of the bar, then click the check mark within three seconds. At 60% or above, click once. The details panel always takes one click. Review and send `/compact` in Codex yourself. |

**Pinning only changes the displayed session.** The command always goes to the active Codex window. Existing drafts and attachments stay in place. If Windows cannot write to the prompt, type `/compact` yourself. Compaction summarizes earlier context and can consume account allowance.

### Make room for your conversation

![Light theme](images/light.png)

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

To start on session creation or resume, use the optional plugin. Download the separate `-plugin.zip` asset from [Releases](https://github.com/Yindfeng/codex-cockpit/releases/latest) or build it with `./build.ps1 -Package`. Extract the ZIP to a permanent folder. From the folder containing `.agents` and `plugins`, run the following commands.

```powershell
codex plugin marketplace add .
codex plugin add context-card@codex-cockpit-local
```

Review the [SessionStart hook](https://developers.openai.com/codex/hooks/) in **Settings → Hooks** or with `/hooks` in the CLI. It runs only after you trust it. The plugin's `context-card` skill can pin the current session. Remove the plugin with `codex plugin remove context-card@codex-cockpit-local`.

</details>
