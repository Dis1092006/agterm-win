# P1: pane overlays

Upstream v0.36.0 can scope an overlay to one split pane and leave the sibling pane live (`docs/upstream/delta-7df70fe-to-v0.36.0.md`, upstream #343, `4b161c90`). Upstream v0.40.0 draws a pane overlay above the session-wide overlay it opened over (`docs/upstream/delta-ed831ab-to-v0.40.0.md`, #831, `c871d8ca`). The port takes both in three PRs: the core first, then the live app, then pages on a pane. The live app part is split in two PRs: P1b-1 is the part the headless host can test, P1b-2 draws the overlay. The pages part is split the same way.

## P1a: core, wire, CLI and headless host (done, #133)

- The session has a left and a right pane overlay slot, each with its command, `cwd`, `wait`, background color, surface and exit code, and a `holdsSessionCover` flag. The slots are never saved.
- `session.overlay.open` with `pane` opens a program on that pane. Errors, upstream's strings: `session.overlay: --pane must be left or right`, `session.overlay.open: --pane is mutually exclusive with --size-percent`, `session.overlay.open: --pane is mutually exclusive with --width/--height`, `pane overlay already open`, `pane not visible`, `overlay hidden`. `--follow` selects the session.
- A pane is visible when the session lays it out: a shown split lays out both panes, a hidden split or a session without a split only the focused pane.
- `session.overlay.close` and `session.overlay.result` with `pane` act on that slot. `result` answers `overlay still running`, `no overlay result` or `exitCode`. `session.overlay.resize` with `pane` answers `session.overlay.resize: --pane is not supported (pane overlays are always full)`.
- The pane arms of `copy`, `text`, `hide`, `show` and `toggle` read and hide the pane slot. `hiddenOverlays` lists `left` and `right`.
- `tree` reports `paneOverlays`, `["left"]`, `["right"]` or both, omitted when neither is open.
- `session.swap` exchanges the two pane overlays. Closing a pane tears down its overlay; closing the primary pane moves the split pane's overlay to the left slot. Closing the session tears down both.
- #831: a pane overlay opened over a session-wide program or page keeps it out of sight while the pane overlay is shown on a laid-out pane. `hiddenOverlays` lists `session` meanwhile.
- CLI `--pane left|right` on `session overlay open`, `close` and `result`. `open --pane` with `--size-percent` or `--width`/`--height` and `result --pane` with `--page` are usage errors. `open --pane --block` polls the same pane.
- A pane takes a program only: `--pane` with a page answers `session.overlay.open: --pane takes a program only, not a page`.
- The live app refused `open --pane` with `session.overlay.open: --pane is not supported by agterm-win yet` until P1b-2.

## P1b-1: zoom, focus, keys and drops (done, #134)

- `surface zoom` takes `overlay-left` and `overlay-right`; `tree` lists them in `surfaces[]` while the pane overlay is shown. `surface cursor` reads them.
- The topmost surface and the focus target of a session go to the focused pane's overlay.
- Alt+F over the focused pane's own overlay does nothing. Alt+W closes that overlay before the session.
- An overlay whose terminal was never created is dropped when its pane leaves the screen, unless a zoom holds it: on hiding the split, on undoing a session or workspace close, and, in the headless host, when the zoom target changes or the focus moves to the other pane of a hidden split. `AppStore.ZoomClaim` tells the store which overlay a zoom holds.

## P1b-2: pane overlays in the live app (done, #136)

- The live host creates and tears down a pane overlay's terminal, and records its exit code when the program ends. `--wait` holds the overlay on the exit line until a key.
- The window draws the pane overlay over its pane only. The sibling pane stays live and takes the keys when it is focused. A click on the overlay focuses its pane.
- The theme and the pane background color work as upstream. A pane overlay on an unfocused pane is muted, as upstream.
- A pane overlay on a pane that stops being laid out keeps running and is drawn again when the pane is shown.
- A terminal that is still starting when a promote moves its overlay lands in the new slot.
- A chord fired in a pane overlay names the pane it covers in `AGT_PANE`.
- The live app stops refusing `open --pane`.

## P1c: pages on a pane

The part is split in two PRs, as P1b was: P1c-1 is the part the headless host can test, P1c-2 draws the page.

### P1c-1: core, wire and headless host (done, #137)

- The pane slot holds a page as well as a program. `--html`, `--url`, `--image` and `--markdown` with `--pane` put the page in that slot, as upstream. Errors in the pane's words: `pane overlay already open`, `pane not visible`. An image on a pane is not sized to the picture.
- The page arms of `submit`, `reload` and `navigate` take `pane`. `result --pane` over a page answers `no overlay result: the slot holds an html page`. `htmlOverlays` reports the pane of each page.
- Hiding a session-wide page hides every slot of the session; hiding a pane page hides that pane only, as upstream.
- A page on a pane is released when its pane, its session or its workspace closes, before the pane overlays are torn down.
- A pane holding a page cannot be zoomed.
- The live app keeps refusing a page on a pane with `session.overlay.open: --pane takes a program only, not a page`, and starts no terminal for a page slot.

### P1c-2: pages on a pane in the live app (done)

- The window draws the page over its pane only, in a web view of its own. The terminal page reports the rectangle of each pane it lays out, and the page's frame follows it. A click on the page focuses its pane. A button on the page that closes, submits or reloads without a target acts on its own pane slot.
- The page hides while a program over the session, a full session page, the scratch terminal or the dashboard is up. While a pane is zoomed, only the page on the zoomed pane shows.
- The live app stops refusing a page on a pane.
