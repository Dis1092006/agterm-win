<!-- agterm-skill -->

# Troubleshooting agterm-win and reporting problems

Two jobs: (1) diagnose a problem from inside an agterm-win session, (2) help the user file it on the repo
as a GitHub issue (a bug, a feature request or a question) — safely, never posting without approval.

## Diagnosing from inside a session

You are inside agterm-win (`AGTERM_ENABLED=1`). Use:

- **Live state** — `agtermctl tree --json`, `agtermctl window list --json`.
- **Keymap problems** — `agtermctl keymap reload` prints the parse-diagnostic count (`ok` = clean). Open **Menu (⌄) ▸ Keyboard Shortcuts** or press **Ctrl+Shift+F1** to read effective bindings, conflicts and diagnostics. Search includes names, groups, chords and diagnostic text. The view updates after reload. Ctrl+Shift+F1 is fixed and is not in `keymap.conf`. The file is read as UTF-8; a UTF-16 file (for example one written by Windows PowerShell 5.1 `Out-File`) gives a single `could not read keymap.conf: …` diagnostic.
- **Settings** - `agtermctl config reload` re-reads `settings.json` and always prints `ok`. A failed
  reload shows the "Config reload failed" bar in the window. There is no ghostty config in agterm-win.
  `restoreRunningCommand` acts on the capture at once; whether a pane runs its saved command is read when its window opens.
- **Logs** — agterm-win writes app diagnostics through `System.Diagnostics.Trace`
  (OutputDebugString); read them with a debug-output viewer such as Sysinternals DebugView. Traced:
  keymap chord conflicts (`keymap: …`), notification registration and show failures, unsupported
  notification sounds, `Settings reload failed: …`, and WebView2 process failures. Failures the user
  must see go to the failure bar (InfoBar) in the window: "Terminal failed to start", "Config reload
  failed", "Command failed".
- **Files** — keymap `~\.agterm-win\keymap.conf` (`<configDirectory>\keymap.conf` when `settings.json`
  sets `configDirectory`); programs that a restore does not run again `restore-denylist.conf`, next to
  `keymap.conf`; settings `~\.agterm-win\settings.json`; window state
  `~\.agterm-win\windows\<window id>.json`; socket path in `$AGTERM_SOCKET`.

### "Custom action does nothing"

Causes, in order: a parse error (see the diagnostics); the chord conflicts with a built-in or another
custom command and was dropped to palette-only (it still runs from the custom command palette,
`Ctrl+Shift+O`); a reserved chord (`ctrl+tab` with any modifiers, `ctrl+1`/`ctrl+2`, `ctrl+shift+f1`); a
modifier-less key (the line becomes palette-only — a custom chord starts with a modifier or `f1` to `f20`); `cmd` and `ctrl` both mean Ctrl on
Windows, so `cmd+k` and `ctrl+k` are the same chord; it fires only while a terminal pane has keyboard
focus, not from a palette or the inline rename box; it runs in `pwsh.exe -NoLogo -NoProfile
-NonInteractive -Command` (or `%COMSPEC% /d /c` when `pwsh.exe` is not on PATH), so profile aliases and
functions are missing and PATH is the one agterm-win started with — use full paths. A non-zero exit posts
no failure bar; only a missing session directory posts "Command failed". Reload after edits:
`agtermctl keymap reload`.

### "An overlay or --command session opens then instantly closes"

The program exited immediately. `session overlay open` runs its command through `%COMSPEC% /c`; check
`agtermctl session overlay result --json` — `exitCode: 9009` is cmd's "is not recognized" (command not
found). `session new --command` and `session scratch --command` start the program directly, with no
shell; a program that is not found shows the "Terminal failed to start" bar with
`CreateProcessW failed for: <command>`. All three use the environment agterm-win started with, so a PATH
change made after agterm-win started is not seen until it restarts. Fix: give a full path
(`C:\Tools\mytool.exe`) or wrap the command in a shell (`pwsh -c 'mytool'`). Any OTHER exit code just means
the program ran and exited on its own — the overlay/session closes when its command finishes, by design.

