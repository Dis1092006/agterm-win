# Relative Terminal Links Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Ctrl+click on a relative path in a terminal pane opens the file it names in the pane's current directory, routed the same way as an absolute drive path.

**Architecture:** `bridge.js` detects relative tokens as links and posts them as today. The window reads the clicked pane's last reported directory from `XtermPage` and passes it to `TerminalLinkOpener`, which joins it with the relative text through `LinkPolicy.RelativePath` and runs the existing reveal, image and markdown route. A relative link that resolves to nothing does nothing.

**Tech Stack:** .NET 10, xUnit, WebView2 + xterm.js (`bridge.js`).

**Spec:** `docs/plans/completed/2026-12-20-relative-terminal-links-design.md`

## Global Constraints

- Relative spelling, after upstream `LinkPolicy.isRelativeSpelling` (`9b8926a5`): the text has a `\` or `/`, the segment before the first separator is not empty, has no `:`, and does not start with `~`.
- The directory must be a fully qualified drive path (`C:\...`); any other value, including a unix-shaped `/home/u` and null, resolves no relative link.
- Every joined candidate goes through `LinkPolicy.ActionFor` before any existence check; `LocalPath` there already folds `.` and `..` segments.
- A relative link with no existing candidate, or with no directory, returns no notice. The absolute `Path not found: C:\...` notice is unchanged.
- No wire command, CLI flag or `AGTERM_*` variable changes: the skill and the plugin version stay as they are.
- `<Version>` in `Directory.Build.props` goes from `0.1.153` to `0.1.154`.
- Test runs: one project at a time with `-m:1`, narrow `--filter`, low priority (the owner's machine stutters under full runs).

## Review Focus

1. A directory with spaces (`C:\My Repo`) and an unquoted relative token with a space (`inbox\my notes\x.md status`): the prefix fallback trims only the relative text, never into the directory. Test in Task 2.
2. `..\x.md` from `C:\repo\sub` reveals `C:\repo\x.md`. Test in Task 2.
3. A WSL or MSYS shell reporting `/home/u`: no probe, no launch, no notice. Test in Task 2.
4. Text inside a URL or a drive path (`https://example.com/a/b`, `C:\a\b`) is not detected a second time as a relative link. Test in Task 4.
5. A relative path followed by `:42`, `.` at the end of a sentence, or `)`: the link ends before it. Test in Task 4.

---

### Task 1: `LinkPolicy.RelativePath`

**Files:**
- Modify: `src/AgTerm.Core/Model/LinkPolicy.cs`
- Test: `tests/AgTerm.Core.Tests/Model/LinkPolicyTests.cs`

**Interfaces:**
- Produces: `public static bool LinkPolicy.IsRelativeSpelling(string raw)` and `public static string? LinkPolicy.RelativePath(string raw, string? cwd)`. `RelativePath` returns `cwd` without trailing separators + `\` + `raw`, unchanged otherwise (no normalization: `ActionFor` does it), or null.

- [ ] **Step 1: Write the failing tests**

```csharp
[Theory]
[InlineData(@"inbox\x.md", true)]
[InlineData("src/foo.cs", true)]
[InlineData(@".\x.md", true)]
[InlineData(@"..\x.md", true)]
[InlineData("README.md", false)]
[InlineData(@"\x.md", false)]
[InlineData("/x.md", false)]
[InlineData(@"C:\x.md", false)]
[InlineData("http://localhost:3000/x", false)]
[InlineData("localhost:3000/x", false)]
[InlineData("~/x.md", false)]
[InlineData(@"~\x.md", false)]
[InlineData("", false)]
public void Relative_spelling_follows_upstream(string raw, bool expected) =>
    Assert.Equal(expected, LinkPolicy.IsRelativeSpelling(raw));

