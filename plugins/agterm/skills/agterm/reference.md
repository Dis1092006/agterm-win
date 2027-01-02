# agterm control reference

Full detail for every `agtermctl` command. See `SKILL.md` for the model and addressing overview, and
`examples.md` for recipes. Each command names its wire command (the `command` field of the JSON
request) as "Wire: `name`.".

## Connection and output

- **Transport**: the app listens on a Windows named pipe. `AGTERM_SOCKET` holds a socket path
  (`<state dir>\agterm.sock`), not a pipe name; agtermctl derives the pipe name from that path. The
  variable can be absent; then run agtermctl without `--socket`.
- **Socket resolution** (when `--socket` is omitted): agtermctl uses the state directory's
  socket, `~\.agterm-win\agterm.sock` by default. It does not read `AGTERM_SOCKET` itself. Passing
  `--socket "$AGTERM_SOCKET"` is the safe explicit form when the variable is set.
- **`--json`**: prints the server's response line unchanged, so a field this agtermctl build does not
  know still reaches you. Without it, ordinary mutations print `ok`, batch
  close/move prints the affected session count, and `tree`/`window list` print a human listing. Use
  `--json` when you need to read ids or values back.
- **Response shape**: `{"ok": true, "result": {…}}` or `{"ok": false, "error": "<message>"}`.
  `result` carries one of: `id` (affected/new session/workspace/window), `text` (session copy/text),
  `exitCode` (overlay result), `count` (diagnostics/search), `affected` (sessions actually changed by a
  batch close/move), `tree` (the tree), `windows` (window list), `ratio` (session resize), `theme`,
  `themes`, `sync`, `light`, `dark` (theme), `events` (events.read), `pick` (pick result), `ask` (ask
  result), `pane` (the pane `ask open` placed a terminal question on). The process exit code is non-zero
  when `ok` is false, and the error goes to stderr as `error: <message>`.
- **Options go after the subcommand**: `agtermctl session type "ls" --target active`, never before it.

## events

`agtermctl events [--json] [--kind KIND ...] [--run UUID --after SEQ] [--limit N]` continuously
prints control events. Wire: `events.read`. Each poll is one ordinary pipe connection and one
`events.read` response. The CLI immediately reads again after a non-empty page and waits 250 ms only
after an empty page.

With no cursor, the first read subscribes from now: it returns an empty batch anchored at the current
tail, and the CLI prints only later events. The app keeps a non-destructive ring of the latest 4,096
events for its current process run. Independent readers do not consume one another's events.

The event kinds and payloads are:

- `status`: `name`, normalized `status` (`idle`|`active`|`blocked`|`completed`), a `blink` boolean,
  and optional `pane`, `color` and `shape` (the last two being the per-call `--color`/`--shape`
  overrides). An event fires whenever the whole indicator changes, not just the state name — so a
  change to `blink`, `pane`, `color` or `shape` alone is a real event you can watch, while re-asserting
  an identical indicator emits nothing. Clearing emits `idle`.
- `notify`: `name`, effective `title`, and `body`. It is emitted for an accepted notification,
  including when desktop banners are disabled.
- `session.created` / `session.closed`: session `name`, emitted when the session enters or leaves a
  visible window tree. Undo emits a new `session.created`; grace-period finalization does not emit a
  second close. A companion's `session.created` also carries `parent`, the parent's id; the human line
  reads `HH:MM:SS session.created NAME parent=ID`.
- `tree.changed`: an empty payload and the affected window id. Name, membership, and ordering changes
  emit it, and so does a `session tint` or `workspace tint` that changes the row's tint. Opening or closing a session overlay and opening, closing or expiring a HUD also emit it. A `session info` set or clear that changes the line, and an info line that expires, emit it too.
  Read `tree --json` for the current snapshot.
- `pane.focused`: `name` (the session name), `pane` (`left` or `right`) and `paneID` (the stable
  surface token of the focused pane, omitted when the pane has none). It fires when the focused pane of
  a session changes, for example when focus moves between the main and the split pane, or when the
  focused split pane closes. A change that moves and returns inside 100 ms emits nothing. A swap of the
  two panes emits nothing, because the same surface keeps focus.
- `app.launched`: an empty payload with no window, workspace or session. The app emits it once per
  process run, at launch, when the control server is accepting connections. A launch whose control pipe
  could not be created emits none, and a later restart of the server does not emit it either. A client
  that reads from the start of the ring sees it, and a client that subscribes from now does not.
- `session.selected`: `name` (the newly selected session) and `previous` (the session id selected before,
  omitted for the first selection). The event fires whoever made the selection, a click, a chord or a
  control command. A cleared selection carries no session.
- `pane.split` / `pane.scratch`: `name` and `status` (`shown` or `hidden`), when the split pane or the
  scratch terminal is shown or hidden.
- `remote.opened` / `remote.closed`: accepted by `--kind` and by `hooks.conf`, but agterm-win has no remote
  sessions, so they never fire.
- `message`: a message was queued for a pane. `session` is the recipient's session and the payload
  carries the recipient's `paneID`, the sender's address as `from` (absent for a sender outside
  agterm-win) and `messageID`; never the body. One event per delivered recipient. The human line reads
  `HH:MM:SS message NAME pane-id=ID from=SENDER id=MESSAGE-ID`, with `from=-` for an anonymous sender.

`status` events also carry `previous`, the status before the write. It equals `status` when only the
shape, color, pane or blink changed.

Every event has `seq` (app-wide sequence), `ts` (Unix timestamp), `kind`, optional
`window`/`workspace`/`session` ids, and `payload`. Human mode prints one compact line. `--json` emits
one bare `ControlEvent` JSON object per line and flushes promptly.

`--kind` may be repeated or comma-separated. Unknown kinds are errors. Filtering advances the global
cursor across nonmatching events, so changing a filter does not replay skipped history. `--limit`
defaults to 100 and accepts 1 through 1,000.

The raw `events.read` response stores the batch under `result.events`:

```json
{"ok":true,"result":{"events":{"run":"01234567-89AB-CDEF-0123-456789ABCDEF","next":42,"items":[]}}}
```

A no-cursor response supplies the `run` and `next` anchor. Resume with both values:
`agtermctl events --run RUN --after NEXT`. The options must appear together. The streaming `--json`
format contains bare events rather than this batch envelope, so a restart-safe client must retain the
cursor from raw `events.read` responses.

Cursor failures return `ok: false`, one of `event run changed`, `event cursor expired`, or
`event cursor is ahead of the current sequence`, plus the current empty anchor under
`result.events`. Treat them as data-loss boundaries. Do not silently use the supplied anchor unless
the caller explicitly accepts dropping the missing interval. `agtermctl events` exits non-zero on a
cursor, transport, or server error. The one exception is a busy pipe once the stream holds a cursor: the
app is there but does not take the connection. The CLI retries with the same cursor, waiting 250 ms and
doubling up to 4 s, and exits non-zero about 30 s after the first refusal in a row, so it never waits
forever on an app that does not answer. A missing pipe means the app quit and exits at once.
`agtermctl session wait` retries the same way.

## Addressing

- `--target` defaults to `active` (the selected session / current workspace). Accepts a full UUID
  (case-insensitive) or a unique prefix. Zero matches → `no such <noun>: <target>`; ambiguous prefix →
  `ambiguous <noun> prefix '<target>' → <ids>` (the error lists candidates).