Copy and paste chords are handled in the terminal pane, after the keymap, so a user `map` on the same
chord wins.

Ctrl+C, Ctrl+Shift+C and Ctrl+Insert copy the selection. With no selection the key goes to the program,
so Ctrl+C still sends an interrupt (0x03). Ctrl+V, Ctrl+Shift+V and Shift+Insert paste the clipboard
text. A clipboard with no text pastes nothing. Right-click pastes too, unless `settings.json` sets
`"rightClickPaste": false`. There is no select-all chord; use `agtermctl session select-all`.

A mouse selection goes to agterm-win's own selection buffer, and a middle-click pastes it (multi-line
text asks first when the program has bracketed paste off). The Windows clipboard changes only with
Ctrl+C or when `settings.json` sets `"copyOnSelect": "clipboard"`; `"off"` keeps selections nowhere.
`agtermctl session select-all` also fills the selection buffer, and the Windows clipboard too in
`"clipboard"` mode.

### "The agent session did not come back after a restart"

The pane ran Claude Code, Copilot CLI or Codex, and after a restart it is a plain shell. Check, in order:

- **"Restore running commands on restart" or "Resume agent sessions after restart" is off.** Both must be
  on (`restoreRunningCommand` and `resumeAgentSessions` in `~\.agterm-win\settings.json`). The hint under
  the second toggle in Settings > General shows, per agent, whether its hooks are on, off or not found.
- **Codex skipped the hooks.** Codex runs a new hook only after the user trusts it; it asks the next time it
  starts. Codex hooks also do not install when the user profile path has a space.
- **Codex's background server is running.** A server started before the setting was on keeps Codex
  sessions, and their hooks, outside the pane. Run `codex app-server daemon stop` once. If the hint says
  `daemon_auto_start = true` is set in `~\.codex\config.toml`, that line keeps the server on; remove it.
- **No message was sent to Codex.** Codex pins its session on the first message, so a Codex pane with no
  message comes back as a shell.
- **The hook failed.** Read `~\.config\agterm\agent-resume\agent-resume.log`. Run
  `agtermctl tree --json` and check that the pane has `restoreCommand`.
- **The user left the agent.** `/exit` or Ctrl+D clears the pin on purpose, so the pane comes back as a
  shell.

### "My session restore override didn't fire"

You set `session restore` but the pane came back as a plain shell (or re-ran the old captured command).
Check, in order:

- **The "Restore running commands on restart" setting is off.** The override obeys the same master switch
  as the rest of restore; a `set`/`--none` while it is off succeeds but nothing runs on relaunch (the
  response says so in `result.text`). Set `"restoreRunningCommand": true` in
  `~\.agterm-win\settings.json` and restart agterm-win; the setting is read when a window opens.
- **The pane resolved to the scratch, or you pinned `--pane right` on a session with no split.** Both are
  rejected at set time (`the scratch terminal is never restored` / `session has no split`), so nothing was
  pinned — re-read the command's output.
- **It already fired once this launch.** The override is consumed once per launch: after it runs, a second
  surface for the same pane in the SAME session gets a plain shell. It is still pinned — `tree` reports
  `restoreCommand` — and fires again on the NEXT restart.
- **The split was hidden at quit.** A hidden split is not restored at all, so its override describes a pane
  that no longer exists: the pin is DROPPED on that launch (`tree` stops reporting `splitRestoreCommand`)
  rather than left to fire into a later manual `Alt+D` split. Show the split before quitting, and re-pin
  after a launch that dropped it. The split pin is also dropped when the split pane's shell exits and the
  split closes.
- **You reopened a closed session or a closed window, not relaunched the app.** The override fires only on
  an app-launch restore — reopening a recently closed session and reopening a closed window do NOT arm it.
  Quit and relaunch agterm-win to see it fire.

