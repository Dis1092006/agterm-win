# Layout Conversion Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A shortcut converts the last typed word in a pane to the other keyboard layout, one more word to the left per press, with Shift to step back.

**Architecture:** A per-pane journal of typed keys lives in `AgTerm.Core` with the conversion and the series logic, tested with fake layout tables. A thin Windows class reads layout tables and switches the layout. The page sends a dedicated `layoutStep` message that carries the text left of the cursor, and the pane handles it in the same handler as typed `data`, so the order of writes to the pty is the order of key presses.

**Tech Stack:** .NET 10, xUnit, WebView2 + xterm.js (`bridge.js`), Win32 P/Invoke (`user32`, `shlwapi`), WinUI 3 for the Settings control.

**Spec:** `docs/plans/completed/2026-12-03-layout-conversion-design.md`. Read it first. Its section "Checked before the plan" holds measured facts this plan relies on.

## Global Constraints

- TDD: the failing test first, watch it fail, then the code. No production code without a failing test.
- One PR per part below, each from a new branch off an up-to-date `origin/main`, in a sibling worktree. Never amend or force-push a pushed branch.
- Every PR raises `<Version>` in `Directory.Build.props` (now `0.1.136`).
- A PR that changes the skill raises the plugin version in `plugins/agterm/.claude-plugin/plugin.json`, `plugins/agterm/.codex-plugin/plugin.json` and `.claude-plugin/marketplace.json` (now `0.1.70`). `SkillTextTests` checks the three are equal.
- Builds treat warnings as errors. Run test projects one at a time: `dotnet test tests/<Project> -m:1`.
- Windows-only surface goes into `parity/windows-only.json` and PLATFORM-NOTES section "Windows-only extensions".
- Action names: `convert_layout`, `revert_layout`. Default chords: `pause`, `shift+pause`. Setting: `layoutConversionPair`. Journal cap: 1000 entries.
- No wire command, no CLI flag, no change to `keymap.run`.
- Comments say why, not what. Docs and commit messages in English, one line per paragraph.
- The app never calls `LoadKeyboardLayout`. Only tests do, and they unload what they loaded.

## Review Focus