- For a WORKSPACE, `active` is where a new session lands: one created in the foreground (the GUI's New Workspace, or `workspace new` without `--collapsed`) until the selection CHANGES — to a different session or to none at all, as when you close the last one — or `workspace select` names another, it is deleted, or focusing another workspace hides it. Hiding drops it for good, so `workspace focus off` does not restore it. Reselecting the already-selected session does not count: `session select`, `overlay open --follow` and single-session `session go` leave it in place. `workspace select` on an EMPTY workspace has no session to select, so it takes the target instead (and unfocuses another focused workspace to reveal it). Else, in the sidebar tree while the applied focus filter shows exactly one workspace and the selected session is outside it or nothing is selected, that one; else the selected session's workspace (the top-level sessions when the selected session is one of them), else the last named workspace, else the top-level sessions. A background create (`workspace new --collapsed`, `session new --create-workspace --no-select`) never takes it. The tree workspace node's `active` flag reads the SELECTED session's workspace only, so right after a foreground create it can name a different workspace than `--target active` resolves to; address by id when the two must agree.
- **For an agent, `active` is the USER's GUI-selected session, not yours.** Your shell is
  `$AGTERM_SESSION_ID`; the user is usually on a different session while you work. Pass
  `--target "$AGTERM_SESSION_ID"` on any session-scoped command (`overlay open`, `scratch`, `type`,
  `text`, `background`, `status`, `copy`, …) that must act on the session you run in — otherwise it hits
  whatever the user has selected. `overlay open` opens in the background without switching the user
  (both full and floating); pass `--follow` to additionally SELECT the target, switching the user to it.
- `--window <id|prefix|active>` (on session/workspace/tree/font/notify commands) picks which window's
  tree to act on; default is the frontmost. With `--window` set, that window must be open. Without it,
  an id/prefix session target is matched across all open windows.
- `window.*` commands take the window selector as a positional argument, default `active` (frontmost).
- A window need not be open to be a `window.*` target (e.g. `window select` opens a closed one).

## tree

`agtermctl tree [--json] [--window W]` — the workspace/session tree. Wire: `tree`. Each session node:
`id`, `name`, `cwd`, `title` (the raw OSC terminal title — e.g. a remote host over SSH — omitted
when none reported; distinct from `name`, the derived sidebar label), `active` (selected),
`parent` (a companion's parent session id, the read side of `session new --parent`; omitted for a
top-level session), `collapsed` (true only for a parent whose companions are folded, the read side of
`session collapse`/`expand`; omitted otherwise),
`content` (`"page"` for a page companion, the read side of `session overlay open --companion`; omitted for a
terminal session),
`split` (split shown), `hasSplit` (whether a second pane exists at all, shown or hidden; omitted when there
is none — read THIS to decide whether a session has a split, because a hidden split reports `split: false`
while its pane stays alive, and it is present exactly when `splitRatio`/`splitFocused` can be),
`splitRatio` (the left-pane fraction 0.05–0.95 of a session that HAS a split —
shown or hidden; omitted when there's no split or the ratio was never explicitly set (divider at the
default 0.5) — the read side
of `session resize`, record it to restore the exact divider position),
`splitFocused` (which pane holds focus in a session that HAS a split — `true` = the split/right pane,
`false` = the main/left pane; omitted when there's no split; the read side of `session focus`, record it
to restore focus via `session focus --pane left|right`),
`commandWait` (whether a `--command` session was created with `--wait` to hold open after the command
exits — the read side of `session new --wait`; omitted for a plain or non-holding session),
`overlay` (overlay shown; reads `false` while the overlay slot holds a HUD),
`overlaySizePercent` (an open overlay's size — the
floating panel's percent of the pane, 1–100; omitted = a full-pane overlay or no overlay, so gate on
`overlay` first; the read side of `session overlay resize`, e.g. record it before switching to `--full`
to restore the exact size of a percent-only panel), `overlayWidth`/`overlayHeight` (a floating overlay's
content size in points as last laid out, after `--width`/`--height` and their cap; omitted for a full
overlay, a HUD, or a session not laid out yet), `hiddenOverlays` (the hidden overlay slots, `["session"]` on agterm-win;
omitted when none is hidden; the read side of `session overlay hide`), `htmlOverlays` (the page in the
overlay slot, see `session overlay open --html`, `--url`, `--image` and `--markdown`; omitted when none), `hud` (the open HUD message
panel, see `session hud`; omitted when none),
`ask` (`{id, pane}` of a pending terminal-style question on this session, see `ask`; omitted when none;
a gui-style question is reported by the top-level `askPending` instead), `scratch` (scratch shown),
`flagged` (in the
flagged working-set), `context` (what the session is about, set with `session context`; omitted when unset),
`info`/`infoMarkdown`/`infoHideAfter` (the sidebar info line from `session info`: its source, whether it is
markdown, and its configured `--hide-after` seconds; all omitted when there is no line),
`tint`/`tintOn` (the sidebar row's tint color and the parts it colors, e.g. `["icon"]` or
`["icon","name","flag"]`, the read side of `session tint`; both omitted when untinted),
`status` (the agent-status — `active`|`completed`|`blocked` — omitted when
idle), `statusPane` (which pane set that status — `left` (main) | `right` (split) | `scratch` — the
`--pane` value from `session status`, omitted when unset or idle; gated on the same non-idle condition
as `status`, so it is never reported without a `status`), `statusBlink` (`true` when the status glyph is
set to blink — the `--blink` value; omitted when idle or not blinking), `statusColor` (the `#rrggbb`
glyph-tint override — the `--color` value; omitted when idle or using the configured color) and
`statusShape` (the glyph silhouette override — the `--shape` value, one of
`circle`|`square`|`triangle`|`diamond`|`capsule`|`star`; omitted when idle or using the configured shape.
Like `statusColor` it reports the PER-CALL override only, so a shape set in settings.json
(`activeStatusShape` and so on) reads back as absent),
`statusChangedAt` (epoch seconds, fractional, of the last status change; any change stamps it: a
`session status` write, including `idle` and a repeat of the same value, and a clear by a key, by
`session type` or by the pane going away. Returning to idle keeps it, so it is the time the session
last changed its status; omitted until a status has been set),
`lastSelectedAt` (when the session last became or stopped being its window's selected session, in epoch
seconds on the same clock; persisted, omitted when no selection has been recorded, which includes a
session restored from a build that did not record it, so absence is not proof of never being used.
Read it with `active`: an active session is selected right now),
`foreground`/`splitForeground` (the live argv of the program that runs in each pane, for example
`["ssh","host"]`; omitted when a shell holds the pane or its processes cannot be read. Windows has no
foreground process, so this is the oldest child under the pane's shell, and a background program counts too.
`agtermctl tree` typed in a pane is that pane's own program),
`foregroundShell`/`splitForegroundShell` (the name of the shell that holds the pane, without the directory
and `.exe`: `pwsh`, `cmd`, `bash`; set only when `foreground` is omitted because a shell holds the pane.
When both are omitted for a pane that exists, it could not be read or has no terminal yet; read `hasSplit`
before the split pair. It does not prove that the shell waits at its prompt: a script or a cmdlet that runs
inside PowerShell shows as `pwsh` too, so never type into a pane because of it),
`restoreCommand`/`splitRestoreCommand` (each pane's persisted restore-command override — the read side of
`session restore`: omitted = no override, `""` = pinned to nothing (a plain shell), a
command string = the shell line that runs on the next launch; reported from persisted state, so a read
after the override already fired still reports what is pinned), `background` (the
background spec set via `session background` — a `{kind, text?, imagePath?, colorHex?, opacity?, fit?,
position?, repeats?}` object; `kind` is `image`/`text`/`color` — omitted when none is set),
`paneBackgrounds` (the per-pane overrides set via `session background --pane`, a `{left?, right?,
scratch?}` object of the same specs; an absent pane inherits `background`; never the effective value;
omitted when no pane has one), `unseen`
(the unseen-notification badge count — raised by `notify`, cleared by `session seen`, session selection, or window activation when that session's main or split pane has accepted focus — omitted
when zero), `fontSize`/`splitFontSize`/`scratchFontSize` (the LIVE font size in points of each pane —
the read side of `font --pane`; each omitted when that pane isn't realized. `fontSize` tracks the
default/left target (the main pane, or the promoted split survivor once the primary exits — the same pane
`font --pane left` writes); only the main pane's size survives a relaunch, so the split/scratch sizes are
live-only (a promoted survivor saves the changes it gets after the promotion) — read them back here rather
than from the snapshot), `splitCwd` (the split pane's working directory, reported while the session has a
split — shown or hidden — and omitted without one), and `surfaces` (array
of `{id, kind, active, visible}` where `kind` is `left`|`right`|`scratch`|`overlay`|`overlay-left`|`overlay-right`; `paneID` is added with the
surface's stable token, omitted when it has none, and always absent on the overlay; `pendingMessages` counts
the messages waiting in the pane's [msg](#msg) mailbox and is omitted at zero), and `realized` (always
present: `true` when the session's main pane has a live, rendering surface, `false` for a session that is
restored but not yet started or whose output is stopped — read it before sending input to a restored session).
The surface `id` is the address for `surface zoom`; hidden-but-alive split/scratch surfaces are included
so a script can zoom them without changing split/scratch visibility first. Caveat: `active`/`visible`
derive from the session's own flags, not from zoom — and `visible` reads false for a pane behind a
FLOATING overlay even though it is visually on screen; address by `id`/`kind`, and read the zoom state
from the top-level `zoomedSurface`. Workspace nodes carry
`id`, `name`, `active`, `sessions` (a flat list, each companion right after its parent), `focused` (whether this workspace is in the sidebar's marked focus set — the read side of `workspace focus`, distinct from `active` the
SELECTED workspace; omitted unless marked, so it is absent entirely when the set is empty; the set can hold several workspaces),
and `collapsed` (whether this workspace is COLLAPSED in the sidebar tree — the read side of
`workspace collapse`/`workspace expand` and `workspace new --collapsed`; `true` when collapsed, omitted
when expanded, so an all-expanded tree carries no `collapsed` keys), and `tint`/`tintOn` (the workspace
row's own tint, the read side of `workspace tint`; both omitted when untinted), and `root` (`true` on the one node holding the
window's top-level sessions, the sessions outside any workspace: its `name` is empty, it comes last in `workspaces` and
shows first in the sidebar; omitted on every named workspace).

The tree object itself carries these top-level read-only fields: `workspaceFilter` (whether the sidebar focus filter is applied over the marked set — the read side of `workspace filter`; always reported, `false` when off), `idleMs` (milliseconds since the last
user input in the window, omitted before any activity), `autoFollowMs` (the window's Auto-follow
timeout in milliseconds, omitted when Auto-follow is disabled), `attentionIncludesActive` (whether
next-attention/prev-attention also stop on `active` sessions, Settings ▸ Agent Status; no command sets it),
`attentionNavigationAcrossWindows` (whether the GUI attention keys walk every open window, Settings ▸ Agent
Status; no command sets it, and `session go` stays in its window either way), `sidebarVisible` (whether the
window's sidebar is currently shown — the read side of the write-only `sidebar` command, so a script
can restore it, e.g. a tmux-style zoom that hides the sidebar and must re-show it only when it was
visible before), `sidebarMode` (`tree` or `flagged` — the sidebar view mode, the read side of
`sidebar mode`), `sidebarFlaggedLayout` (`flat`, `plain` or `tree` — how the flagged view draws, the read side of `sidebar flagged-layout`; the same value in every window's tree), `flaggedOrder` (the window's flagged session ids in the flat list's saved order — the read side of `session flag move`; omitted when nothing is flagged), `quickVisible` (whether the app-level quick panel is currently shown — the read
side of the write-only `quick` command, so a script can make the toggle idempotent), `linkOpenMode` (`browser`, `overlay`, `overlay95`, `overlay75` or `overlay50` — where a Ctrl+clicked web link opens, the read side of `browser links`; the same value in every window's tree), `zoomedSurface`
(the control id of the surface terminal zoom currently fills the window with —
`surface:<session-id>:<kind>` or `quick`; omitted when nothing is zoomed — the read side of the
write-only `surface zoom` command, so a script can check "is it already zoomed" and
record-then-restore), and the four read sides of the write-only `dashboard` command (all omitted when
no dashboard is open): `dashboardMembers` (the pane refs the open dashboard shows, in grid order —
`<session-id>:left` for a primary pane, `<session-id>:right` for a split pane, so a split session appears
as both), `dashboardHighlighted` (the highlighted cell's pane ref — the one Enter jumps into, focusing
that exact pane), `dashboardFontSize` (the absolute font size in points applied to the cells, omitted when
the mode is `untouched`), and `dashboardFontMode` (`auto` for `--auto-size`, `fixed` for `--font-size`, or
`untouched`), plus `pickPending` (the id of the window's pending `pick`, omitted when none) and
`askPending` (the id of the window's pending gui-style `ask`, omitted when none). `idleMs` is live
and grows while the window is idle, so it is on `tree` only, never `window.list`; `sidebarVisible` is on
both; `workspaceFilter`, `sidebarMode`, `sidebarFlaggedLayout`, `flaggedOrder`, `quickVisible`, `linkOpenMode`, `zoomedSurface`, and the four `dashboard*` fields are `tree`-only
(a GUI/keyboard change would leave a cached copy stale).
All are read-only projections of GUI state.

## workspace

Each window also holds its top-level sessions, the sessions outside any workspace, in one container the sidebar lists
first (for now without a header row). `root` names it wherever a workspace is expected: `session new --workspace`,
`session move <workspace>`, `msg send --all --workspace`, and `--target` on `workspace focus` and `workspace flag`;
`active` resolves to it when it is the current container (Addressing above). The commands that act on one named
workspace (rename, delete, select, move, collapse, expand, tint, theme and icon) refuse it, by `root`, id, prefix or `active`, with `top-level sessions are not a workspace`.

- `workspace new [name] [--collapsed] [--tint COLOR [--tint-on PARTS]] [--window W]` — create a workspace; returns its id. Wire:
  `workspace.new`. Name defaults
  to an auto-generated one. `--collapsed` creates it CLOSED in the sidebar tree so a script can build a
  workspace and fill it with `session new --no-select` without it ever opening (a fresh workspace is
  expanded by default). Read the state back from the tree workspace node's `collapsed` flag.
  `--tint`/`--tint-on` create it with a row tint, as `workspace tint` sets one; `--tint-on` without
  `--tint` is refused, and an invalid value creates nothing.
- `workspace rename <name> [--target] [--window W]`. Wire: `workspace.rename`.
- `workspace theme [name] [--target] [--window W]`: Windows-only. Set the workspace's own terminal theme; a missing or blank name clears it, and the workspace shows the global theme again. An unknown name returns `unknown theme: <name>`, the string `theme.set` uses. Answers `{"id":...}`, as `workspace.rename` does. The tree's workspace node reports `theme` with the stored name. Wire: `workspace.theme`.
- `workspace icon [name] [--target] [--window W]`: Windows-only. Set the workspace's own sidebar icon, a Segoe Fluent Icons name such as `MapPin`. A missing or blank name clears it, and the row shows the default icon again. An unknown name returns `unknown icon: <name>`, with the name trimmed. Names match exactly, including case: `mappin` is unknown. Answers `{"id":...}`. The tree's workspace node reports `icon` with the stored name. On a machine whose fonts lack the glyph (Windows 10), an accepted name draws as the default icon. The name can instead be the path of an `.ico`, `.png` or `.svg` file (any value with a character other than a letter or a digit is a path); the row draws it at 16 px in its own colors. A relative path is resolved against agtermctl's current directory. Errors: `icon file not found: <path>`, `unsupported icon file: <path>`, and, for a relative path sent over the wire, `icon file path must be absolute: <path>`. The path is stored, not the file; a file that is gone later draws the default icon. Wire: `workspace.icon`.
- `icon list`: Windows-only. List the icon names `workspace icon` accepts: the 1533 Segoe Fluent Icons names in code-point order. Returns `result.icons`; human output prints one name per line. Wire: `icon.list`.
- `workspace delete [--target] [--window W]` — deletes the last named workspace too, which leaves only the top-level sessions.
  Wire: `workspace.delete`.
- `workspace select [--target] [--window W]`. Wire: `workspace.select`.
- `workspace go --to next|prev [--window W]` — step the CURRENT workspace one place through the visible workspaces, wrapping, and select its first session; answers `{"id":...}` with the workspace now current. Relative to the current one, so it takes no `--target` (the shape `session go` has; `workspace move` is the verb that reorders). When the only visible workspace is already current there is nowhere to step, with one exception: it is the only one marked in the applied focus filter, it has sessions, and the selected session is not in it (or nothing is selected). Then the step enters it. Errors: `workspace.go requires --to next|prev` for a missing or unknown direction; `no other workspace to navigate to` in flagged mode, with no workspace rows, or when the only visible one is already current, outside that exception. The top-level sessions are never a stop: from one of them `next` enters the first visible workspace and `prev` the last, even when only one is visible. Wire: `workspace.go`.
- `workspace move --to up|down|top|bottom [--target] [--window W]` — reorder among siblings. Wire:
  `workspace.move`. Missing
  or invalid `--to` errors. Note: `--target active` resolves to the current container (Addressing above),
  which can change between calls; address a specific workspace by id to step the same one.
- `workspace focus [on|off|toggle|add] [--target] [--window W]` — mark ONE workspace, or the top-level sessions with `--target root`, in the sidebar's focus set, which the sidebar can show alone (the filter); returns the workspace id. Wire:
  `workspace.focus`. `on` marks the target alone and applies the filter. `off` unmarks it (the filter switches off when the set empties). `toggle` (default) replaces the set with the target and applies the filter, or clears when the target is the only marked one and the filter is applied. `add` marks the target alongside the others and leaves the filter flag alone, so a set is built one workspace at a time with the whole tree on screen. Per-window and persisted; orthogonal to `sidebar mode` (the flagged flat list ignores the filter).
  While the filter is applied, `session go` and `workspace go` are scoped to the marked workspaces (and to the flagged set in flagged mode), a new workspace joins the set, and closing the current session reselects inside the visible set. An explicit `session select` or `workspace select` outside the set turns the filter off and keeps the set. An unknown mode errors.
- `workspace filter [on|off|toggle] [--window W]` — apply or lift the filter over the marked set, keeping the set; answers `{"ok":true}`. Wire: `workspace.filter`. It acts on the whole window, so it takes no `--target`. Read the state back from the tree's top-level `workspaceFilter`; the marked set is each workspace node's `focused` flag. `on` with an empty set shows the full tree.
- `workspace flag [on|off|toggle] [--target W] [--window W]` — flag or unflag EVERY session of one workspace as one value, including those the flagged tree layout hides; the control twin of the workspace row's Flag All Sessions. `--target root` flags the top-level sessions. `toggle` (default) unflags only when every session is flagged and otherwise flags them all, so it is not a per-session invert. `on`/`off` are idempotent; an empty workspace changes nothing; returns the workspace id. Wire: `workspace.flag`. Read back from each session's `flagged`. Unflagging can move the selection like `session flag off`.
- `workspace tint <COLOR|clear> [--on PARTS] [--target W] [--window W]` — tint the workspace's OWN sidebar
  row, with the same colors, `--on` and refusals as `session tint`, except that a workspace row has no flag:
  `--on` is `icon`, `name` or `icon,name`, a `flag` part errors `--on must list icon and/or name, comma-separated`
  (client side) and `invalid tint placement: <parts> (icon,name)` (wire side). It never colors the sessions inside,
  which keep their own tints. Returns the workspace id. Wire: `workspace.tint`. Read back from the
  workspace node's `tint`/`tintOn`.
- `workspace collapse [--target] [--window W]` — collapse ONE workspace's subtree in the sidebar tree
  (hide its sessions); returns the workspace id. Wire: `workspace.collapse`. The per-workspace
  counterpart of `sidebar collapse`
  (which collapses ALL but the current workspace) — this targets exactly the addressed workspace and does
  not depend on which one is active. Idempotent. Persisted. Read back from the tree workspace node's
  `collapsed` flag.
- `workspace expand [--target] [--window W]` — expand ONE workspace's subtree (show its sessions);
  returns the workspace id. Wire: `workspace.expand`. The inverse of `workspace collapse`, and the
  per-workspace counterpart of
  `sidebar expand`. Idempotent. To TOGGLE a workspace, read its `collapsed` flag off `tree` first, then
  call `expand` or `collapse`.

## session

- `session new [--cwd DIR] [--workspace W] [--workspace-name NAME] [--create-workspace] [--command CMD] [--wait] [--name NAME] [--after SID | --before SID] [--no-select] [--tint COLOR [--tint-on PARTS]] [--window W]`
  — create a session and focus it; returns the new id. Wire: `session.new`. `--cwd` sets the start
  directory (default the user's home directory). The destination workspace is addressed one of two
  mutually-exclusive ways: `--workspace`
  (id / unique prefix / `active`, the default, or `root` for the top-level sessions) or `--workspace-name` (the sidebar label) — the latter
  errors if no workspace has that name unless `--create-workspace` is also passed, which reuses an
  existing one or creates it when absent (idempotent). `--command` runs that command as the session's
  process instead of the default shell (no echoed command line; the session closes when the command
  exits). It runs argv-style (tokenized, quotes respected, but NO shell), so shell operators (`;`,
  `&&`, `$VAR`, redirects, globs) are not interpreted. Windows resolves the program name the usual way
  (`CreateProcessW`); when the program cannot start, the window shows the "Terminal failed to start"
  failure bar. Wrap in a shell for shell syntax —
  `--command "pwsh -NoLogo -Command 'Get-ChildItem; git status'"` —
  or give an absolute path. Without `--command` the session runs the default shell: `pwsh.exe` from
  `PATH`, else `powershell.exe` from `PATH`, else `%COMSPEC%`, else `cmd.exe`.
  `--wait` (only with `--command`, else an error) HOLDS the session open after the command exits
  with the final output intact instead of closing immediately —
  so you can read a build/test/deploy's final output or an early failure that would otherwise flash and
  vanish. It persists across restart (unlike an overlay's live-only `--wait`), so a restored command
  session that re-runs its command holds again; read it back on `tree`'s `commandWait`.
  The command is persisted (`SessionSnapshot.initialCommand`) and re-runs on restore when
  `restoreRunningCommand` in settings.json is `true` (default off → a restored session is a plain
  shell). `--name`
  seeds the session's custom name (the sidebar label; blank/omitted leaves the auto basename),
  equivalent to a `session rename` right after create. `--after SID` / `--before SID` place the new
  session directly after / before an anchor session instead of appending at the end (the anchor is a
  session address — id / unique prefix / `active`). The anchor CARRIES ITS OWN WORKSPACE (resolved
  across all workspaces), so it names the destination workspace itself — `--after`/`--before` are
  therefore mutually exclusive with each other and with `--workspace`/`--workspace-name` (the anchor
  already picks the workspace). `agtermctl session new --after active` is the headline case: create
  right after the current session in one round-trip. Without either flag it appends, whatever the user's
  Settings placement for New Session. `--no-select` creates the session in the BACKGROUND:
  it is added to the sidebar but NOT selected or focused, so the current selection and focus are left
  untouched (the new node is not `active` in `tree` — that flag is the read-back); omit it for the default
  select-and-focus behavior. Every other addressing/placement option composes with it, and a background
  `--create-workspace` create does not clear a focused-workspace filter either (it leaves the sidebar view
  put instead of revealing the new workspace). `--tint COLOR` creates the session with a row tint and
  `--tint-on` places it as `session tint --on` does (default icon); `--tint-on` without `--tint` is
  refused, and an invalid value creates nothing. `--parent SID` creates a companion session instead; see
  the next entry.
- `session new --parent SID [--cwd DIR] [--command CMD [--wait]] [--name NAME] [--no-select] [--tint COLOR [--tint-on PARTS]] [--window W]`
  — create a companion session: an ordinary session that belongs for life to the parent SID (id / unique
  prefix / `active`). Wire: `session.companion.new`, with the parent as target. A companion SID means its
  parent, so the new one becomes a sibling. It lands in the parent's workspace right after the parent and
  its earlier companions. `--cwd` defaults to the parent's focused-pane directory; the other options work
  as on `session new`. `--parent` refuses `--workspace`, `--workspace-name`, `--create-workspace`,
  `--after` and `--before`; a raw pipe request carrying them gets
  `a companion takes no workspace or placement: it lands under its parent`. Returns `result.id` (the new
  companion; the human output prints it) and `result.parent` (the parent id). Against an app too old for
  companions the CLI prints `error: the running app is too old for companions`, exits 1, and nothing was
  created. Read-back: the tree session node's `parent`.
  Use it to keep a related program next to a session:
  `agtermctl session new --parent active --command "ping -t localhost" --name net`.
  Status, notify, type, split, rename, flag and close act on a companion as on any session, and closing one
  closes only it. Moving the parent carries its companions, and closing it closes them; one undo restores
  the group. If the parent's shell exits while it has companions, a fresh shell starts in the same directory
  instead of the session closing (a parent created with `--command` comes back as a plain shell). A shell
  that exits within 2 seconds of such a restart closes the group.
  In the sidebar tree a companion row nests one level under its parent. The palettes, the session switcher
  and the flagged view label it `parent › name`. The user creates one with New Companion in the session's
  row menu, or from the command palette (the action `new_companion`, for the active session).
  A page companion shows an HTML page instead of a terminal and never starts a shell; it is created with
  `session overlay open --html|--url --companion`.
- `session collapse [--target] [--window W]` — fold a parent's companions; returns the session id. Wire:
  `session.collapse`. Saved across a restart. A session without companions errors
  `session has no companions`. Read-back: the tree session node's `collapsed`. The sidebar hides
  the companion rows of a folded parent; their sessions keep running. The parent's row then shows a marker
  while a hidden companion is `blocked`, `completed` or has unseen notifications. Selecting a hidden companion
  opens the parent on screen, and `collapsed` stays as it was saved. `sidebar expand|collapse` and
  `workspace collapse|expand` act on workspaces only.
- `session expand [--target] [--window W]` — unfold a parent's companions, with the same return, error and
  read-back. Wire: `session.expand`.
- `session duplicate --companion [--target] [--no-select] [--window W]` — Duplicate as Companion: create a
  companion of the target with its split axis and ratio, and start another copy of the program that runs in
  each pane, in that program's working directory. Wire: `session.companion.duplicate`. A pane with a shell at
  its prompt gets a plain shell in its directory. Each program becomes the pane's creation command, as
  `session new --command` sets one, so the pane closes when it exits. An argument that holds the target's
  session id or pane id gets the copy's. Every pane is checked before anything is created, and a refused pane
  is named (`left pane: the pane's foreground program cannot be read; nothing was created`): the program, its
  executable or its working directory cannot be read or is gone, the program is listed in
  `restore-denylist.conf` (see "restore" below), an argument has a control character, the
  command line is over 4096 bytes, the pane has no terminal yet, or a program overlay is shown over it. A page
  companion is refused with `a page companion has no terminal to duplicate`. `--no-select` (only with
  `--companion`) creates it without selecting it. Returns `result.id` and `result.parent`.
  Windows has no foreground process, so the program is the oldest child that runs under the pane's shell. A
  program started in the background counts too, only the first program of a pipeline is copied, and a script or
  cmdlet running inside PowerShell itself is not seen, so that pane gets a plain shell. Name, status, flag,
  overlays, scratch and background are not copied. The user does the same with Duplicate as Companion in the
  session's row menu, or from the command palette (the action `duplicate_companion`).
- `session duplicate [--target] [--window W]` — create a fresh session in the SAME workspace as the
  target, inserted directly AFTER it, rooted at the target's focused-pane working directory (the live
  cwd the sidebar row shows); selects + focuses the new session and
  returns its id. Wire: `session.duplicate`. There are NO other options — the target session names both
  the destination workspace
  and the cwd — and `--target` defaults to `active`. It is equivalent to
  `session new --cwd <source cwd> --after <source>` in ONE atomic round-trip.
  ONLY the directory carries over: the duplicate is a plain default shell with the auto basename, and it
  does NOT inherit the source's custom name, `--command`, split, scratch, status, flag, font size, or
  background — it is "new session seeded with the source's cwd", not a clone of state. Errors: the usual
  resolver errors for an unresolvable / ambiguous target, and `could not duplicate session` when creation
  fails. READ-BACK: no new tree field — `tree` itself is the read-back, since the new session node appears
  directly after its source, carrying the source's focused-pane cwd. That equals the source node's
  `tree.cwd` for a non-split session (and a split focused on its primary pane); for a split focused off its
  primary the source node's `tree.cwd` reports the primary pane while the duplicate carries the focused
  pane's directory. It is the control half of the sidebar row's **Duplicate Session** context-menu item
  (single-selection only).
- `session restart [--command LINE] (--pane-id TOKEN | --pane left|right) [--target] [--window W]` — replace
  one pane's shell. Wire: `session.restart`. Ends the shell and its foreground program, then starts a new
  default shell in the same pane that runs LINE in that shell's syntax and stays interactive. Without
  `--command` it runs the pane's current foreground program again: the argv `tree` reports as
  `foreground`/`splitForeground`, in the directory that program is running in, and the reply carries the
  argv as `restart.replayedArgv`. That is the program as it runs now, not the line that started it, so
  environment assignments, redirections and the rest of a pipeline are not reconstructed.
  A replay is refused with nothing changed when a shell holds the pane (the pane's own shell running a
  builtin or a loop included), when the program cannot be read, when it is listed in `restore-denylist.conf`
  (`ping is on the restore denylist`; see "restore" below), when its directory is unavailable or when
  the new shell would change one of its arguments; pass `--command` then. An empty `--command` is an error,
  never a replay. The pane keeps its place, stable id and `AGTERM_*` environment and starts blank; the line
  is typed into the new shell, so it shows at the first prompt. Works on a hidden split and in a background
  window. The reply comes after the new shell exists: `restart.oldPid`, `restart.newPid`, `restart.paneID`,
  `pane`. Those are the pane's shells; read the program from `tree`'s `foreground`/`splitForeground`. No
  scratch. An unresolved `--pane-id` is an error even beside `--pane`. LINE is one shell line, at most 4096
  bytes. Clears that pane's status, ask, HUD, pane overlay and mailbox; keeps its restore pin. A pane whose
  terminal is not created yet answers `session not realized`. If the old program does not end or the new
  shell does not open, the pane closes and the error says so.
- `session close [--target T ...] [--undoable] [--window W]` — close one session, or repeat `--target` to close
  several sessions in the same window/store. Wire: `session.close`. Batch close honors the grace-undo
  setting (`closeGraceUndoEnabled` in settings.json, default on): one grouped
  undo/reopen record when enabled, immediate close when disabled. Returns `result.affected`. With
  `--undoable` the close takes the grace window when the setting allows it and the result adds `undoable`
  (`true` when it can be undone, `false` when the setting is off): `{"id":…,"undoable":true}` for one target,
  `{"affected":N,"undoable":…}` for a batch. Without `--undoable` the field is left out.
  Every ok reply carries `result.closed`, the ids it closed. Closing a parent closes its companions too and
  sets `result.affected` to the group size, so a parent with two companions prints `3 sessions`.
- `session close --window W --target UUID --expect-companions UUIDS` - close a session and its companions at
  once, only if the companions are exactly the ones listed. Wire: `session.close.checked`. Use it when the
  group was read from `tree` earlier and a companion opened since then must not be closed with it. Pass full
  UUIDs (no prefix, no `active`) for the window and the target, then the companion UUIDs separated by commas,
  folded companions and pages included; order does not matter. Pass `''` for none (`'""'`
  in Windows PowerShell 5.1, which drops an empty argument). A changed set answers
  `session companions changed; read tree before retrying`, a companion of the group still inside its undo
  grace answers `session group has companions pending undo`, and a group id that the window holds twice
  answers `a session or companion UUID is duplicated in the selected window`. Nothing is closed in any of
  these. It does not take `--undoable` or a second `--target`. On the wire: `target`, `args.window` and
  `args.expectCompanions` (an array of UUID strings, `[]` for none). The reply carries `result.closed`,
  `result.affected` for a group and `result.recentID`, the entry `recent open` takes back, when Recent Closed
  kept the session. An app too old for it refuses with `the running app is too old for checked close`. From an
  HTML page, name both the target and the window: the target does not default to the page's session.
- `session wait --until STATUS [--until STATUS ...] [--timeout SECONDS] [--target]` — block
  until the session's agent status is one of the given values (`idle`, `active`, `completed`, `blocked`).
  It is a CLI-side loop over `events.read` and `tree`, not a wire command, and it searches every open
  window for the target. If the status already matches, it returns at once. On a match it prints the
  status (with `--json`, `{"id":…,"status":…}`) and exits 0. It exits 2 with
  `session closed` on stderr when the session closes first, and exits 124 with `timed out` on stderr when
  `--timeout` passes. Without `--timeout` it waits for ever. Errors: `provide at least one --until status`,
  `invalid status: <value> (expected idle, active, completed or blocked)` and
  `--timeout must be a positive number of seconds`.
- `session select [--target] [--window W]`. Wire: `session.select`.
- `session rename <name> [--target] [--window W]`. Wire: `session.rename`.
- `session reveal [--target] [--window W]` — select the target session. Wire: `session.reveal`. On
  Windows it does not open a file manager (the sidebar row menu's "Reveal in Explorer" item does). It
  errors with `session cwd is not an existing directory` when the session's directory no longer exists.
- `session go --to next|prev|first|last|next-attention|prev-attention [--window W]` — move the
  selection relative to the CURRENT one (no `--target`). Wire: `session.go`. Operates over the
  VISIBLE/FILTERED set: the
  flagged sessions in flagged mode, the focused workspace's sessions when a workspace is focused, else
  all sessions (clearing the flag/focus restores the full set). next/prev wrap around at the ends (last→first,
  first→last); first/last jump to the ends of that set; next-attention/prev-attention step only through the filtered
  sessions needing attention (status blocked/completed, plus active when the tree reports
  `attentionIncludesActive: true`), wrapping, always within the addressed window. Returns the newly selected id.
- `session move <workspace> [--target] [--window W]` — relocate the session to another workspace
  (appends), `root` among the top-level sessions. Wire: `session.move`. OR `session move --to up|down|top|bottom [--target]` — reorder
  within its workspace. OR
  `session move --after SID | --before SID [--target]` — place the session directly after / before an
  anchor session (id / unique prefix / `active`). The anchor CARRIES ITS OWN WORKSPACE (resolved across
  all workspaces), so it relocates + positions in one shot, wherever the anchor lives — cross-workspace
  placement falls out for free. Exactly one placement intent is required among {positional workspace,
  `--to`, `--after`/`--before`}; `--after`/`--before` are mutually exclusive with each other, with `--to`,
  and with a destination workspace (the anchor already names the workspace).
  Repeat `--target` for a batch move with the workspace and after/before placement forms; the sessions
  move as one ordered block after all sources are removed. Repeated `--target` is rejected with
  `--to up|down|top|bottom` because relative reorder is per-session. Batch moves return `result.affected`,
  counting only sessions whose position/workspace changed. Moving a parent carries its companions; a move
  that would take a companion out of its group errors `a companion moves only among its siblings`, while a
  move that changes nothing still answers ok.
- `session type <text> [--stdin] [--select] [--pane left|right|scratch] [--pane-id TOKEN] [--target] [--window W]` — inject text
  as real keystrokes (printable runs plus Return for each newline; no bracketed-paste markers). Wire:
  `session.type`. On success `result.pane` names the pane it typed into (`left|right|scratch`).
  `--stdin` reads the text from stdin instead of the argument. `--select` selects (and realizes) a
  never-shown session before injecting. Any realized session is normally typable without `--select`.
  `--pane left` types into the main pane (the default when omitted), `--pane right` into the split pane
  (errors with `session has no split pane` when the session has no split), `--pane scratch` into the
  session's scratch terminal even while it is hidden (`session has no scratch terminal` when none opened);
  like `session text`, no `other` value. `--pane-id` is the pane's stable token (`$AGTERM_PANE_ID`): a
  live token overrides `--pane`, an empty one counts as absent, and an unknown one without `--pane`
  fails with `unknown pane id: <token>` (with `--pane` it falls back to that pane). `--select` realizes the MAIN pane only — a split pane must
  already exist.
- `session copy [--target] [--window W]` — returns `result.text` with the session's current selection.
  Wire: `session.copy`.
  Does NOT touch the system clipboard (pipe the returned text into another `session type`). No/empty
  selection → `no selection` error. Selection is readable on any realized session regardless of focus, but
  always from the main PANE — a selection made in a covering overlay is `session overlay copy`'s, not this
  command's.
- `session paste [--pane left|right|scratch] [--target] [--window W]` — paste the Windows clipboard text
  into a pane of the session. Wire: `session.paste`. An empty clipboard pastes nothing. `--pane` also
  accepts the aliases `primary`/`top` for `left` and `split`/`bottom` for `right`. `right` is the split
  pane (`session has no split pane` when there is none), `scratch` is the scratch terminal even while
  it is hidden (`session has no scratch terminal` when none opened). Omitted and `left` are the main
  pane, which still reaches a promoted split survivor. Any other value is
  `--pane must be left, right, or scratch`; the server gives the same error, so a raw pipe client gets
  it too. The reply is `result.id` with no `pane`. Read it back with `session text --pane` naming the
  same pane. A never-shown session → `session not realized`.
- `session select-all [--target] [--window W]` — select the session's entire terminal buffer (main pane).
  Wire: `session.selectall`. Read the resulting selection
  back with `session copy`. A never-shown session → `session not realized`.
- `session text [--all] [--lines N] [--pane left|right|scratch] [--pane-id TOKEN] [--target] [--window W]` — returns `result.text`
  with the session's terminal buffer as PLAIN TEXT (no ANSI/color). Wire: `session.text`. `result.pane`
  names the pane that was read (`left|right|scratch`). `--pane-id` (the shell's `$AGTERM_PANE_ID`) follows
  the same rule as for `session type`: a live token overrides `--pane`, and an unknown token without
  `--pane` fails with `unknown pane id: <token>` instead of reading the on-screen pane. By default it
  reads the VISIBLE
  SCREEN of the on-screen pane. `--all` reads the whole buffer including scrollback; `--lines N` reads the
  full buffer and keeps only the last N CONTENT lines (trailing blank rows trimmed; `--all` and `--lines`
  are mutually exclusive and `--lines` must be > 0 — enforced server-side too). `--pane left` reads the
  main pane, `--pane right` the split pane (errors if the session has no split), `--pane scratch` the
  session's scratch terminal even while it is hidden (its buffer is kept alive; `session has no scratch
  terminal` when none opened); omit `--pane` for the visible pane (the scratch terminal when it covers the
  session, else the focused pane). NOTE: unlike
  `session focus`, `--pane` here has NO `other` value — only `left`/`right`/`scratch`, and no overlay value:
  every one of them reads the surface UNDER a covering overlay, whose buffer is `session overlay text`'s.
  A genuinely BLANK screen is
  NOT an error (returns `ok` with an empty string, unlike `session copy`'s `no selection`), but a failed
  read IS an error (`failed to read surface buffer`). Pipe the text into `grep`/`fzf` to extract URLs,
  paths, etc.
- `session search [needle] [--next|--prev|--close] [--target] [--window W]` — search the target
  session's live terminal scrollback. Wire: `session.search`. Selects the target first (so the search
  bar and match highlights
  render). With a `needle` it sets the query (opening the bar if needed) and highlights matches; with no
  needle and no flag it just opens the empty bar. `--next`/`--prev` step the selected match;
  `--close` closes the bar (the three flags are mutually exclusive). Returns `result.count` (total
  matches) and `result.text` (the counter string: "N of M", "M matches", or "no matches"); the count
  settles asynchronously, so the command waits briefly for it. Without `--json` it prints `result.text`
  (or `ok` on close / an empty bar).
- `session split [on|off|toggle] [--axis vertical|horizontal] [--target] [--window W]` — second shell side by
  side (`vertical`, the default: left/right) or stacked (`horizontal`: top/bottom). Wire:
  `session.split` with an optional `axis` arg. `off` HIDES it
  but keeps the shell alive (mirrors Alt+D); the pane's surface is torn down only when its shell exits
  or `session split close` runs. The axis applies only when the split is shown: `toggle --axis X` on a shown
  split of the other axis re-axes it instead of hiding it, and `on --axis X` on a shown split of the other
  axis re-axes it. A split created this way focuses the new pane. `--axis` also works on
  `session split visibility`. Unknown mode errors; an unknown axis errors with
  `invalid split axis: X (vertical|horizontal)` (the CLI refuses it first with
  `--axis must be vertical or horizontal`). The tree carries `splitAxis` (`vertical` or `horizontal`) while a
  split exists, shown or hidden.
- `session split close [--target] [--window W]` — tear the split pane down: the surface dies, whatever it
  runs dies with it, and `hasSplit`/`splitRatio`/`splitFocused` drop out of `tree`. Wire:
  `session.split.close`. Reaches a HIDDEN pane too, which `session type --pane right $'exit\n'` cannot
  do once the pane is past a prompt (nested shell, ssh, an agent). Answers `{"id":...}` and succeeds on a
  session with no split.
- `session swap [--target] [--window W]` — exchange both terminals' positions and primary/split roles
  without restarting either process. Wire: `session.swap`. Focus follows its terminal; the split ratio
  stays fixed. Works when the split is shown or hidden. Errors `session has no split pane` when there is
  no split and `session not realized` when a pane has no surface yet (a pane created a moment ago is
  waited for up to about 0.4 s). The new primary supplies `tree`'s `cwd`/`title`/`restoreCommand`/
  `commandWait`; the other side supplies `splitCwd`/`splitRestoreCommand`/`splitCommandWait`.
  `AGTERM_PANE` is the shell's spawn role and is stale after a swap; use `AGTERM_PANE_ID`. Answers
  `{"id":...}`.
- `session scratch [on|off|toggle] [--command CMD] [--follow] [--target] [--window W]` — a third, full-coverage
  shell that renders like a full overlay but behaves like the split. Wire: `session.scratch`. `off` hides
  it keep-alive; typing
  `exit` in it closes it and the next `on` spawns a fresh shell. `on` does not switch sessions, so a script can show a scratch without pulling the window away; `--follow` selects the target first (the
  scratch is full-coverage and owns focus). `--command` (only when showing) runs that program as the
  scratch's process instead of the default shell — argv-style (no shell, tokenized like
  `session new --command`: wrap in `"pwsh -NoLogo -Command '…'"` for shell syntax or use an
  absolute path) and RUN-ONCE like `session new --command` (after it exits, the next `on` is a plain
  shell). A scratch is expendable, so passing `--command` while one is already open respawns it. Not
  persisted. Unknown mode errors. The tree's `scratch` flag tracks visibility.
- `session focus [left|right|other] [--target] [--window W]` — move keyboard focus between the two
  split panes (`other` toggles, the default; `top`/`primary` and `bottom`/`split` are aliases for `left`
  and `right`, in either axis). Wire: `session.focus`. Errors when the session has no split.
  Works whether the
  split is shown side-by-side or hidden (maximized) — when hidden, focusing a pane swaps which one shows.
- `session resize (--split-ratio R | --grow-left D | --grow-right D) [--target] [--window W]` — move the
  split DIVIDER. Wire: `session.resize`. (The divider is otherwise mouse-drag only; there is no
  GUI/menu/keymap action, so bind a
  key by mapping a `command "agtermctl session resize …"` custom action). Provide exactly one form:
  `--split-ratio` sets the absolute primary-pane fraction (`0..1`; left, or top in a horizontal split);
  `--grow-left D` / `--grow-right D` nudge
  it by the fraction `D` (grow-left shrinks the right pane and vice-versa). `--grow-primary`/`--grow-top`
  are aliases for `--grow-left`, and `--grow-split`/`--grow-bottom` for `--grow-right`; the usage error
  names all seven forms. The result is clamped to
  `0.05..0.95` and persisted, and the applied (clamped) fraction is printed (and returned as `result.ratio`
  under `--json`). Errors when the session has no split. Resizing a hidden split updates the stored
  fraction; it takes effect when the split is next shown.
- `session status <idle|active|completed|blocked> [--blink] [--auto-reset] [--sound NAME] [--color #rrggbb] [--shape circle|square|triangle|diamond|capsule|star] [--pane left|right|scratch] [--pane-id TOKEN] [--target] [--window W]` —
  set the sidebar agent-status glyph. Wire: `session.status`. `--blink` requests an attention pulse.
  `--auto-reset` clears it back to idle once the session
  is visited (use for a one-shot completion flash). `--sound` requests a
  one-shot sound when the status is set.

  `default` and `beep` are synonyms for the Windows system alert. Other names resolve case-insensitively to top-level `.wav` filename stems in `%WINDIR%\Media` or `<state directory>\sounds` (normally `~\.agterm-win\sounds`). Keep the exact stem, including any `Windows ` prefix, and quote names with spaces: `--sound "Windows Notify Calendar"`. An optional `.wav` suffix is accepted. User files override same-name Windows files; `default` and `beep` remain reserved aliases. No sound files are bundled. Settings lists the installed catalog with Preview. Reopen Settings to refresh the list after adding or removing files.

  Unknown explicit names return `unknown sound: <name> (use 'default', 'beep', or one of: <Windows list>)` before resolving the target, with no status change. The hint lists installed Windows stems in case-insensitive alphabetical order. Empty means no explicit sound; whitespace is a name, not empty. Without an explicit sound, a transition into `blocked` plays `blockedStatusSoundName` from settings.json if set. Repeated `blocked` writes do not replay this default. A missing blocked default stays stored, logs a diagnostic, and does not prevent the status change. The same resolved status sound within 200 ms is played once; Preview bypasses this throttle. Status and Preview sounds do not use the notify suppression check.

  `notify` has no sound argument; it uses `notificationSoundName`. None is silent. For `default` and `beep`, Windows owns the toast's audio and applies Do Not Disturb, priority mode, and the per-app sound switch. Named WAVs mute the toast and play through the app; the InfoBar fallback also uses app playback. App-played notify audio requires notifications enabled for the app, `NotificationMode` unrestricted when that property exists (PriorityOnly also skips audio), and the shell accepting notifications (state 5 or 7). On older Windows versions without `NotificationMode`, an undocumented WNF quiet-hours read substitutes for the mode check; any nonzero profile skips audio, while a failed read is logged and continues to the shell check. Status sounds and Preview bypass these notify checks. If a configured notify sound is missing or cannot play, the app logs the failure and tries the Windows default sound, subject to the same checks. Missing stored names appear as `(unavailable)` in Settings with Preview disabled. App playback runs serially in the background so a later clip does not cut off an earlier clip.

  `--color` (`#rrggbb`) overrides the glyph tint for THIS call only — it rides the status, so the next
  `session status` without `--color` reverts to the configured color (`activeStatusColorHex` and so on
  in settings.json; a malformed hex errors).
  Use it to distinguish states beyond the fixed palette (e.g. a caller-specific blocked color).
  `--shape` (`circle`, `square`, `triangle`, `diamond`, `capsule`, `star`) overrides the glyph SILHOUETTE
  the same way — it rides the status, so the next `session status` without `--shape` reverts to the
  configured shape (`activeStatusShape` and so on in settings.json), else the built-in plain circle (an
  unknown name errors, listing the six).
  Shape is a second channel alongside the tint, so a session stays distinguishable at a glance and for a
  color-blind user; use it to mark one session for the length of a run.
  The value is read back on `tree` as the session node's `statusShape` (the per-call override only, like
  `statusColor`), and rides the `status` control event's `shape` payload field so an `events` consumer can
  explain a shape-only change.
  A `--shape` on `idle` is accepted and ignored, since an idle session draws no glyph.
  `--pane` (`left`|`right`|`scratch`, `left`=main, `right`=split; defaults to `left` when omitted) records
  which pane set the status. When that pane goes away (the split closes, the scratch shell exits),
  agterm-win clears the status. A key typed in the tagged pane clears an `active` status only on an
  interrupt (Ctrl+C, Escape) and clears `blocked` and `completed` as the `statusReset` setting says (see
  Settings): `firstKey` (default) clears on any key, `enter` on Enter (a `blocked` status also clears on an
  interrupt), `never` clears nothing. `session type` text counts as typing in the pane it goes to, but is
  never an interrupt, and text with a line break counts as Enter. A pane can only change a `blocked` status it
  owns: a write that is not `blocked` from another pane errors `blocked status owned by pane <pane> (write from
  that pane to change it)` and changes nothing. A write without `--pane` reads as `left`, so a bare
  `session status idle` cannot clear a block owned by the right pane or the scratch. `session go --to next-attention|prev-attention`
  only STEPS the selection to attention
  sessions; it does not move focus into the tagged pane. The GUI attention keys do show the pane that set a
  `blocked` or `completed` status. An agent that runs in a split or scratch should
  set its own pane. The value is read back on `tree` as the session node's `statusPane`. An invalid
  value errors (`--pane must be left, right, or scratch`).
  `--pane-id` is the surface's stable spawn token (the shell's `$AGTERM_PANE_ID`) — the agent-status hook
  forwards it automatically. When it resolves against the session's LIVE surfaces it OVERRIDES `--pane`, so
  a status from a pane whose baked role went stale (a split survivor promoted into the main pane, then a
  re-split) lands on the pane's CURRENT slot instead of the stale role; an absent/unknown token falls back
  to `--pane`. Scripts normally set `--pane` directly and leave `--pane-id` to the hook.
  An unknown state errors. Setting non-idle is for agents/hooks; `idle` clears it (also available in the GUI).
- `session flag [on|off|toggle|clear|move] [--before S|--after S] [--target] [--window W]` — flag/unflag a session for the flagged
  working-set view (a durable, persisted membership). Wire: `session.flag`. `on`/`off`/`toggle` act on
  `--target` (default
  `active`) and are idempotent; `clear` ignores the target and unflags every session in the window.
  Pair with `sidebar mode flagged` to see just the flagged sessions as a flat `session : workspace`
  list. Unknown mode errors. The tree's `flagged` flag tracks membership, and the top-level `flaggedOrder` the saved order.
  `move` places the flagged target right before or after another flagged session of the same window in the flat list's saved order, with exactly one of `--before`/`--after` (no other mode takes them). New flags join the end of that order; the `tree` flagged layout ignores it. The order is persisted per window. Errors: `a session cannot be its own anchor`, `session.flag move needs a flagged session and a flagged anchor`; an unchanged order still answers ok.
- `session context [TEXT] [--clear] [--target] [--window W]` — set or clear what a session is about, shown in
  the title bar. Wire: `session.context` with `args.mode` `set` (plus `args.text`) or `clear`. The text says
  what the session is FOR — a PR, an issue, a task. It persists across a relaunch and stays until `--clear`;
  nothing expires it. The text is trimmed; at most 256 UTF-8 bytes; no control characters or line breaks.
  Exactly one of TEXT or `--clear` (client error `provide exactly one of a TEXT or --clear`). Errors:
  `context must not be empty (use --clear to remove it)`, `context must be at most 256 UTF-8 bytes`,
  `context must not contain control characters or line breaks`, `session.context set requires text`,
  `session.context clear takes no text`, `invalid context mode: <mode> (set|clear)`. Answers `{"id":...}`.
  A normal title bar shows it on its second line in place of the working directory; a compact one appends it
  after the session name as `name · context`. The `sessionContext` interface element hides it. A duplicated
  session does not inherit it. The tree's `context` field is the read side.
- `session info <TEXT|--clear> [--markdown] [--hide-after SECONDS] [--target] [--window W]` — show one line
  under the session's sidebar row saying what it is doing NOW: the step an agent is on, a count, a test
  run's progress. Use `session context` for what the session is for; this line is for activity.
  - Wire: `session.info` with `args.mode` `set` (plus `args.text`, optional `args.markdown` and
    `args.hideAfter`) or `clear`. Answers `{"id":...}`.
  - Exactly one of TEXT or `--clear`; `--clear` refuses TEXT, `--markdown` and `--hide-after`. Client errors:
    `provide exactly one of a TEXT or --clear`, `--clear takes no --markdown or --hide-after`,
    `hide-after must be 0...86400 seconds`. A rejected set leaves the line and its expiry as they were.
  - Each successful set replaces the whole line. Leaving out `--markdown` sends plain text, and leaving out
    `--hide-after` cancels an earlier expiry, so pass every flag on every set.
  - TEXT is at most 512 UTF-8 bytes, markup included, and must show as one non-blank line with no control
    characters or line breaks.
  - `--markdown` reads TEXT as inline markdown: `**bold**`, `*italic*`, `` `code` ``, a link (its label
    shows), `^[text](color: "NAME")` and `^[text](dim: true)`, which combine as
    `^[text](color: "red", dim: true)`. NAME is `red`, `orange`, `yellow`, `green`, `blue`, `purple` or
    `gray`, quoted; an unknown NAME is refused. An unknown attribute key is ignored and its text shows unstyled.
  - `--hide-after SECONDS` (0 to 86400, 0 for never) clears the line by itself. Every successful set with a
    positive `--hide-after` restarts that interval, even with identical text. A hook or loop reporting
    activity must pass a positive value and repeat it on each refresh, so a line from a process that died
    goes away.
  - Wire errors, each prefixed `session.info: `: `info text is empty`, `info text must be one line`,
    `info text contains a control character`, `info text is over 512 bytes`,
    `invalid info markdown; quote attribute values: ^[text](color: "green")`,
    `unknown info color: <name> (red|orange|yellow|green|blue|purple|gray)`,
    `--hide-after must be 0...86400 seconds`. Also `session.info set requires text`,
    `session.info clear takes no text, markdown or hide-after` and `invalid info mode: <mode> (set|clear)`.
  - The line is never saved: it is gone after a relaunch, a duplicate starts without it, and closing the
    session drops it. Undoing a close brings back a line without `--hide-after`, never a timed one.
  - The tree reads back `info` (the source as sent), `infoMarkdown` and `infoHideAfter` (the configured
    seconds, not the time left), all omitted when there is no line. A set or clear that changes the line
    shown emits `tree.changed`.
  - The sidebar draws the line under the session's row, cut to one line with an ellipsis; hover shows the
    whole text. Settings > Interface > Session info (`sessionInfoDisplay`) picks where it shows: Always
    (default), Flagged (the flagged view only) or Off. Off hides the line; the session keeps it and the tree
    still reports it.

  ```powershell
  agtermctl session info --markdown --hide-after 30 --target $env:AGTERM_SESSION_ID '**3** agents ^[running](color: "green") ^[1 idle](dim: true)'
  agtermctl session info --clear --target $env:AGTERM_SESSION_ID
  ```
- `session tint <COLOR|clear> [--on PARTS] [--target] [--window W]` — color the session's sidebar row so it
  stands out at a glance (red for production, green for dev). COLOR is `red|orange|yellow|green|blue|purple|gray`.
  `--on` is a comma list of `icon`, `name` and `flag`; omitted, a recolor keeps the row's placement and an untinted row
  starts on the icon. `flag` (agterm-win only) colors the flag drawn after a flagged session's name; on an
  unflagged session it shows nothing until the session is flagged. The `sessionFlags` interface element hides
  that flag. `clear` removes the tint and refuses `--on`. Wire: `session.tint` with `args.mode`
  `set` (plus `args.tint` and an optional `args.tintOn` array) or `clear`, which refuses either. Errors:
  `tint must be one of: red|orange|yellow|green|blue|purple|gray, or clear`, `--on does not apply to clear`,
  `--on must list icon, name and/or flag, comma-separated` (client side); `session.tint set requires a color`,
  `invalid tint: <value> (red|orange|yellow|green|blue|purple|gray)`, `invalid tint placement: <parts> (icon,name,flag)`,
  `session.tint clear takes no color or placement`, `invalid tint mode: <mode> (set|clear)` (wire side).
  Returns the session id. Persisted across a relaunch; a duplicated session starts untinted. Read back from
  the node's `tint`/`tintOn`. agterm-win draws the tint in the theme's ANSI colors, so it stays readable on a
  dark or a light theme; the row menu's Tint submenu and the palette's "Tint Session" rows set it too.
- `session seen [--target] [--window W]` — clear the session's unseen-notification badge without changing
  the selection, focus, or agent status. Wire: `session.seen`. It is the focus-free counterpart to
  `notify`: `notify` raises the red badge, and the other way to clear it is visiting the
  session. Idempotent — a no-op when the badge is already zero. Read the current count from the tree node's
  `unseen` field. This lets an orchestrator acknowledge a driven session's notifications over the pipe
  while keeping the badge a real attention signal on the sessions a human tends.
- `session restore (<command> | --none | --clear) [--pane left|right] [--pane-id TOKEN] [--target] [--window W]`
  — pin the command a pane re-runs on the NEXT launch. Wire: `session.restore`. Provide exactly
  one of: a `<command>` shell line to pin, `--none` to pin nothing (the pane restores a plain shell),
  or `--clear` to drop the override.
  Tri-state, read back on the tree node as `restoreCommand` (main pane) / `splitRestoreCommand` (split
  pane): omitted = no override, `""` = pinned to nothing, a command = the pinned line.
  The override is written NOW and consumed on the next launch — it never touches the running session — and
  it is STICKY: it fires again on every restart until cleared. It wins over EVERYTHING else the pane could
  restore, including the session's own `session new --command`, which a pinned line (or
  `--none`) suppresses — so a restored `--command` session runs the pinned line instead, as typed input
  rather than the exec path, and its `--wait` close-on-exit behavior no longer applies.
  It is gated on `restoreRunningCommand` in settings.json (a pinned command while
  the setting is off succeeds with a note in `result.text` that it will not run; `--none`/`--clear` get no
  note, since their outcome is delivered either way). It is typed
  verbatim as one line into the pane's shell (pwsh or cmd), so `cd x && claude --resume y` works as
  written. A line that contains control characters is not typed.
  A split HIDDEN at quit comes back hidden, and its pin runs there.
  It exists for NON-IDEMPOTENT commands — `claude --resume <id> --fork-session` mints a NEW session on every
  restart, so restoring it verbatim never reattaches the session the user was in. A Claude Code
  `SessionStart` hook that rewrites the override to the live session id on every start makes the next
  restart reattach instead of fork (see examples.md). Ownership flips to whoever sets it: write once and
  forget, and it stays pinned to a stale id — that is the deliberate hook-driven tradeoff.
  `--pane` (default `left`) picks the pane; `--pane right` errors when the session has no split, and
  `scratch` is rejected (`the scratch terminal is never restored`). `--pane-id` (the shell's
  `$AGTERM_PANE_ID`) resolves the pane's LIVE slot, so a hook in a promoted-then-re-split pane still pins
  the right one; UNLIKE `session status`, a token that does not resolve is an error unless `--pane` is also
  given as the fallback (a silent main-pane default here would overwrite the wrong pane).
  The pinned value is SHELL CODE: it persists in the window's state file (`windows/<id>.json`), is readable
  via `tree`, and may enter shell history when it runs — so it must not carry secrets, and only
  safely-interpolated values (a UUID-shaped session id) belong in it. It persists immediately, so a
  force-quit does not lose a hook's write; if that write fails the command answers with an ERROR rather
  than `ok` (the previous override is still in effect and still fires, so re-issue the same request to
  retry). Not to be confused with the app-global `restore clear`, which
  clears every session's captured foreground command; this is per-session and clears only the override.
- `session background image <path> [--opacity F] [--fit contain|cover|stretch|none] [--position P] [--repeat] [--target] [--window W]`
  — set an image watermark behind the terminal. Wire: `session.background` (all four forms).
  `--opacity` is 0.0–1.0 (default 1.0);
  `--fit` defaults to `contain`; `--position` is `center` (default) or an edge/corner anchor
  (`top-left`, `top-center`, `top-right`, `center-left`, `center-right`, `bottom-left`, `bottom-center`,
  `bottom-right`); `--repeat` tiles to fill blank space. Errors on a bad fit/position, an out-of-range
  `--opacity` (must be 0.0–1.0), a path that does not end in `.png`, `.jpg` or `.jpeg`
  (`unsupported image (PNG or JPEG only): <path>`), a missing file, or a path containing control
  characters.
- `session background text <text> [--color #rrggbb] [--opacity F] [--fit ...] [--position ...] [--target] [--window W]`
  — set a text watermark behind the terminal. `--color` must be a `#rrggbb` hex value;
  `--opacity`/`--fit`/`--position` as above. `text` is capped at 256
  characters (a watermark is a word or two).
- `session background color <#rrggbb> [--target] [--window W]` — set a SOLID terminal background color.
  Takes no opacity. Errors on a malformed color
  (must be a `#rrggbb` hex value).
- `session background clear [--target] [--window W]` — remove the session's background.
  Per session; persisted, so it survives a relaunch. The window draws the background behind the
  session's main, split and scratch panes; overlay and HUD panes keep their own. Read the current
  background back from a session's `background` field in `tree --json` (a `{kind, colorHex, …}` object,
  omitted when none).
- All four take `--pane left|right|scratch` (aliases `primary`/`top`, `split`/`bottom`): set or clear that
  pane's own override instead of the persisted session default. A pane without one inherits the default;
  `clear --pane` returns it to inheriting; set/clear without `--pane` never touch overrides. The override
  follows its terminal (`session swap`, a closed left pane promoting the right); left/right persist, a
  scratch override ends with that scratch terminal. Errors `session has no split pane` / `session has no
  scratch terminal` when the pane does not exist, and `--pane must be left, right, or scratch` on a bad
  name. Read the default from `background` and pane overrides from `paneBackgrounds` in `tree --json`.
- `session overlay open <command> [--cwd DIR] [--wait] [--block] [--size-percent N [--width PT] [--height PT]] [--background-color #rrggbb] [--follow] [--pane left|right] [--target] [--window W]`
  — run `command` in an ephemeral terminal on top of the session; it closes when the command exits.
  Wire: `session.overlay.open`.
  `command` runs through `%COMSPEC% /c` (cmd.exe), so cmd operators (`&&`, `|`, `>`) DO work here. For
  PowerShell syntax, wrap it: `"pwsh -NoLogo -Command '…'"`. A command that is not found makes cmd
  exit non-zero — the overlay flashes open then vanishes and `overlay result` reports that code.
  Full-size by default (hides the session); `--size-percent N` (1–100) makes it a floating framed panel
  with the session visible behind. **By default the overlay does NOT switch the active session** — full
  and floating both open on `--target` and run their program in the background, appearing when the user
  visits that session. **Pass `--follow` to select the target after opening** (a no-op if it is already
  active); use it when you want the user pulled to the overlay, omit it to open quietly. `--background-color #rrggbb` gives the overlay pane its own solid
  background color, independent of the session's own `session background color` (nil = the default theme
  background). `--wait` keeps the overlay open after the command exits, under a
  `[process exited with code N; press any key to close]` line: a key in the overlay closes it, and so
  does `session overlay close`. `--block` waits for the command to exit and makes agtermctl exit with the
  command's status
  (cannot combine with `--wait`); the program renders normally — capture its OUTPUT via the program's
  own output file, not the control channel. Returns the overlay's session id. `--target` defaults to
  `active`, so an automated caller should pass `--target "$AGTERM_SESSION_ID"` — otherwise a (usually
  blocking, full-pane) overlay lands on whatever session is currently active, not the calling one.
  `--pane left|right` scopes the overlay to ONE split pane and leaves the sibling pane live; a click on
  it focuses that pane. A pane overlay is always full-pane:
  `--pane` with `--size-percent` or `--width`/`--height` is a usage error.
- `session overlay resize (--size-percent N [--width PT] [--height PT] | --width PT [--height PT] | --height PT | --full) [--target] [--window W]`
  — resize an ALREADY-OPEN overlay in place. Wire: `session.overlay.resize`. `--size-percent N` (1–100)
  makes it a floating framed panel and `--full` switches it back to the full-pane overlay that hides the
  session; passing both, or none of the options, or a percent outside 1–100, is an error.
  `--width`/`--height` (positive points, also on `open` beside `--size-percent`) override the given
  content axes of a floating overlay; a point axis is capped at 80% of the session, a percent axis keeps
  1–100. With `--size-percent` the panel re-sizes from that percent with exactly the point axes given;
  alone they change only their axes of a panel that is already floating (`session.overlay.resize:
  --width/--height need a floating overlay; pass --size-percent too` on a full one); `--size-percent`
  alone or `--full` drops them. Refused on a HUD (`a hud measures its own height: --width/--height do not
  apply`). A point is a CSS pixel of the terminal page. Read back `overlayWidth`/`overlayHeight`.
  The overlay program keeps running across the
  resize — it is a layout re-flow, never a re-spawn. Errors `no overlay` when none is open. Returns the
  session id. It has no `--pane`: pane overlays are always full-pane, and a `pane` on the wire errors
  `session.overlay.resize: --pane is not supported (pane overlays are always full)`. Other errors: `session.overlay: --width/--height must be positive`,
  `session.overlay.open: --width/--height need --size-percent`,
  `session.overlay.resize: --full is mutually exclusive with --width/--height`.
- `session overlay close [--pane left|right] [--target] [--window W]` — close (destroy) the overlay. Wire:
  `session.overlay.close`. `--pane` closes that split pane's overlay; omit it for the session-wide one.
- `session overlay hide|show|toggle [--pane left|right] [--target] [--window W]` — hide the overlay
  without closing it, or show it again. Wire: `session.overlay.hide`, `session.overlay.show`,
  `session.overlay.toggle`. `toggle` hides while it is shown, else shows it, and `result.text` says
  `hidden` or `shown`. A hidden program keeps running, `--block` keeps waiting and `session overlay
  result` still answers. The slot stays taken until the overlay closes: `session overlay open`, or
  `session hud` on the session-wide slot, fails with `overlay hidden` while it is hidden. A HUD cannot be
  hidden (`no overlay`). The
  user's chord is `toggle_overlay` (Ctrl+Shift+J). Read it back as `hiddenOverlays` on `tree`.
- `session overlay result [--pane left|right] [--target] [--window W]` — returns `result.exitCode` once
  the overlay has closed. Wire: `session.overlay.result`. Errors `overlay still running` while up (a
  `--wait` overlay is up until its key), `no overlay result` if none ran, `no overlay result: the slot
  holds an html page` over a page. `--pane` reads that split pane's overlay; omit it for the session-wide
  one. `--page` and `--pane` cannot be combined.
- `session overlay result --page ID` — the outcome of the page `open --html` named (`result.pageID`),
  readable after the page and its session are gone, up to the 32 most recent finished outcomes (a page still
  open is never evicted; an aged-out id answers `no such page`): `result.pageOutcome` `{pageID, outcome, value?}` with
  `outcome` `pending`, `submitted` (with its `value`, possibly empty) or `dismissed`. Prints that JSON and
  exits 0 submitted, 2 dismissed, 1 still pending or on error. Wire: `session.overlay.result` with `page`
  and no target. Errors `no such page`, `invalid page id`.
- `session overlay submit --value TEXT [--pane left|right] [--target] [--window W]` — answer an HTML page
  with TEXT (empty is a real answer) and close it; a `--block` caller prints it. Wire:
  `session.overlay.submit` with `value`. Errors `no overlay`, `the overlay is not an html page`,
  `session.overlay.submit requires a value`. `--pane` answers the page on that pane.
- `session overlay copy [--pane left|right] [--target] [--window W]` — returns `result.text` with the
  selection made INSIDE the overlay. Wire: `session.overlay.copy`. `session copy` cannot reach it: that one
  addresses the pane the overlay covers, so a selection the user made in the overlay reads as
  `no selection` there. Does NOT touch the system clipboard. Errors `no overlay` with nothing in the slot,
  `overlay not realized` in the moment after `open` before its terminal is up, `no selection` when nothing
  is selected, `no overlay to read: the slot holds a hud` for a HUD, whose text is agterm's own, and
  `no overlay to read: the slot holds an html page` for a page. `--pane` reads that split pane's overlay.
- `session overlay text [--all] [--lines N] [--pane left|right] [--target] [--window W]` — returns
  `result.text` with the overlay's terminal buffer. Wire: `session.overlay.text`. `session text` reads the
  surface UNDERNEATH — its `--pane right` returns the shell, not the program drawn over it. `--all` and
  `--lines N` mean what they do on `session text` and are mutually exclusive. What comes back is a TUI's
  DRAWN screen, wrapped as rendered, not the output the program would have printed — for output, prefer
  the program's own output file. Errors `no overlay`, `overlay not realized`, and the HUD and html page
  refusals as `session overlay copy` does, plus `failed to read surface buffer` on a real read failure. It
  has no `no selection`: a blank realized screen is `ok` with an empty string.
- `session overlay open --html FILE [--cwd DIR] [--navigation] [--js] [--chromeless] [--block] [--size-percent N [--width PT] [--height PT]] [--background-color #rrggbb] [--follow] [--pane left|right] [--target] [--window W]`
  — show a local HTML file in the overlay slot instead of running a program. Wire: `session.overlay.open`
  with `html` (and `navigation`, `javascript`, `chromeless`). The page shows over the session, full or floating, with a
  strip that names the file. It does not take the keyboard until the user clicks it. While it has the
  keyboard, the app's built-in shortcuts, the Ctrl+Tab switcher and Ctrl+Shift+F1 still work; custom
  keymap commands do not.
  agtermctl makes `FILE` and `--cwd` absolute against the caller's directory. `--cwd DIR` grants the page
  read access inside `DIR`; it must contain `FILE` and must not be a drive root or the user profile.
  Without `--cwd` the page has no file access. `--js` lets the page run its own JavaScript (off by
  default). A `--js` page, a URL page included, closes its own overlay with `window.close()` when the web
  view accepts the call; it may refuse, for example after `history.pushState`, and the page then needs
  `session overlay close`. `--navigation` adds the back, forward, reload, open in browser and Show in Explorer buttons.
  `--chromeless` shows the page without the strip, so the page fills the panel; it takes no
  `--navigation`. There is no Close button then: Alt+W, while the page or its session has the keyboard,
  a `data-agterm="session.overlay.close"` button of its own, or `overlay close` closes it.
  A page takes no `COMMAND` or `--wait`. `--pane left|right` puts the page over that split pane only and
  leaves the sibling pane live, as with a program; a click on the page focuses that pane. It takes no
  `--size-percent` or `--width`/`--height`.
  The page on a pane hides while a program over the session, a full session page, the scratch terminal
  or the dashboard is up. Returns the session id and `result.pageID`, the page's
  own id. With `--block` the command waits for the page to answer and prints its outcome as JSON:
  `{"pageID":"…","outcome":"submitted","value":"main"}` with exit 0, `{"pageID":"…","outcome":"dismissed"}`
  with exit 2 when the page closes unanswered (the Close button, Alt+W, `session overlay close`, its own
  `window.close()`, its session closing), exit 1 on error; `--json` prints the raw reply. It polls by that
  page id, so a page opened later in the same slot cannot answer for it. A page holds the slot like a program: `overlay open` over it fails with `overlay already open`,
  `overlay close` releases it, `overlay hide` hides it. It shows on `tree` as `htmlOverlays` (`pane` =
  `left`|`right` for a page on a pane, `file`,
  `cwd`, `state` = `loading`|`loaded`|`failed`, `error`, `title`, `page`, `canGoBack`/`canGoForward`,
  `navigation`, `javascript`, `chromeless`, `persistent`, `browse`, `hidden`, `id`, `zoom` = the page zoom, see `font`). Errors: `session.overlay.open takes a command or --html, not both`,
  `session.overlay.open: --wait cannot be combined with --html`,
  `session.overlay.open: --navigation requires --html or --url`,
  `session.overlay.open: --js requires --html or --url`,
  `session.overlay.open: --chromeless requires --html or a loopback --url` (with a program),
  `session.overlay.open: --chromeless cannot be combined with --navigation`, and `session.overlay.open: ` followed by
  `html file must be an absolute path`, `cwd must be an absolute path`,
  `cwd must not be / or the home directory`, `cwd must be a directory containing the html file` or
  `html file is outside cwd`.

  **Page bridge.** The page can run any command itself; it is trusted like a program overlay, and a URL,
  image or markdown page gets none of this. `data-agterm="<cmd>"` on a button (`type="button"` outside a
  form) or a form sends the pipe's request with page JavaScript off: `data-agterm-target` is the target,
  `data-agterm-args` a JSON object of fixed arguments, and a form's named, enabled controls override
  matching keys by field name (`type=number` sends a number and an empty one nothing, a checkbox true or
  false, a selected radio, the clicked named submit button or anything else a string; controls a disabled
  fieldset covers are skipped). A form is refused before it sends with `more than one value for NAME`
  (a key with two values), `file inputs are not supported: NAME` or `not a number: NAME`.
  `data-agterm-into="<selector>"` shows `result.text`, else the result's JSON, or the error, as text. A
  `--js` page also gets `agterm.request(cmd, {target, args})`, returning a promise that resolves with the
  result or rejects with the error. What the page leaves out comes from where it sits NOW: a session
  command (the `session.*` names bar `new`, `go` and `close.checked`, plus `notify`, `font.*`, `keymap.run` and a non-gui
  `ask.open`) gets the page's session; a `window.*` command that takes a window gets it as target; anything
  else gets `--window`, except the app-global `hooks.*` and `browser.*`, which get none. An explicit
  target, `active`, window or batch is used as given, and `dashboard` keeps its ids and still lands in the
  page's window. A page's `reload` defaults to `--current`. Besides the pipe's own errors a request can
  answer `requests from frames are refused` (any request from a frame), `page closed` (the page went away
  while it waited), `invalid request` (a body that is not an object) and `control is unavailable` (the
  app is not taking control requests). Escape outside text you put in a page: it can run commands.
- `session overlay open --url URL [--navigation] [--js] [--chromeless] [--persistent] [--browse] [--size-percent N [--width PT] [--height PT]] [--background-color #rrggbb] [--follow] [--pane left|right] [--target] [--window W]`
  — show a web page in the overlay slot instead of running a program. Wire: `session.overlay.open` with
  `url` (and `navigation`, `javascript`, `chromeless`, `persistent`, `browse`). `URL` must be an absolute `http` or `https` URL and is sent as
  typed; `localhost` is the PC running agterm-win. The strip names the page's origin, and the page keeps
  its own white background. A link to the same origin loads in place; a click on a link to another site
  asks the user, then opens it in the default browser; a page's own redirect to another site fails the
  load with `navigation blocked: <url>`. `--browse` lets the page leave its first site: links,
  redirects and scripts load any http or https address in place, a new window still asks and opens in
  the browser, and the strip, `page` and open in browser follow the address shown. `--navigation` adds the back, forward, reload, open in browser and
  copy link buttons (both take the address shown; copy link is a button only, with no command: read the
  address from `page` in `htmlOverlays` on `tree`). `--chromeless` drops the strip, as for `--html`, only
  when the host is typed as `127.0.0.1`, `[::1]` or `localhost`, in any case, so a page served from this PC
  can look like the app's own; `127.1`, `0.0.0.0` or `app.localhost` are refused. It takes no
  `--navigation` or `--browse`. It takes no `COMMAND`, `--wait`, `--block` or `--cwd`.
  Each page gets its own in-memory browser storage, gone when it closes. With `--persistent` the page
  instead uses one saved store shared by every `--persistent` page of this agterm-win state directory, so
  cookies, `localStorage` and IndexedDB survive the overlay and an app restart. A login that leaves the
  site still fails without `--browse`, cookies are shared across ports of one host, and a cookie without
  an expiry is not promised to outlive the app. The open fails, with nothing opened, when the store
  cannot be set up, or while `browser clear` is removing it (`browser storage is being cleared`).
  Everything else is as for `--html`: the result, the slot, `reload`, `navigate`, and `htmlOverlays` on
  `tree`, where the page shows as `url` (as typed) instead of `file` and `cwd`. `navigate finder` fails
  on a web page: it has no file to show. Errors: `session.overlay.open takes --html or --url, not both`,
  `session.overlay.open takes a command or --url, not both`,
  `session.overlay.open: --wait cannot be combined with --url`,
  `session.overlay.open: --cwd cannot be combined with --url`,
  `session.overlay.open: --url must be an absolute http or https URL`,
  `session.overlay.open: --chromeless cannot be combined with --browse`,
  `session.overlay.open: --chromeless with --url requires a loopback host: 127.0.0.1, ::1 or localhost`,
  `session.overlay.open: --browse requires --url` (also with `--html`),
  `session.overlay.open: --persistent requires --url` (also with `--html` or a program) and
  `session.overlay.open: persistent browser storage is not available`.
- `session overlay open --image FILE [--size-percent N [--width PT] [--height PT]] [--background-color #rrggbb] [--follow] [--pane left|right] [--target] [--window W]`
  — show a png, jpg, gif or webp picture in the overlay slot. A user's Ctrl+click on the picture's path
  opens the same page. Wire: `session.overlay.open` with `image`. agtermctl makes `FILE` absolute against the caller's
  directory. Without a size the panel takes the picture's shape: its natural size on this display, scaled
  up to 240 points wide when narrower and down to fit 80% of the session when larger, the picture filling
  it. A later resize replaces that size. The page embeds the file: no script, no other file access. It
  takes no `COMMAND`, `--html`, `--url`, `--wait`, `--block`, `--companion`, `--navigation`, `--js`, `--chromeless`, `--browse` or `--cwd`. The file
  is read when the command runs, so one on slow or network storage holds the reply until it is read.
  Everything else is as for `--html`: the result, the slot, `reload` (which reads the file again) and
  `htmlOverlays` on `tree`, where the page shows as `image` (the absolute path) instead of `file` and
  `cwd`. The page has no navigation, so its strip shows only the file name, Hide and Close.
  `navigate browser` opens the file in the app registered for its type, and `navigate finder` fails on
  an image page: it has no file page to show. Errors:
  `session.overlay.open takes one of a command, --html, --url, --image or --markdown`,
  `session.overlay.open: --image takes no --wait, --cwd, --navigation, --js, --chromeless, --persistent or --browse`,
  `session.overlay.open: --image must be an absolute path`,
  `session.overlay.open: --image must be a png, jpg, jpeg, gif or webp file`, and `session.overlay.open: `
  followed by `unreadable image: <path>` (not a regular readable file),
  `not a png, jpg, gif or webp image: <path>` (the contents, whatever the name) or
  `image too large (over 64 MB): <path>` / `image too large (over 100 megapixels): <path>`.
- `session overlay open --markdown FILE [--size-percent N [--width PT] [--height PT]] [--background-color #rrggbb] [--follow] [--pane left|right] [--target] [--window W]`
  — render a `.md` or `.markdown` file as a page in the terminal theme, the view a user's Ctrl+click on its
  path opens (at 95%). Wire: `session.overlay.open` with `markdownFile`, apart from the HUD's `markdown`
  flag. agtermctl makes `FILE` absolute against the caller's directory. Code is highlighted, task lists show
  boxes, and headings get GitHub-style anchors. Pictures in the file's own folder are embedded, symlinks
  resolved first; any other picture, and any past the first 256, shows its alt text and nothing is fetched.
  Raw HTML stays text and the page runs no script of its own; a web link opens in the browser after the
  confirmation, a `#heading` link scrolls, any other link is plain text. It takes no `COMMAND`, `--html`,
  `--url`, `--image`, `--wait`, `--block`, `--companion`, `--navigation`, `--js`, `--chromeless`, `--browse` or `--cwd`, so its strip shows only the
  file name, Hide and Close. The file is checked when the command runs and read when the page loads.
  Everything else is as for `--html`: the result, the slot, `reload` (which reads the file again) and
  `htmlOverlays` on `tree`, where the page shows as `markdown` (the absolute path) instead of `file` and
  `cwd`. `navigate browser` fails with `a markdown page opens only in its overlay`, and `navigate finder`
  fails as on an image page. Errors:
  `session.overlay.open: --markdown takes no --wait, --cwd, --navigation, --js, --chromeless, --persistent or --browse`,
  `session.overlay.open: --markdown must be an absolute path`,
  `session.overlay.open: --markdown must be a .md or .markdown file`, and `session.overlay.open: `
  followed by `unreadable markdown file: <path>` (not a regular readable file) or
  `markdown file too large (over 4 MB): <path>`. A file that is not UTF-8 text opens and fails with
  `not a UTF-8 text file: <path>`.
- `session overlay open --html FILE|--url URL --companion [page flags] [--follow] [--target] [--window W]`
  — open the page as a page companion of the target instead of in its overlay slot: a companion session
  (see `session new --parent`) that shows the page and never starts a shell. Its row sits under the parent,
  labelled with the page's file name or origin (a rename wins), with a page icon. The page flags of
  `--html` and `--url` apply (`--navigation`, `--chromeless`, `--js`, `--persistent`, `--browse`,
  `--background-color`, `--cwd` for `--html`); `--follow` selects the new row. `--companion` requires
  `--html` or `--url` and refuses `--pane`, `--size-percent`, `--width` and `--height`; an `--html` companion
  takes `--block`, which waits on the page's outcome as for any page. Wire: `session.companion.page`, with
  the parent as target (a companion target means its parent); the parent's own overlay slot is never
  touched. Returns `result.id` (the new companion; the human output prints it), `result.parent`, and
  `result.pageID` for `session overlay result --page`. Against an app too old for companions the CLI prints
  `error: the running app is too old for companions` and exits 1, with nothing created.
  Unlike a page in the overlay slot, the page takes the keyboard when the user selects its row.
  The page and the row end together: when the page closes itself (`window.close()`, a submit) or
  `session overlay close` runs on it, the row closes at once. The strip's Close button and Alt+W close it like
  any session, with the close confirmation setting and the grace-period undo. A page companion is never
  saved: it is gone after a restart and is not in Recent Closed, so recreate it from an `on app.launched`
  hook. `session overlay hide`/`toggle` answer `no overlay`, `show` succeeds and changes nothing,
  and the strip has no Hide button. Terminal commands and anything that would cover, float or replace the
  page are refused with `<cmd>: not available on a page companion`: `session.type`, `.text`, `.copy`,
  `.paste`, `.selectall`, `.search`, `.background`, `.swap`, `.focus`, `.resize`, `.split`,
  `.split.close`, `.scratch`, `.restore`, `session.overlay.open`, `session.hud.open`, a floating
  `session.overlay.resize`, a terminal-style `ask.open` (the default), and `surface.zoom`/`surface.cursor` aimed at
  the page explicitly. Close, rename, flag, tint, status, notify, and the page's own reload, navigate,
  result and submit keep working. The dashboard leaves page companions out. Read it back as the tree node's
  `content`.
- `session overlay reload [--current] [--pane left|right] [--target] [--window W]` — reload the page in the
  overlay slot: the file it opened with, or with `--current` the page shown now. Wire:
  `session.overlay.reload` (`current`). Returns the session id. `--pane` reloads the page on that pane.
  Errors `no overlay` when the slot is empty, `the overlay is not an html page`
  over a program or a HUD.
- `session overlay navigate back|forward|browser|finder [--pane left|right] [--target] [--window W]` — step
  the page's history, open it in the default browser, or reveal its current file in Explorer (`finder`,
  file pages only). Wire: `session.overlay.navigate` (`to`). Errors as `reload`, plus
  `session.overlay.navigate requires back, forward, browser or finder` and `html overlay not realized`
  while no web view shows the page (the page has not been shown yet).

- `session hud [open] <message>|--file FILE [--markdown] [--font-size PT] [--detail T] [--spinner] [--spinner-style S] [--position P] [--background-color #rrggbb] [--text-color #rrggbb] [--size-percent N] [--sticky] [--no-frame] [--hide-after SECONDS] [--pane P] [--pane-id ID] [--target] [--window W]`
  — post a PASSIVE message panel over the session and return its id. Wire: `session.hud.open`.
  The panel is an HTML layer in the terminal page. It occupies the same session-wide slot
  as `session overlay open`, but carries a message rather than a program: it takes no input, the session
  keeps keyboard focus and stays typable, and the terminal behind it is neither dimmed nor click-blocked.
  Meant for the seconds before an agent can show anything — computing the items for `pick`, waiting on a
  slow command — so the user reads what is happening in the session he is about to be pulled into.
  `open` is the group's default subcommand (`session hud "gathering options…"`); a message that is
  literally `update` or `close` needs the explicit `session hud open` verb. `--detail` adds a dim second line,
  `--spinner` animates a glyph beside the message in the default `bar` style, `--spinner-style` picks
  another from `bar|braille|circle|blocks|dot` and turns the spinner on by itself — `dot` blinks rather than
  animating, for a panel that sits up for minutes. `--spinner-style none` is accepted too and leaves the
  panel static, so the `none` a read-back reports can be echoed straight back; an unknown name is refused
  `invalid spinner: <value> (bar|braille|circle|blocks|dot|none)`. `--position` anchors the panel to one of
  the nine `top-left|top-center|top-right|center-left|center|center-right|bottom-left|bottom-center|bottom-right`
  (default `center`), the same anchors `session background` takes; every anchor off center holds a fixed
  margin off that pane edge on each axis it names, so a panel at the largest allowed size never overhangs.
  `--hide-after SECONDS` makes the panel take itself down; omitted or 0 leaves it up until something closes
  it, and anything outside `0...86400` is refused rather than clamped. Every successful open or update restarts the interval and an omitted value cancels it, like every other
  option an update replaces rather than patches, while a refused write leaves the live panel's own deadline
  alone. The clock is elapsed lifetime rather than viewing time: it runs while the session is unselected, its
  pane hidden or its window minimized, and expiry closes the panel without selecting anything. A session
  closed with undo still pending takes a TIMED panel down with it; one posted without `--hide-after` comes
  back with the session. `hud.hideAfter` reads back the configured seconds, 0 for a panel that stays, never
  a countdown.
  `--pane primary|left|top|split|right|bottom` makes the selected pane the bounds for measurement, explicit
  size, anchor, and margin. `--pane-id` takes the shell's stable `$AGTERM_PANE_ID`; a live token overrides
  `--pane`, while an unknown token uses that role as fallback or errors without one. The stored identity follows
  pane swap and promotion. Open refuses a pane that is not rendered. Hiding the target suppresses the panel,
  and showing it restores the panel. Destroying the target closes the HUD.
  A corner is what keeps a long-lived panel out of the text the user is reading. The bare `top`/`bottom`
  this argument shipped with are still accepted for `top-center`/`bottom-center`, and `hud.position` reports
  the canonical anchor whichever spelling was sent. The panel is measured from the message against its own font on BOTH
  axes separately — width from the longest wrapped line, height from the number of them — so a title and a
  subtitle give a wide, short panel rather than a square one. `--size-percent N` (1–100) overrides the WIDTH
  only; the height always follows the message, since a caller-set height could only strand it in an empty
  box. The effective width is bounded to 10–80% of the pane, or up to 100% with `--sticky` off center, and
  a HUD cannot be made full-size, so without it a requested 100 reads
  back as 80. Both effective shares read back, as `hud.sizePercent` and `hud.heightPercent`. The height
  follows the rendered rows, capped at 80% of the pane, so a pane narrowed until a line wraps gains that row.
  Markdown wraps at the panel's text width once a width is set, by `--size-percent` or by
  `session overlay resize`, and at 60 columns at most while the app measures the width.
  `--sticky` drops the edge margin, so the panel sits flush against the edge or corner `--position` names
  (`center` has no edge and ignores it); it does not force full width. `--no-frame` draws no border, no
  rounded corners and no blank row above and below the text, keeping the opaque backing. Together they make
  a caption, a strip across the top as tall as its text:
  `session hud --markdown --sticky --no-frame --position top --size-percent 100 "**deploy api** [PR](https://…) · [docs](https://…)"`.
  It is still the one transient slot: `session overlay open` closes it, a restart drops it, and zoom, the
  dashboard hide it. The HUD stays rendered behind the detached quick panel. A script re-posts it after a restart. A frameless panel is
  its rendered rows plus 12 pixels of padding tall. Both read back, as `hud.sticky` and
  `hud.frame`, and an update that omits either returns the panel to its margin or its frame. `--background-color #rrggbb` gives the panel its own solid
  background, read once when the panel is created; `--text-color #rrggbb` colors the TEXT and, unlike the
  background, an update can change it. Both read back, as
  `hud.backgroundColor` and `hud.textColor`. Message and detail are capped at 256 characters and
  reject control characters — newline included, since the panel prints straight into a live terminal and
  `--detail` is the second line on offer.
  `--markdown` renders the message as standard markdown (CommonMark plus pipe tables, parsed with Markdig):
  headings, bold, italic,
  strikethrough, nested lists, code blocks, block quotes, rules and tables; an image shows its
  alt text and raw HTML stays literal. A link shows its label, underlined when a Ctrl+click opens it:
  `http`, `https`, `mailto` and `ftp` open with the system handler, a local `file://` link (empty or
  `localhost` host) selects the file in Explorer, and a link to anything else is its plain label. A link
  URL must be printable ASCII as written; percent-encode spaces and non-ASCII characters. That Ctrl+click
  is the one click the panel takes, and it moves no focus. It raises the message cap to 4096 characters
  and allows newlines and tabs
  in it; every other control character is still refused and the detail keeps the plain rules. Markdown
  semantics apply: a single newline inside a paragraph is a space, so end a line with two spaces or a
  backslash, or use list items, to keep rows apart; lists always render tight. Text wraps as the sizing
  paragraph above says, while table rows stay intact, and the rows sit left-aligned as one block. What does not
  fit the panel is clipped: a table row too wide ends in `…`, and rows past the panel's height give way to a
  dim `… N more`, itself clipped in a narrow panel. A table is framed in box-drawing borders with a rule under its header; trailing
  all-empty table rows and an all-empty header row are not shown, the latter leaving no header rule.
  A markdown message that renders nothing visible is refused like an empty one.
  `--file FILE` reads the message from a UTF-8 file instead of the argument, exactly one of the two, once per
  command (nothing watches the file), dropping a leading BOM and one trailing newline. `agtermctl` reads it
  before sending and
  fails there with `cannot read --file <path>: <reason>` or `--file <path> is not valid UTF-8`; passing both or
  neither fails with `MESSAGE and --file are mutually exclusive` or `provide MESSAGE or --file`, and every cap
  still applies to what is sent. `--font-size PT` (6–72, drawn as CSS pixels) sets the
  panel's own font, used for its text and its measurement; it is fixed for the panel's life, and omitting
  it uses the session's size at open. A window resize or divider drag re-measures the panel by itself.
  Errors `session.hud.open requires a message` on a missing or
  empty message, `hud text must not contain control characters`, `hud message too long (max 256
  characters)` (4096 with `--markdown`) / `hud detail too long (max 256 characters)`,
  `font-size must be 6...72 points` from the CLI (`session.hud.open: --font-size must be 6...72 points` from
  the raw protocol), `invalid color: <value> (#rrggbb)`,
  `invalid text color: <value> (#rrggbb)`,
  `invalid position: <value> (top-left|top-center|top-right|center-left|center|center-right|bottom-left|bottom-center|bottom-right|top|bottom)`,
  `invalid spinner: <value> (bar|braille|circle|blocks|dot|none)`,
  `--pane must be left or right`, `hud pane must be left or right` when a pane ID resolves to scratch,
  `pane not visible`, `unknown pane id: <token>`,
  and `session.hud.open: --size-percent must be 1...100`.
  A second `hud` replaces the first; a `session overlay open` replaces a HUD, while a HUD over a RUNNING
  program is refused with `overlay already open` — a message is replaceable, a program is not.
- `session hud update <message>|--file FILE [--markdown] [--detail T] [--spinner] [--spinner-style S] [--position P] [--text-color #rrggbb] [--size-percent N] [--sticky] [--no-frame] [--hide-after SECONDS] [--pane P] [--pane-id ID] [--target] [--window W]`
  — repaint the live panel in place: no re-spawn, no blink, the panel does not flicker. Wire:
  `session.hud.update`. It REPLACES the
  whole spec rather than patching it, so `--detail`, the spinner, `--position`, `--text-color`, and pane selectors must be
  repeated to survive and an omitted one drops. `--spinner-style` may name a DIFFERENT style than the panel
  opened with, and `--text-color` a different color; the look changes in place. It shares `open`'s message,
  text, color, position, spinner, and pane-spelling
  validation. Pane lifecycle differs: update accepts a hidden target, while a missing split errors
  `session has no split` instead of `pane not visible`. There is no `--background-color`: the panel reads
  that once at creation, so only a fresh `session hud` can change it, and `tree` keeps reporting the creation
  color across updates. The same holds for the font: `update` takes no `--font-size`, and a raw protocol
  update carrying `fontSize` is refused with
  `session.hud.update: --font-size is fixed at open; reopen the hud to change it`. `--markdown` must be repeated
  like every other option, or the panel returns to plain text. Errors `no hud` when none is up.
- `session hud close [--target] [--window W]` — take the panel down. Wire: `session.hud.close`. Errors
  `no hud` when none is up, so it is not idempotent. A program overlay in the same slot is left alone;
  `session overlay close` also takes a HUD down. Closing the session with
  Alt+W is a soft close: a HUD with `--hide-after` closes, one without stays and comes back on undo.

## window

- `window new [name] [--minimized]` — create and open a window; returns its id. Wire: `window.new`.
  `--minimized` (wire `minimized: true`) minimizes it to the taskbar once it is open, and leaves frontmost
  on a window you can still see — for building a set of project windows and ending up on one you are
  looking at. The window shows briefly on its way to the taskbar. When no other open window is visible,
  frontmost stays on the new window.
- `window list` — `result.windows`, each with `id`, `name`, `open`, `active`, `autoFollowMs` (the
  window's applied Auto-follow timeout in milliseconds, omitted when Auto-follow is disabled), and
  `sidebarVisible` (whether that window's sidebar is shown, read from the open window's store — omitted
  for a closed window with no live store), and `geometry` (the open window's live frame `{x, y, width,
  height, display}` in the SAME units `window move`/`window resize` take — `x`/`y` top-left relative to
  `display`, y down — omitted for a closed window; the read side of `window move`/`window resize`, so
  record it, move/resize, then restore the exact frame), plus `fullscreen`, `zoomed` and `minimized`
  (whether the window is full screen / maximized / minimized to the taskbar — the read side of
  `window fullscreen` / `window zoom` / `window minimize`, so a script can act idempotently; all omitted
  for a closed window). A minimized window still reports its `geometry`: the frame it comes back to.
  Wire: `window.list`. The
  `geometry`/`fullscreen`/`zoomed`/`minimized` fields come only from open windows, so a hand-drag or a GUI
  toggle is reflected without needing another command. Unlike `tree`, `window.list` does NOT carry `idleMs`.
- `window select <id>` — raise it if open, else open it. A minimized window is restored. Wire: `window.select`. Windows may refuse to bring the window to the foreground for a background caller; then the taskbar button flashes, and the window still counts as frontmost for routing. Activation clears the unseen count of the session whose main or split pane has accepted focus, including a zoomed pane or highlighted dashboard cell. That session need not be selected. Other sessions keep their counts. The command waits for this policy before replying.
- `window go --to next|prev` — raise the next or previous OPEN window in library order, wrapping, starting from the active one; answers `{"id":...}` with the window now active. A closed entry is never a step candidate: `window select` is the verb that opens one. Relative to the active window, so it takes no id. Errors: `window.go requires --to next|prev` for a missing or unknown direction; `no other open window to navigate to` with fewer than two open windows (always, in the headless host). Raising the window follows the same activation policy as `window select`. Wire: `window.go`.
- `window close <id>` — close the on-screen window (the record is kept; reopen with select). Wire:
  `window.close`. Closing the last open window exits agterm-win after it answers; the record is kept as
  closed and the next launch reopens it. To exit with every window kept open, the user runs the `quit` action (see [keymap.conf format](#keymapconf-format)).
- `window rename <id> <name>`. Wire: `window.rename`.
- `window delete <id>` — keep-at-least-one; deleting the last errors. Wire: `window.delete`.
- While the `quit` action runs, the window list is frozen for the next launch: `window new`, `window select` of a closed window, `window rename` and `window delete` answer `app is quitting` and change nothing. `window select` of a window that is still open answers ok.
- `window resize <id> --width W --height H` — frame size in logical points. Wire: `window.resize`. The
  window must be open. The size is
  clamped into `[320×240, the display's work area]`, so an oversized or under-min request is
  bounded to fit rather than applied verbatim. Prints the applied width and height as `W H`; JSON reports
  `result.width` and `result.height`, rounded to integer points like `window list` geometry.
- `window move <id> --x X --y Y [--display N]` — top-left position in logical points, relative to the full
  bounds of display `N` (default the window's current display; y measured from the display top). Wire:
  `window.move`. The window must be open. The
  origin is clamped so an off-screen request keeps an 80-point strip of the window on the target display.
- `window zoom <id>` — toggle the window between its normal frame and a maximized (fill-screen, NOT
  full screen) frame. Wire: `window.zoom`. A second call restores the prior frame.
  The window must be open. This is the control half of the title bar's maximize button.
- `window fullscreen <id>` — toggle full screen (no title bar, no taskbar). Wire: `window.fullscreen`. A
  second call exits. The window must be open. This is the control half of the `toggle_fullscreen`
  built-in action (Alt+Return, rebindable) — distinct from `zoom`, which only maximizes the frame.
- `window minimize <id> [on|off|toggle]` — minimize the window to the taskbar, or restore it. Wire:
  `window.minimize` with `mode`. The mode resolves against the window's current state, so `on` and `off`
  are idempotent and only `toggle` (the default) flips. Both positionals are optional, and a window
  address is always a hex id prefix or `active`, so `window minimize on` targets the active window.
  Errors: `invalid window minimize mode: <mode>`; `window not open — window.select it first` for a closed
  window; `cannot minimize a full-screen window — window.fullscreen it first` for a full-screen window
  that is not minimized. Restoring puts the window back on screen without activating it — use
  `window select` to restore and raise in one step. Minimizing the frontmost window moves frontmost to
  the first open window that is not minimized; with none, frontmost stays. This is the control half of
  the title bar's minimize button. Read back as `minimized` on `window list`. The state is live only: it
  is not saved, so every window reopens restored after a restart. The headless host answers
  `window management is not available in the headless host`.

`window resize`/`move` are control-native (no GUI equivalent — the title bar already drags-to-resize).

## surface

Entering session zoom or changing its target ends search in the window's active session. Zooming a background session also ends that session's search. Leaving zoom does not reopen either search. Quick-panel zoom changes neither window zoom nor session searches.

`agtermctl surface zoom [show|hide|toggle] [--target SURFACE_ID|active|quick] [--window W]` — zoom one
terminal surface to fill the window's terminal area. Wire: `surface.zoom`. `SURFACE_ID` comes from
`agtermctl tree --json` at `.result.tree.workspaces[].sessions[].surfaces[].id`, for example
`surface:<session-id>:right` for the split pane or `surface:<session-id>:overlay-right` for a pane
overlay covering it. Omit `--target` (or pass `active`) to act on the active surface in the
frontmost or `--window` window, never the quick panel. Explicit `quick` independently fills the detached panel's monitor work area and ignores `--window`. All modes, including `hide`, refuse a hidden panel with `surface not available: quick`. While quick is zoomed, every tree reports `zoomedSurface: "quick"`; unzooming or hiding quick restores the window's own zoom readback.

For session surfaces, `show` is idempotent; `hide` exits zoom and is idempotent too (when an explicit id is provided, it
only clears that same zoom target, and succeeds as a no-op even if that surface has since vanished);
`toggle` enters when unzoomed and exits when that surface is already zoomed. Read the current zoom
back from the tree's top-level `zoomedSurface` (the zoomed surface's control id, omitted when nothing
is zoomed). This is NOT
`window zoom`: session zoom does not change the window frame, and it does not change split ratios, focus,
sidebar state, or split/scratch visibility. While zoomed, the hidden deck keeps running:
`session.split`/`session.scratch`/overlay opens on the zoomed session still spawn their shells behind the
zoom layer. With a pick pending in the window, turning a zoom on answers `pick pending`; with a window
question (`ask --style gui`) pending it answers `ask pending`. Use `surface zoom` when the user/agent
needs a pane fullscreen inside agterm-win; use `window zoom` only to maximize the whole window on screen.

`agtermctl surface cursor [--target SURFACE_ID|active|quick] [--pane-id TOKEN] [--window W]` — the surface's
zero-based cursor column, counted from the left edge of the grid. Wire: `surface.cursor`. Plain output is
the bare number, so `col=$(agtermctl surface cursor)` works; under `--json` it is `.result.cursor.column`.
The target vocabulary and its refusals are `surface zoom`'s, so an explicit `SURFACE_ID` reads a hidden pane
or a background session as readily as the visible one. It is a pure read: it neither selects nor realizes the
target, and it reports no field in `tree`, so poll it when you need it. With `--pane-id` the target is a
SESSION (`active` or a session id) and the token picks the pane; a surface id or `quick` beside it errors
`surface.cursor: --pane-id takes a session target`, and an unknown token errors `unknown pane id: <token>`.
An unrealized surface errors `surface not realized`; an unreadable one `failed to read cursor position`.
There is no row. Treat the column as a one-way signal about the line: past the prompt it proves the line is
NOT empty, at the prompt it proves nothing, because the caret may have been moved back over text that is
still there. Never read "column equals the prompt" as "the composer is empty".

## dashboard

`agtermctl dashboard <ids…> [--font-size N | --auto-size] [--window W]` opens a per-window, view-only
grid of the named sessions' live panes; `agtermctl dashboard --mru [--font-size N | --auto-size]
[--window W]` opens the window's most-recently-used sessions instead of naming ids; `agtermctl dashboard
--close [--window W]` closes the open one. The cell unit is a session+pane: a non-split session is ONE
cell, and a SPLIT session shows as TWO cells — its left/primary pane and its right/split pane. The
positional ids are session addresses (id / unique prefix / `active`), each of which may carry a
`:left`/`:right` pane suffix to place THAT PANE ALONE — the same form `dashboardMembers` reports back, so
`dashboard <a>:left <b>:right` grids one pane per session while a bare id still takes every pane of its
session. The suffix composes with any head, so `active:left` and `<prefix>:right` both work, and it is
case-insensitive. `:primary`/`:top` alias `:left`, and `:split`/`:bottom` alias `:right`; readback remains
`:left`/`:right`. Other suffixes (`:scratch`, `:overlay`, a typo like `:lft`, or a pasted
`surface:<id>:left` zoom address) are rejected and fail the whole command with `dashboard: invalid session
id '<raw>' — use <id>, <id>:left, or <id>:right`. Unresolved ids are dropped — including `:right` on a
session with no split, which parses fine but names no pane — and cells are deduped by session+pane, so a
bare id beside a pane ref for the same session collapses instead of double-hosting a surface. A grid that
expands to no cells at all is an error (`no dashboard sessions resolved`) and leaves any open dashboard
untouched. The 9-cell cap counts PANES (laid out `ceil(sqrt(n))`), applied after
each session expands into its pane cells: if the panes exceed 9 the first 9 are kept and the dropped-pane
count is reported in the response text (`dropped N pane(s) beyond the 9-cell limit`, appended to any
`unresolved:` note with `; `). `--window` targets a specific window's dashboard (default: the frontmost).
`--mru` draws its members from the window's recency (most-recent first); it is mutually exclusive with
explicit ids and `--close`, composes with the font flags and `--window`, and errors with `no recent
sessions` when the window has none.

A cell placed by a `:right` ref FOLLOWS its pane through promotion: when a split session's main shell
exits, agterm-win promotes the survivor into the primary slot, and the grid rewrites that cell to `<id>:left`
rather than dropping it, so a dashboard built to watch an agent in the split pane keeps watching it.

The most-recently-used grid also has a GUI opener — **Ctrl+Shift+G** (the `dashboard` built-in action,
rebindable in `keymap.conf`), the title bar's **Dashboard** button, and the command palette's
**Dashboard** entry all TOGGLE the
frontmost window's dashboard: open it over the window's most-recently-used sessions auto-sized (identical to
`dashboard --mru --auto-size`) when closed, close it when open. It is a no-op while terminal zoom is active.
There is no new control command for it — the control `dashboard` command is unchanged. Wire:
`dashboard` (open, `--mru` and `--close` alike).

It is **view-only**: no cell forwards keyboard or mouse input to its program — the whole grid shows live
output, and once open the keyboard drives it. A click on a cell highlights it and then jumps into it like
Enter. Arrow keys move a highlight between cells (2-D, no wrap; clamped into a
ragged last row), Enter jumps into the highlighted session AND focuses that exact pane (selecting the
session, focusing the primary pane for a `:left` cell or the split pane for a `:right` cell, then closing
the dashboard), and Esc closes it (leaving the selection as it was). Because a cell forwards no input, a
program you dashboard keeps running but you cannot type into it from the grid — jump in with Enter first.

Font size is optional and mutually exclusive: `--font-size N` sets an absolute cell font in points
(must be finite and positive), while `--auto-size` sizes the cells relative to the settings.json
`fontSize`, shrinking as the grid grows so a dense 3×3 stays readable. Omit both to leave each pane's own
font untouched. The applied size and mode read back on the tree's top-level `dashboardFontSize` /
`dashboardFontMode`; the member pane refs and the highlighted cell read back on `dashboardMembers` /
`dashboardHighlighted` (each a `<session-id>:left`/`<session-id>:right` pane ref). While a dashboard with
a font size is open, a member pane's `fontSize`/`splitFontSize` reads the size its cell shows.

The dashboard and terminal zoom are **mutually exclusive**: opening a dashboard closes any active zoom,
and a zoom becoming active while the dashboard is open closes the dashboard. Opening (and closing) the
dashboard resizes each pane's pty to (and back from) its cell, so a running program receives a resize
event and may redraw — "view-only" means no input reaches the cell, not that the pane's process is
untouched.

Invalid invocations error (rejected at the CLI and re-checked server-side): `--font-size` with
`--auto-size`, a non-positive `--font-size`, `--close` combined with ids, `--mru`, or a font option,
`--mru` combined with explicit ids, and an open with neither ids nor `--mru`.

## pick

`agtermctl pick [--prompt TEXT] [--query TEXT] [--select ID] [--allow-custom] [--follow] [--window W] [--no-block]`
reads choices from stdin and opens a fuzzy picker centered in the target window. Wire: `pick.open`.
`pick` defaults to the open
subcommand, so `agtermctl pick open` is not required. Stdin is read unconditionally, so a call that supplies
no items needs `< /dev/null` or it blocks. Stdin that is not UTF-8 text or a JSON item array fails with
`stdin must be UTF-8 text or a JSON item array` (exit 1); a leading BOM is dropped. With no open window
the open fails with `no open window`.

The first non-whitespace input byte selects the format. `[` starts a JSON array of objects with required `id` and `label` strings plus optional `subtitle`, `status`, `statusColor`, and `statusShape` strings. The status fields draw a trailing glyph: `status` takes `idle|active|completed|blocked` (absent or `idle` draws none), `statusColor` takes `#rrggbb`, and `statusShape` takes `circle|square|triangle|diamond|capsule|star`. Shape and color use the sidebar settings when omitted. Invalid values are rejected, even when status is absent or idle. Any other input is split into lines, blank and whitespace-only lines are dropped, and each remaining line becomes both the id and label. Item ids must be unique, labels must not be empty, labels and subtitles may not contain control characters, and a picker accepts at most 1,000 items. An empty list is rejected with `pick.open requires at least one item` unless `--allow-custom` is set, which accepts it and opens a plain text prompt. Omitting `items` altogether is rejected with `pick.open requires items`, reachable only over the raw protocol: the CLI always sends the list it parsed, empty or not.

The query matches item labels only; a subtitle is displayed but never searched, so consequence text on one
row cannot filter out its safer neighbour. An empty query lists the items in the order the caller supplied
them, so without `--select` the first item is the one Return runs on open.

`--prompt` sets the query field's placeholder text. `--query` prefills it and filters on open, which ranks
by match score and so does not preserve the supplied order; the seeded text opens selected, so the first
keystroke replaces it rather than appending. `--select ID` opens with that item highlighted and scrolled
into view, so Return on an untouched picker runs it and Up/Down read relative to it; the id must name a
supplied item (`pick select must name an item id` otherwise, an `--allow-custom` empty list included), and a
`--query` that filters it out leaves the first visible row highlighted. The seed is consumed at open and
has no tree read-back; the result's `id` and `index` report what was picked. `--allow-custom` adds a row for a nonmatching
query and returns it as a custom result; with an empty item list that row is the only possible one, and it
appears as soon as the query is nonblank, prefilled or typed; whitespace and newlines are trimmed first.
A background `--window` target is raised only with `--follow`. Pick shares its window modal slot with
GUI asks. A competing open fails with `pick already pending`, or `ask already pending` when a GUI ask
owns the slot. Terminal asks use separate session slots.

The default call polls until the user answers and prints one bare JSON result:

```json
{"result":"picked","id":"production","label":"Production","index":1}
{"result":"custom","query":"new target"}
{"result":"cancelled"}
```

Picked and custom results exit 0. Cancellation exits 2. Protocol, validation, transport, and server
failures exit 1. The blocking client polls every 100 ms for the first second, then every 500 ms.

`--no-block` returns immediately with `{"id":"<pick-id>"}`. Use
`agtermctl pick result <pick-id> [--window W]` for a one-shot read; it prints the same bare result JSON,
including `{"result":"pending"}`, and exits 1 while pending. Wire: `pick.result`. Use
`agtermctl pick cancel <pick-id> [--window W]` to cancel it. Wire: `pick.cancel`. Result and cancel
require the exact picker
id. Without `--window`, the globally unique id keeps result/cancel pinned to its owning window even if
the frontmost window changes. With `--window`, a live or close-retained result must belong to that
window. A wrong id returns `unknown pick: <id>`.

Read the live picker id from the tree's top-level `pickPending` field. It is omitted after selection,
custom input, cancellation, or window closure. Esc, closing the picker, closing its window, and Alt+W
(`close_session`) resolve it as cancelled. When agterm-win exits, a blocking client may observe a
transport failure instead of the final cancellation.
A terminal result stays readable by its own id after the next picker opens in that window, and after the
window closes — including permanent window deletion — so a blocking caller always reads back the answer
it waited for. Results age out oldest-first: the 8 most recent per open window, and 32 across closed ones.

## ask

`agtermctl ask [open] TITLE --button ID=LABEL [--button ...] [--message TEXT]` opens a question without
reading stdin. Wire: `ask.open`. Use explicit `ask open` when the title is `open`, `result`, or `cancel`.

`--style terminal` is the default and uses the window's selected session, with one pending ask per
session. It is drawn inside the terminal page over the pane or the whole session. It stays rendered behind the detached quick panel and defers autofocus while quick holds the keyboard. `--target` can name an unselected session without selecting it; its ask waits hidden.
`--pane left|right` and `--pane-id TOKEN` narrow placement without requiring a target. A live token takes
precedence over the role, and the pane must be laid out by its session at open.
`--style gui` uses the window modal slot shared with pick. Without a target, it centers over the
terminal area, excluding the sidebar. An explicit GUI target must be selected in its window;
GUI pane selectors require it. Terminal asks can coexist with GUI asks and picks.
`--window W` selects the window; `--follow` raises it without changing session selection.

Supply one to six buttons with unique ids and nonempty labels. A token without `=` is both id and label;
otherwise the first `=` separates them. Title, message, and labels reject control characters.
`--default ID` sets the initial highlight; otherwise the first non-destructive button is highlighted,
or the first button if it is the only choice. Tab/arrows move the highlight, Return answers, and
`--hotkey ID=LETTER` assigns a unique ASCII letter shortcut; it matches the key at that Latin letter's
position, so it also works on a non-Latin keyboard layout. `--destructive ID` cannot name the default.
`--align left|center|right` defaults to right. `--width N` fixes the width to 10...100 percent of the
region; omitted means content sizing. Invalid style, alignment, and width return `unknown style`,
`unknown align`, and `width must be 10 to 100` respectively.

`--input line|multiline` adds a text field between the message and the buttons, and the question
takes the full panel width. `--value TEXT` is the field's initial text and `--placeholder TEXT` the hint
shown while it is empty; both require `--input` (`value requires input`, `placeholder requires input`),
and another mode returns `unknown input`. The text is at most 65536 UTF-8 bytes (`ask text too long (max
65536 bytes)`). A line field takes no control characters; a multiline field allows newline and tab only
(`ask text must not contain control characters`). An edit or a paste that breaks a rule is refused whole.
Without `--button` the form gets `ok=OK` (the default) and `cancel=Cancel` (the cancel button). A field
takes no `--hotkey` (`ask input does not take hotkeys`). In the field, Tab and Shift+Tab move the
highlight and Esc escapes. Return answers a line field; a multiline field takes Return as a newline and
answers on Ctrl+Return. `--cancel ID` names the button that ends the ask like Esc: pressing it returns
`escaped`. An unknown id returns `unknown cancel button: ID`.

`--choice ID=LABEL` (1 to 50 items) adds a radio list between the message and the buttons, or a
checkbox list with `--multiple`. A token without `=` is both id and label. `--choice-subtitle ID=TEXT`
adds a dimmed description under that item; it may span lines. `--checked ID` checks an item at open;
repeat it with `--multiple`. Without `--checked` a radio list checks its first item and a checkbox list
none. `--input` and `--choice` are exclusive (`input and choices are exclusive`), and `--multiple` and
`--checked` require `--choice` (`multiple requires choices`, `checked requires choices`). Other errors:
`ask choices must be 1 to 50`, `ask choice label must not be empty`, `ask choice ids must be unique`,
`ask checked ids must be unique`, `unknown checked choice: ID`, and `radio choices accept one checked id`.
Without `--button` the list gets OK and Cancel too. In the list, Up and Down move the cursor, Space
checks the cursor's item, and a click checks the clicked one; Left, Right and Tab move the button
highlight and Return answers.

`--other PLACEHOLDER` adds one free-form line after the items, with the placeholder as its hint. Text
with a non-space character enables and selects the line. Clearing the text disables it, and a radio list
goes back to its previous pick. While the line is selected, the answer adds its raw `text` beside
`selected`: a radio list answers the text with `selected` `[]`, never both, and a checkbox list answers
the checked ids and the text. On the line Space is text, Up returns to the item above, and Down stays. A
click on its marker checks it like an item once it has text. `--other` requires `--choice`
(`other requires choices`). A blank placeholder returns `ask other placeholder must not be blank`, and a
control character in it `ask text must not contain control characters`.

```powershell
agtermctl ask "Open which?" --multiple --choice 398="issue #398" --choice-subtitle 398="waits on you" --choice 395="PR #395"
agtermctl ask "Deploy where?" --choice staging --choice production --other "another environment"
```

The blocking call prints one bare result:

```json
{"result":"answered","id":"yes","label":"Yes","index":0}
{"result":"answered","id":"ok","label":"OK","index":0,"text":"the field's text"}
{"result":"answered","id":"ok","label":"OK","index":0,"selected":["398","395"]}
{"result":"answered","id":"ok","label":"OK","index":0,"text":"canary","selected":[]}
{"result":"escaped"}
{"result":"cancelled"}
```

Index follows caller order. `text` is there on an answer to a question with `--input`, or with `--other`
while its line is selected, with whitespace and newlines kept. `selected` is there only on an answer to
a question with `--choice`; it lists the checked ids in caller order, exactly one for a radio list unless
the `--other` line answered, when it is `[]` beside `text`. An answer exits 0, including a named No button; inspect `id` before acting.
Esc on a question, or Alt+W (`close_session`) over a GUI question, returns `escaped` with exit 3.
Cancellation exits 2; failure exits 1.
`--no-block` prints `{"id":"<ask-id>"}`. `ask result ID [--window W]` prints the current or finished result,
including `{"result":"pending"}` with exit 1. Wire: `ask.result`. `ask cancel ID [--window W]` cancels a
pending question and
returns `ok`; cancelling a retained finished result is a successful no-op. Wire: `ask.cancel`. Both
commands use the exact
global id and reject a mismatched explicit window.

Session nodes expose terminal asks as `ask: {id, pane?}`; `pane` follows the current left/right role and
is omitted for
session-wide placement. Top-level `askPending` is the window's GUI slot. Resolution removes the field
for that slot. The raw open reply echoes `result.pane` for pane placement. The latest 32 finished results
are retained across both styles, including after owner closure; pending requests are never evicted.
App shutdown can interrupt polling. Ask emits no events.

## quick

`agtermctl quick [show|hide|toggle]` controls one app-level detached floating panel, not a session or saved window. Wire: `quick`. The default local chord is Alt+\` (`quick_terminal`). Every window's tree reports the same top-level `quickVisible`. Human summons dismiss on blur; control `show` or toggle-on pins the panel, including when it is already visible. `show` is allowed under session zoom. A pending GUI picker or question blocks showing; a newly opened GUI modal hides the panel. `hide` clears panel zoom and pinning but retains its shell and page. Closing an ordinary window does not destroy them; closing the last ordinary window ends the app. The shell gets only `AGTERM_ENABLED` and `AGTERM_SOCKET`, with no window, session, workspace or pane identifiers.

`agtermctl quick type TEXT` (or `--stdin`) injects literal keystrokes into the app-level quick terminal. Wire: `quick.type`. There is no `--target`, `--window` or `--pane`. A shown panel waits briefly for realization; a never-created shell answers `quick terminal not open`, and an unavailable shown surface answers `quick terminal not realized`. Typing into a shown-then-hidden quick terminal still works.

`agtermctl quick text [--all] [--lines N]` prints the app-level quick-terminal buffer as plain text without touching the clipboard. Wire: `quick.text`.
`--all` reads the
full screen + scrollback, `--lines N` keeps only the last N (mutually exclusive). Polls for the surface
like `quick type`. Errors with `quick terminal not open` (never shown), `failed to read surface buffer`
(shown surface never realized in time).

## sidebar

`agtermctl sidebar [show|hide|toggle]` — show/hide the frontmost window's workspace/session sidebar.
Wire: `sidebar`. `toggle` is the default; an unknown mode is an error. The GUI half is the title-bar
button, the Ctrl+Shift+P palette "Toggle Sidebar", and the Alt+S keymap action (`toggle_sidebar`).

Settings > Interface > Show sidebar only in the active window (`autoHideSidebarInactiveWindows`, default off) overrides manual visibility on each terminal-window activation: the activated window shows its sidebar and every other open window hides it. Enabling the setting applies this immediately, including with one window. Switching to another app does not change sidebars. Disabling keeps the current per-window visibility; it does not restore earlier manual choices.

`agtermctl sidebar mode [tree|flagged|toggle]` — flip the frontmost window's sidebar VIEW between the
workspace tree and the flat flagged working-set list (the durable per-session `flag`; each flagged row
is labeled `session : workspace`, even across workspaces; `sidebar flagged-layout` picks another layout). Wire: `sidebar.mode`. `toggle` is the
default; idempotent
(delta-computed); an unknown mode is an error. Persisted
per-window. While in `flagged` mode, `session go` navigation (and the Ctrl+Tab MRU switcher) is scoped
to the flagged sessions only; back in `tree` it spans the focused workspace's sessions (when focused)
or all sessions. The GUI half is the sidebar's flagged-view button and the Ctrl+Shift+P palette
("Show Flagged Sessions" / "Show All Sessions"). Use with `session flag` to build and view a
cross-workspace working set.

`agtermctl sidebar flagged-layout [flat|plain|tree|toggle]` — set how the flagged view draws. Wire: `sidebar.flagged-layout`. `flat` (the default) lists the flagged sessions as `session : workspace`; `plain` lists them by session name only; `tree` groups them under their workspace rows, with the same collapse state as the ordinary tree and the focus filter ignored. `toggle` (the default) switches `tree` to `flat` and `flat` or `plain` to `tree`. The value is app-wide: it applies to every window and is saved as the `flaggedViewLayout` setting (Settings > General). The reply text is the new layout. An unknown mode is an error: `invalid flagged layout: X`. Read it back from the tree's `sidebarFlaggedLayout`. In the flagged `tree` layout, `sidebar expand` and `sidebar collapse` act on the workspace rows; in `flat` and `plain` they are no-ops.

`agtermctl sidebar expand [--window W]` — expand every workspace row in a window's sidebar tree.
Wire: `sidebar.expand`.
Defaults to the frontmost window; `--window` (id / prefix / `active`) targets any OPEN window, so a
script can expand a background window's tree. Idempotent (a clean no-op when all are already expanded);
a graceful no-op in `flagged` mode with the `flat` or `plain` layout (no workspace rows); a named-but-closed window errors.

`agtermctl sidebar collapse [--window W]` — collapse every workspace EXCEPT the current one (the same
resolution as `--target active`), which stays expanded and is scrolled into view. Wire:
`sidebar.collapse`. Same `--window`
selector and defaults as `expand`. Idempotent; a graceful no-op in `flagged` mode with the `flat` or `plain` layout; a named-but-closed
window errors.

`agtermctl sidebar width <points> [--window W]` — set a window's sidebar width, the divider a drag would
move. Wire: `sidebar.width`. The width is clamped to the drag range (160 to 560 points) and persisted for
that window. The reply carries the STORED width, `{"sidebarWidth":271.3}`, and the human output prints it
as a bare number with the double's own digits (`300.0`, `271.34`): a value outside the range comes back
clamped, so compare the echo to your request NUMERICALLY to detect a clamp. Same `--window` selector and
defaults as `expand`. A missing or non-finite width errors `sidebar.width requires a width in points`; a
named-but-closed window errors. `tree` does not carry the width.

## version

`agtermctl version` — which agterm-win answers on the pipe. Wire: `version`. App-global: it takes no
target and no `--window`, and it answers with no window open. The result is `app` (`{"version":"0.1.74",
"commit":"1a2b3c4"}`; `commit` is the short source revision and is omitted when the build has none) and,
only when the executable on disk differs from the running one, `installed` in the same shape. The disk
identity is read on every call, so an app updated in place under a running session shows up as the
difference. The headless host has no installed executable, so it never reports `installed`. Human output
is `VERSION` or `VERSION (COMMIT)`, an `installed: ...` line only when it differs, and a `client: PATH`
line with the agtermctl executable that ran, as a diagnostic for a stale agtermctl earlier on PATH.
`--json` prints the raw response and omits the `client:` line.

## notify

`agtermctl notify <body> [--title T] [--target] [--window W]` — post a Windows desktop notification
attributed to a session (default: the active session of the frontmost window). Wire: `notify`.
`--title` defaults to
the session name. Clicking the banner reveals that session. A session keeps one such banner: a newer
`notify` replaces it, the session's OSC 9/777 banners do not, and focusing the session removes it.
This is the only way to post a banner. Control-native (no GUI/menu equivalent). The banner is a
Windows App SDK app notification; when the app runs elevated, system notifications are disabled by
policy, or registration fails, an InfoBar in the session's window shows it instead. The session's window
must be open (`session's window is not open` otherwise).

The banner is gated by settings.json `notificationsEnabled` (a banner is posted unless it is `false`);
the unseen badge is
not. With banners off the command still succeeds and still raises the badge, but no banner is posted
— so it answers `ok` with an advisory `result.text` (`badge updated, but "Show notification banners" is
off, so no banner was posted`) instead of a bare `ok`. Treat the presence of `result.text` as "no banner
appeared"; a delivered notification carries none. The badge itself reads back on `tree` as `unseen`;
settings.json `notificationBadgeEnabled` only hides it in the sidebar.

Settings > Notifications > Flash taskbar button offers Off (default) and Once, using the existing `dockBounce` field. `once` and legacy `untilFocused` run as Once; absent, `off`, and unknown values run as Off. Opening Settings or editing another field preserves the raw value. Choosing Off removes the override. Once requests one taskbar-only flash on the notification's owning terminal window, with no added sound or activation. The taskbar can stay highlighted after flashing. No notification flash starts while any agterm window is foreground, including Settings and Quick Terminal. The first target stays pending until real app-window activation, Off, target close, or shutdown; repeats do not restart it or flash additional windows. A logical `window select` alone is not acknowledgement. Existing flashing after a refused explicit window raise is separate and unchanged.

The flash follows explicit `notify` and accepted terminal OSC notifications, even with banners off, Do Not Disturb / Focus Assist enabled, or Windows notifications disabled for the app. Toast and sound suppression still apply independently. `session status` does not flash.

**Terminal OSC notifications.** Main and split panes accept `ESC ] 9 ; body BEL` and `ESC ] 777 ; notify ; title ; body BEL`; ST (`ESC \`) can replace BEL. OSC 777's title and body may be empty; extra semicolons belong to the body. An empty title uses the sanitized session display name, not the focused split's title. Recognized OSC 9 ConEmu subcommands are excluded, including progress (`9;4`), cwd (`9;9`), wait-input and semantic-prompt forms. No ConEmu command is executed. Scratch, overlay and quick-terminal notifications produce no event, badge, sound, banner or flash.

The firing pane must not hold actual terminal keyboard focus in the foreground window. Selection alone is not focus: background windows, unfocused visible split panes, and terminals behind a native editor or dialog can notify. Accepted notifications emit the existing `notify` event, raise unseen, and request attention before checking `notificationsEnabled`; `notificationBadgeEnabled` only controls badge rendering. No agent status or attention-list membership changes. Banners and sound use the same settings as explicit `notify`, whose wire behavior and focused-session delivery remain unchanged.

The renderer budget is app-wide: at most one OSC notification each second; the same last emitted concatenated title/body needs five seconds. Rejected rate attempts do not extend either interval. Focused or sessionless attempts consume the renderer budget before ownership/focus filtering, matching upstream ordering. Explicit `notify` does not use this budget. Oversized payloads are rejected before native transport; the native host also checks the limit and bounds pending OSC delivery to 64.

Windows safety differences: payloads over 2,047 UTF-8 bytes are dropped instead of using a partial payload. Titles (including the session-name fallback) and bodies are capped at 63/255 UTF-8 bytes without splitting Unicode characters. Control and bidi-formatting characters are stripped; body LF and TAB remain. Toasts are plain text. Rejection diagnostics contain no payload and are limited to one per second per window.

Delivered toasts replace by window/session/pane identity; an explicit `notify` has its own slot per session, so a pane's OSC toast does not replace it. Clicking activates the owning window, exits zoom/dashboard, and selects the firing pane (the main pane for `notify`). A saved closed window is reopened; a missing split falls back to main, a moved session uses its current owner, and stale targets do not recreate sessions or unknown windows. Actual terminal focus/refocus clears unseen and removes that session's delivered toasts, including the `notify` one. Background selection and `session seen` keep their badge-only behavior.

Returning to a window applies the same badge policy as `window select`, even when no other agterm-win window was activated in between. The policy clears the badge of the session whose main or split pane has accepted focus, without a session switch. An overlay, scratch, or quick pane clears no session badge. Zoom and dashboard panes follow the same owner check even when their session is not selected.

For agentic attention (waiting on input, or a finished result), prefer `session status` over `notify`.
The two overlap, either can raise an "I need you" signal, but a notification is a
one-shot banner and an unseen badge that stays until the session is visited, while `session status` is a
typed state (`active`/`blocked`/`completed`) that stays on the row until acted on, is more precise, and
drives the attention list, the optional title-bar attention button (settings.json `attentionButtonEnabled`),
and attention navigation (`session go --to next-attention`). The list and the button span every open
window; `session go` steps within its window. Neither survives an app restart. Keep
`notify` for a one-off nudge that needs no follow-up.

## msg

Per-pane mailboxes: a program leaves a message for another pane's program instead of typing into its
terminal, and the receiver reads it when it chooses. Mailboxes live in the running app's memory; nothing
is drawn on screen.

- `agtermctl msg send TEXT|--stdin (--to SESSION:PANE ... | --all [--workspace W]) [--as SESSION:PANE-ID]`
  (`msg.send`). SESSION is a session id, a unique id prefix or `active` (the active window's selected
  session), looked up in every open window. PANE is a
  pane id (`surfaces[].paneID` from `tree --json`) or `left` (alias `primary`, `top`), `right` (`split`,
  `bottom`) or `scratch`, resolved once at send time; a bare session is an error. Aliases of one pane are
  delivered once. `--all` reaches every live pane in every open window except the sender; `--workspace`
  narrows it (`root` for the top-level sessions). A pane whose terminal is not created yet (a session restored
  but not started) is not a live pane. The reply carries `messageID` (shared by every copy), `delivered`
  (canonical `SESSION:PANE-ID` addresses) and `rejected` (`{address, reason}`, reason `mailbox full` or
  `unknown pane`). The CLI prints the id, one stderr line per rejection, and exits 1 when anything was
  rejected; the delivered copies stay queued. `--stdin` reads the body as UTF-8.
- `agtermctl msg read [--ack] [--wait [--timeout N]] [--as SESSION:PANE-ID]` (`msg.read`) returns the
  oldest messages, up to 32, as `messages` (`{id, from?, to, ts, body}`) plus `remaining`, the pending
  messages not in this batch, and removes nothing; reading again returns the same prefix. Human output is
  `ID from SENDER` (or `from outside agterm`) followed by the body; `N more pending` goes to stderr.
  `--ack` removes the returned batch in the same mailbox operation and answers `acked` with its ids; the
  CLI prints nothing and fails unless `acked` names exactly the returned messages. This is at most once:
  a reply lost on the way is not redelivered. `--wait` repeats the same read every 250 ms until a message
  arrives; `--timeout` prints `timed out` and exits 124.
- `agtermctl msg ack ID... [--as SESSION:PANE-ID]` (`msg.ack`) removes ids from the caller's mailbox and
  answers `acked` with those actually removed; unknown or already removed ids are not an error.

Identity is always `SESSION:PANE-ID`, never a role, so a swap cannot re-point it. The CLI builds it from
`AGTERM_SESSION_ID` and `AGTERM_PANE_ID`, or takes `--as`. The app refuses an identity whose pane is not
a live pane of that session. `read` and `ack` require one; `send` without either variable and without
`--as` is anonymous (`from` absent), and one variable without the other, or an empty one, is an error.

Limits: body 64 KiB UTF-8; a mailbox holds 256 messages and 1 MiB of bodies, and a full one rejects
that recipient alone.

A mailbox lives while the same terminal runs in its pane. Closing the pane, its session, workspace or
window, `session restart` of the pane, and the exit of the main pane drop it; the split that takes the main pane's place keeps its own
mailbox. An undone close comes back
with an empty mailbox. A reload of the window's terminal page gives every pane a new `paneID` and drops
all mail in that window. Hiding a split or the scratch and a swap keep it. Nothing survives quitting the
app. Read back `pendingMessages` on the tree surface node and the `message` event; a hook on `message`
reacts to new mail without polling.

## font

`agtermctl font inc|dec|reset [--pane left|right|scratch] [--target] [--window W]` — increase / decrease /
reset the font size of a session pane. Wire: `font.inc`, `font.dec`, `font.reset`. `--pane` picks which
surface's font to change, like `session type`
and `session text`: omitted or `left` is the main pane, `right` the split pane (errors with `session has
no split pane` when the session has no split), `scratch` the session's scratch terminal (settable even
while hidden). No `other` value. Only the MAIN pane's size is persisted across relaunch; a split/scratch
pane's font change is live-only. A font change saves the size; until the first one the session has no saved
size and opens at the base font size. `config reload` clears every saved size. The GUI chords are Alt++ /
Alt+- / Alt+0; they act on the pane that has keyboard focus (main, split, scratch or overlay), or on the
selected session's active pane when the focus is outside the terminal. Read the
resulting size back from
`tree` — `fontSize` (main), `splitFontSize`, `scratchFontSize`, each in points and omitted when that pane
isn't realized.

A pane under an HTML overlay (the session-wide one covers both split panes and a shown scratch) zooms
the page instead of the terminal, from the command and from the chords: one page zoom shared by every
HTML overlay, kept across launches as the setting `htmlOverlayZoom`, read back as `htmlOverlays[].zoom`
(1 = actual size, 0.5 to 3). A hidden page leaves the terminal font to the chords and the command. A chord
on the dashboard changes the tile font.

## keymap

`agtermctl keymap reload` — re-read and apply `keymap.conf`; returns `result.count` = the number of
parse diagnostics (0 = clean; the human output prints `ok` for 0, else `N diagnostic(s)`). Wire:
`keymap.reload`. App-global (no `--window`). The reply carries only the count, not the diagnostic texts.

`agtermctl keymap list [--json]` — print the keymap last loaded from `keymap.conf`, the one every window arms.
Wire: `keymap.list`. App-global: no target, and `--window` is not accepted. A window applies a reload a moment
later, so right after `keymap reload` the list already shows the new file. `--json` gives `result.keymap`:

```json
{
  "path": "C:\\Users\\me\\.agterm-win\\keymap.conf",
  "actions": [
    { "action": "new_window", "chord": "ctrl+alt+n" },
    { "action": "toggle_split", "chord": "ctrl+shift+s", "alternates": ["ctrl+a>s", "f6"], "overridden": true },
    { "action": "next_session", "chord": "ctrl+alt+down", "alternates": ["ctrl+a>ctrl+n"], "repeats": true },
    { "action": "rename_session" }
  ],
  "commands": [
    { "name": "Build", "shortcut": "ctrl+shift+b", "errorHud": true, "errorPosition": "top-right", "errorPane": "left", "repeats": false },
    { "name": "Notes", "errorHud": false, "errorPosition": "center", "repeats": false }
  ],
  "diagnostics": [ { "line": 4, "message": "unknown verb 'mapp'" } ]
}
```

- `path` is the `keymap.conf` the keymap was loaded from, the file `keymap reload` reads.
- `actions[]` has every one of the 57 built-in actions, bound or not, in the app's order. `chord` is the Windows
  spelling of the `keymap.conf` syntax: the modifiers `ctrl`, `alt`, `shift` in that order, then the key.
  `cmd` and `ctrl` both mean Ctrl, so `new_window` shows `ctrl+alt+n`. The string can be pasted into a `map` line.
  `chord` is left out for an action with no single chord. `alternates[]` has the other binds of the action, a
  leader sequence joined by `>`, and is left out when there are none. `overridden` is `true` only when the action's Windows key
  differs from its shipped Windows default, so `map ctrl+alt+n new_window` is not an override. Otherwise it is
  left out. `repeats` is `true` when the `map` line has `--repeat` and kept a leader sequence, and is left out otherwise.
- `commands[]` has the custom commands in file order. `shortcut` is written as it is in the file, alternatives
  joined by `|`, and is left out for a palette-only command. `repeats` is always written: `true` when the line
  has `--repeat` and kept a leader sequence, else `false`. `errorHud` is `true` when
  the line has `--error-hud`. `errorPosition` is the panel position, `center` unless `--error-position` set another.
  `errorPane` is `left` or `right` and is left out when `--error-pane` is not given. All three are described under
  `keymap.conf format` below.
- `diagnostics[]` has the parser diagnostics, the same ones `keymap reload` counts, and then the Windows
  shadowing diagnostics that the Keyboard Shortcuts view shows, for example a chord that resolves to another
  built-in so that this one never fires. `line` 0 means the whole file. The count `keymap reload` prints
  stays parser-only.

The human output, without `--json`:

```text
keymap: C:\Users\me\.agterm-win\keymap.conf

actions:
    new_window      ctrl+alt+n
  * toggle_split    ctrl+shift+s|ctrl+a>s|f6
    next_session    ctrl+alt+down|ctrl+a>ctrl+n  --repeat
    rename_session  -

commands:
    Build  ctrl+shift+b  --error-hud --error-position top-right --error-pane left
    Notes  (palette only)

diagnostics:
    line 4: unknown verb 'mapp'
```

`*` marks an overridden action and `-` an action with no chord. A row whose `repeats` is true has `--repeat`
after its chords. A command with `--error-hud` ends its row with
`--error-hud --error-position POS`, and with ` --error-pane PANE` when a pane is set. A command without
`--error-hud` shows no error options. The `commands:` and `diagnostics:` blocks are left out when empty.
A diagnostic on line 0 prints without `line 0:`.

Upstream also reports `menu[]`, the macOS menu key equivalents. agterm-win has no macOS menu, so it is not
written.

`agtermctl keymap run NAME [--target T] [--window W]` — start a custom command from `keymap.conf` by name.
Wire: `keymap.run`, with `args.name`. `--target` defaults to `active`. `NAME` is matched exactly, with no
trimming; copy it from `keymap list`. The command runs as it does from the custom command palette for that
session: in the session's focused pane, primary or split, never the scratch terminal or an overlay. It gets that
pane's working directory, selection and `AGT_*` values. The selection comes from the pane, and reading it can wait
briefly on the window, the same as `session copy`; if the pane does not answer, the command runs with an empty
selection. The session does not have to be the active one, and
running the command does not select it. Returns `result.id`, the session's id (the human output is `ok`).
The reply means the process started. Its exit status and output are not reported, though a command with
`--error-hud` still shows its failure panel in the window. Errors:
`keymap.run requires a command name`, `no custom command named NAME`, `custom commands are not available`
(the headless host cannot run them), `no such session: TARGET` and `ambiguous session prefix 'TARGET' → …` for a
bad `--target`, and `NAME did not start: REASON`, for example `session is no longer available`, or the Windows error when
the shell does not start. A session directory that is gone does not stop the command. A start failure also shows the `Command failed` bar in the window.
A command cannot run from the session of an HTML page, because agterm-win has no HTML overlays.

`agtermctl keymap check FILE` — check a keymap file without loading it. It runs in the CLI: no wire command, no
`--socket` or `--json`, and the app does not have to run. Use it on a changed copy before it replaces the live
`keymap.conf`, because a reload applies the valid lines and skips the invalid ones. It prints the diagnostics
`keymap list` would show for the file, the Windows shadowing ones included, one per line (`line N: MESSAGE`, or
`MESSAGE` alone for the whole file).

- Exit 0: the file causes no diagnostic, and the last line is `ok`. The default keymap itself has two shadowing
  diagnostics, for `ctrl+alt+up` (`previous_attention_session`) and `ctrl+alt+down` (`next_attention_session`).
  They are printed before `ok` while the file leaves those two actions alone. A `map` line that binds one of them
  to its losing chord causes the diagnostic, so the exit is 1.
- Exit 1: the file causes a diagnostic, or it is missing, unreadable or not UTF-8 (`could not read FILE: REASON`
  on stderr).

```powershell
agtermctl keymap check "$HOME\.agterm-win\keymap.new.conf"
```

A second `command` line with a name that is already taken is skipped with the diagnostic
`command '<name>' is already defined; command skipped`, so a name addresses at most one command.

**Menu (⌄) ▸ Keyboard Shortcuts** (or **Ctrl+Shift+F1**) opens a read-only, searchable list of effective Windows bindings, grouped by action category and custom commands. It includes unbound actions, shortcut conflicts and keymap diagnostics. An open list updates after `agtermctl keymap reload` and keeps its search text. Esc closes it and returns focus to the terminal. The opener chord is fixed and is not in `keymap.conf`; it cannot be rebound or unbound there. The list is a Windows UI addition, not a control command or a new builtin action.

### keymap.conf format

The file lives at `<config dir>\keymap.conf` (the config dir is settings.json `configDirectory`, default
`~\.agterm-win`). Two verbs, line-based; blank lines and `#` comments ignored:

- `map <chord> [--repeat] <action>` — rebind a built-in action. The chord may be a leader sequence, and several
  alternatives may be joined by `|` with no spaces: `map alt+d|ctrl+a>d toggle_split`. The first single chord is
  the one the menu shows. Every other alternative must start with a modifier or a function key. The line replaces
  the default chord, so a line with only a leader sequence leaves the action without a single chord.
- `command "<name>" [chord] [--repeat] [error options] <shell...>` — define a custom shell command, listed in the separate custom
  command palette (`Ctrl+Shift+O`). The quoted name may contain spaces. The post-name token is the chord only if it
  parses AND starts with a modifier or a function key (another bare key is rejected). It may also hold
  alternatives joined by `|`; one that breaks the rule is dropped alone. No chord → palette-only. The error
  options are described below.

Outside quotes, single or double, a `#` starts a comment at the start of a line or after unescaped whitespace. Outside single quotes a
backslash escapes the next character, so `git commit -m "Fix \"Open #42\""` and `echo ticket\ #42` keep their
`#`. The quoted name of a `command` line stays literal. A Windows path that ends in a backslash before its closing
quote escapes that quote: in `explorer "C:\dir\" # open` the comment stays in the command. Write `"C:\dir\\"`, or
put the comment on its own line.

A **leader sequence** is chords joined by `>`, e.g. `ctrl+a>g`. The next chord must follow within 1.5 s, and
Escape abandons the prefix. Leader sequences and custom command chords work while a terminal pane has the
keyboard, not from the sidebar.

`--repeat`, after the chord in either verb, is tmux's `bind -r`. After a leader sequence fires, its prefix stays
live until 0.5 s after the last key is released, so the last chord of any `--repeat` sequence with that prefix
fires again alone: with `map ctrl+a>ctrl+n --repeat next_session` press `ctrl+a ctrl+n ctrl+n`, or hold the last
key. Any other key ends the window and is matched afresh; Escape ends it and still reaches the program. Moving the keyboard
out of the terminal (another app or agterm window, the sidebar, a palette, the search field) ends it too. A last chord without a modifier
(`ctrl+a>n`) takes that letter when it is typed within the window. Only a leader sequence can repeat: with
single chords `--repeat` is accepted and does nothing. In a `command` line it can stand in any order among the
error options.

Conflicts do not depend on the order of the lines. A single chord of a built-in action wins over a command or a
sequence that starts with it. Two `map` lines on one chord are both dropped, and so are two commands or sequences
where one is the start of the other. Each drop is a diagnostic; the other alternatives of the line stay.

A command without `--error-hud` reports only a start failure, through the `Command failed` bar. A command that
exits non-zero shows nothing. To add a ten-second failure panel, put `--error-hud` after the optional chord,
before the shell body:

```text
command "Build" ctrl+a>b --error-hud .\build.ps1
command "Deploy" --error-position top-right --error-pane left --error-hud .\deploy.ps1
```

The panel shows over the session when the command exits non-zero or does not start. It has the command name with
the exit status (`Build: exit 1`) or the start error, and the last usable line of stderr if there is one. Only
commands with `--error-hud` capture stderr. A command that exits 0 shows nothing. The panel is `center` over the
whole session by default. `--error-position POS` takes the same nine positions as `session hud --position`,
including the `top` and `bottom` aliases. `--error-pane left|right` puts the panel over that pane. If that pane is
not shown, the panel covers the whole session at the same position. Any overlay or HUD already open on the session keeps
its slot, and no panel opens over it. A command that does not start also shows the `Command failed` bar.

The options may come in any order. `--error-position` and `--error-pane` need `--error-hud`. A missing or invalid
value, a repeated option, an unknown option that starts with `--error-`, or an empty shell body gives a
diagnostic and skips the command. The first token that is not `--repeat` and does not start with `--error-` ends the options and starts
the shell body, so `--error-hud .\script.ps1 --error-pane right` passes `--error-pane right` to the script. `--`
ends the options explicitly, for example before a shell body that starts with `--error-` or `--repeat`. A palette-only command
puts the options right after the quoted name. A chord is never looked for after the options.

A **chord** is modifier words joined by `+` then a base key: modifiers `ctrl`, `cmd`, `opt`, `shift`
(also `control`, `command`, `option`, `alt`). On Windows `cmd` and `ctrl` are both Ctrl, `opt`/`alt` is
Alt; there is no separate Windows-key modifier. The
base key is a single character, `f1` to `f20`, or `tab`/`space`/`return`/`delete`/`left`/`right`/`up`/`down`/`pause` (`pause` is a
Windows-only name, and a `map` line may bind it without Ctrl or Alt, as it may the function keys; a bound Pause no longer reaches the program in the pane; `ctrl+pause` and `cmd+pause` parse but never fire, because Windows sends Ctrl+Pause as the Break key); `esc` is
not bindable. A key typed
with Shift is written `shift+<base>` (`shift+/` = `?`, `shift+=` = `+`, `shift+5` = `%`) — the base key,
not the shifted glyph. `+`/`>` can't be a bare key token (they are the separators), though those keys are
bindable via `shift+=`/`shift+.`. A `map` line may not bind a bare, modifier-less arrow (`map left …`) —
a built-in chord is always on, so a bare arrow would swallow the key everywhere;
any modifier makes it bindable. A bound function key no longer reaches the program in the pane. Some chords
are reserved (Ctrl+Tab with any other modifiers, for the session switcher, plain Ctrl+1 / Ctrl+2, and
Ctrl+Shift+F1, for the Keyboard Shortcuts view) and cannot be bound.

Custom commands run through `pwsh.exe -NoLogo -NoProfile -NonInteractive -Command <line>`, or
`%COMSPEC% /d /c <line>` when pwsh is not on PATH. Tokens are expanded into that line raw — prefer the
`$env:AGT_*` environment form for untrusted content. A program in the pane can set the session title
(OSC) and working directory (OSC 7),
so `{AGT_SESSION_NAME}` and `{AGT_SESSION_PWD}` are as untrusted as `{AGT_SELECTION}`; use the
environment form for any of them:

- `{AGT_SESSION_NAME}` / `$env:AGT_SESSION_NAME` — the session's display name (its custom name, else the
  focused pane's terminal title, settable via OSC, else the folder name of its working directory).
- `{AGT_SESSION_PWD}` / `$env:AGT_SESSION_PWD` — the focused pane's working directory. The command itself starts in that directory only when it is a directory here, else in the user profile directory, so a deleted directory does not stop it; the variable keeps the reported path either way.
- `{AGT_SELECTION}` / `$env:AGT_SELECTION` — the current selection of the surface the chord fired in, an
  overlay's included.
- `{AGT_PANE}` / `$env:AGT_PANE` — the pane the command fired from: `left` (main), `right` (split), or
  `scratch` (the session's scratch terminal). Feed it back as `session type --pane $env:AGT_PANE` to type
  into the very pane the shortcut was pressed in. A chord fired inside an overlay names the pane UNDER it
  (the scratch when the scratch is up), so the reply lands where the user returns when the overlay closes.
- `{AGT_PANE_ID}` / `$env:AGT_PANE_ID` — the stable token of the surface in the pane `AGT_PANE` names
  (empty when that pane has no surface). Feed it back as `session type --pane-id $env:AGT_PANE_ID` or
  `session text --pane-id $env:AGT_PANE_ID`; the token keeps pointing at the same shell after a promote
  or re-split. Unlike the session tokens it is allowed in a sessionless launcher.
- Plus `AGT_SESSION_ID`, `AGT_WORKSPACE_ID`, `AGT_WORKSPACE_NAME`, `AGT_WINDOW_ID`, `AGT_WINDOW_NAME`
  and `AGT_SOCKET`, as tokens and environment variables.

Built-in action names for `map` include: `new_window`, `new_workspace`, `new_session`, `new_root_session` (no default chord),
`open_directory`, `rename_session`, `duplicate_session`, `new_companion` (no default chord), `duplicate_companion` (no default chord), `close_session`, `reopen_recent`, `undo_close`, `clear_status`, `increase_font_size`,
`decrease_font_size`, `reset_font_size`, `toggle_split`, `toggle_horizontal_split`, `toggle_scratch`, `toggle_sidebar`, `quick_terminal`,
`session_palette`, `command_palette`, `custom_command_palette`, `dashboard`, `edit_flagged_sessions`, `edit_focused_workspaces` (no default chord), `convert_layout` and `revert_layout` (default chords `pause` and `shift+pause`), `quit` (no default chord), and the navigation actions (`previous_session`, `next_session`,
`first_session`, `last_session`, `previous_attention_session`, `next_attention_session`,
`previous_workspace`, `next_workspace`, `toggle_workspace_collapse`, `previous_window`, `next_window` (these five have no default chord),
`focus_left_pane`, `focus_right_pane`, `select_theme`). Editing the keymap from a terminal: open
`keymap.conf` in an editor, run `agtermctl keymap check FILE` on it, then `agtermctl keymap reload`.

`new_root_session` opens a shell among the top-level sessions, in the directory `newSessionDirectory` picks and at the place `newSessionPlacement` picks, the way `new_session` opens one in the current workspace. It runs from a chord the user binds or from the command palette, as New Top-Level Session. Over the wire, `session new --workspace root` creates a session there.

`quit` closes every window and ends every running program, and the next launch opens all the windows again. It asks in a dialog first, unless the setting `confirmQuit` is off (on when absent). Closing windows one by one does not do that, because each closed window stays closed. `quit` runs from a chord the user binds (`map ctrl+shift+q quit`) or from the command palette. It has no wire command or CLI flag, and `keymap run` does not run it.

`convert_layout` replaces the last typed word of the focused pane with the same keys typed in the other keyboard layout (`ghbdtn` becomes `привет`), and each further press converts the next word to the left. In a word typed in both layouts of the pair the first press converts only the keys at its end typed in the layout of the last key, and leaves signs at the start of that part that stay signs after the conversion: `регионов/jhufybpfwbq` becomes `регионов/организаций`. The next press then converts the rest of that word. When nothing but such signs is left in that part (`регионов/`), the first press converts the whole word. `revert_layout` takes the last step back. They run only from their chords: `keymap run` runs custom commands only, `keymap list` lists both, and the command palette does not. A bound Pause no longer reaches the program in the pane. A user binding of `pause` or `shift+pause` in `keymap.conf` wins, and the action then has no key. Any typed key ends the series, so `revert_layout` after further typing does nothing.

They convert only text typed in the pane, in a program that receives plain characters, such as the Claude Code prompt. Pasted text, and text typed before a paste or a cursor move, is not converted. They also work on the alternate screen, so Claude Code with `"tui": "fullscreen"` is covered. They do nothing on a shell line (PowerShell, cmd), or when the text left of the cursor does not match what was typed, as in vim's normal mode. The layouts they convert between come from the `layoutConversionPair` setting (see [settings.json](#settingsjson)).

## config

`global-hotkey ctrl+opt+space` in `keymap.conf` registers an optional system-wide quick-panel toggle. It takes one modified chord, with no alternatives, leader sequence or trailing arguments. The last valid line wins. It is separate from local shortcut conflict checks and takes precedence while agterm is foreground too. Reload with `agtermctl keymap reload`. Windows uses `RegisterHotKey`; registration conflicts appear in app diagnostics, not the parser error count. US and Russian ANSI positions use the existing virtual-key mapping. On remapped Latin layouts such as Dvorak, the global chord follows the virtual key rather than the physical position; local shortcuts are unchanged.

`agtermctl config reload` - re-read settings.json and apply its theme, font and notification settings to
every window; it also clears per-session font zoom. Wire: `config.reload`. agterm-win reads no ghostty
config, so `result.count` is always 0. App-global (no `--window`).

### settings.json

`settings.json` in the state directory (`~\.agterm-win` by default) holds the app settings. Use Settings for available controls, or edit the file and run `agtermctl config reload`.
Fields this reference names: `fontFamily`, `fontSize`, `theme`,
`darkTheme`, `followSystemAppearance`, `backgroundOpacity`, `backgroundBlur`, `ignoreReduceTransparency`, `notificationsEnabled`,
`notificationBadgeEnabled`, `notificationSoundName`, `blockedStatusSoundName`, `dockBounce`, the
`active`/`blocked`/`completed` `StatusColorHex` and `StatusShape` fields, `configDirectory`,
`restoreRunningCommand`, `resumeAgentSessions`, `newSessionDirectory`, `closeGraceUndoEnabled`, `statusReset`, `htmlOverlayZoom`, `linkOpenMode`, `terminalInputSource` and `layoutConversionPair`. An omitted field keeps its
default.

`htmlOverlayZoom` is the page zoom of every HTML overlay (0.5 to 3; absent, `null` or out-of-range values read as 1 or the nearest bound). The font chords and `font` over a page step it and save it, and `config reload` applies an edited value to the open pages.

`backgroundOpacity` below 1 makes the window transparent, and `backgroundBlur` above 0 blurs what is behind it. With Windows Settings > Personalization > Colors > Transparency effects off the window is opaque; `"ignoreReduceTransparency": true` keeps the opacity then, without the blur. The panels stay opaque in both cases. The saved values do not change.

`linkOpenMode` is where a Ctrl+clicked web link opens: `browser` (absent or unknown values read as this), `overlay`, `overlay95`, `overlay75` or `overlay50`. `agtermctl browser links` and Settings > "Open links in" set it.

`layoutConversionPair` in `settings.json` sets the two layouts `convert_layout` and `revert_layout` convert between. It is an array of two Windows keyboard layout identifiers (KLID, eight hex digits), for example `["00000409", "00000419"]` for US English and Russian. Absent means automatic: with exactly two installed layouts, those two; with three or more, the first installed layout that explains every character of the word and the installed layout after it in the Windows order; after the last one comes the first. When no installed layout explains every character of the word, the word is not converted. A value that is not two different eight-hex-digit strings, or that does not name two installed layouts, is ignored and the automatic choice is used. A configured pair is used for every word: a word with a character that neither of its layouts types is not converted, and the automatic choice is not tried. Settings > Key Mapping > "Retype in other layout" offers Automatic or Pair with two lists of the installed layouts; Automatic removes the key. A change in Settings applies to open panes at once, without a restart; after a hand edit of the file run `agtermctl config reload`. The setting is Windows-only. It has no wire command and no CLI flag of its own.

`terminalInputSource` in `settings.json` locks one keyboard layout while a terminal has the keyboard. It is a KLID (eight hex digits), for example `"00000409"` for US English; absent means off. A layout switch made in a terminal goes back, and the earlier layout returns when the keyboard goes to another app, a web page in an overlay or a text field. A layout that is not installed locks nothing. While the lock is on, `convert_layout` and `revert_layout` change the text but not the layout. Settings > Key Mapping > "Lock in terminals" lists the installed layouts. After a hand edit of the file run `agtermctl config reload`. It has no wire command and no CLI flag.

`statusReset` (`firstKey` | `enter` | `never`, default `firstKey`; absent or unknown reads as `firstKey`) decides when a key typed in the pane that owns a `blocked` or `completed` status clears it: on the first key, on Enter only (a `blocked` status also clears on an interrupt), or never. `session type` follows it too. An `active` status clears only on an interrupt in every mode. Settings > Agent Status has the same choice, and `config reload` applies it.

Windows-only `overlayOpacity` controls the background of Keyboard Shortcuts, palettes, the session switcher and session questions. Absent or `null` keeps the current theme look. An explicit number from `0` (transparent) to `1` (opaque) applies that opacity to an opaque light/dark theme base color; text, controls and scrims are unchanged. Finite out-of-range numbers are clamped when applied, without changing the saved value. A wrong JSON type, an overflowing number or malformed JSON triggers the existing whole-file recovery to default settings. Windows Settings > Personalization > Colors > Transparency effects off forces opaque panel backgrounds regardless of this setting; switching it on restores the configured opacity or the current theme look. Windows switch changes apply while the app runs. After editing `settings.json`, run `agtermctl config reload` to update all windows, including panels already open. For example, `"overlayOpacity": 1` makes panels opaque even when Windows transparency effects are on.

Windows-only `closeOnShellExit` decides whether a shell pane (the main or split pane of a session created without `--command`) closes when its shell exits. `graceful`, the default (also when absent or unknown), closes it on exit code 0 and keeps it open on any other code; `always` closes it on any code; `never` keeps it open on any code. A held pane shows `[process exited with code N; press any key to close]`, and the next key the user presses in it closes it. `session type` writes to the dead shell and does not close it: close a held session with `agtermctl session close --target <id>`. A `--command` session still closes or holds by `--wait`.

## theme

The app's out-of-the-box default theme is the bundled **agterm** theme (a fresh install opens on it).
A separate **default terminal** entry means "no theme" — the built-in base colors (`theme` absent). The
catalog is the 603 names of upstream agterm: the Ghostty theme pack plus `agterm`, embedded in the app.

`agtermctl theme list` — list the bundled theme names; returns `result.themes` (the names),
`result.theme` (the current plain theme, absent = the built-in base colors / "default terminal"), and
`result.sync` with `result.light`/`result.dark` (the per-appearance themes). Wire: `theme.list`. While
syncing,
`result.theme` is absent — the state rides the three sync fields. Human output prints one name per
line with a leading "default terminal" row, the active one(s) marked `* `; when syncing, a header notes
the light/dark pair and both sides are marked.

`agtermctl theme set [name]` — set and persist the terminal theme app-wide (settings.json `theme` and
`darkTheme`), per slot. Wire: `theme.set`.
- `theme set <name>` sets the light/single theme; a dark theme, if set, is KEPT (syncing stays on).
  Omit the name for the built-in base colors ("default terminal") — with a dark theme set, that
  clears BOTH (an unnamed side can't be part of a pair).
- `theme set --dark <name>` sets the dark theme — the terminal then tracks the Windows light/dark app
  mode (settings.json `followSystemAppearance`), applying the matching side automatically as it
  switches (the light side seeds from
  the current theme, else `Builtin Light`). `--light <name>` is an alias for the positional name.
- `theme set --dark none` clears the dark theme — tracking stops, the light theme stays as the single
  theme.
The response always echoes the full state (`result.theme`/`sync`/`light`/`dark`). An unknown name
returns `unknown theme: <name>`; a positional name combined with `--light` returns
`theme.set takes either a name or --light, not both`. Human
output prints `ok`. App-global (no `--window`). The GUI's live-preview picker (`select_theme`,
"Select Theme…" in the command palette)
previews live; committing it replaces the CURRENT appearance's side when syncing (the pair is
kept); over the pipe `theme set` is the commit, with no preview.

## hooks

A hook runs a shell line when a control event fires. The lines live in `hooks.conf`, next to `keymap.conf`
(`~\.agterm-win\hooks.conf` by default). Hooks are app-wide: both commands refuse `--target` and `--window`.

```
on <kind> <shell...>
```

`<kind>` is any event kind (`status`, `notify`, `session.created`, `session.closed`, `session.selected`,
`tree.changed`, `pane.split`, `pane.scratch`, `pane.focused`, `remote.opened`, `remote.closed`,
`app.launched`). Blank lines and lines starting with `#` are ignored. A line with an unknown kind, a missing
command or the same kind and command as an earlier line is skipped with a diagnostic.

- Every line runs one child at a time, through `cmd.exe /d /s /c`, with no console window, in the app's
  working directory. An event that arrives while the child runs waits in order; the queue holds 256 and
  drops the oldest. Nothing is retried, and the child's output is discarded.
- The child gets the event on standard input as one JSON object, the shape `agtermctl events --json`
  prints. It gets these variables: `AGT_EVENT_KIND`, `AGT_EVENT_STATUS`, `AGT_EVENT_HOST` (always empty),
  `AGT_SESSION_ID`, `AGT_WORKSPACE_ID`, `AGT_WINDOW_ID` and `AGT_SOCKET` (the control pipe name; pass it as
  `--socket`). In a plain command line cmd keeps `%VAR%` as text when the variable is empty, so put such a
  test in a `.cmd` file.
- A hook that emits an event of its own kind runs again. The queue bounds concurrency; it does not detect loops.
- The palette's Edit Hooks opens the file (a commented starter is written first) and reloads it on close. Reload
  Hooks and Settings > Key Mapping > hooks.conf > Reload apply it too. A hook that cannot start or exits non-zero shows a banner.

- `agtermctl hooks reload` — re-read and apply `hooks.conf`. Wire: `hooks.reload`. Prints the diagnostic count (`ok` with none, else `N diagnostic(s)`). A running child of a line that stays keeps running.
- `agtermctl hooks list [--json]` — one row per hook in file order: `line N: on <kind> <command>`, then
  `running pid P for Ns`, `pending N`, `dropped N` and `last failure: …` when they apply, and `(retired, removed
  from the file)` for a removed line whose child still runs. The parse diagnostics follow. Wire: `hooks.list`.
  With `--json`, `result.hooks` carries `path`, `hooks` (`line`, `kind`, `command`, and optional `runningPid`,
  `elapsedSeconds`, `pending`, `dropped`, `lastFailure`, `retired`) and `diagnostics` (`line`, `message`).

## browser

- `agtermctl browser clear` — remove every cookie and all site data held by the saved store of
  `--persistent` URL overlays. Wire: `browser.clear`. The reply comes after the removal finished. With
  nothing ever saved it answers ok. Clearing local data does not sign you out on the server. App-global;
  refuses a target or `--window` (`browser.clear takes no target or --window`). Errors
  `browser.clear: N persistent page(s) still open` while such a page is open, including one in a
  just-closed session that can still be restored, `browser.clear: browser storage is being cleared`
  while another clear runs, and `browser.clear: persistent browser storage is not available`.
- `agtermctl browser links [MODE]` — read or set where a Ctrl+clicked web link from a terminal opens.
  Wire: `browser.links` with optional `args: ["MODE"]`; the reply text is the mode in effect. `browser` opens
  the system browser. `overlay`, `overlay95`, `overlay75` and `overlay50` open an http or https link as a
  browsing, `--persistent` URL overlay over the clicked pane's session, at full size or that percent. The
  browser opens it instead when the session shows a HUD, a pane is zoomed, or the overlay slot is taken or
  hidden. Ctrl+Shift+click always opens the browser. A link in a HUD and other schemes open as before. In
  `browser` mode a Ctrl+clicked markdown path opens at 95%; in an overlay mode at that mode's size. The mode
  is saved as the setting `linkOpenMode` and read back as the tree's `linkOpenMode`. App-global; refuses a
  target or `--window` (`browser.links takes no target or --window`). An unknown mode errors with
  `invalid link mode: MODE`; the CLI checks it first (`mode must be browser, overlay, overlay95, overlay75 or overlay50`).

## recent

The recently closed list is the one File > Open Recent shows. It keeps the last 20 closed sessions and
workspaces and drops the oldest silently.

- `agtermctl recent list` — one row per entry, newest first: the full `id`, kind, title, subtitle in
  parentheses and a `+N companion(s)` count for a session entry that restores more than one session.
  Wire: `recent.list`. With `--json` the result carries `result.recent`, an array of `id`, `kind`
  (`session` or `workspace`), `title`, optional `subtitle`, `closedAt` (Unix seconds), `workspaceID` and
  `sessionIDs`. An empty list prints `no recently closed items`.
- `agtermctl recent open [id] [--window W]` — reopen an entry by its id or a unique prefix, the newest
  when no id is given. Wire: `recent.open`. The entry comes back with its split, flag, context and
  restore pins. It goes to `--window`, or the frontmost window, unless another window already holds its
  session or its workspace. The window is not raised. `result.recentOpen` carries `item`, `window` (where
  it went) and `complete`. An entry whose restore was incomplete stays in the list. A closed parent comes
  back with the companions that closed with it. A companion that closed alone comes back under its parent;
  when the parent is not open, the parent's own entry is reopened first. When the parent is neither open nor
  in the list, the error is `parent session is not open or in Recent Closed`.
- `agtermctl recent clear` — empty the list. Wire: `recent.clear`.

## clipboard

`agtermctl clipboard set [text]` — copy text to the Windows clipboard of the machine the CLI runs on.
It does not talk to the app, so it has no wire command and refuses `--socket`, `--target` and `--json`.
Without `text` it reads standard input; with a terminal on standard input and no text it exits 64 with
`give the text as an argument or pipe it on standard input`. Put `--` before text that starts with a
dash. The text must be valid UTF-8: otherwise the error is
`text is not valid UTF-8; the Windows clipboard holds Unicode text`. A clipboard failure reports
`could not set the Windows clipboard: error N`. These and the empty or too-large refusals exit 1.

## agent-hook

`agtermctl agent-hook resume <agent> <start|end>` — Windows-only. The command that an agent's session
start and session end hooks run. `<agent>` is `claude`, `copilot` or `codex`. The hook JSON comes on
standard input. The pane comes from `$AGTERM_SESSION_ID`, `$AGTERM_PANE` and `$AGTERM_PANE_ID`, and the
pipe from `$AGTERM_SOCKET`. It has no wire command of its own: it sends `session.restore` and `tree`.

- `start` reads the agent session id from the JSON and pins the agent's resume command on the pane:
  `claude --resume <id>`, `copilot --resume=<id>` or `codex --no-daemon resume <id>`. A missing id, an id
  that is not a UUID, or a Copilot subagent payload (`agentId` or `parentAgentId`) pins nothing. Codex
  fires its start hook on the first message, so a Codex pane with no message gets no pin.
- A Codex hook run by Codex's shared background app-server (`$CODEX_DAEMON_SHUTDOWN_SOCKET` is set) does
  nothing: that process carries the `AGTERM_*` of another pane.
- `end` clears the pin, but only when the pane's pin is the resume command of the session that ends. A pin
  set by someone else, or by a newer agent session after `/clear`, stays. Claude clears on `reason`
  `prompt_input_exit` or `logout`, Copilot on `user_exit` or `complete`, Codex on any reason. A Claude
  pane closed by an app quit ends with `other` and keeps the pin, so the session comes back. Codex end
  also clears the older pin `codex resume <id>`.

```bash
agtermctl agent-hook resume claude start < payload.json   # what a Claude Code SessionStart hook runs
agtermctl agent-hook resume copilot end < payload.json    # what a Copilot CLI sessionEnd hook runs
```

It always exits 0, so a hook never blocks the agent. Outside agterm (no `$AGTERM_SESSION_ID`) it does
nothing. A refused request or an unreachable pipe prints `error: <message>` to standard error. The pin is
typed at launch only while `restoreRunningCommand` is `true`.

The setting `resumeAgentSessions` (Settings > General, "Resume agent sessions after restart") installs
these hooks for Claude Code, Copilot CLI and Codex, and turning it off removes them. The hooks run the
script `~\.config\agterm\agent-resume\agterm-agent-resume.cmd`, which logs what `agtermctl` prints to
standard error into `agent-resume.log` in the same folder. For Codex it also writes
`daemon_auto_start = false # agterm-win` under `[features]` in `~\.codex\config.toml`, so a plain `codex`
runs in its own pane; turning the setting off removes that line, and a value the user set stays.

## restore

When agterm-win quits while settings.json `restoreRunningCommand` is `true`, it saves the program that runs
in each pane, and the next launch types that command into the pane's new shell. A pane at its prompt restores
as a plain shell. A command is replayed once; the next quit captures again. A command that the shell would
change by its quoting rules is not typed.

`restore-denylist.conf` in the config directory (`~\.agterm-win`, or `configDirectory` from settings.json)
lists the programs that are not run again: one name per line, matched on the program's file name without
`.exe` and without regard to case; blank lines and lines that start with `#` are ignored. A pane whose captured
program is listed comes back as a plain shell. `session restart` without `--command` and `session duplicate
--companion` refuse such a program. A pin (`session restore`) and a `session new --command` session's own
command do not read the list. It is read at launch, so an edit acts from the next launch on. When the file is
missing, the app writes one that lists `tmux`, `screen` and `zellij`. A tool that runs in `node.exe` is matched
by `node`, not by its own name.

`agtermctl restore capture` — do that capture now and persist, so an exit that never reaches a clean quit
(a killed process, a crash, a hard reset) still restores. Wire: `restore.capture`. App-global (no `--window`),
covers every open window. Prints `captured N panes` (`captured 1 pane`); the count is in `result.count`. A
pane at its prompt is not counted and its slot is emptied. Typed in a pane, the command captures itself for
that pane, so run it from a script, a keymap command or another terminal when that matters. While the setting
is off it fails with `restore.capture requires rerun mode; configured restore mode is none`. When a window
cannot be saved, it fails with `captured N panes but at least one window's save failed; failed windows keep
their argv in memory until they save successfully`.

`agtermctl restore clear` — clear every session's saved CAPTURED foreground command and persist.
Wire: `restore.clear`. A later quit or `restore capture` fills them again. It does NOT clear
a `session.new --command` session's own command (`initialCommand`, the durable creation identity), which
still re-runs on restore when settings.json `restoreRunningCommand` is `true`. App-global (no
`--window`), prints `ok`.

For a PER-SESSION, per-pane override that pins (or suppresses) what a pane restores, use
`session restore` (in the session section above): it is what a `SessionStart` hook rewrites to reattach
a non-idempotent command. `restore clear`
here is app-global and touches only the captured commands, not those overrides.

## Errors you may see

Many of these are the start of the message; the full error adds the rejected value or the accepted values.

`no such <noun>: <target>` / `ambiguous <noun> prefix …` (target resolution), `no such session`, `invalid split mode` /
`invalid scratch mode`, `session has no split` (focus), `no selection` (copy), `overlay already open` /
`no overlay` / `overlay still running` / `no overlay result` (overlay), `no such page` / `invalid page id` (an html page outcome), `invalid flag mode` (session flag), `invalid workspace flag mode: <value>` (workspace flag over the raw socket; the CLI rejects it locally with `mode must be on, off, or toggle`),
`invalid fit` / `invalid position` / `invalid opacity` / `invalid color` / `text too long` /
`unsupported image (PNG or JPEG only)` / `no such image file` / `image path must not contain control characters` / `invalid background mode` (session background),
`invalid sidebar mode` (sidebar), `invalid focus mode` (workspace focus),
`pick pending` / `ask pending` (quick show, surface zoom, dashboard, search while a picker or window
question is up), `quick terminal not open` / `quick terminal not realized` (quick type) /
`failed to read surface buffer` (quick text / session text),
`invalid restore mode` / `session.restore set requires a command` / `command must not contain control characters` /
`command too long (max 1024 bytes)` / `the scratch terminal is never restored` / `unknown pane id` /
`failed to save the restore override, the previous value is still in effect` (session
restore; a `session restore --pane right` on a session with no split also returns `session has no split`),
`window not open — window.select it first`
(resize/move/`--window`), `unknown theme: <name>` (theme set),
`invalid color (expected #rrggbb)` (session status --color),
`invalid shape: <value> (circle|square|triangle|diamond|capsule|star)` (session status --shape over the
raw pipe; the `agtermctl` CLI rejects the same value locally with
`shape must be one of: circle, square, triangle, diamond, capsule, star`),
`--pane must be left, right, or scratch` (the `--pane` value check — the `agtermctl` CLI rejects a bad pane
with this for session status/type/text, and over the raw pipe `session.status` returns this same string;
`session.type`/`session.text` over the raw pipe instead return `invalid pane: <value>`). Unknown commands
fail to decode and return a structured error, never a crash.