Confirm what is pinned from `tree --json`: the node's `restoreCommand` (main pane) / `splitRestoreCommand`
(split pane) reports the persisted value, which survives after the override fires, so a read at any point
shows the truth.

### "notify says ok but no notification appears"

Check the `notificationsEnabled` field in `~\.agterm-win\settings.json` first (apply a change with
`agtermctl config reload`). With it `false`, `notify` succeeds and the unseen badge still rises, but no
banner is posted — the command answers `ok` with
`result.text` = `badge updated, but "Show notification banners" is off, so no banner was posted`
(a delivered notification carries no `result.text`). agterm-win posts banners as Windows app
notifications; when it cannot register or show one (for example when it runs elevated), it shows the
notification in a bar inside the window instead. Windows notification settings and Do not disturb can
also hide a banner that was posted.

To separate "never posted" from "posted but not shown": `tree --json` shows a rising `unseen` on the
target session whenever the command reached the notification path, and Trace (see Logs above) records
notification registration and show failures.

### "The agent-status glyph updates the wrong session"

One session's glyph blinks/changes while the work is happening in a DIFFERENT session — typically when
the agents run inside tmux (or a tmux-backed session manager like agent-deck). Cause: the working
process inherited another session's `AGTERM_SESSION_ID`, and the script that sets the status passes
that id as `--target`. The usual carrier is a long-lived daemon started from inside an agterm-win
session — a tmux server captures the spawning shell's `AGTERM_*` into its GLOBAL environment
(`tmux show-environment -g | grep AGTERM`), and every pane created on that server inherits it, no
matter which client attaches. Diagnose: in the shell that runs the agent, compare
`echo "$AGTERM_SESSION_ID"` with the session's `id` in `agtermctl tree --json` — if the id is not the
session the process lives in, it leaked. Fix a poisoned tmux server without restarting it:
`for v in AGTERM_ENABLED AGTERM_PANE AGTERM_PANE_ID AGTERM_SESSION_ID AGTERM_SOCKET AGTERM_WINDOW_ID AGTERM_WORKSPACE_ID; do tmux set-environment -g -r "$v"; done`,
then restart the affected panes/processes (a respawn is enough; existing processes keep their
inherited copy). Prevent it: start daemons and session managers with the variables scrubbed
(`env -u AGTERM_SESSION_ID … <cmd>`, full list in SKILL.md), or from a shell outside agterm-win.

### "Copilot status stays active after an error, or does not update"

Run **Menu (⌄) ▸ Help ▸ Install Agent Status Hooks** again to update the owned Copilot hooks, then restart Copilot CLI so it loads the updated configuration. Both the hooks and skill installers use `COPILOT_HOME` from agterm-win's environment, or `~\.copilot` when it is unset or empty. Set the same value before starting agterm-win and Copilot CLI. An override that points to a missing directory is skipped; it does not install to `~\.copilot` instead.

An unrecoverable Copilot error clears the unfinished status. A recoverable error leaves it active, and an ordinary completed turn keeps its completed indication. Session-end cleanup tracks the Copilot session identity, so detached `/clear` handlers cannot erase a replacement prompt's status. A background subagent's prompt, stop, notification, error or session end does not change the parent's glyph. Its tool calls set the glyph active, as they do for Claude Code.

Status delivery failures are recorded locally in `~\.config\agterm\agent-status\agent-status.log`, with a UTC timestamp, the `agtermctl` exit code and stderr. The hooks still exit 0 so a missing tool or unavailable pipe does not interrupt the agent. Successful delivery and calls outside agterm create no log. If the log cannot be written, the hook reports that on stderr. The log contains no hook payload, prompt, transcript or credentials; review and scrub stderr before sharing it. App diagnostics still use Trace, not this file.

### "OpenCode status does not show"

