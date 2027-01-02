# Upstream agterm changes from v0.40.0 to v0.51.1

Snapshot of 2027-01-01. It compares v0.40.0 `c63e5158` (2026-11-02), where `docs/upstream/delta-ed831ab-to-v0.40.0.md` ends, with the tag v0.51.1 `d6157240` (2026-12-31). There are 858 commits and 21 releases between them.

This file continues that catalog and has the same purpose: a list to choose features from, one at a time. The pin stays `7df70fe`. "The first catalog" below means `delta-7df70fe-to-v0.36.0.md`, and "the second catalog" means `delta-ed831ab-to-v0.40.0.md`. When a change extends an item there, this file names the section and does not repeat the item.

Sources:

- Upstream `CHANGELOG.md`, sections v0.41.0 to v0.51.1. `#NNN` below is an upstream PR.
- `git log c63e5158..v0.51.1` in the upstream repository.
- `docs/upstream/surface-v0.51.1.json`: the output of `tools/extract_surface.py` at `d6157240`, in the same format as `parity/surface.json`.

Sections 11 to 13 (Live sessions, remote hosts and agterm-server, the iPhone app) list capabilities, not every change. Their fixes are in the upstream changelog.

## Port status

Each item ends with its state in agterm-win:

- `Port: done`: implemented, with the agterm-win PR or commit.
- `Port: partly`: some of the item is implemented; the line says what is missing.
- `Port: not done`: not implemented.
- `Port: not applicable`: the item has no Windows form; the line says why.

A port PR is written `agterm-win #N`. A command or field taken from upstream is also listed in `parity/adopted.json`, and a difference the port keeps on purpose is described in `docs/PLATFORM-NOTES.md`.

## Size

| | v0.40.0 `c63e5158` | v0.51.1 `d6157240` | difference |
|---|---|---|---|
| Protocol commands | 131 | 195 | +64 |
| ControlArgs | 102 | 143 | +41 |
| ControlResult | 45 | 59 | +14 |
| Session node in `tree` | 61 | 84 | +23 |
| Workspace node in `tree` | 8 | 9 | +1 |
| Window node in `tree` | 10 | 12 | +2 |
| Keymap actions | 54 | 73 | +19 |
| `{AGT_X}` tokens | 12 | 12 | 0 |
| AppSettings | 55 | 66 | +11 |
| Snapshot | 10 | 12 | +2 |
| WorkspaceSnapshot | 5 | 7 | +2 |
| SessionSnapshot | 27 | 33 | +6 |

Nothing is removed. None of the names in `parity/windows-only.json` is in the v0.51.1 snapshot.

