# Relative terminal links: design

## Intent

Terminal output often names a file relative to the shell's current directory, for example `inbox\ga4-site-search-off-and-debugview.md` in a Claude Code answer. Ctrl+click opens `C:\...\inbox\ga4-site-search-off-and-debugview.md` but does nothing on the relative spelling. The relative spelling should open the same file the same way.

Upstream does this since #874 (`9b8926a5`, v0.41.0): `LinkPolicy.locations` joins a relative link to the clicking pane's directory with `relativePath`, checks the candidates on disk off the main actor, and routes the first one that exists.

## Goals

- Ctrl+click on a relative path in a pane resolves it against that pane's current directory and routes the result as an absolute path is routed today: image and markdown to the session overlay, anything else to Explorer with `/select,`.
- Ctrl+Shift+click behaves the same for a relative path as for an absolute one.

## Non-goals

- The rest of upstream #874: the read-only text page, `path:line` locations, `session.overlay.open --text`, and the Cmd+Option reveal chord. Each can be taken later on its own.
- Bare file names without a separator (`README.md`). Upstream does not link them either.
- `~\` and `~/` paths.
- Links in HUD panels and HTML overlays. Only terminal panes.

## Constraints

- Upstream's rule for a relative spelling (`isRelativeSpelling`): the text has a separator, the first segment is not empty, has no `:`, and does not start with `~`. On Windows the separator is `\` or `/`. So `inbox\x.md`, `.\x.md`, `..\x.md` and `src/foo.cs` are relative; `C:\x`, `http://localhost:3000`, `~/x` and `\x` are not.
- The directory is the one upstream `linkClickCwd` takes, read at click time: the pane's own last OSC 7 or OSC 9;9 report, else the directory the pane started in, then the main pane's `CurrentCwd ?? InitialCwd` or the split pane's `CwdFor(Right)`. The scratch resolves the same way, as upstream `82910bb8` (#981) does; at `9b8926a5` it had no directory. A pane no session owns, an overlay or the quick terminal, resolves no relative link, as upstream with a nil `cwd`. So a session started with `--command`, whose program reports no directory, still resolves against its start directory. After a `cd`, an older line resolves against the new directory; upstream does the same.
- A joined path passes the same `LinkPolicy` validation as an absolute path before any existence check: no UNC, device, stream or reserved names.
- A relative link with no candidate on disk does nothing and shows no notice, as upstream, where the link then keeps its route as typed and a relative spelling has none. Text such as `and/or` is detected as a link, so a notice there would be noise.

## Approaches

1. **Detect in `bridge.js`, resolve in `TerminalLinkOpener`.** The page marks relative tokens as links and posts them as today; the host joins them with the pane's directory and runs the existing open path. The page does not know the directory, and the host already owns validation and the existence check. Chosen.
2. Send the directory to the page and join in JavaScript. Duplicates the validation and still needs the host for the existence check. Rejected.
3. Ghostty-style link regex for the whole line. A rewrite of the working absolute-path detection for no gain. Rejected.

## Design

- `bridge.js`: `terminalLinkMatches` also finds relative tokens. A token starts at the start of the line, after whitespace, or after a quote or an opening bracket, and must match the relative rule above. It ends by the same rules as an unquoted drive path, including the leaf-space cut and the trailing-punctuation trim; a quoted token ends at its closing quote. A token that overlaps a URL or a drive path is skipped. A quoted text is one link only when its first segment has no space and no other link starts inside it, so `` `cat inbox\x.md` `` links `inbox\x.md`; its quotes must stand apart from words, so the apostrophes in `don't` and `it's` do not pair up. An unquoted relative path ends at the first space, so `src/a.cs docs/b.cs` is two links; a relative path with spaces needs quotes, and even then not in its first segment. A quoted list such as `"src/a.cs, docs/b.cs"` is not one link.
- `TerminalLinkOpener.OpenAsync` takes the pane's directory. A target with the relative spelling is joined to it, and the joined path goes through the existing reveal, image and markdown route with the trailing-punctuation fallback. Not found, or no directory: no notice.
- `MainWindow.OpenTerminalLinkAsync` asks `LiveControlHost.LinkCwdAsync` for the directory: the session that owns the pane gives it through `Session.LinkCwd`, and `XtermPage.ReportedCwd` supplies the scratch pane's own report.
- `docs/PLATFORM-NOTES.md`: the terminal link section stops saying relative paths do nothing, and "Upstream behavior adopted beyond the pin" records the relative link part of `9b8926a5`.
- Version bump in `Directory.Build.props`. The skill is not touched: no wire command, flag or variable changes.

## Left to the builder

- The exact regex for the relative token start.