Run **Menu (⌄) ▸ Help ▸ Install Agent Status Hooks** and read the OpenCode line of the result, then restart OpenCode so it loads the plugin: `~\.config\opencode\plugins\agterm-status.js` for OpenCode 1.x, `~\.config\opencode\plugins\agterm-v2\tui.js` for 2.x. The installer runs `opencode --version` with the environment agterm-win was started with, and asks for the version when it cannot read it. After an upgrade of OpenCode from 1.x to 2.x run the installer again. The configuration directory must already exist; start OpenCode once to create it. For 2.x it can be another one: `OPENCODE_CONFIG_DIR`, or `opencode` in `XDG_CONFIG_HOME`. A file with that name that agterm-win did not write is left untouched: move it away and install again.

With two permission prompts open, the glyph stays blocked until both are answered. Delivery failures go to the same `agent-status.log` as the Copilot hooks above.

### "Ctrl+Z does not undo in Claude Code"

This is not an agterm-win bug, so do not file it. Claude Code binds its input undo (`chat:undo`) to Ctrl+_ (Ctrl+Shift+-) and Ctrl+-, not to Ctrl+Z, in any terminal. Ctrl+Z undoes at the PowerShell prompt because PSReadLine binds it there, but PSReadLine does not read keys while Claude Code runs in the pane. Use Ctrl+Shift+-, or have the user add the binding in `~\.claude\keybindings.json`. Merge it into an existing file and do not overwrite the file:

```json
{ "bindings": [ { "context": "Chat", "bindings": { "ctrl+z": "chat:undo" } } ] }
```

Claude Code picks the file up without a restart.

## Reporting: decide bug vs unsupported FIRST

- A **supported** thing misbehaves (a documented command/feature does the wrong thing, a crash, a parse
  bug) → a GitHub **issue** filed as a bug.
- The user wants something **not supported**, or it is a question / idea / "can it do X" → a GitHub
  **issue** that says in its title that it is a feature request or a question. Do NOT file a feature
  request as a bug. The repository has no Discussions.

## Hard rules for filing

1. **Never run any `gh` command without the user's explicit approval in this conversation.** Drafting
   is fine; posting needs a clear go-ahead ("post it").
2. **Check tooling first** — `gh auth status`. If `gh` is missing or not logged in, do NOT install or
   authenticate it. Give the user the prefilled content plus the URL to paste it into:
   - issue: <https://github.com/Dis1092006/agterm-win/issues/new>
3. **Draft first.** Show the user the full title and body, and get explicit approval before any `gh`.
4. **Scrub sensitive content** before showing or posting: API tokens/keys, passwords, internal
   hostnames/IPs, usernames embedded in absolute paths (replace with `~` or `<user>`), private repo
   names, and the contents of a selection / `session.copy` / clipboard. When unsure, ask.
5. **Gather the repro facts yourself** where you can: the build version (`agtermctl --version` prints the
   version and commit of the `agtermctl.exe` published next to `agterm-win.exe`), `agtermctl tree --json`
   shape, a scrubbed `keymap.conf` excerpt, a scrubbed DebugView (Trace) excerpt, and the text of any
   failure bar.

## Issue template (bug)

```
Title: <short, specific>

What happened: <one or two sentences>
Expected vs actual: <…>
Steps to reproduce:
1. …
2. …
Environment: agterm-win <version>, Windows <version>
Logs: <scrubbed DebugView (Trace) excerpt and failure bar text, if any>
Config: <scrubbed keymap.conf lines, if keymap-related>
```

File it (only after approval) with `--body-file -` so a multi-line body is not mangled by quoting:

```bash
gh issue create -R Dis1092006/agterm-win --title "<title>" --body-file - <<'EOF'
<body>
EOF
```

## Feature request / question

```bash
gh issue create -R Dis1092006/agterm-win --title "Feature request: <title>" --body-file - <<'EOF'
<body>
EOF
```

Use a `Feature request:` or `Question:` title prefix. Same draft-first, scrub, and explicit-approval
rules apply.
