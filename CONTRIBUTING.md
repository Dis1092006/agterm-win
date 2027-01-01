# Contributing to agterm-win

## Before you start

If this is your first pull request to agterm-win, open an [issue](https://github.com/Dis1092006/agterm-win/issues) that describes what you plan to build and why. Then wait for a reply before you write code. Some ideas do not fit the project, and it costs less to find that out before the work is done.

Check that what you want does not already exist. agterm-win has a broad control API, custom commands you bind yourself in `keymap.conf`, and six Settings tabs, so a lot is reachable without new code. Look at `agtermctl --help`, the [README](README.md), `docs/PLATFORM-NOTES.md` and the bundled agent skill under `plugins/agterm/skills/agterm/` before you propose anything.

This repository has no Discussions. Use an issue for a bug, a question or a plan.

## Is it worth it?

Weigh what a feature adds against the code it brings with it.

- **Does it help most users, or one setup?** A feature for a few edge cases rarely pays for the work to maintain it.
- **Does it belong here or upstream?** agterm-win is a Windows port of [umputun/agterm](https://github.com/umputun/agterm). It matches upstream's wire contract byte for byte: the `agtermctl` commands, arguments, results and error strings, the keymap grammar, the `BuiltinAction` names, the `{AGT_X}` tokens and the settings field names. The parity pin is upstream `7df70fe`, and `parity/surface.json` is its snapshot. A change to any of these needs an upstream equivalent, or a reason to be a Windows-only extension (see below). Propose it in an issue first.
- **Does it belong in xterm.js?** Terminal emulation and rendering come from xterm.js running in WebView2. Bugs and requests in those areas belong in [xtermjs/xterm.js](https://github.com/xtermjs/xterm.js). A workaround here for an xterm.js problem needs a recorded reason in `docs/PLATFORM-NOTES.md`.
- **Is it a Windows-only divergence?** Some changes have no upstream analogue: the named pipe transport, a macOS feature Windows does not have, a command only this port has. Each one is recorded in `docs/PLATFORM-NOTES.md` with the reason.
- **Does it change what agterm-win is?** It is a terminal with a two-level workspace to session sidebar. It is not a multiplexer, not a session manager for other tools, not an IDE. A PR that pulls it in those directions does not fit.
- **Is the code proportional to the value?** Several hundred lines for something a custom command in `keymap.conf` already covers is too much. Keep it small.

## Development setup

You need:

- Windows 11 on x64. It ships the WebView2 Runtime. Windows 10 is not tested.
- The .NET SDK 10.0.400 or a later .NET 10 feature band. `global.json` pins `10.0.400` with `rollForward: latestFeature`.
- PowerShell 7 (`pwsh`) and Git on `PATH`. The terminal, live and CLI tests start them.
- Visual Studio 2022 or later with the Desktop development with C++ workload, only to publish with Native AOT through `publish.proj`. Ordinary builds and tests do not need it.

Build and test from the repository root:

```powershell
dotnet build "AgTerm.slnx"
dotnet build "src\AgTerm.App" -p:Platform=x64
dotnet test "AgTerm.slnx" -m:1
```

The first command builds the solution. The second builds the WinUI app project on its own. It needs `-p:Platform=x64`, because the app has no AnyCPU platform. The third runs the test projects one at a time, as CI does. With `-m:1` the live ConPTY and WebView2 suites do not compete for CPU.

All three must pass with 0 warnings before you send a PR. `Directory.Build.props` sets `TreatWarningsAsErrors`, so a warning fails the build. An incremental build can skip a warning, so add `--no-incremental` to see all of them.

The live tests in `tests/AgTerm.Xterm.Tests` start real ConPTY shells and a real WebView2. They run as part of `dotnet test`.

Each test process has its own temp directory, `%TEMP%\agterm-run-<pid>`. `Path.GetTempPath()` returns it in a test. The process deletes it at exit. What is left there, for example after a crash, goes away when the next test process starts.

Build output follows the SDK's [artifacts output layout](https://learn.microsoft.com/dotnet/core/sdk/artifacts-output) (`UseArtifactsOutput` in `Directory.Build.props`). Everything lands under `artifacts\`: `artifacts\bin\<Project>\debug\`, `artifacts\obj\<Project>\`, and publish output under `artifacts\publish\`.

### A second instance for manual checks

After `dotnet build`, the app is `artifacts\bin\AgTerm.App\debug\agterm-win.exe` and the CLI is `artifacts\bin\AgTerm.Cli\debug\agtermctl.exe`. Started as is, the app uses your real state in `~\.agterm-win` (the home folder, not `%LOCALAPPDATA%`; `docs/PLATFORM-NOTES.md` says why). For experiments, start it with its own state folder. The state folder also sets the control pipe name, so this instance never touches your real workspaces:

```powershell
$env:AGTERM_STATE_DIR = "$env:TEMP\agterm-dev"
& ".\artifacts\bin\AgTerm.App\debug\agterm-win.exe"
```

`agtermctl` finds the app only when both use the same pipe: run it from a shell with the same `AGTERM_STATE_DIR`, or pass `--socket`. One app instance runs per state folder.

### Publish

`AgTerm.App` is an unpackaged, self-contained WinUI 3 app (`WindowsPackageType=None`, `WindowsAppSDKSelfContained=true`): a plain exe, no MSIX and no Windows App SDK runtime to install. WebView2 Evergreen ships with Windows 11. `publish.proj` puts the app, its runtime files and `agtermctl` into one folder:

```powershell
dotnet build "publish.proj"
dotnet build "publish.proj" "-p:RunnablePlatform=ARM64"
dotnet build "publish.proj" "-p:RunnableOutDir=C:\tools\agterm-win"
```

The first command publishes x64 into `artifacts\publish\agterm-win\release_x64\`. The second publishes ARM64 and needs the local ARM64 tools below. The third publishes into a folder of your choice.

`agtermctl.exe` is published with Native AOT as one native exe, about 5 MB on x64. It stays beside the app for the Help menu installers and the agent status hooks. It does not load the app's `hostfxr.dll`; a framework-dependent CLI in the same folder would load that DLL and fail to find a shared runtime.

Native AOT needs Visual Studio 2022 or later with the Desktop development with C++ workload, the Windows SDK and the C++ x64/x86 tools. Publishing ARM64 locally also needs the C++ ARM64/ARM64EC build tools; CI builds and tests ARM64. `publish.proj` adds the Visual Studio Installer folder to the PATH of the CLI publish, so it works from an ordinary PowerShell window.

Pushes to `main` and manual workflow runs publish the CLI and run its behavior tests on x64 and ARM64. Pull requests build and test without publishing the CLI. To run those tests against a local publish:

```powershell
dotnet build "publish.proj"
$env:AGTERMCTL_PUBLISHED_EXE = (Resolve-Path "artifacts\publish\agterm-win\release_x64\agtermctl.exe").Path
dotnet test "tests\AgTerm.E2E\AgTerm.E2E.csproj" -c Release --filter "FullyQualifiedName~PublishedCliTests"
Remove-Item "Env:AGTERMCTL_PUBLISHED_EXE"
```

### Rider

Open `AgTerm.slnx` and pick the `Debug | x64` solution configuration, because the app has no AnyCPU platform. Rider takes the WinUI 3 app for a UWP app, and its UWP run configuration cannot set environment variables, so do not use it. Add a ".NET Executable" configuration instead: the exe path is `artifacts\bin\AgTerm.App\debug\agterm-win.exe`, and Before launch builds the project `AgTerm.App`. Keep two copies: `App (dev)` with `AGTERM_STATE_DIR=<a full temp path>\agterm-dev` (Rider does not expand `%TEMP%`), and `App (real)` without it. C# debugging is ordinary .NET. The xterm.js side runs in WebView2: inspect it with the WebView2 DevTools, not the C# debugger.

## Parity with upstream

The contract matched byte for byte is the `agtermctl` CLI and the JSON wire protocol. Scripts and the agent skill call exactly these.

- **Match:** command names, arguments, results and error strings; `agtermctl` subcommands, flags and both their human and `--json` output; the keymap grammar, `BuiltinAction` names and default chords; `{AGT_X}` tokens; settings and persistence field names.
- **Adapt**, recorded in `docs/PLATFORM-NOTES.md`: the transport (a unix socket becomes a named pipe behind `agtermctl --socket`), and features with no Windows analogue, such as the foreground pid or kitty graphics. These answer with a well-formed `{"ok":false,"error":...}`, never a crash, so a script written for agterm gets an answer in the protocol's shape.
- **Skip:** rendering, visual chrome, macOS installers.

The parity pin is upstream `7df70fe` (after v0.16.1), and `parity/surface.json` is its snapshot. The pin does not move. Features that upstream added after it are taken one at a time:

- `docs/upstream/delta-7df70fe-to-v0.36.0.md` lists what upstream added after the pin, and `docs/upstream/surface-v0.36.0.json` is the upstream snapshot at `ed831ab`.
- `docs/upstream/delta-ed831ab-to-v0.40.0.md` continues it up to v0.40.0, and `docs/upstream/surface-v0.40.0.json` is the upstream snapshot at `c63e5158`.
- `docs/upstream/delta-c63e5158-to-v0.51.1.md` continues it up to v0.51.1, and `docs/upstream/surface-v0.51.1.json` is the upstream snapshot at `d6157240`.
- A command, argument or field taken from upstream goes into `parity/adopted.json` with its upstream sha.
- A command or field that upstream does not have goes into `parity/windows-only.json`.

The test suites read these files and check the code against them: builtin actions, settings, snapshot and tree fields, and the agent skill text. CI runs them on every pull request.

`tools/extract_surface.py` takes a snapshot of what an agterm checkout lets a script drive. It parses the declarative Swift sources (`ControlProtocol.swift`, `BuiltinAction.swift`, `CustomCommand.swift`, `AppSettings.swift`, `Snapshot.swift`) and needs no Swift compiler:

```powershell
python "tools/extract_surface.py" --agterm "<agterm-clone>" --out "parity/surface.json"
```

`--ref <rev>` reads another upstream revision without checking it out. A snapshot holds:

- `control.commands`: the commands, as Swift case and wire string; 66 at the pin
- `control.args`, `result`, `sessionNode`, `workspaceNode`, `windowNode`: field lists
- `keymap.actions`: the `BuiltinAction`s and their default chords, 41 at the pin; `keymap.tokens`: the `{AGT_X}` set
- `settings`: the `AppSettings` fields; `persistence`: the `Snapshot` and `SessionSnapshot` fields

## Repository layout

```
src/                         the app, the control server, agtermctl and the terminal backend
tests/                       xUnit suites per project; AgTerm.E2E drives agtermctl end to end
tools/extract_surface.py     surface extractor (snapshots an upstream revision)
tools/app_icon.py            draws the app icons in src/AgTerm.App/Assets
parity/                      surface.json (the pin), adopted.json, windows-only.json
docs/agterm-windows-spec.md  the portable data, protocol and keymap spec
docs/PLATFORM-NOTES.md       where and why this port differs from upstream
docs/upstream/               upstream changes after the parity pin
docs/plans/                  implementation plans; finished ones move to docs/plans/completed/
plugins/agterm/              the agent skill, packaged as a plugin
```

`docs/agterm-windows-spec.md` has the full data model, protocol and keymap format. It is written in Russian; the upstream catalogs in `docs/upstream/` are in English.

## AI-assisted contributions

This project is written with AI tools too. The expectations below apply to every PR.

**Quality expectations**

- Review your own code before you submit it, whether you or a tool wrote it.
- Follow the project's conventions. Read the codebase first, with or without AI help. The binding rules are in `CLAUDE.md`; these are the ones that catch people out:
  - **Module boundary.** `AgTerm.Core` is host-free: it targets plain `net10.0` and has no WinUI, WebView2 or ConPTY dependency. Model, persistence, parsing and dispatch logic go there. `AgTerm.Terminal` holds the ConPTY backend, `AgTerm.Xterm` the WebView2 and xterm.js bridge, and `AgTerm.App` the WinUI 3 shell. When a feature splits, put the host-free half in `AgTerm.Core` and keep the rest a thin adapter for side effects.
  - **TDD, strictly.** Write the failing test first, watch it fail, then write the smallest code that passes it. No production code without a failing test. `CLAUDE.md` names the `superpowers:test-driven-development` skill for this. The `superpowers:*` skills are optional agent tooling, not a requirement.
  - **Tests.** The suites use xUnit, one test project per source project. Add coverage to the suite that already owns the behavior. Tests ported from upstream's Swift suites live in `Ported` folders.
  - **Wire format.** JSON must match the output of Swift `Codable`: camelCase property names exactly as in the Swift structs, and an absent optional is left out of the output, never written as `null`. Wire error strings are part of the contract. Copy them verbatim from `docs/agterm-windows-spec.md` or the upstream Swift source.
  - **Versions.** Every PR raises `<Version>` in `Directory.Build.props` by hand, whatever it changes. A change to the agent skill also raises the plugin `version` in `plugins/agterm/.claude-plugin/plugin.json`, `plugins/agterm/.codex-plugin/plugin.json` and the plugin entry of `.claude-plugin/marketplace.json`. The three must stay equal. The plugin version has the app's major and minor, and its patch moves only with the skill; a PR that raises the app's minor sets the plugin to `<major>.<minor>.0`. CI compares both with the current tip of main (`tools/check-version-bump.ps1`), so a PR whose number main has already taken fails until it is raised again.
  - **Documentation.** A change to a wire command, a CLI flag, an `AGTERM_*` variable or the keymap updates the bundled agent skill under `plugins/agterm/skills/agterm/` in the same PR. `tests/AgTerm.Cli.Tests/SkillTextTests.cs` checks that the skill reference names every wire command and that the plugin manifests carry one version. Plans and design specs go into `docs/plans/`, and the PR that finishes a plan moves it to `docs/plans/completed/`.
- Code has to be readable by a person who maintains it a year from now.
- Commit messages and PR descriptions should say something specific. Generic AI output is not enough.
- Keep PRs focused. Unrelated cleanup does not belong in a feature PR, so send it separately.
- Checking AI output for security problems is your job. These tools introduce vulnerabilities that are not obvious on a quick read.
- You must understand and be able to explain every line you submit. If I ask about a change in review, "the AI wrote it" does not answer the question.

**Reviewable scope**

- A PR has to be sized for a human to review.
- Split a large change into focused, logical PRs.
- A PR that touches dozens of files with thousands of lines is not reviewable. Break it down.

**What I cannot accept**

- Unreviewed AI output left for me to clean up.
- Code with no tests, or with a failing build or test run.
- Changes that ignore project conventions after someone pointed at them.
- PRs that do not respond to review feedback.

I maintain this project alone and review every PR myself. If a PR would take more of my time to fix than to write the change again, I close it and say why.

## Adding a user-facing action

You cannot guess this convention from the code: a new user action is not done when the button works.

Anything added to `AppStore` (`src/AgTerm.Core/Model`) for a user to do from the sidebar, a menu, a palette or a keymap chord also needs all of these:

1. a `Command` case and its wire string in `src/AgTerm.Core/Protocol/Command.cs`, with new arguments in `ControlArgs` and new result fields in `ControlResult`
2. handling in `ControlDispatcher`, which owns the host-free part (argument parsing, validation, error text, response shape) and calls the host through an `IControlActions` method for the side effect alone
3. that method in `HeadlessControlActions` (`src/AgTerm.ControlServer`). The live app runs the same class through `LiveControlHost` in `AgTerm.Xterm`, which passes it callbacks for the effects that need a real window or pane.
4. an `agtermctl` subcommand in `src/AgTerm.Cli`, in the `*Commands.cs` file for its group
5. tests: wire round-trip and dispatcher tests in `tests/AgTerm.Core.Tests`, an end-to-end test through `agtermctl` in `tests/AgTerm.E2E`, and a live test in `tests/AgTerm.Xterm.Tests` when the command drives a real pane or window
6. its route to a window in `LiveApplicationHost` (`src/AgTerm.Xterm`): a command with a session target goes into `UsesSingleSessionTarget`, one with a workspace target into `UsesWorkspaceTarget`. Without that, a target in another window is looked up in the frontmost window and is not found. `LiveApplicationHostRoutingTests` fails for a command that has no route.

The UI and the control pipe change the same `AppStore`, and they must not drift apart. A command that sets or changes session, workspace or window state also needs a matching read-back field in `tree` (`ControlTreeNodes.cs`): on `ControlSessionNode` for session state, on `ControlWorkspaceNode` for workspace state, and on the `ControlTree` root for window state, so a script can query the value it just wrote.

Record where the command comes from. A command, argument or field taken from upstream goes into `parity/adopted.json` with its upstream sha. One that upstream does not have goes into `parity/windows-only.json` and the "Windows-only extensions" section of `docs/PLATFORM-NOTES.md`. The parity tests compare the code with these lists.

The bundled agent skill under `plugins/agterm/skills/agterm/` describes the control API and changes with it.

This applies to an action that changes session, workspace or window state and that a script or an agent could need. These are exempt: actions on text typed in a pane (`convert_layout`, `revert_layout`), the app lifecycle (`quit`), the Help menu installers, and pure rendering or visual polish. A PR that adds an action without a wire command names the exemption it claims.

## Issues and PRs

Every issue and pull request has to answer two questions:

1. **What is the problem?** What exactly is broken, missing or awkward. Be specific. "It would be nice to have X" is not a problem statement.
2. **How does this solve it?** Why this approach is the right fix, and how it addresses the cause rather than the symptom.

If a PR does not say what problem it solves, I ask for that before I review the code.

Reviews rank findings by [REVIEW.md](REVIEW.md): what a bug costs in this repository, what to check first and what to skip.