1. A key typed right after the shortcut: the replacement must reach the pty before that key. Test in Part 5, Task 5.2.
2. Caps Lock on: the typed character has a case the table does not predict for that Shift state. The word is not converted and nothing is written. Test in Part 3, Task 3.2.
3. A `data` message longer than one character (a paste, an emoji as a surrogate pair, an IME commit): the journal is cleared, the next shortcut does nothing. Test in Part 3, Task 3.1.
4. The pty is gone when the step writes (the pane's process ended between the key press and the write): `ConPtySession.Write` reports it, the journal is cleared and the system layout is not switched. Tests in Part 2, Task 2.1 (the real `ConPtySession`) and Part 5, Task 5.1.
5. The user adds or removes a Windows layout while the app runs: the next series reads the installed list again and does not use a stale handle. Test in Part 5, Task 5.1.

---

## Part 1 (PR): the `pause` key in the keymap grammar

### Task 1.1: `pause` parses, routes and prints

**Files:**
- Modify: `src/AgTerm.Core/Keymap/Chord.cs` (`Keybinds.BindableNamedKeys`)
- Modify: `src/AgTerm.Core/Keymap/WindowsVirtualKeyNames.cs`, `src/AgTerm.Core/Keymap/WindowsShortcutText.cs`
- Modify: `src/AgTerm.Xterm/Assets/bridge.js` (`normalizeKey`, line 1734)
- Modify: `parity/windows-only.json`, `docs/PLATFORM-NOTES.md`, `plugins/agterm/skills/agterm/reference.md` (keymap.conf format), plugin versions
- Test: `tests/AgTerm.Core.Tests/Keymap/KeybindTests.cs`, `WindowsVirtualKeyNamesTests.cs`, `WindowsShortcutTextTests.cs`, `tests/AgTerm.Core.Tests/Protocol/WindowsOnlySurfaceTests.cs`, `tests/AgTerm.Xterm.Tests/XtermPageLiveTests.cs`, `tests/AgTerm.Cli.Tests/SkillTextTests.cs`

**Interfaces:**
- Produces: the base key name `pause` in keymap chords; `PhysicalChord.Key == "pause"` from both the page and the window key path.

- [x] **Step 1: Failing tests**

```csharp
// KeybindTests
Assert.Equal(new Chord(Modifiers.None, "pause"), Keybinds.Parse("pause")!.Single());
Assert.Equal(new Chord(Modifiers.Shift, "pause"), Keybinds.Parse("shift+pause")!.Single());
// WindowsVirtualKeyNamesTests: virtual key 0x13 names "pause"
// WindowsShortcutTextTests: "pause" prints "Pause", shift+pause prints "Shift+Pause"
// WindowsOnlySurfaceTests: windows-only.json has a "keymapKeys" section with name "pause",
//   and docs/upstream/surface-v0.40.0.json does not declare that key
```

Live test `Pause_bound_to_a_builtin_chord_is_intercepted_and_not_sent_to_the_pty`: push an intercept table with `{key:"pause"}`, feed `\u001b[>5u`, `agterm.dispatchKey(pane, {key:'Pause', code:'Pause'})`, assert one chord with `Key == "pause"` and no `data`. A second dispatch with `code:''` gives the same chord (spec, check 7: the match must not depend on `code`).

- [x] **Step 2: Run them, see them fail** (`dotnet test tests/AgTerm.Core.Tests -m:1 --filter "FullyQualifiedName~Keymap"`).
- [x] **Step 3: Implement.** Add `"pause"` to `BindableNamedKeys`; `0x13 => "pause"`; `"pause" => "Pause"`; `case "Pause": return "pause";` in `normalizeKey`. Add the `keymapKeys` section to `windows-only.json`. If `KeymapCompatTests` pins the named-key set to upstream, extend it to read the new section.
- [x] **Step 4: Docs.** PLATFORM-NOTES "Windows-only extensions": `pause` is a Windows-only key name; a bound Pause no longer reaches the program in the pane (win32 record in a shell, `57362` under the kitty protocol). Skill `reference.md` lists `pause` among the named keys.
- [x] **Step 5: All tests pass; bump versions; commit.**

---

## Part 2 (PR): one ordered input path per pane

No behavior change. Every write to a pane's pty goes through one gate.

### Task 2.1: `ConPtySession.Write` reports whether it wrote

**Files:**
- Modify: `src/AgTerm.Terminal/ConPtySession.cs:286-307`
- Test: `tests/AgTerm.Terminal.Tests/` (next to the existing `ConPtySession` tests)

**Interfaces:**
- Produces: `public bool WriteText(string text)` and `public bool Write(byte[] data)`. False when the session is disposed or the pipe write throws `IOException`. Today both cases return silently (`ConPtySession.cs:289-307`), so a caller cannot tell.

- [x] **Step 1: Failing test** on a real session: `Write` returns true while the child runs, and false after `Dispose()` and after the child has exited and its pipe is closed.
- [x] **Step 2: Fail. Step 3: Implement.** The change of the return type breaks two method-group uses, and they are fixed in this task:
  - `TerminalPane.cs:64`: `terminal.DataReceived += pty.WriteText;` becomes `terminal.DataReceived += data => pty.WriteText(data);`.
  - `XtermPaneSurface.cs:179`: `KeystrokeText.Write(text, Pane.Pty.WriteText, Thread.Sleep)` becomes `KeystrokeText.Write(text, piece => Pane.Pty.WriteText(piece), Thread.Sleep)`. `KeystrokeText.Write` keeps its `Action<string>` parameter.
  - `XtermPaneSurface.cs:142` and every call in `tests/AgTerm.Terminal.Tests` and `tests/AgTerm.Xterm.Tests` are plain statements and compile unchanged.

  All of these ignore the result on purpose in this task: nothing reads it until `PaneInput` (Task 2.2), and the tests write to a session they know is alive.
- [x] **Step 4: Pass.** No behavior change.

### Task 2.2: `PaneInput`

**Files:**
- Create: `src/AgTerm.Xterm/PaneInput.cs`
- Modify: `src/AgTerm.Xterm/TerminalPane.cs:64`, `src/AgTerm.Xterm/XtermPaneSurface.cs:142,179`
- Test: `tests/AgTerm.Xterm.Tests/PaneInputTests.cs`

**Interfaces:**
- Consumes: `ConPtySession.WriteText : string -> bool`.
- Produces:

```csharp
internal enum AtomicWrite { Nothing, Written, Failed }

internal sealed class PaneInput
{
    public PaneInput(Func<string, bool> writeToPty);
    /// One chunk xterm encoded from the keyboard.
    public void Typed(string data);
    /// Text that does not come from the keyboard: session.type, initial input. Holds the gate for the whole text.
    /// The callback gets an Action<string>, the shape KeystrokeText.Write takes; the gate reads each piece's result itself.
    public void External(Action<Action<string>> writeAll);
    /// Runs compose under the gate. Null from compose: Nothing, no write and no event.
    /// Otherwise the text is written: Written when the pty took it, Failed when it did not.
    /// written runs under the same gate, right after a successful write and before any other write or Sequenced action.
    public AtomicWrite Atomic(Func<string?> compose, Action? written = null);
    /// Runs an action under the gate, in order with the writes: a journal change that is not a write.
    public void Sequenced(Action action);
    public event Action<string>? TypedWritten;      // raised under the gate, before the write
    public event Action? ExternalWritten;           // raised under the gate, once per External call, before its first write
    public event Action? WriteFailed;               // raised under the gate when a write returned false; never for Nothing
}
```

Every change of the journal happens under this gate: `TypedWritten`, `ExternalWritten`, `WriteFailed`, and `Sequenced` for a key press, a buffer switch and the end of the pane's process (Part 5).

The write sites after this task: `TerminalPane` subscribes `terminal.DataReceived += Input.Typed`; `XtermPaneSurface.cs:142` becomes `Input.External(write => write(KeystrokeText.ToPtyInput(...)))`; `XtermPaneSurface.cs:179` becomes `Input.External(write => KeystrokeText.Write(text, write, Thread.Sleep))`. `PaneInput` is the only reader of the result of `ConPtySession.WriteText`.

- [x] **Step 1: Failing tests.** `Typed` raises `TypedWritten` and then writes. `External` writes every piece with no `Typed` chunk and no `Sequenced` action between them when another thread calls those meanwhile (a blocking fake writer). `Atomic` returns `Nothing` when compose returns null, writes nothing and raises no event; returns `Written` when the writer returns true and runs `written` before a `Typed` chunk or a `Sequenced` action that another thread started during the write; returns `Failed` and raises `WriteFailed` once when the writer returns false, without running `written`; `Nothing` does not run it either. `Typed` and `External` raise `WriteFailed` when a piece's write returns false. `Sequenced` actions and `Typed` chunks from two threads never run inside one another.
- [x] **Step 2: See them fail.**
- [x] **Step 3: Implement** with one lock. `KeystrokeText.Write(text, write, Thread.Sleep)` at `XtermPaneSurface.cs:179` runs inside `External`.
- [x] **Step 4: Route the three write sites through `TerminalPane.Input`.** `ConPtySession.WriteText` has no other caller in `src/AgTerm.Xterm` afterwards; check with `grep -rn "Pty.WriteText\|Pty.Write(" src`.
- [x] **Step 5: `dotnet test tests/AgTerm.Terminal.Tests -m:1` and `dotnet test tests/AgTerm.Xterm.Tests -m:1` pass; bump version; commit.**

---

## Part 3 (PR): the logic in `AgTerm.Core`

All files under `src/AgTerm.Core/Input/`, tests under `tests/AgTerm.Core.Tests/Input/`. No UI, no P/Invoke.

### Task 3.1: `TypingJournal`

**Interfaces:**
- Produces:

```csharp
public readonly record struct KeyEntry(string Code, bool Shift, char Char);

public sealed class TypingJournal
{
    public const int Cap = 1000;
    public IReadOnlyList<KeyEntry> Entries { get; }
    /// A keydown the pane passed to xterm.
    public void Keystroke(string code, string key, bool shift, bool ctrl, bool alt, bool meta);
    /// A chunk written to the pty from the keyboard.
    public void Data(string data);
    public void Clear();
    /// Replaces the entries from index to the end; used by a conversion step.
    public void ReplaceTail(int index, IReadOnlyList<KeyEntry> entries);
    public event Action? Changed;   // typing or a clear; not ReplaceTail
}
```

- [x] **Step 1: Failing tests**, one per rule of the spec section "Journal":

```csharp
Type("g"); Assert.Equal([new KeyEntry("KeyG", false, 'g')], journal.Entries);      // keystroke then matching data
journal.Keystroke("KeyG", "g", false, false, false, false); journal.Data("x");      // data differs -> cleared
journal.Keystroke("Backspace", "Backspace", ...); journal.Data("\u007f");           // removes the last entry
journal.Data("\u001b[I"); journal.Data("\u001b[O");                                 // focus reports: unchanged
journal.Data("\u001b[D"); journal.Data("\r"); journal.Data("hello");                // arrow, Enter, paste: cleared
journal.Data("😀");                                                       // surrogate pair: cleared (Review Focus 3)
journal.Keystroke("KeyG", "g", shift:false, ctrl:true, ...); journal.Data("\u0007");// Ctrl chord: cleared
// 1001 typed keys: Entries.Count == 1000 and the first entry is the second key typed
// Backspace on an empty journal: stays empty, no exception
```

- [x] **Step 2: See them fail. Step 3: Implement. Step 4: Pass. Step 5: Commit.**

### Task 3.2: layout tables, conversion, pair choice

**Interfaces:**
- Produces:

```csharp
public interface ILayoutTable
{
    string Id { get; }                                  // the Windows KLID, e.g. "00000419"
    char? CharFor(string code, bool shift);             // null: no single character (dead key, unknown key)
}

public sealed record LayoutPair(ILayoutTable A, ILayoutTable B);

public static class LayoutConverter
{
    /// The entry in the other layout of the pair and the layout it went to.
    /// Target is null when both layouts give the same character. The result is null when neither explains the entry.
    public static (KeyEntry Entry, ILayoutTable? Target)? Convert(KeyEntry entry, LayoutPair pair);
}

public static class LayoutPairChooser
{
    /// configured: two KLIDs from settings, or null. Null result: the word is not converted.
    public static LayoutPair? Choose(IReadOnlyList<ILayoutTable> installed, IReadOnlyList<string>? configured, IReadOnlyList<KeyEntry> word);
}
```

- [x] **Step 1: Failing tests** with a fake English and Russian table (`KeyG`: `g`/`G` and `п`/`П`; `Quote`: `'`/`"` and `э`/`Э`; `Digit1`: `1`/`!` in both):

```csharp
Convert(('g', KeyG))  -> ('п', target ru)
Convert(('п', KeyG))  -> ('g', target en)
Convert(('"', Quote, shift)) -> ('Э', target ru)
Convert(('1', Digit1)) -> ('1', target null)
Convert(('G', KeyG, shift:false)) -> null            // Caps Lock (Review Focus 2)
Convert(('€', KeyE)) -> null
// Chooser: two installed, no setting -> those two
// three installed (en, ru, uk), no setting, word "ghbdtn" -> (en, ru): the first that explains every key, then the next
// three installed, word no single layout explains -> null
// configured ["00000409","00000422"] -> (en, uk); configured names a layout that is not installed -> automatic choice
// one installed -> null
```

- [x] **Steps 2-5 as above.**

### Task 3.3: `LayoutConversion` (the series and the screen check)

**Interfaces:**
- Consumes: `TypingJournal`, `LayoutConverter`, `LayoutPairChooser`.
- Produces:

```csharp
public enum LayoutStep { Convert, Revert }

/// What the page read at the key press.
public readonly record struct LineSnapshot(string TextBeforeCursor, bool LineIsWrapped);

/// DeleteCount DELs, then Text. ActivateLayoutId: the layout (KLID) to switch the system to, or null.
/// RestoreProfile: the exact input profile to go back to on a full revert, or null.
public sealed record LayoutStepResult(int DeleteCount, string Text, string? ActivateLayoutId, string? RestoreProfile)
{
    public string ToPtyInput();   // DeleteCount times 0x7f, then Text
}

public sealed class LayoutConversion
{
    public LayoutConversion(TypingJournal journal);
    /// Null: do nothing. installed and active are read by the caller at the key press.
    public LayoutStepResult? Step(LayoutStep step, LineSnapshot line, IReadOnlyList<ILayoutTable> installed,
        IReadOnlyList<string>? configuredPair, ActiveLayout? active);
    /// The caller saw the system layout become layoutId as the direct result of this series' request.
    public void SwitchConfirmed(ActiveLayout now);
}
```

The series ends on `TypingJournal.Changed`. After a step the journal holds the converted entries (`ReplaceTail`).

`ActiveLayout(Id, Profile)` is the KLID of the active layout and its exact input profile, the HKL as eight hex digits (Part 4). The KLID picks the pair and the layout to switch to. The profile is what a full revert restores: two profiles can share one KLID, as the US keyboard under en-US and en-GB.

A full revert sets `RestoreProfile` only when `SwitchConfirmed` was called in this series and `active.Profile` still equals the confirmed profile. Without the confirmation a full revert restores the text only: the active layout alone cannot tell the series' switch from the user's own choice.

- [x] **Step 1: Failing tests.** Each line is one test; the journal is filled by typing through `Keystroke`/`Data`, the snapshot is given by hand.

```
typed `"ghbdtn vbh`, line `❯ git commit -m "ghbdtn vbh`
  Convert -> (3, "мир", activate ru);  line `...ghbdtn мир`
  Convert -> (11, "Эпривет мир", null)
  Revert  -> (11, "\"ghbdtn мир", null)
  Revert  -> (3, "vbh", restore <the profile active before the series>)       // after SwitchConfirmed(ru), the confirmed profile still active
  Revert again -> null
first word of a fresh prompt: typed `ghbdtn`, line `❯ ghbdtn` -> (6, "привет", ru)
line does not end with the journal text (`❯ ` only, the program took the key) -> null
char before the word is not a space (`foo€xyz`, journal `xyz`) -> null
word starts in column 0: LineIsWrapped false -> converted; true -> null
word wider than the line (TextBeforeCursor shorter than the word) -> null
mixed word `gр` (g from en, р from ru) -> (2, "пh", ActivateLayoutId null)
a word with an unexplained key -> null, and a second Convert does not go past it
empty journal -> null; boundary at the first entry -> null
a typed key after a step ends the series: the next Convert starts from the new last word
full revert after SwitchConfirmed, when the active profile is no longer the confirmed one -> RestoreProfile null
full revert when the first step did not switch (mixed word) -> RestoreProfile null
full revert when the switch was requested but Windows never applied it (no SwitchConfirmed, the active layout is still the one from before the series) -> RestoreProfile null
full revert when the request failed and the user chose the same layout by hand (no SwitchConfirmed, the active layout is ru) -> RestoreProfile null, the text is restored
the snapshot is stale: typed `ghbdtn`, line `❯ ghbd` -> null and the journal is unchanged; the same step with line `❯ ghbdtn` -> (6, "привет", ru)
```

- [x] **Steps 2-5 as above.** Bump version; commit; PR.

---

## Part 4 (PR): Windows layouts

### Task 4.1: `WindowsKeyboardLayouts`

**Files:**
- Create: `src/AgTerm.Core/Input/IKeyboardLayouts.cs`
- Create: `src/AgTerm.Terminal/Keyboard/WindowsKeyboardLayouts.cs`, `KeyboardNative.cs`, `DomScanCodes.cs` (if `AgTerm.Terminal` does not reference `AgTerm.Core`, put the three in `src/AgTerm.Xterm/Keyboard/`)
- Test: `tests/AgTerm.Terminal.Tests/Keyboard/` (or the Xterm test project, same rule)

**Interfaces:**
- Produces:

```csharp
public sealed record KeyboardLayoutInfo(string Id, string DisplayName);

public interface IKeyboardLayouts
{
    IReadOnlyList<ILayoutTable> Installed();            // read from Windows at each call (Review Focus 5); no IMEs, one per KLID
    IReadOnlyList<KeyboardLayoutInfo> InstalledInfo();  // the same, only layouts with a real KLID: Settings saves ids from this list
    ActiveLayout? Active();                             // the layout of the thread that owns the focus window, and its exact profile
    bool Activate(string id);                           // by KLID; false: not installed or the focus window is not ours
    bool ActivateProfile(string profile);               // the exact profile from Active(); false: no longer installed or the focus window is not ours
}

public sealed record ActiveLayout(string Id, string Profile);   // in AgTerm.Core: the KLID and the HKL as eight hex digits
```

Facts from the spec (checks 2 and 5), do not re-derive:
- KLID from HKL: high word `0xFxxx` means a variant, `xxx` is the `Layout Id` value under `HKLM\SYSTEM\CurrentControlSet\Control\Keyboard Layouts\<KLID>`; otherwise the KLID is the high word as eight hex digits.
- Display name: `Layout Display Name` through `SHLoadIndirectString`, fallback `Layout Text`.
- Character: `MapVirtualKeyExW(scan, 3, hkl)` then `ToUnicodeEx(vk, scan, state, buf, n, 4, hkl)`; flag `4` keeps the keyboard state. A result that is not exactly one character is `null`.
- Active: `GetGUIThreadInfo(0)` gives the focus window; `GetKeyboardLayout(thread)`. The focus window of a pane belongs to the app's UI thread (spec check 2).
- Switch: the spec measured `PostMessage(focus, WM_INPUTLANGCHANGEREQUEST = 0x50, 0, hkl)`. It only queues the request: the layout changes later. Task 4.2 measured `SendMessageTimeoutW` instead: the layout reads new right after it, so the app uses that call (design file, check 8). Switch only when the focus window's process is the current process.
- `Activate` returns true when the request was made, not when the layout changed. The pane confirms a switch only when `Active()` read right after `Activate` has the requested layout as its `Id` (Part 5, Task 5.1). With the synchronous call that read gives the new layout.
- `DomScanCodes`: DOM `code` to scan code for the 48 character keys and `Space` (`Backquote` 0x29, `Digit1`-`Digit0` 0x02-0x0B, `Minus` 0x0C, `Equal` 0x0D, `KeyQ`-`KeyP` 0x10-0x19, `BracketLeft` 0x1A, `BracketRight` 0x1B, `Backslash` 0x2B, `KeyA`-`KeyL` 0x1E-0x26, `Semicolon` 0x27, `Quote` 0x28, `KeyZ`-`KeyM` 0x2C-0x32, `Comma` 0x33, `Period` 0x34, `Slash` 0x35, `IntlBackslash` 0x56, `Space` 0x39).

- [x] **Step 1: Failing tests.**

```csharp
// pure
Assert.Equal("00000419", Klid.FromHkl(0x04190419, layoutIdLookup: _ => null));
Assert.Equal("00010409", Klid.FromHkl(0xF0020409, layoutIdLookup: id => id == "0002" ? "00010409" : null));
Assert.Equal(0x22, DomScanCodes.For("KeyG")); Assert.Null(DomScanCodes.For("F5"));
// live, with a test-only loader that calls LoadKeyboardLayout("00000419", KLF_NOTELLSHELL) and unloads in Dispose
// when the layout was not already in the list; the test is skipped when the load returns 0 (spec check 3: the runner is not measured)
Assert.Equal('п', table.CharFor("KeyG", false)); Assert.Equal('П', table.CharFor("KeyG", true));
Assert.Equal('Э', table.CharFor("Quote", true)); Assert.Null(table.CharFor("F5", false));
// every Installed() table has an Id that InstalledInfo() also lists, with a non-empty DisplayName
```

- [x] **Steps 2-4.** `Active`, `Activate` and `ActivateProfile` have no automated test past the list lookup: they need the focus. They are checked by hand in Task 4.2 and in Part 5.

### Task 4.2: measure how the switch is confirmed

A spike in an isolated instance, with the script pattern of the spec's check 2 (`SendInput` by scan code, read the pane with `agtermctl session text`). No production code beyond the choice it makes in `Activate`.

- [x] **Step 1:** Measured with `SendMessageTimeoutW(focus, WM_INPUTLANGCHANGEREQUEST, 0, hkl)` from another process instead of `ActivateKeyboardLayout(hkl, 0)` on the UI thread, which needs a build with a debug entry point and is not measured. Read `GetKeyboardLayout` of the thread in the next statement. Record whether it already reads the new layout, and whether the G key sent right after types the new character.
- [x] **Step 2:** The same with `PostMessage`: read the layout in the next statement and send the G key with no delay. Record what it types.
- [x] **Step 3:** Use the synchronous call if Step 1 confirms it. Otherwise keep `PostMessage` and write two limits into PLATFORM-NOTES in Part 5 (the measurement chose the synchronous `SendMessageTimeoutW`, but it was made from another process and with injected keys, so it does not show that the two limits are gone: manual checks 2 and 8 of Task 5.3 decide it in the running app with a real keyboard, and a limit that remains is written into PLATFORM-NOTES): a key pressed before Windows applies the switch is typed in the old layout, and a full revert does not restore the layout.
- [x] **Step 4:** Write both results into the spec, section "Checked before the plan", as check 8.
- [x] **Step 5: Bump version; commit; PR.**

---

## Part 5 (PR): actions, wiring, notes, skill

### Task 5.1: the pane owns a journal and runs a step

**Files:**
- Modify: `src/AgTerm.Xterm/Assets/bridge.js` (manifest handling near line 2942, key handler near 3481, `window.agterm` test helpers), `src/AgTerm.Xterm/XtermPage.cs` (`BridgeMessage` fields, manifest publishing), `src/AgTerm.Xterm/XtermTerminal.cs` (`HandleMessage`), `src/AgTerm.Xterm/TerminalPane.cs`
- Test: `tests/AgTerm.Xterm.Tests/TerminalPaneLayoutConversionTests.cs`, `XtermPageLiveTests.cs`

**Interfaces:**
- Consumes: `PaneInput`, `TypingJournal`, `LayoutConversion`, `IKeyboardLayouts`.
- Produces:
  - Host to page, in the hotkey manifest: `layoutChords: [{ctrl, alt, shift, key, step}]`, the effective chords of the two actions in that manifest generation. They are also in `builtinSingles`, as every builtin chord is.
  - Page to host: `{type:"layoutStep", paneId, generation, step:"convert"|"revert", textBeforeCursor, lineWrapped}`. `textBeforeCursor` is `buffer.active.getLine(baseY + cursorY).translateToString(false, 0, cursorX)`; `lineWrapped` is that line's `isWrapped`.
  - Page to host: `{type:"bufferChanged", paneId, alternate}` from `term.buffer.onBufferChange`.
  - `XtermTerminal` events: `LayoutStepRequested : Action<LayoutStep, LineSnapshot>`, `KeyTyped : Action<string code, string key, bool shift, bool ctrl, bool alt, bool meta>` (from the existing `userKeystroke` message; `UserKeystroke` keeps its meaning), `BufferChanged : Action<bool alternate>`.
  - `XtermPage.HotkeyGeneration : long`, the generation of the manifest it published last.
  - `TerminalPane` gets `IKeyboardLayouts` and a `Func<IReadOnlyList<string>?>` for the configured pair (null until Part 6).

**The page keeps the existing choice of the winner.** The key handler at `bridge.js:3481` stays in its order: an armed custom sequence first, then the zoom passthrough, then `interceptChords`. Only at the point where it would post `chord` for a builtin hit it checks `layoutChords`: a match posts `layoutStep` with the same `generation` and the snapshot, anything else posts `chord` as today. A layout chord that completes or continues a custom sequence never becomes a `layoutStep`.

**The host drops a stale step.** `XtermTerminal.HandleMessage` raises `LayoutStepRequested` only when the message's `generation` equals `XtermPage.HotkeyGeneration`.

**A paste is reported before its data.** The page posts `{type:"pasted", paneId}` before the `data` of a paste, on every path it pastes by: `agterm.paste`, the textarea `paste` event, right-click and middle-click paste, and the key it sends to PSReadLine's Paste function. `XtermTerminal` raises `Pasted`, and the pane runs `Input.Sequenced(journal.Clear)`. `Clear` also drops the pending keystroke, so a key that produced no data cannot explain a pasted character. Without this a paste of one character after such a key is recorded as that key, the screen check passes, and a step rewrites pasted text.

**Everything that touches the journal runs under the `PaneInput` gate, in message order:**
- `KeyTyped` -> `Input.Sequenced(journal.Keystroke)`.
- `PaneInput.TypedWritten` -> `journal.Data`.
- `ExternalWritten`, `WriteFailed`, `BufferChanged` (both directions) and the end of the pane's process -> `journal.Clear`, the last two through `Input.Sequenced`.
- A step runs inside `HandleMessage`, on the thread that handles `data`, through `Input.Atomic`: read the layouts and `Active()`, call `LayoutConversion.Step`, return `ToPtyInput()`. The three outcomes of `Atomic`:
  - `Nothing` (the step returned null: the screen check failed or there is nothing to convert): the journal stays as it is, so a second press after the screen caught up converts the word.
  - `Failed`: the journal is already cleared by `WriteFailed`, and the layout is left alone.
  - `Written`: the switch and its confirmation run in the `written` callback of `Atomic`, under the gate, so a `session.type` or the end of the process cannot clear the series between the write and the confirmation. In the callback, when `ActivateLayoutId` is set: call `IKeyboardLayouts.Activate(id)`; if it returned true and `Active()` read in the next statement has `Id` equal to `id`, call `LayoutConversion.SwitchConfirmed` with that value. When `RestoreProfile` is set: call `IKeyboardLayouts.ActivateProfile(profile)`. Nothing about the layout happens after `Atomic` returns.
- While the alternate buffer is active a step writes nothing.

- [x] **Step 1: Failing tests** with a fake `IKeyboardLayouts` and a recording pty writer:

```
typed g,h,b,d,t,n; LayoutStepRequested(Convert, ("❯ ghbdtn", false)) -> pty got 6 DEL + "привет"; Activate("00000419") called once
a step then a typed key "x": the pty got the replacement before "x"
the writer returns false for the step -> journal empty, Activate never called, a second step writes nothing   (Review Focus 4)
a key press with no data (KeyTyped g), then Pasted, then data "g", line "❯ g" -> a step writes nothing
live, in XtermPageLiveTests: each paste path posts `pasted` before the `data` of the paste
a step with a stale snapshot ("❯ ghbd") -> nothing written, WriteFailed not raised; the same step with "❯ ghbdtn" -> 6 DEL + "привет"
the fake's Activate returns true and Active() then reads the target -> a full revert calls ActivateProfile with the profile that was active before the series (en-GB, not en-US, when both are installed)
the fake's Activate returns false, then the fake's Active() reads the target (the user chose it) -> a full revert restores the text and calls neither Activate nor ActivateProfile
the fake's Activate returns true but Active() still reads the old layout -> the same: text only
session.type from another thread starts while the step's write is in progress (a blocking fake writer) -> Activate and SwitchConfirmed ran before the journal was cleared; after the clear a revert does nothing
session.type after typing and before the step -> the step writes nothing
KeyTyped("KeyG","g"), then session.type "zz" from another thread, then data "g" -> journal empty, the step writes nothing
BufferChanged(true), typed "dd", BufferChanged(false), then a step on the normal screen -> nothing written
a step while the alternate buffer is active -> nothing written
the pane's process ends -> journal empty
the fake's Installed() returns one more layout on the second series -> the second series uses it (Review Focus 5)
a layoutStep message whose generation is not HotkeyGeneration -> LayoutStepRequested is not raised
```

- [x] **Step 2: Live tests** in `XtermPageLiveTests.cs`:
  - `A_key_pressed_right_after_the_layout_chord_reaches_the_pty_after_the_replacement` (Review Focus 1): publish a manifest with `layoutChords` for `pause`, feed `❯ ` as output, dispatch `g h b d t n` and feed the same letters back as output, then dispatch `Pause` and `x` in one script call. The recorded pty writes end with 6 DEL, `привет`, `x`, in that order. This proves the order of bytes, not the layout `x` is typed in (Task 4.2 and manual check 8).
  - `A_layout_chord_that_completes_a_custom_sequence_runs_the_custom_command`: the manifest has a custom command on `ctrl+a > l` and `convert_layout` rebound to `l`. Dispatch `ctrl+a`, then `l`: one `customHotkey` message, no `layoutStep`. Dispatch `l` alone: one `layoutStep`.
  - `A_layout_chord_in_a_zoomed_pane_follows_the_zoom_passthrough`: with the pane zoomed and the chord in the zoom passthrough list, the key goes to the terminal and no `layoutStep` is posted.
  - `Leaving_the_alternate_screen_posts_a_buffer_change`: feed `\u001b[?1049h` then `\u001b[?1049l`; two `bufferChanged` messages, `alternate` true then false.
- [x] **Steps 3-5: fail, implement, pass.**

### Task 5.2: the two builtin actions

**Files:**
- Modify: `src/AgTerm.Core/Keymap/BuiltinAction.cs`, `WindowsDefaultChords.cs`, `KeybindingsCatalog.cs`
- Modify: `src/AgTerm.App/WindowCommandRouter.cs`, `MainWindow.xaml.cs` (handler table near 1149, manifest publishing), `QuickTerminalWindow.cs` (its action switch near 311), `ModalWindowChrome.cs`, `WindowPaletteActions.cs` where they enumerate actions
- Modify: `parity/windows-only.json` (new `keymapActions` section), `tests/AgTerm.Core.Tests/TestSupport/ParitySurface.cs`
- Test: `tests/AgTerm.Core.Tests/Keymap/BuiltinActionTests.cs`, `WindowsDefaultChordTests.cs`, `KeybindingsCatalogTests.cs`, `tests/AgTerm.Core.Tests/Protocol/WindowsOnlySurfaceTests.cs`

**Interfaces:**
- Produces: `BuiltinAction.ConvertLayout` (`convert_layout`), `BuiltinAction.RevertLayout` (`revert_layout`); `DefaultChord()` is `null` for both (the parity surface has no chord for them); `WindowsDefaultChords.For` gives `pause` and `shift+pause`; catalog names "Convert Layout of Last Word" and "Revert Layout Conversion".

- [x] **Step 1: Failing tests.** `ActionSetMatchesParitySurface` expects the pin, the adopted actions and the `keymapActions` of `windows-only.json`. `WindowsOnlySurfaceTests`: both names are absent from `docs/upstream/surface-v0.40.0.json`. `ShippedDefaultsAreAllDistinct` still holds. A `map alt+l convert_layout` line parses and overrides the default.
- [x] **Step 2: Fail. Step 3: Implement.** The window handlers for the two actions do nothing and report handled: a step needs the page's snapshot, so it runs only from `layoutStep`. The manifest's `layoutChords` are the effective chords of the two actions after user `map` lines, taken from the same resolved keymap as `builtinSingles` and published under the same generation.
- [x] **Step 4: Pass.**

### Task 5.3: notes, skill, manual checks

**Files:** `docs/PLATFORM-NOTES.md`, `plugins/agterm/skills/agterm/SKILL.md`, `reference.md` (the count "41 built-in actions" changes), plugin versions, `tests/AgTerm.Cli.Tests/SkillTextTests.cs`.

- [x] **Step 1: Failing `SkillTextTests`**: the skill names `convert_layout` and `revert_layout`.
- [x] **Step 2: Write.** PLATFORM-NOTES: what the actions do, that they run only from a chord, that the screen check is a heuristic, the two supported Claude Code scenarios, shell lines not supported yet, the wrapped-line limit, what manual checks 2 and 8 showed about the layout switch, and that a full revert restores an ordinary keyboard layout exactly but an input method only as far as its handle identifies it.
- [x] **Step 3: Manual checks in an isolated instance** (`AGTERM_STATE_DIR` and `WEBVIEW2_USER_DATA_FOLDER` set to scratch folders), with a real keyboard. Record each result in the PR description:
  1. Claude Code idle: type `ghbdtn`, Pause gives `привет`, the system layout is Russian.
  2. Phrase: `ghbdtn vbh rfr ltkf`, four presses, then Shift+Pause four times returns the text and the English layout. This is the first run of the switch on the app's own UI thread. If the English layout does not come back, the switch was not confirmed there: record it, and PLATFORM-NOTES says a full revert restores the text only.
  3. Claude Code while it works on a prompt: the same as 1.
  4. `?` on an empty prompt, then Pause: nothing changes.
  5. A word after Left arrow: nothing changes.
  6. The page reports `code` `Pause` for the real key (spec check 7); note the value.
  7. pwsh line: Pause does nothing.
  8. Type `ghbdtn`, press Pause and at once type `vbh` as fast as the hands allow, ten times. Note how often the first letter after Pause arrives in the old layout. If it does, PLATFORM-NOTES says so.
  9. In Claude Code open an editor on the alternate screen (`vim` from a `!` command), type there, leave, press Pause: nothing changes.
- [x] **Step 4: All suites pass; bump versions; commit; PR.**

---

## Part 6 (PR): the setting and its Settings control

### Task 6.1: `layoutConversionPair`

**Files:**
- Modify: `src/AgTerm.Core/Model/AppSettings.cs`, `SettingsEditor.cs` (as `copyOnSelect`, lines 101 and 140), `parity/windows-only.json` (`settings`)
- Modify: `src/AgTerm.Xterm` where panes are created, to pass the pair into `TerminalPane`
- Test: `tests/AgTerm.Core.Tests/Model/` settings tests, `WindowsOnlySurfaceTests.cs`

**Interfaces:**
- Produces: `AppSettings.LayoutConversionPair : IReadOnlyList<string>?` (JSON `layoutConversionPair`, omitted when null); `EffectiveLayoutConversionPair()` returns null unless the value is two different eight-hex-digit strings.

- [x] **Step 1: Failing tests.** Round trip keeps `["00000409","00000419"]`; an absent key stays absent on save; one element, three elements, equal elements and a non-hex string give `null` from `EffectiveLayoutConversionPair()`; a reload applies a changed pair to open panes without a restart.
- [x] **Steps 2-4.**

### Task 6.2: the Settings control

**Files:** `src/AgTerm.App/SettingsWindow.cs` (General tab), a small view model in `src/AgTerm.Xterm` or `AgTerm.Core` for the choice.

**Interfaces:**
- Consumes: `IKeyboardLayouts.InstalledInfo()`.
- Produces: `LayoutPairChoice` with `IsAutomatic`, `First`, `Second`, `Options`, and `ToSetting() : IReadOnlyList<string>?`.

- [x] **Step 1: Failing tests** for `LayoutPairChoice`: a saved pair of installed layouts shows as that pair; a saved layout that is not installed shows as Automatic; Automatic gives `null`; picking the layout already in the other list swaps the two; with fewer than two installed layouts the pair choice is disabled.
- [x] **Step 2: Fail. Step 3: Implement the model, then the control**: a radio choice Automatic / Pair and two combo boxes with `DisplayName`.
- [ ] **Step 4: Manual check**: change the pair in Settings, see `settings.json`, convert a word with three layouts installed.
- [x] **Step 5: Skill and PLATFORM-NOTES** describe the setting; plugin and app versions; move this plan and the design to `docs/plans/completed/`; commit; PR.

---

## After the plan

The second step from the spec, shell lines (win32-input-mode records in the journal, PSReadLine and cmd), is not in this plan. It gets its own design note when the first version is in use.
