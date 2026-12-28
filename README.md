# agterm-win

An unofficial Windows port of [umputun/agterm](https://github.com/umputun/agterm), a macOS terminal for coding agents. It keeps agterm's `Workspace → Session` model and its control API. `agtermctl`, the `AGTERM_*` environment variables and the `keymap.conf` format are the same as upstream, so a script written for agterm runs here unchanged. The app runs on ConPTY, WinUI 3 and xterm.js in WebView2; the CLI is built on System.CommandLine. The agent skill is this repository's own copy of upstream's skill, adapted to Windows (see [Agent skill](#agent-skill)).

This is not a fork. agterm is a native macOS app in Swift; this repository re-implements its design and its wire contract in .NET. It is not maintained by the agterm author: report Windows bugs and requests in [this repository's issues](https://github.com/Dis1092006/agterm-win/issues), not in umputun/agterm. Read [CONTRIBUTING.md](CONTRIBUTING.md) before you send a pull request.

**Status:** early release, used daily by the author. Download a build from [Releases](https://github.com/Dis1092006/agterm-win/releases), or build it from source (see [Build from source](#build-from-source)).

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
- Install Agent Status Hooks: the sidebar shows when Claude Code, Copilot CLI, Pi or OpenCode 1.x is working, waiting or done.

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
- The agent status hooks: the agterm-win entries in `~\.claude\settings.json`, `agterm-win-status.json` in the `hooks` folder of Copilot CLI (`~\.copilot\hooks`) and `agterm-status.ts` in `~\.pi\agent\extensions`, and the folder `~\.config\agterm\agent-status` with the hook scripts and their log.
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

## Parity policy (strict)

The contract we must match byte-for-byte is the **`agtermctl` CLI + the JSON wire protocol** — that is
what scripts and the agent-skill (`Bash(agtermctl:*)`) actually call. Explicitly:

- **Match:** command names, args, results, error semantics; `agtermctl` subcommands/flags and both its
  human and `--json` output; keymap grammar + `BuiltinAction` names/default chords; `{AGT_X}` tokens;
  settings/persistence field names.
- **Adapt (documented in `PLATFORM-NOTES.md`):** transport (unix socket → named pipe, hidden behind
  `agtermctl --socket`); anything with no Windows analogue (foreground-pid for `tree.foreground` /
  restore-running-command; kitty-graphics image display). These return a well-formed
  `{"ok":false,"error":…}` — never a crash or garbage — so a foreign script gets a protocol-shaped answer.
- **Skip:** rendering, visual chrome, macOS installers.

## Following upstream

The parity pin is upstream `7df70fe` (after v0.16.1), and `parity/surface.json` is its snapshot. The pin does not move. Features that upstream added after it are taken one at a time:

- `docs/upstream/delta-7df70fe-to-v0.36.0.md` lists what upstream added after the pin, and `docs/upstream/surface-v0.36.0.json` is the upstream snapshot at `ed831ab`.
- `docs/upstream/delta-ed831ab-to-v0.40.0.md` continues it up to v0.40.0, and `docs/upstream/surface-v0.40.0.json` is the upstream snapshot at `c63e5158`.
- A command, argument or field taken from upstream goes into `parity/adopted.json` with its upstream sha.
- A command or field that upstream does not have goes into `parity/windows-only.json`.

The test suites read these files and check the code against them: builtin actions, settings, snapshot and tree fields, and the agent skill text. CI runs them on every pull request.

### `tools/extract_surface.py`

Snapshots the drivable surface of an agterm checkout into `parity/surface.json` by parsing the host-free
declarative sources (`ControlProtocol.swift`, `BuiltinAction.swift`, `CustomCommand.swift`,
`AppSettings.swift`, `Snapshot.swift`) — no Swift compiler needed.

```sh
python tools/extract_surface.py --agterm <agterm-clone> --out parity/surface.json
```

`--ref <rev>` reads another upstream revision without checking it out. A snapshot captures:

- `control.commands` — commands (swift case → wire string); 66 at the pin
- `control.args` / `result` / `sessionNode` / `workspaceNode` / `windowNode` — field lists
- `keymap.actions` — `BuiltinAction`s + default chords, 41 at the pin; `keymap.tokens` — the `{AGT_X}` set
- `settings` — `AppSettings` fields; `persistence` — `Snapshot`/`SessionSnapshot` fields

## Layout

```
src/                       the app, the control server, agtermctl and the terminal backend
tests/                     xUnit suites per project; AgTerm.E2E drives agtermctl end to end
tools/extract_surface.py   surface extractor (snapshots an upstream revision)
tools/app_icon.py          draws the app icons in src/AgTerm.App/Assets
parity/                    surface.json (the pin), adopted.json, windows-only.json
docs/agterm-windows-spec.md  the portable data/protocol/keymap spec
docs/PLATFORM-NOTES.md     where and why this port differs from upstream
docs/upstream/             upstream changes after the parity pin
docs/plans/                implementation plans; finished ones move to docs/plans/completed/
plugins/agterm/            the agent skill, packaged as a plugin
```

See the portable spec (`docs/agterm-windows-spec.md`) for the full data model, protocol, and keymap format
that drive the implementation. The spec is written in Russian; the upstream catalogs in `docs/upstream/` are in English.

## Development

`AgTerm.App` is a WinUI 3 app, **unpackaged + self-contained** (`WindowsPackageType=None`,
`WindowsAppSDKSelfContained=true`): a plain exe, no MSIX and no Windows App SDK runtime install
(WebView2 Evergreen ships with Windows 11).

**SDK.** The build needs the .NET SDK 10.0.400 or a later feature band of .NET 10: `global.json` pins `10.0.400` with `rollForward: latestFeature`.

**Build.** The app declares `Platforms=x64;ARM64` (no AnyCPU), which is a trap for direct builds:

```powershell
dotnet build AgTerm.slnx                              # solution build — works on any platform
                                                      # (the .slnx maps AgTerm.App to x64)
dotnet build src/AgTerm.App -p:Platform=x64           # direct project build — the -p:Platform=x64
                                                      # is REQUIRED, or WindowsAppSDKSelfContained
                                                      # fails with "requires a supported Windows
                                                      # architecture" (AnyCPU default)
```

Build output follows the SDK's [artifacts output layout](https://learn.microsoft.com/dotnet/core/sdk/artifacts-output)
(`UseArtifactsOutput` in `Directory.Build.props`), so everything lands under `artifacts\` instead of a
`bin\`/`obj\` pair per project: `artifacts\bin\<Project>\debug\`, `artifacts\obj\<Project>\`, and
publish output under `artifacts\publish\`.

**Tests.** Run the full local suite with the same project ordering as CI:

```powershell
dotnet test AgTerm.slnx -m:1
```

`-m:1` runs test projects one at a time so the live ConPTY and WebView2 suites do not contend for CPU.

**Settings.** Open Menu (⌄) ▸ Settings in the title bar, or press **Alt+,** or **Ctrl+,**. An explicit user keymap binding on either chord takes priority, including a leader prefix. One app-owned window contains General, Appearance, Interface, Notifications, Agent Status, and Key Mapping. Opening it again raises the same window and selects General. Changes save automatically to `settings.json` and apply to every open window and existing or future pane without restarting shells. `restoreRunningCommand` still requires an app restart, as its control notes.

The window merges unrelated external file edits and preserves unknown or deferred settings. A conflicting edit keeps the draft unsaved and shows an error; Reload from file discards it, while Retry unsaved changes tries saving it again. Malformed or unreadable files are never replaced with defaults. A saved change that fails to apply is reported separately; reload retries application. You can still edit the file directly and run `agtermctl config reload`. Key Mapping reuses the searchable shortcut catalog and supports choosing a different keymap directory. Settings uses the global agterm theme's light/dark chrome, not workspace colors or the Windows app theme.

**Publish (for daily use).** `publish.proj` puts the app, its runtime files, and the companion CLI into one directory:

```powershell
dotnet build "publish.proj"                                      # x64 → artifacts\publish\agterm-win\release_x64\
dotnet build "publish.proj" "-p:RunnablePlatform=ARM64"            # local ARM64 tools required
dotnet build "publish.proj" "-p:RunnableOutDir=C:\tools\agterm-win" # somewhere on PATH
```

`agterm-win.exe` (the `AgTerm.App` project) publishes as a self-contained directory with the Windows App SDK and .NET runtime beside the exe. No runtime install is required. Keep the directory together. `agtermctl.exe` publishes with Native AOT as one self-contained native executable (about 5 MB on x64), without CLR startup or a runtime bundle to extract. It stays beside the app for the Help menu installers and agent-status hooks. It does not load the app's `hostfxr.dll`; a framework-dependent CLI in the same directory would pick up that DLL and fail to find a shared runtime.

Native AOT publishing requires Visual Studio 2022 or later with the **Desktop development with C++** workload, the Windows SDK, and the C++ x64/x86 tools. ARM64 AOT is built and tested in CI. Local ARM64 publishing also requires the **C++ ARM64/ARM64EC build tools** component. Ordinary managed builds and tests do not need the native toolchain. `publish.proj` adds the Visual Studio Installer directory to the CLI publish process's PATH so the SDK can find `vswhere.exe`. It works from ordinary PowerShell without a Developer PowerShell or a manual PATH change.

Pushes to `main` and manual workflow runs publish the CLI and run its behavior tests on x64 and ARM64. Pull requests run the build and test job without publishing the CLI. To run those tests against a local native publish:

```powershell
dotnet build "publish.proj"
$env:AGTERMCTL_PUBLISHED_EXE = (Resolve-Path "artifacts\publish\agterm-win\release_x64\agtermctl.exe").Path
dotnet test "tests\AgTerm.E2E\AgTerm.E2E.csproj" -c Release --filter "FullyQualifiedName~PublishedCliTests"
Remove-Item "Env:AGTERMCTL_PUBLISHED_EXE"
```

**Run (manual).** After `dotnet build`, the app exe lands at
`artifacts\bin\AgTerm.App\debug\agterm-win.exe` and the CLI at
`artifacts\bin\AgTerm.Cli\debug\agtermctl.exe`.
A bare launch uses the real state (`~\.agterm-win` — the home directory, not `%LOCALAPPDATA%`;
`docs/PLATFORM-NOTES.md` records why). For experiments, run an **isolated
instance** — a separate state dir also derives a separate control pipe, so it never touches your
real workspaces:

```powershell
$env:AGTERM_STATE_DIR = "$env:TEMP\agterm-dev"
& ".\artifacts\bin\AgTerm.App\debug\agterm-win.exe"
```

`agtermctl` finds the app only when both derive the same pipe: run it from a shell with the same
`AGTERM_STATE_DIR` (or pass `--socket` explicitly). One app instance per state dir — the pipe is
shared.

**Run (Rider).** Open `AgTerm.slnx` and pick the **`Debug | x64`** solution configuration (the same
AnyCPU trap). Rider detects WinUI 3 as **UWP** and its auto-created UWP run configuration has no
environment-variables support — don't use it. Instead add a **“.NET Executable”** configuration:
exe path = `artifacts\bin\AgTerm.App\debug\agterm-win.exe`, Before launch =
Build Project `AgTerm.App` (with `Debug | x64` active). Keep two copies: `App (dev)` with
`AGTERM_STATE_DIR=<explicit temp path>\agterm-dev` (Rider does not expand `%TEMP%`) and `App (real)`
with none. C# debugging is ordinary .NET; the xterm.js side lives in WebView2 — inspect it with
WebView2 DevTools, not the C# debugger.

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

Keymap modifiers map as `cmd`→**Ctrl**, `ctrl`→Ctrl, `opt`→Alt, `shift`→Shift (spec §9 leaves the
mapping to the platform; rationale and the candidate-priority rule are in
`docs/PLATFORM-NOTES.md`).

That fold would put 13 shortcuts on bare Ctrl, which in a Windows terminal belongs to the shell:
Ctrl+D ends input, Ctrl+Z suspends, Ctrl+W deletes a word, Ctrl+P walks history. Every shortcut that
would land there ships on Alt with the same key instead. Shortcuts that already carry Shift or Alt
keep the upstream chord, because a shell never reads those. A `map` line in `keymap.conf` overrides
either default.

| Action                 | macOS default | Windows          | Action                       | macOS default | Windows              |
| ---------------------- | ------------- | ---------------- | ---------------------------- | ------------- | -------------------- |
| `new_window`           | ⌘⌥N           | Ctrl+Alt+N       | `toggle_fullscreen`          | ⌃⌘F           | Alt+Enter            |
| `new_workspace`        | ⌘⇧N           | Ctrl+Shift+N     | `toggle_flag`                | ⌘⇧F           | Ctrl+Shift+F         |
| `new_session`          | ⌘N            | Alt+N            | `focus_left_pane`            | ⌘⌥←           | Ctrl+Alt+←           |
| `open_directory`       | ⌘O            | Alt+O            | `focus_right_pane`           | ⌘⌥→           | Ctrl+Alt+→           |
| `close_session`        | ⌘W            | Alt+W            | `previous_session`           | ⌘⌥↑           | Ctrl+Alt+↑           |
| `reopen_recent`        | ⌘⇧T           | Ctrl+Shift+T     | `next_session`               | ⌘⌥↓           | Ctrl+Alt+↓           |
| `undo_close`           | ⌘Z            | Alt+Z            | `previous_attention_session` | ⌃⌥↑           | _(shadowed — remap)_ |
| `increase_font_size`   | ⌘+            | Alt+Plus         | `next_attention_session`     | ⌃⌥↓           | _(shadowed — remap)_ |
| `decrease_font_size`   | ⌘-            | Alt+Minus        | `quick_terminal`             | ⌃`            | Alt+\`               |
| `reset_font_size`      | ⌘0            | Alt+0            | `session_palette`            | ⌃P            | Alt+P                |
| `toggle_split`         | ⌘D            | Alt+D            | `command_palette`            | ⌃⇧P           | Ctrl+Shift+P         |
| `toggle_scratch`       | ⌘J            | Alt+J            | `custom_command_palette`     | ⌃⇧O           | Ctrl+Shift+O         |
| `toggle_terminal_zoom` | ⌘⇧↩           | Ctrl+Shift+Enter | `show_attention`             | ⌃⇧I           | Ctrl+Shift+I         |
| `toggle_search`        | ⌘F            | Alt+F            | `dashboard`                  | ⌘⇧D           | Ctrl+Shift+D         |
| `toggle_sidebar`       | ⌃⌘S           | Alt+S            | `toggle_overlay`             | ⌘⇧J           | Ctrl+Shift+J         |

Keyless actions (`rename_*`, `delete_*`, `duplicate_session`, `new_companion`, `duplicate_companion`, `clear_status`,
`select_theme`, `toggle_flagged_view`, `focus_workspace`, `first_session`, `last_session`, `quit`) bind via `map` in
`keymap.conf`. _Shadowed_: `cmd` and `ctrl` fold onto the same physical key, and the cmd
interpretation wins — `⌃⌥↑↓` lose to `⌘⌥↑↓`; `map` them to free chords
(e.g. `map ctrl+shift+down next_attention_session`). Both carry Alt, so the shell is unaffected.
A line can hold several chords joined by `|`, and a chord can be a leader sequence: `map alt+d|ctrl+a>d toggle_split`.
`--repeat` after the chord lets the last key of a sequence fire again alone: with `map ctrl+a>ctrl+n --repeat next_session`, press Ctrl+A once and then Ctrl+N several times, or hold it.
The function keys F1 to F20 need no modifier: `map f5 toggle_scratch`.
F2 additionally renames the selected sidebar row, and so does a double click on a session row (UI gestures, not keymap binds). Palettes/split/scratch/zoom/overlay/fullscreen/quick/
dashboard hotkeys are implemented in the live app.

## License

MIT, Copyright (c) 2026 Dmitry Samsonov ([Dis1092006](https://github.com/Dis1092006)). See [LICENSE](LICENSE).

The repository includes material from agterm, xterm.js and iTerm2-Color-Schemes, all under the MIT License. [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) lists what comes from where and holds their notices.

Microsoft and Windows are trademarks of the Microsoft group of companies. Microsoft does not sponsor or endorse agterm-win.
