# agterm-win

An unofficial Windows port of [umputun/agterm](https://github.com/umputun/agterm), a macOS terminal for coding agents. It keeps agterm's `Workspace → Session` model and its control API. `agtermctl`, the `AGTERM_*` environment variables and the `keymap.conf` format are the same as upstream, so a script written for agterm runs here unchanged. The app runs on ConPTY, WinUI 3 and xterm.js in WebView2; the CLI is built on System.CommandLine. The agent skill is this repository's own copy of upstream's skill, adapted to Windows (see [Agent skill](#agent-skill)).

This is not a fork. agterm is a native macOS app in Swift; this repository re-implements its design and its wire contract in .NET. It is not maintained by the agterm author: report Windows bugs and requests in [this repository's issues](https://github.com/Dis1092006/agterm-win/issues), not in umputun/agterm. Read [CONTRIBUTING.md](CONTRIBUTING.md) before you send a pull request.

**Status:** early release, used daily by the author. Download a build from [Releases](https://github.com/Dis1092006/agterm-win/releases), or build it from source (see [Build from source](#build-from-source)).

## What you get

![agterm-win with three workspaces in the sidebar: Claude Code in a split session, Copilot CLI waiting for an answer, and status marks on running and finished sessions](docs/images/screenshot.png)

- **A sidebar of workspaces and sessions.** A workspace groups sessions, for example one per project, and can have its own theme and icon. A companion session sits under the session it belongs to. Flag a session to find it again.
- **Agent status in the sidebar.** It shows when Claude Code, Copilot CLI, Pi or OpenCode is working, waiting for you or done. Claude Code, Copilot CLI and Codex also get an icon before the session name. The attention list collects every session with a status, the ones waiting for you first. The dashboard shows the latest sessions of the window side by side, up to nine panes.
- **Agent sessions survive a restart.** Claude Code, Copilot CLI and Codex come back with the same conversation after agterm-win restarts, once you turn on two settings (see [Agent sessions after a restart](#agent-sessions-after-a-restart)). The output of shell panes comes back too.
- **Panes and overlays.** Split a session in two, cover it with a scratch terminal for a moment, or put a terminal or a web page over it. Alt+\` opens a quick terminal over the window. A `global-hotkey` line in `keymap.conf` opens it from any app.
- **Control from scripts and agents.** `agtermctl` creates sessions, splits panes, types into them, reads their screen, posts notifications and asks you a question in a dialog. The agent skill teaches Claude Code, Codex and Copilot CLI to use it.
- **Your own keys.** `keymap.conf` rebinds any action, adds leader sequences and custom commands, and reloads without a restart. App shortcuts stay off bare Ctrl, so Ctrl+D, Ctrl+W and Ctrl+Z reach the shell (see [Hotkeys on Windows](#hotkeys-on-windows)).
- **Text typed in the wrong keyboard layout.** Press Pause, and the last word typed in the pane is retyped in the other layout: `ghbdtn` becomes `привет`. Each further press takes one more word to the left. Shift+Pause takes the last step back.

Some of these exist only in agterm-win. [Windows-only extensions](docs/PLATFORM-NOTES.md#windows-only-extensions) lists them.

## Install

You need Windows 11 on x64. The ARM64 build starts in CI, but it was not tested on an ARM64 device. Windows 10 is not tested.

1. Open the latest release on the [Releases](https://github.com/Dis1092006/agterm-win/releases) page. Pick the zip by `$env:PROCESSOR_ARCHITECTURE` in PowerShell: `AMD64` takes `agterm-win-<version>-x64.zip`, `ARM64` takes `agterm-win-<version>-arm64.zip`.
2. Extract the zip into a folder whose name has no version in it, for example your user folder. Explorer's Extract All proposes a folder named after the zip, with the version in it: change it, or run `Expand-Archive "agterm-win-0.2.0-x64.zip" -DestinationPath "$HOME"` with your file name. The zip holds one folder, `agterm-win`. Keep its files together.
3. Start `agterm-win\agterm-win.exe`. The build is not signed, so Windows shows "Windows protected your PC" on the first start. Click More info, then Run anyway. With Smart App Control on, Windows blocks the app and offers no way to allow it. Build it from source instead.

Nothing needs to be set up in `~\.agterm-win`. The app creates it on first start.

Set up your agents (Claude Code, Codex, Copilot CLI) before you run the installers below. Some of them skip an agent whose configuration folder is not there yet.

The first start shows a welcome dialog that offers the three installers below. They are also in Menu (⌄) ▸ Help in the title bar, where you can run them at any time:

- Install Command Line Tool: adds `agtermctl` to your user PATH. New panes in agterm-win and shells started from the Start menu see it. A shell started from one that was already open keeps the old PATH.
- Install Agent Skill: lets Claude Code, Codex and Copilot CLI drive the terminal (see [Agent skill](#agent-skill)).
- Install Agent Status Hooks: the sidebar shows when Claude Code, Copilot CLI, Pi or OpenCode is working, waiting or done.

To get agent sessions back after a restart, open Settings > General and turn on "Restore running commands on restart" and "Resume agent sessions after restart". The hint under the second setting shows which agents got the hooks and which ones will not resume. Agents with the hooks that start after that come back with the same session. For an agent you set up later, turn the setting off and on again, or restart agterm-win. [Agent sessions after a restart](#agent-sessions-after-a-restart) has the details for Codex.

To hear about new versions, use Watch > Custom > Releases on this repository.

To check the download, run `gh attestation verify "agterm-win-0.2.0-x64.zip" -R "Dis1092006/agterm-win"` with your file name. It shows that the zip was built by this repository's release workflow. Without `gh`, compare `(Get-FileHash "agterm-win-0.2.0-x64.zip").Hash.ToLower()` with the line for that file in `SHA256SUMS.txt` of the release.

Before using or redistributing the bundled Microsoft SDK files, read and agree to [the Microsoft component terms](https://github.com/Dis1092006/agterm-win/blob/main/MICROSOFT-TERMS.txt). If you do not agree, do not use or redistribute those files. These terms do not change the MIT license for agterm-win.

### Update

1. Use Menu (⌄) ▸ Quit agterm-win in the title bar. It keeps every window for the next launch. Closing the windows one by one brings back only the one closed last.
2. Delete the old `agterm-win` folder. Extracting over it can leave old files behind.
3. Extract the new zip into the same folder as before, so that `agterm-win` is at the same path. Change the folder Extract All proposes. Then start `agterm-win\agterm-win.exe`.

The folder name stays the same in every version, so the PATH entry and the agent hooks keep working.

### Uninstall

First turn off Settings > General > "Resume agent sessions after restart": it removes the resume hooks it added to Claude Code, Codex and Copilot CLI. Then quit the app and delete the `agterm-win` folder. These stay behind until you remove them:

- The `agterm-win` folder entry in your user `Path`, if you ran Install Command Line Tool. Remove it in Settings > System > About > Advanced system settings > Environment Variables.
- The agent status hooks: the agterm-win entries in `~\.claude\settings.json`, `agterm-win-status.json` in the `hooks` folder of Copilot CLI (`~\.copilot\hooks`), `agterm-status.ts` in `~\.pi\agent\extensions`, `agterm-status.js` or `agterm-v2\tui.js` in `~\.config\opencode\plugins`, and the folder `~\.config\agterm\agent-status` with the hook scripts and their log.
- The agent skill folders `~\.claude\skills\agterm`, `~\.codex\skills\agterm` and `~\.copilot\skills\agterm`.
- `~\.agterm-win`: your sessions, settings and keymap.

## Build from source

You need:

- Windows 11 on x64.
- The .NET SDK 10.0.400 or a later feature band of .NET 10. A .NET 11 SDK alone does not build it.
- Visual Studio 2022 or later with the "Desktop development with C++" workload. `agtermctl` is built with Native AOT, and AOT needs the C++ tools. Without them the build fails at its last step.

Run from the root of the clone:

```powershell
dotnet build "publish.proj"
& ".\artifacts\publish\agterm-win\release_x64\agterm-win.exe"
```

The first command puts the app and `agtermctl.exe` into `artifacts\publish\agterm-win\release_x64\`. Keep the files of that folder together. Quit the app before you build again: a running app keeps its files locked. Then set it up as in [Install](#install), from "Set up your agents".

To change the code, run the tests or run a second instance for experiments, see [Development setup](CONTRIBUTING.md#development-setup) in CONTRIBUTING.md. It also describes how the port follows upstream and how the repository is laid out.

## Settings

Open Menu (⌄) ▸ Settings in the title bar, or press Alt+, or Ctrl+,. The window has six tabs: General, Appearance, Interface, Notifications, Agent Status and Key Mapping. A change is saved to `~\.agterm-win\settings.json` at once and applies to every open window and pane without restarting the shells. "Restore running commands on restart" is the exception: it takes effect after the app restarts. With it on, agterm-win saves the running program of each pane when it closes, and the next start runs it again.

You can also edit `settings.json` by hand and run `agtermctl config reload`. The Settings window keeps edits made in the file. When the file and the window change the same setting, the window keeps its change unsaved and shows an error with Reload from file and Retry. A file that cannot be read is never replaced with defaults.

## Agent skill

The agent skill in `plugins/agterm/skills/agterm` teaches a coding agent to drive agterm-win with `agtermctl`. It is upstream's skill adapted to Windows; `docs/PLATFORM-NOTES.md`, "Agent skill", lists what changed.

Install it in one of two ways:

- From the app: Menu (⌄) ▸ Help ▸ Install Agent Skill… in the title bar. It copies the skill to `~\.claude\skills\agterm` and `~\.codex\skills\agterm`, and to `~\.copilot\skills\agterm` when Copilot CLI is installed.
- As a plugin from the marketplace in this repository:
  - Claude Code: `/plugin marketplace add Dis1092006/agterm-win`, then `/plugin install agterm@agterm-win`.
  - Codex: `codex plugin marketplace add Dis1092006/agterm-win`, then `codex plugin add agterm@agterm-win`.
  - Copilot CLI: `copilot plugin marketplace add Dis1092006/agterm-win`, then `copilot plugin install agterm@agterm-win`.

Use one of them, not both. With both, the agent loads two copies of the skill.

## Agent sessions after a restart

Turn on Settings > General > "Restore running commands on restart" and, under it, "Resume agent sessions after restart". A pane that ran Claude Code, Copilot CLI or Codex then comes back with the same agent session after agterm-win restarts. The second setting adds hooks to each agent it finds, and the hint under it shows the result. Codex asks to trust the new hooks the next time it starts. For Codex the setting also turns off its shared background server in `~\.codex\config.toml`, because hooks run there would pin the wrong pane; if one is already running, stop it once with `codex app-server daemon stop`. A `daemon_auto_start = true` that you set yourself in that file stays as it is, and the hint says Codex sessions are not resumed. Set it to `false`, then stop the running server.

## Hotkeys on Windows

Keymap modifiers map as `cmd`→**Ctrl**, `ctrl`→Ctrl, `opt`→Alt, `shift`→Shift (spec §9 leaves the mapping to the platform; the reasons and the candidate-priority rule are in `docs/PLATFORM-NOTES.md`).

That fold would put 13 shortcuts on bare Ctrl, which in a Windows terminal belongs to the shell: Ctrl+D ends input, Ctrl+Z suspends, Ctrl+W deletes a word, Ctrl+P walks history. Every shortcut that would land there ships on Alt with the same key instead. Shortcuts that already carry Shift or Alt keep the upstream chord, because a shell never reads those. A `map` line in `keymap.conf` overrides either default.

| Action                    | macOS default | Windows          | Action                       | macOS default | Windows             |
| ------------------------- | ------------- | ---------------- | ---------------------------- | ------------- | ------------------- |
| `new_window`              | ⌘⌥N           | Ctrl+Alt+N       | `toggle_fullscreen`          | ⌃⌘F           | Alt+Enter           |
| `new_workspace`           | ⌘⇧N           | Ctrl+Shift+N     | `toggle_flag`                | ⌘⇧F           | Ctrl+Shift+F        |
| `new_session`             | ⌘N            | Alt+N            | `focus_left_pane`            | ⌘⌥←           | Ctrl+Alt+←          |
| `open_directory`          | ⌘O            | Alt+O            | `focus_right_pane`           | ⌘⌥→           | Ctrl+Alt+→          |
| `close_session`           | ⌘W            | Alt+W            | `previous_session`           | ⌘⌥↑           | Ctrl+Alt+↑          |
| `reopen_recent`           | ⌘⇧T           | Ctrl+Shift+T     | `next_session`               | ⌘⌥↓           | Ctrl+Alt+↓          |
| `undo_close`              | ⌘Z            | Alt+Z            | `previous_attention_session` | ⌃⌥↑           | _(shadowed, remap)_ |
| `increase_font_size`      | ⌘+            | Alt+Plus         | `next_attention_session`     | ⌃⌥↓           | _(shadowed, remap)_ |
| `decrease_font_size`      | ⌘-            | Alt+Minus        | `quick_terminal`             | ⌃`            | Alt+\`              |
| `reset_font_size`         | ⌘0            | Alt+0            | `session_palette`            | ⌃P            | Alt+P               |
| `toggle_split`            | ⌘D            | Alt+D            | `command_palette`            | ⌃⇧P           | Ctrl+Shift+P        |
| `toggle_horizontal_split` | ⌘⇧D           | Ctrl+Shift+D     | `custom_command_palette`     | ⌃⇧O           | Ctrl+Shift+O        |
| `toggle_scratch`          | ⌘J            | Alt+J            | `show_attention`             | ⌃⇧I           | Ctrl+Shift+I        |
| `toggle_terminal_zoom`    | ⌘⇧↩           | Ctrl+Shift+Enter | `dashboard`                  | ⌘⇧G           | Ctrl+Shift+G        |
| `toggle_search`           | ⌘F            | Alt+F            | `toggle_overlay`             | ⌘⇧J           | Ctrl+Shift+J        |
| `toggle_sidebar`          | ⌃⌘S           | Alt+S            | `convert_layout`             | _(none)_      | Pause               |
|                           |               |                  | `revert_layout`              | _(none)_      | Shift+Pause         |

Keyless actions (`rename_*`, `delete_*`, `new_root_session`, `duplicate_session`, `new_companion`, `duplicate_companion`, `clear_status`, `select_theme`, `toggle_flagged_view`, `toggle_workspace_filter`, `previous_workspace`, `next_workspace`, `toggle_workspace_collapse`, `previous_window`, `next_window`, `focus_workspace`, `edit_flagged_sessions`, `edit_focused_workspaces`, `first_session`, `last_session`, `quit`) bind via `map` in `keymap.conf`. `convert_layout` and `revert_layout` exist only in agterm-win.

_Shadowed_: `cmd` and `ctrl` fold onto the same physical key, and the `cmd` chord wins: `⌃⌥↑↓` lose to `⌘⌥↑↓`. `map` them to free chords, for example `map ctrl+shift+down next_attention_session`. Both carry Alt, so the shell is unaffected.

A line can hold several chords joined by `|`, and a chord can be a leader sequence: `map alt+d|ctrl+a>d toggle_split`. `--repeat` after the chord lets the last key of a sequence fire again alone: with `map ctrl+a>ctrl+n --repeat next_session`, press Ctrl+A once and then Ctrl+N several times, or hold it. The function keys F1 to F20 need no modifier: `map f5 toggle_scratch`. F2 also renames the selected sidebar row, and so does a double click on a session row. These two are UI gestures, not keymap binds.

## License

MIT, Copyright (c) 2026 Dmitry Samsonov ([Dis1092006](https://github.com/Dis1092006)). See [LICENSE](LICENSE).

The repository includes material from agterm, xterm.js and iTerm2-Color-Schemes, all under the MIT License. [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) lists what comes from where and holds their notices.

Microsoft and Windows are trademarks of the Microsoft group of companies. Microsoft does not sponsor or endorse agterm-win.
