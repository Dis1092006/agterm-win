# P1: pane overlays

Upstream v0.36.0 can scope an overlay to one split pane and leave the sibling pane live (`docs/upstream/delta-7df70fe-to-v0.36.0.md`, upstream #343, `4b161c90`). Upstream v0.40.0 draws a pane overlay above the session-wide overlay it opened over (`docs/upstream/delta-ed831ab-to-v0.40.0.md`, #831, `c871d8ca`). The port takes both in three PRs: the core first, then the live app, then pages on a pane.

## P1a: core, wire, CLI and headless host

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
- The live app refuses `open --pane` with `session.overlay.open: --pane is not supported by agterm-win yet` until P1b.

## P1b: pane overlays in the live app

- The live host creates, sizes and tears down a pane overlay's terminal, and records its exit code when the program ends.
- The window draws the pane overlay over its pane only. The sibling pane stays live and takes the keys when it is focused.
- Focus, Alt+W (the focused pane's overlay before the session), the theme and the pane background color work as upstream.
- A pane overlay on a pane that stops being laid out keeps running and is drawn again when the pane is shown.
- The live app stops refusing `open --pane`.

## P1c: pages on a pane

- `--html`, `--url`, `--image` and `--markdown` with `--pane` show the page on that pane, as upstream.
- The page arms of `submit`, `reload` and `navigate` take `pane`. `htmlOverlays` reports the pane of each page.
- The `session.overlay.open: --pane takes a program only, not a page` refusal goes away.