[Theory]
[InlineData(@"inbox\x.md", @"C:\repo", @"C:\repo\inbox\x.md")]
[InlineData("src/foo.cs", @"C:\repo\", @"C:\repo\src/foo.cs")]
[InlineData(@"..\x.md", @"C:\", @"C:\..\x.md")]
public void Relative_paths_join_a_drive_cwd(string raw, string cwd, string expected) =>
    Assert.Equal(expected, LinkPolicy.RelativePath(raw, cwd));

[Theory]
[InlineData(@"inbox\x.md", null)]
[InlineData(@"inbox\x.md", "")]
[InlineData(@"inbox\x.md", "/home/u")]
[InlineData(@"inbox\x.md", @"\\server\share")]
[InlineData(@"inbox\x.md", "C:relative")]
[InlineData(@"inbox\x.md", "C:\\repo\u0007")]
[InlineData("README.md", @"C:\repo")]
public void Relative_paths_need_a_relative_spelling_and_a_drive_cwd(string raw, string? cwd) =>
    Assert.Null(LinkPolicy.RelativePath(raw, cwd));

[Fact]
public void A_joined_parent_segment_is_folded_by_ActionFor() =>
    Assert.Equal(new HudLinkAction.Reveal(@"C:\repo\x.md"),
        LinkPolicy.ActionFor(LinkPolicy.RelativePath(@"..\x.md", @"C:\repo\sub")));
```

- [ ] **Step 2: Run them and watch them fail**

Run: `dotnet test tests/AgTerm.Core.Tests -m:1 --filter "FullyQualifiedName~LinkPolicyTests"`
Expected: build error, `LinkPolicy` has no `IsRelativeSpelling` / `RelativePath`.

- [ ] **Step 3: Implement both methods in `LinkPolicy.cs`**

`IsRelativeSpelling`: the first `\` or `/` exists, the text before it is not empty, has no `:`, and does not start with `~`. `RelativePath`: null unless `IsRelativeSpelling(raw)` and `cwd` is `X:\` or `X:/` at the start and has no control characters; doc comments cite upstream `LinkPolicy.relativePath` (`9b8926a5`, #874).

- [ ] **Step 4: Run the tests and see them pass**

Run: `dotnet test tests/AgTerm.Core.Tests -m:1 --filter "FullyQualifiedName~LinkPolicyTests"`
Expected: all pass.

- [ ] **Step 5: Commit**

`git add src/AgTerm.Core/Model/LinkPolicy.cs tests/AgTerm.Core.Tests/Model/LinkPolicyTests.cs` then `git commit -m "feat(links): join a relative link to a drive cwd"`.

---

### Task 2: `TerminalLinkOpener` resolves relative links

**Files:**
- Modify: `src/AgTerm.Xterm/TerminalLinkOpener.cs`
- Test: `tests/AgTerm.Xterm.Tests/TerminalLinkOpenerTests.cs`

**Interfaces:**
- Consumes: `LinkPolicy.IsRelativeSpelling`, `LinkPolicy.RelativePath` (Task 1).
- Produces: `OpenAsync(string target, bool allowPathFallback = false, Func<string, Task<bool>>? showImage = null, Func<string, Task<bool>>? showMarkdown = null, Func<string, Task<bool>>? showUrl = null, string? cwd = null)` and `Open(string target, bool allowPathFallback = false, string? cwd = null)`. The parameter is added last so the existing call `new TerminalLinkOpener().OpenAsync(target, allowPathFallback,` in `MainWindow` keeps its text (a source test checks it).

- [ ] **Step 1: Write the failing tests**

```csharp
[Theory]
[InlineData(@"inbox\x.txt", @"C:\repo", @"C:\repo\inbox\x.txt")]
[InlineData(@".\x.txt", @"C:\repo", @"C:\repo\x.txt")]
[InlineData(@"..\x.txt", @"C:\repo\sub", @"C:\repo\x.txt")]
[InlineData("src/x.txt", @"C:\My Repo", @"C:\My Repo\src\x.txt")]
public void A_relative_link_reveals_the_file_in_the_cwd(string target, string cwd, string path)
// probe returns true; Assert.Equal(path, Assert.Single(probed)); Explorer select arguments for path

[Fact]
public async Task A_relative_markdown_link_is_shown()
// OpenAsync(@"inbox\x.md", showMarkdown: record, cwd: @"C:\repo"); asked == [@"C:\repo\inbox\x.md"], nothing started

[Theory]
[InlineData(@"inbox\my notes\x.txt status", @"C:\My Repo", @"C:\My Repo\inbox\my notes\x.txt")]
[InlineData(@"inbox\x.txt status pending", @"C:\My Repo", @"C:\My Repo\inbox\x.txt")]
public void The_relative_fallback_trims_only_the_link_text(string target, string cwd, string existing)
// allowPathFallback: true; probe true only for `existing` and for @"C:\My"; last probe == existing,
// @"C:\My" and @"C:\My Repo" never probed

[Theory]
[InlineData(null)]
[InlineData("/home/u")]
public void A_relative_link_without_a_drive_cwd_does_nothing(string? cwd)
// probe and start throw; Assert.Null(notice)

[Fact]
public void A_missing_relative_file_returns_no_notice()
// probe false; Open(@"inbox\x.txt", allowPathFallback: true, cwd: @"C:\repo") is null; nothing started

[Fact]
public void A_relative_link_that_escapes_validation_never_probes()
// Open(@"inbox\x.txt:stream", cwd: @"C:\repo") — probe throws; result null
```

- [ ] **Step 2: Run them and watch them fail**

Run: `dotnet test tests/AgTerm.Xterm.Tests -m:1 --filter "FullyQualifiedName~TerminalLinkOpenerTests"`
Expected: build error on the `cwd` argument.

- [ ] **Step 3: Implement**

Check the relative spelling first, before `ActionFor` on the raw target, as upstream does. For a relative target: build candidates from the raw text with the same fallback loop as today (`TrimFallbackEnd` and the whitespace cuts, only when `allowPathFallback`), but stop the loop before it reaches the first separator of the raw text; join each candidate with `LinkPolicy.RelativePath(candidate, cwd)` and route it through the existing reveal/image/markdown branch. Extract the candidate loop into one private method used by both the absolute and the relative case, parameterized by the smallest allowed end and a function that maps a prefix to the path to validate. Return null for any relative outcome that opens nothing.

- [ ] **Step 4: Run the tests and see them pass**

Run: `dotnet test tests/AgTerm.Xterm.Tests -m:1 --filter "FullyQualifiedName~TerminalLinkOpenerTests"`
Expected: all pass, the existing absolute-path tests included.

- [ ] **Step 5: Commit**

`git commit -m "feat(links): open a relative terminal link from the pane cwd"` with both files.

---

### Task 3: Pass the clicked pane's directory

**Files:**
- Modify: `src/AgTerm.Xterm/XtermTerminal.cs` (the `"cwd"` case near line 190)
- Modify: `src/AgTerm.Xterm/XtermPage.cs`
- Modify: `src/AgTerm.App/MainWindow.xaml.cs:795-812`
- Test: `tests/AgTerm.Xterm.Tests/XtermPageLinkTests.cs`

**Interfaces:**
- Consumes: `TerminalLinkOpener.OpenAsync(..., cwd)` (Task 2).
- Produces: `public string? XtermTerminal.ReportedCwd { get; }`, set from `CwdReport.Parse` before `CwdChanged` fires; `public string? XtermPage.ReportedCwd(string paneId)`, null for an unknown pane.

- [ ] **Step 1: Write the failing tests** (in the style of the existing `XtermPageLinkTests`, with the fake host's `RaiseMessage`)

```csharp
[Fact]
public async Task The_page_reports_a_pane_cwd_from_its_last_cwd_message()
// OpenTerminalAsync("known"); ReportedCwd("known") is null;
// RaiseMessage {type:"cwd", paneId:"known", uri:"file:///C:/repo"}; Assert.Equal(@"C:\repo", page.ReportedCwd("known"))
// RaiseMessage {type:"cwd", paneId:"known", uri:"\"C:\\other\""} (the OSC 9;9 form bridge.js forwards); Assert.Equal(@"C:\other", ...)
// Assert.Null(page.ReportedCwd("unknown"))

[Fact]
public void The_window_passes_the_clicked_pane_cwd_to_the_opener()
// source test next to the existing one: MainWindow.xaml.cs contains "page.ReportedCwd(paneId)"
```

- [ ] **Step 2: Run them and watch them fail**

Run: `dotnet test tests/AgTerm.Xterm.Tests -m:1 --filter "FullyQualifiedName~XtermPageLinkTests"`
Expected: build error on `ReportedCwd`.

- [ ] **Step 3: Implement**

`XtermTerminal` keeps the parsed path. `XtermPage.ReportedCwd` looks the pane up in `_terminals`. In `MainWindow`, the `TerminalLinkRequested` lambda reads `page.ReportedCwd(paneId)` on the UI thread, before any `await`, and passes it to `OpenTerminalLinkAsync`, which passes it as `cwd:` to `OpenAsync`.

- [ ] **Step 4: Run the tests and see them pass; build the app**

Run: `dotnet test tests/AgTerm.Xterm.Tests -m:1 --filter "FullyQualifiedName~XtermPageLinkTests"` then `dotnet build src/AgTerm.App -p:Platform=x64`
Expected: tests pass; build succeeds with no warnings.

- [ ] **Step 5: Commit**

`git commit -m "feat(links): pass the clicked pane cwd to the link opener"`.

---

### Task 4: Detect relative paths in `bridge.js`

**Files:**
- Modify: `src/AgTerm.Xterm/Assets/bridge.js` (`terminalLinkMatches`, around line 3131)
- Test: `tests/AgTerm.Xterm.Tests/XtermPageLinkLiveTests.cs`

**Interfaces:**
- Produces: matches `{ start, end, text, allowPathFallback }` for relative tokens, with `allowPathFallback: !quoted` as for drive paths.

- [ ] **Step 1: Write the failing tests** (cheap form: `BootAsync("")` and `terminalLinkMatches(...)` through `EvalAsync`, as `A_tab_ends_a_detected_path_before_terminal_tab_expansion` does)

```csharp
[Theory]
[InlineData(@"inbox\ga4-site-search-off-and-debugview.md", @"inbox\ga4-site-search-off-and-debugview.md")]
[InlineData(@"Готово: inbox\x.md. Дальше", @"inbox\x.md")]
[InlineData(@"see src/foo.cs:42:10 here", "src/foo.cs")]
[InlineData(@"(.\x.md)", @".\x.md")]
[InlineData(@"[..\x.md]: done", @"..\x.md")]
[InlineData("\"my notes\\x.md\" extra", @"my notes\x.md")]
[InlineData(@"inbox\my notes\x.md  title", @"inbox\my notes\x.md")]
public async Task The_matcher_detects_relative_paths(string text, string expected)
// Assert.Equal(new[] { expected }, matches.map(m => m.text))

[Theory]
[InlineData("https://example.com/a/b", "https://example.com/a/b")]
[InlineData(@"C:\a\b.md", @"C:\a\b.md")]
[InlineData("file:///C:/a/b", "file:///C:/a/b")]
public async Task Urls_and_drive_paths_are_not_matched_twice(string text, string only)

[Theory]
[InlineData("README.md")]
[InlineData(@"~\x.md")]
[InlineData("~/x.md")]
[InlineData(@"\\server\share\x.md")]
[InlineData("localhost:3000/x")]
public async Task The_matcher_skips_text_that_is_not_relative(string text)
// empty result
```

Also add `[InlineData(@"inbox\x status", true)]` and `[InlineData("\"inbox\\x status\"", false)]` to `Only_detected_unquoted_paths_request_prefix_fallback`.

- [ ] **Step 2: Run them and watch them fail**

Run: `dotnet test tests/AgTerm.Xterm.Tests -m:1 --filter "FullyQualifiedName~XtermPageLinkLiveTests"`
Expected: the new cases fail with an empty match list.

- [ ] **Step 3: Implement**

A relative token starts at the start of the text or after whitespace, `"`, `'`, `` ` ``, `(`, `[` or `<`, and its first segment satisfies the relative rule from Global Constraints. Skip a start that falls inside an earlier match. From there, end it exactly as an unquoted or quoted drive path ends today, with the drive path's fixed `start + 3` replaced by the length of the first segment plus its separator; reuse the drive-path code instead of copying it.

- [ ] **Step 4: Run the tests and see them pass**

Run: `dotnet test tests/AgTerm.Xterm.Tests -m:1 --filter "FullyQualifiedName~XtermPageLinkLiveTests"`
Expected: all pass, the existing drive-path and URL cases included.

- [ ] **Step 5: Commit**

`git commit -m "feat(links): detect relative paths as terminal links"`.

---

### Task 5: Docs and version

**Files:**
- Modify: `docs/PLATFORM-NOTES.md` (line 344 and the section "Upstream behavior adopted beyond the pin", line 658)
- Modify: `Directory.Build.props`

- [ ] **Step 1: Update `docs/PLATFORM-NOTES.md`**

Line 344: relative paths no longer "do nothing"; schemeless POSIX paths still do. In "Upstream behavior adopted beyond the pin", one entry: a relative path (the upstream spelling rule, `\` or `/` as the separator) joins the clicked pane's last reported directory (upstream `9b8926a5`, #874); a pane with no drive-path directory, or no existing file, does nothing and shows no notice; the text page, `path:line` and the reveal chord from the same commit are not taken. Each paragraph on one line.

- [ ] **Step 2: Bump `<Version>` to `0.1.154`**

- [ ] **Step 3: Full verification**

Run, one at a time: `dotnet build AgTerm.slnx --no-incremental`, `dotnet test tests/AgTerm.Core.Tests -m:1`, `dotnet test tests/AgTerm.Xterm.Tests -m:1 --filter "FullyQualifiedName~Link"`, `dotnet build src/AgTerm.App -p:Platform=x64`.
Expected: no warnings, all pass.

- [ ] **Step 4: Commit**

`git commit -m "docs: record relative terminal links; bump version to 0.1.154"`.