The format of the snapshot is unchanged. Upstream renamed `BuiltinAction` to `Action` and added 14 palette commands to it that `keymap.conf` does not accept (`606378c5`, #1376). `keymap.actions` in the snapshot holds only the actions `keymap.conf` accepts, as before.

The snapshot does not have:

- Event kinds. `ControlEvents.swift` has seven new ones: `opener.run`, `progress`, `page`, `review.opened`, `review.changed`, `review.later` and `review.ended` (section 14).
- Fields at the top of `tree`: `sidebarDensity`, `sidebarWorkspaceWeight`, `sidebarSelection`, `sidebarPanel`, `activeProjection`, `projections`, `snapshotUnsaved`, `canGoBack`, `canGoForward`, `snoozeWakeMode`, `remote` and `catalogViewers`.
- Fields of `surfaces[]`: `device`, `attachEnded`, `attachWaiting`, `remote` and `originPaneID` (section 12).
- Fields of `htmlOverlays[]`: `document`, `pdf`, `text`, `markdownView`, `acceptFiles`, `fileDrops`, `esc`, `ctrlTab`, `clicked`, `review`, `methods` and `fileTree` (sections 1 to 4).
- The tokens `$AGT_PATH` and `$AGT_LINE` of an `open` rule (section 4).

## 1. Reviews

- `agtermctl review open FILE`, `review open --diff [REV [REV]] [--staged]` and `review open --render PAGE.html` show a document, a git diff or a rendered HTML page over the session #1468. The user writes notes on lines and answers questions that `--cards FILE` pins to the text; `--wait` prints the answer. Commands `review.open`, `review.show`, `review.note`, `review.answer`, `review.submit`, `review.cancel`, `review.result`. All arguments are in one object, the arg `review`; the result is `review`. Port: not done.
- Notes are saved as they are typed and come back after a restart. The session shows `blocked` until the review ends. `tree` reports `reviews`, and `reportedStatus` with `reportedStatusPane`: the status the review hides #1468. Port: not done.
- `review.move` shows an open review over another session of its window, and `review.later` marks it as one to answer later #1479. Port: not done.
- `review open --folder DIR`: notes on any file of a folder #1497. Port: not done.
- Fixes: an email address in a reviewed markdown file crashed the app at every start #1522; a review that crashes while it opens is held back at the next start, with Open Again and Cancel #1525. Port: not done.

## 2. File viewers

These extend the second catalog, section 5. The port has image and markdown pages.

- Text pages #874: Cmd-click on a source, config or text file, or on a `path:line` location, shows it read-only with line numbers and syntax highlighting. `session overlay open --text FILE [--line N]`, args `textFile` and `line`. Cmd+Option-click reveals the path in Finder. Port: partly. A Ctrl+click on a relative path resolves it against the pane's directory (agterm-win #126). The text page, `path:line` and the reveal chord are not ported; such a file is revealed in Explorer.
- Log pages #899: a `.log` or `.out` path opens on its last lines and follows the file. `--tail N --follow-file`, args `tail` and `followFile`; `session.overlay.follow`. Port: not done.
- Search in text pages: `session.overlay.search` #899. Cmd+F goes to what is on top: a page, an overlay or the quick terminal. Port: not done.
- Line wrap: `session.overlay.wrap` #934. Port: not done.
- Diff pages: code colored by file language over row bands #921, steps between changes with `session.overlay.changes` #916, a file list with `session.overlay.files` #997. Port: not done.
- JSON Lines: `.jsonl` and `.ndjson` open one record per line, and `session.overlay.expand` lays each record out over several rows #1028. CSV and TSV open in columns, switched by the same command #1339. Port: not done.
- PDF: a clicked `.pdf` path, and `session overlay open --pdf FILE` (arg `pdf`) #1155. Port: not done.
- HTML files: Cmd-click on a local `.html` or `.htm` path opens it with no script and no network #917. Port: not done; a Ctrl+click reveals the file in Explorer.
- Files page #1497: File > Files and the action `open_files` (no chord) show the pane's git checkout, or its folder, as a tree with the selected file beside it. `session overlay open --folder DIR` (arg `folder`), `session.overlay.open.file`, `session.overlay.diff`. The setting `fileListWidth`. Port: not done.
- Esc or Cmd+. closes a viewer page, one layer per press #1110. Port: not done. Here Esc on a page reaches the page.
- Text, log, diff and markdown pages are native views #1313. Markdown gets Find, a heading list and folding `<details>`. Port: not applicable: the port shows pages in WebView2. Find and the heading list are not in its markdown page.
- `viewerZoom`: text viewers, markdown pages and reviews share one zoom, apart from web pages #1486. Port: not done; the port has one zoom, `htmlOverlayZoom`, for every page.
- Markdown details: YAML frontmatter shows as a code block #897; a wide table scrolls sideways #1484; smaller headings #1479. Port: not done for the frontmatter. The rest is visual.

## 3. HTML and web pages

These extend the first catalog, section 3, and the second catalog, sections 2 and 5.

- A page as a session of its own #930: `session overlay open --html|--url --page` sends `session.page`. The row holds companions, is saved and restored, and comes back from Recent Closed. SessionSnapshot `page`. Port: not done. The port has page companions, which are not restored.
- A markdown file as a page session or page companion: `--markdown FILE --page|--companion` #1244. Port: not done.
- Markdown links: a clicked markdown file follows relative links to its neighbours, with back and forward; `--markdown FILE --navigation` is the control form #931. Port: not done.
- `session.overlay.page` prints the page's HTML, or its rendered text with `--text` (arg `visibleText`, result `document`) #1285. Port: not done.
- A page and scripts talk both ways: `agterm.expose()` offers methods, `tree` lists them as `methods`, and `agtermctl call PAGE_UUID:group.method` runs one through `session.overlay.call` (args `method`, `params`; result `value`) #1483. `agterm.emit()` sends a `page` event #1493. Port: not done. The port has `data-agterm` tags and `agterm.request` (agterm-win #121).
- `--accept-files` gives a `--html --js` page the paths of files dropped or pasted on it (arg `acceptFiles`) #1144. `--file-drops` lets a loopback `--url --js --chromeless` page take dropped files with their contents (arg `fileDrops`) #1342. Port: not done.
- `--esc close|hide` on a `--url` page acts on an Esc that the page leaves unhandled (arg `esc`) #1312. `--ctrl-tab` offers Ctrl-Tab to a `--js` page before the session switcher (arg `ctrlTab`) #1520. Port: not done.
- `reload_page` on `cmd+r` reloads the page in front #1306. Port: not done. The port has `session.overlay.reload` and the button on the strip.
- The bar shows the page title first, then its address #1443. Port: not done: the strip shows the address first.
- Pages get the sidebar's color as `--agterm-sidebar-background` #1501. Port: not done; the port gives the background, foreground and palette.
- http pages at `*.localhost` names load in the overlay #1207. Port: done before upstream: WebView2 loads them. `--chromeless` still takes only `localhost`, `127.0.0.1` and `[::1]`.
- A web page over a dark theme flashed white #1311. Port: not done: a web page starts on a white canvas (`HtmlOverlayView.AddControl`).
- Another session in a panel: `session overlay open --session ID [--title-bar]` (args `session`, `titleBar`; `overlaySession` in `tree`) shows the session's panes, and the user can type in them #1511. It shows only Live panes (section 11). Port: not done.

## 4. Links, files and the clipboard

- `open` rules in `keymap.conf`: `open *.md COMMAND "$AGT_PATH"` runs a program on a clicked file instead of the built-in page #1051. `keymap list` reports the rules, and each run emits `opener.run`. `$AGT_LINE` carries the line of a clicked `path:line` #1210. A rule also takes files that have no page #1465. Port: not done.
- `agterm://session/<id>` links select the session on Cmd-click #964, also as plain text (`5eee361e`). The app registers the scheme, so a link from another program raises the window #1041. Port: not done.
- Holding Cmd over a link shows its target at the bottom of the pane #1001. Port: not done.
- Paste and drop follow one rule #1035: files paste as shell-escaped paths, otherwise text, otherwise a clipboard image is saved as a PNG and its path is pasted. Port: not done: paste takes text only, and a pane takes no dropped files.
- `session paste --stdin` pastes text without the clipboard, with `session.paste.text` #1091. Port: not done.
- With `linkOpenMode` on an overlay, a click replaces a hidden page that an earlier click opened; `htmlOverlays[].clicked` marks such a page #880. Port: not done.
- A clicked path at the end of a sentence opened nothing because of the trailing punctuation #881. Port: done before upstream: link detection leaves the punctuation out.
- A link to a public or Tailscale IP address opens in the browser, not in the overlay (`1c7e7f3d`). Port: not applicable: WebView2 loads plain http from any address. Upstream's overlay does not.
- `session overlay open` refuses `/dev/fd` paths #1078. Port: not applicable: Windows shells have no such paths.

## 5. Sidebar

- `sidebar.density default|compact|toggle`, the setting `sidebarDensity` #884. `sidebar.workspace-weight`, the setting `sidebarWorkspaceWeight`, from `light` to `bold` #1249. Port: not done.
- Tint colors teal, pink, brown, indigo and mint, and any `#rrggbb` from the CLI #890. A new tint starts on the last Show On pick #910. Port: not done: the port has the seven colors of v0.40.0.
- `workspaceChevrons` in `shownInterfaceElements`, on by default; the workspace menu gets Collapse Workspace and Expand Workspace #909. An empty workspace has no triangle #1407. Port: not done.
- HTML panel #1261: `sidebar panel open --html FILE [--js] [--height N] [--all-windows]` docks a page at the bottom of the sidebar. Commands `sidebar.panel.open`, `sidebar.panel.close`, `sidebar.panel.reload`, `sidebar.panel.collapse`, `sidebar.panel.expand`, `sidebar.panel.height` #1421. The arg `allWindows`; Snapshot `sidebarPanel`. Port: not done.
- Projections #1308: `sidebar.projection.set NAME SESSION...`, `sidebar.projection.show`, `sidebar.projection.delete`. The sidebar tree shows only the named list, and navigation stays inside it. The arg `sessions`. A window keeps its lists until it closes. Port: not done. The port's class `SidebarProjection` is unrelated.
- `tree` lists the selected rows as `sidebarSelection` #1435. Port: not done.
- `session select --no-reveal` (arg `noReveal`) selects a session without unfolding or scrolling the sidebar #1279. Port: not done.
- A workspace or companion group that a selection unfolded folds again when the selection leaves #1411. Port: not done: a revealed group stays open until it is folded (agterm-win #68).
- A click on a workspace icon folds the workspace at once #952. Port: partly. A row click folds with no delay here. With `workspaceRowClickExpands` off only the chevron folds, and upstream's icon still does.
- The marker of a folded parent takes the color of its most urgent companion and shows for a working one #1031. Port: partly: the port has the marker for a blocked, completed or unseen companion.

## 6. Companions and top-level sessions

These extend the second catalog, section 2.

- Top-level sessions outside workspaces #1069: `session new --workspace root`, `session move root`, the action `new_root_session` (no chord). `tree` lists the group as a workspace node with `root: true`; WorkspaceSnapshot `root`. The last named workspace can be deleted. Port: partly, in agterm-win #201: wire, tree and snapshot; the sidebar block and Recent Closed follow.
- Convert to Companion #926: a fresh shell takes the session's place, and the session moves under it. `session convert --companion` sends `session.companion.convert`; the action `convert_companion` (no chord). Port: not done.
- Move a companion under another session: `session move --parent SID [--index N]` sends `session.companion.move` (args `parent`, `index`) #1014. The same command makes a top-level session a companion, and `session move --top-level` sends `session.companion.promote` #1073. Several rows can be dragged at once #1227. Port: not done: a companion moves only among its siblings.
- Reopening a closed workspace could put a companion after an unrelated session, and closing that session closed the companion too #1214. Port: not done. `RegroupCompanions` looks for the parent only among the sessions of the reopened workspace.

## 7. Snooze, navigation and the dashboard

- Snooze #1274: `session.snooze --for 1h|4h|8h|1d|2d|1w [--wake MODE]` and `session.unsnooze`. The session leaves the sidebar, navigation and attention, and its alerts are muted; it keeps running. Actions `snooze_1h`, `snooze_4h`, `snooze_8h`, `snooze_1d`, `snooze_2d`, `snooze_1w` and `go_to_snoozed`, all without a chord. Args `until`, `wake`. `tree` reports `snoozedUntil`, `snoozeEffectiveUntil`, `snoozeWake` and `snoozeShowing`. The setting `snoozeWakeMode`, SessionSnapshot `snoozedUntil` and `snoozeMode`, `snoozed` in `shownInterfaceElements`. Port: not done.
- Back and forward through the visited sessions #1182: `session_back` on `cmd+[` and `session_forward` on `cmd+]`, `session go --to back|forward`, `backForward` in `shownInterfaceElements`. Port: not done.
- `previous_visible_session` and `next_visible_session` (no chord), `session go --to prev-visible|next-visible`: skip sessions in folded groups #1389. Port: not done.
- `session go --to N` selects the Nth session in sidebar order #953. Port: not done.
- The MRU dashboard follows the flagged view and the workspace filter #1238, and page sessions do not take its cells #1237. Port: not done: `DashboardMruMembers` takes the recent sessions of the whole window, and a recent page companion costs a cell.

## 8. Agent status and progress

- Progress bars: a program that reports OSC 9;4 gets a bar under its session's name #1164, program overlays too #1166. `session.progress set|pause|error|indeterminate|clear` (arg `percent`) #1167. `tree` reports `progress`; `sessionProgress` in `shownInterfaceElements`. Port: not done.
- **Behavior change:** a split session stays `active` while either pane works, and `tree` lists `activePanes` #1016. A status from another pane under a `blocked` one is recorded, so the error `blocked status owned by pane X` is gone. Port: not done: the port still answers that error.
- `tree` reports `statusSince`, when the status last changed #1308. Port: not done. `statusChangedAt` is ported.
- `session status --if-idle` (arg `ifIdle`) writes only over `idle` #959. Port: not done.
- Shapes `triangle-down`, `play`, `seal`, `bolt`, `bell` #898 and `checkmark` #947. Port: not done: the port has the six shapes of the pin.
- Typing in a session clears its unseen badge; the setting `badgeReset` picks the first key, Enter or never #960. Port: not done: a visit or `session seen` clears it.
- A `completed` status comes back after a window is reopened or the app restarts, when the shell kept running #1264. Port: not done. It needs section 11.
- Claude Code hooks: the row stays `active` while background subagents and workflows run #959, and while a background shell runs (`2b66c171`); `AGTERM_CLAUDE_IGNORE_SHELLS=1` turns the shell rule off #1098. Port: not done: `Stop` always sets `completed`.
- Claude Code hooks: a turn cancelled by an Esc from `session type` is cleared #1162. Port: not done: injected text never counts as an interrupt.
- Claude Code and Codex hooks give up after 5 seconds #1125. Port: partly: the Copilot CLI status hooks have a limit of 10 seconds, the Claude Code ones have none.
- Copilot CLI hooks #1120, #1121. Port: partly: the port has its own hooks since agterm-win #2 (PLATFORM-NOTES "Help menu"). After a finished turn, `/exit` (reason `user_exit`) leaves the status `completed`; upstream sets it to `idle`.
- Antigravity CLI (`agy`) hooks #1102, #1142, #1321. Port: not done.
- Codex hooks: subagents #1350, open prompts #1363, a Codex started by Claude Code #1117. Port: not applicable: the port does not install Codex status hooks.
- Skills and hooks for Codex go under `CODEX_HOME` #905. Port: partly: the resume hooks do, Install Agent Skill writes to `~\.codex`.

## 9. Control API and CLI

- `agtermctl act NAME` runs a built-in action by its keymap name through `action.run`, and `agtermctl call COMMAND --args JSON` sends any control command #1464. Port: not done.
- `agtermctl insert TEXT` types into the focused field of a page or an ask (arg `ask`, result `insert`) #1302; `--submit` presses Return through `insert.submit` #1426. Port: not done.
- `pick`: an item takes a hidden `search` string #1287. `pick --session S` binds a picker to a session, reported as `pick` on its node, and `--timeout` on `pick` and `ask open` cancels one left unanswered (arg `timeout`) #949. Port: not done.
- `session close --expect-companions UUIDS` closes only when the companions match, through `session.close.checked` (arg `expectCompanions`) #1119. Port: done. It differs in that the port has no remote or catalog refusals and no `--terminate` or catalog options to exclude (PLATFORM-NOTES "Upstream features adopted beyond the pin").
- `session close` answers `recentID` or `undoID`, and `session.undo` takes the second while the grace lasts #999. Port: not done.
- `session split close --pane-id ID` ends either pane, through `session.split.close.pane` #1445. Port: not done.
- `keymap.run.pane` runs a custom command in the pane that `--pane-id` names #1272. Port: not done.
- `workspace new --after|--before` #1437. Port: not done.
- `tree` reports `scratchCwd`, and a custom command from the scratch terminal gets the scratch's directory in `AGT_SESSION_PWD` #981. Port: partly: a relative link clicked in the scratch resolves there (agterm-win #126). The custom command still gets the main pane's directory.
- `tree` reports `snapshotUnsaved` while a window's state cannot be saved #900. Port: not done.
- `update.check`, `updates` in `version`, and an in-app update through Sparkle #1029; `updates` in `shownInterfaceElements`. Port: not done. Sparkle is for macOS only.

## 10. Keymap and keyboard

- `agtermctl keymap check FILE` checks a file with no running app and exits 1 on a diagnostic #1163. Port: done (upstream `03affdeb`).
- A `#` after an escaped quote or space no longer cuts a keymap command #1163. Port: done in agterm-win #180 (upstream `03affdeb`).
- `keymap.conf` can bind Ctrl-1 and Ctrl-2; unbound, they still focus a pane #1463. Port: not done: both are reserved.
- A held shortcut for navigation or font size repeats #1343, #1461. Port: done before upstream: the page sends a built-in chord on every key repeat.
- A focused page keeps the `undo_close` chord for its own undo #1387. Port: partly, in agterm-win #189: Ctrl+Z and Ctrl+Y, with or without Shift, stay with the page. Any other chord, the default Alt+Z included, still goes to the app (PLATFORM-NOTES).
- The release of a reserved shortcut no longer reaches the pane it switched to #1393. Port: done. Custom chords and leader keys are remembered in `consumedKeys` in `bridge.js`, built-in chords and Ctrl+Tab in `chordKeys`, until the release. A held key goes on repeating after the modifier is up, and those repeats do not reach the new pane either. A key held before the modifier went down keeps its release, because the program saw its press.
- Keyboard layout lock: the setting `inputSourceMode` adds **Switch on focus** #1161. The lock holds in every agterm window #925 and over a page #904. Port: not done: the lock holds only in a terminal. It ends when another app takes the keyboard (upstream #988), as in the port.
- Repairs of the keyboard focus in Find, renames, palettes and the dashboard #1452, #1454, #1456, #1475, #1488, #1414. Port: not applicable: they follow from AppKit focus rules.

## 11. Live sessions

All items depend on the first catalog, section 1. Port: not done for the whole section, except where an item says otherwise.

- Running commands are recorded every 5 minutes, so they come back after a crash #1223. This covers Re-run commands too. Port: not done: the port records at quit and on `restore.capture` (agterm-win #181).
- The scratch terminal has its own daemon and survives a relaunch #999. SessionSnapshot `scratchPaneIdentity`.
- Live panes start the shell named in ghostty.conf `command` #895. A Live pane holds its program until the terminal attaches #1083.
- The session host starts as a background job on macOS 27 #987 and is replaced after an update or a new login #972; `liveHostStale` and `splitLiveHostStale` in `tree`. Sessions keep Accessibility, Screen Recording and the microphone across updates #1491.
- zmx is v1.0.1 #1077. `zmx.kill.pane` ends one daemon by its pane token #999.
- Fixes in capture at quit #918, #1043, lost last output #1056, `session restart` right after `session new` #1286, a freeze on close #1125, #1370, and a broken `settings.json` that ended Live shells #1211.

## 12. Remote hosts and agterm-server

All items depend on the first catalog, sections 1 and 2. Port: not done for the whole section.

- agterm-server #949: a headless agterm on a Linux host serves the control API and runs sessions as daemons. `server install HOST` installs it. It serves the message bus #996, events and `session wait` #999. Results `headless`, `versions`; `ended` and `interactions` on the session node; SessionSnapshot `ended`.
- Remote windows: `window.remote.open` shows a server's sessions in a window that mirrors it #949, and another Mac's window too (arg `originWindow`, result `macCatalog`) #1018. The action `open_remote_window`. `window.remote.dismiss` #949; `window.remote.reconnect` and `session.reconnect` #1257. `remote` and `catalogViewers` on the window node; `pending`, `scratchBacked`, `scratchPaneID` and `scratchPendingMessages` on the session node.
- Detach and terminate: `session.detach`, `session.reattach`, `workspace.detach`, `workspace.reattach`, the action `detached_sessions` #949; `session.terminate` #999.
- The catalog protocol between the two ends #949: `catalog.subscribe`, `catalog.op`. Args `opID`, `epoch`, `rev`, `panes`, `scratch`, `attachPending`; the result `receipt`; Snapshot `catalogOperations`.
- New Remote Session #1034: `session new --remote HOST` sends `session.remote.new`; the action `new_remote_session`. `remote.list` prints `remotes.conf` (result `remotes`) #1231. Attach Remote Attention, the action `attach_remote_attention` on `cmd+opt+shift+r` #1143. File > Edit Remotes #1169.
- Attached sessions act like local ones #999: split, scratch, restart, undo and Recent Closed run on their host, and the rows come back after a relaunch. WorkspaceSnapshot `attached`. `remoteSessionID` #937 and `followsCompanions` #1044 in `tree`. A rename goes to the origin #1196. `zmx attach --workspace` #1049.
- Pane lead: asks, picks, pages and sounds go to the Mac that leads the pane #1023; a lead is taken back after a reconnect #1072 or a relaunch #1082. SessionSnapshot `leads`.
- Files across hosts: a clicked path opens from the far side #923, pasted files are copied there #1035, Cmd+Option-click saves a file here #1472, and `open` rules get a local copy #1465. Viewer pages work on remote sessions #891, #978. Page events from a remote page carry the result `originPageID` #1493.

## 13. The iPhone app

It connects to a Mac or an agterm-server host over ssh, shows the sessions with their status and opens one pane at a time #1179. Everything here depends on sections 11 and 12. Port: not done for the whole section.

- Pairing: `phone pair`, `phone list`, `phone remove`, Settings > Phones #1179. The setting `pairingSshd` names another ssh server #1204.
- Agent questions: Claude Code's questions show as cards. `ask.agent` (args `token`, `context`; result `token`), `question.answer` (args `question`, `button`, `selected`) and `question.presence` (arg `viewer`) #1179.
- Alerts wait while a Mac is in use; the setting `macIdleMinutes` #1186, #1190. A session alerts at most once in 10 minutes #1247.
- Sessions from the phone: new, rename, duplicate, close, custom commands #1272, snooze #1274, flag #1326.
- Terminal: compose sheet #1201, #1291, keeping the host's size #1278, selection by word #1424, dictation #1428, inline images #1328, swipes between panes #1324. The setting `phonesUseTheme` #1251.
- Pages on the phone #1215, and the Mac's sidebar panels through `sidebar.panel.attach` #1372.

## 14. Events

These extend the second catalog, section 10.

- `opener.run` #1051 (section 4). `progress` #1164 (section 8). `page` #1493 (section 3). `review.opened`, `review.changed`, `review.later`, `review.ended` #1468, #1479 (section 1). Port: not done.
- An `agtermctl events` from before v0.51.0 that runs without `--kind` exits on the first `page` event #1493. Port: not applicable: the port sends no `page` events.
- Idle `events`, `session wait` and `msg read --wait` cost the app less CPU #955. Port: not applicable: the change is in upstream's own socket server.

## 15. Settings and persistence

Nothing is removed or renamed.

- `confirmQuit`: the quit question can be turned off #1112. Port: done in agterm-win #142 (upstream `b4460858`).
- `AppSettings`, the other new fields: `sidebarDensity`, `sidebarWorkspaceWeight` (section 5), `snoozeWakeMode` (section 7), `badgeReset` (section 8), `inputSourceMode` (section 10), `viewerZoom`, `fileListWidth` (section 2), `macIdleMinutes`, `phonesUseTheme`, `pairingSshd` (section 13). Port: not done.
- New values in `shownInterfaceElements`: `workspaceChevrons`, `backForward`, `snoozed`, `sessionProgress`, `updates`. Port: not done. The port keeps the pin's `hiddenInterfaceElements`.
- Snapshot, WorkspaceSnapshot and SessionSnapshot fields are in sections 3, 5, 6, 7, 11 and 12. Port: not done.

## 16. Behavior changes in commands already implemented

These items change what agterm-win already does. They do not depend on new features. The status change of #1016 is in section 8, and the fixes of #1214 and #1238 are in sections 6 and 7.

- A session or window reopened while the app runs runs its `session restore` pins; before, only a launch did #1348, #1403. Port: not done: `SessionFrom` arms the pins only for a launch.
- A new or reopened session that takes the selection clears the auto-reset `completed` of the session it replaced #1265. Port: partly. A session reopened from Recent Closed goes through `SelectSession`, which clears it. `AddSession` sets the selection directly and leaves it.
- With "Current session's directory", a new session from another workspace's row takes its folder from that workspace's most recent session #873. Port: not done: it takes the folder of the selected session.
- A page that clears session flags clears them in its own window, not in the frontmost one #1261. Port: partly: a `clear` with no target and no window goes to the page's window. With the target `active` and no window it still clears the frontmost window's flags; upstream takes the page's window there too.
- A hidden split keeps the pane the user chose when the user returns to a session with an old `blocked` or `completed` status #1416. Port: done before upstream: only an attention step or idle auto-follow reveals the pane that set the status.
- Captured commands were lost when the app quit before its window opened #1356. Port: done in agterm-win #181: a pane that never opened keeps its command.
- A pane overlay could return 0 without running its command (`a6eb50dd`). Port: not applicable: the cause is a SwiftUI view that is reused with an empty command.
- `font` with `--pane right` was refused under an open page when the right pane had not started #1488. Port: done before upstream: the page is checked before the terminal.
- A theme previewed in the picker could be saved by another settings change #1113. Port: not applicable: the cause is in upstream's picker; the port previews a theme without writing it to the settings.
- The color scheme query answered light on a dark Mac when one theme served both appearances #961. Port: not applicable: xterm.js answers from the pane's own colors.

## 17. Outside parity

- macOS and rendering: ghostty v1.4.0 #883; window drags on macOS 27 #1335; sidebar leaks on macOS 27 #1097, #1130; App Nap #1125; `minimum-contrast` in a translucent window #1171; flicker with the compact toolbar #995; window title updates #817, #911; native HUDs #1297; hover help in Settings #1164; `launch` log category #1080.
- Help > Install Hub, which installs the separate project agterm-hub #1506.
- No code: cookbook recipes, among them `two-agent-mailbox-chat` #876, `annotate-document`, `session-finder` #1287, `recent-projection` #1308 and `teleport-session` #1231; the section Socket requests in the command reference #1506; the site.

## How to recompute

```
git -C <agterm-clone> fetch origin --tags
git -C <agterm-clone> log --oneline c63e5158..v0.51.1
```

A surface snapshot of the tag, without a checkout:

```
python tools/extract_surface.py --agterm "<agterm-clone>" --ref "v0.51.1" --out "surface-new.json"
```

Compare the result with `docs/upstream/surface-v0.40.0.json` for the size table, and with `parity/adopted.json` and `parity/windows-only.json` for name clashes. Event kinds and the fields listed under Size are not in the snapshot; read them from `ControlEvents.swift`, `ControlTree.swift`, `ControlProjection.swift` and `ControlProjection+Text.swift` in `agtermCore/Sources/agtermCore` with `git -C <agterm-clone> show v0.51.1:<path>`.
