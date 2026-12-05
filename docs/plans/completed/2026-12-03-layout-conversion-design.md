# Convert the last typed words to the other keyboard layout

Design, 2026-12-03. Not started.

## Intent

A user types into a pane with the wrong keyboard layout active: `ghbdtn` where `привет` was meant, or the reverse. Today the fix is to delete the text, switch the layout and type it again. The feature replaces the text in place: a shortcut converts the last typed word to the other layout, and each further press converts one more word to the left.

The main case is the prompt of Claude Code, where the mistake is sometimes one word and sometimes a whole phrase. The first version supports the Claude Code prompt, while Claude Code is idle and while it works. PowerShell and cmd lines are a second step (see "Second step: shell lines"). In other programs the shortcut may work, without a promise.

## Goals

- One shortcut converts the last typed word. Each further press converts the next word to the left.
- The same shortcut with Shift takes the last step back.
- The direction is never chosen by the user. Each key goes to the layout it was not typed in.
- It works for any pair of installed Windows layouts where one key press gives one character (Russian, Ukrainian, Greek, Hebrew, English and so on). A user with two layouts configures nothing.
- A user with three or more layouts can name the pair, in the Settings window or in `settings.json`. Without it the automatic choice can pick the wrong target for them.
- After the first conversion in a series the system layout switches to the target one, so the next typed text is right.

## Non-goals

- Automatic detection of a wrong layout while typing.
- Converting text that was not typed in this pane since the last reset: pasted text (the page reports a paste before its data, and the journal is cleared), text recalled from history, text left of a moved cursor.
- Converting a selection.
- PowerShell and cmd lines in the first version.
- Layouts with dead keys or AltGr levels beyond plain keys, and IME input. A word that holds such a key is not converted (see "Keys that are not converted"). An input method is not a candidate for the pair: a layout whose language is Japanese, Chinese or Korean, or whose handle marks a legacy IME, is left out of the installed list.
- Parity with upstream. Upstream has no such feature.

## Anti-goals

- The feature should not delete or change text it did not type. This is not a guarantee, and the document does not claim one. The journal only proves which characters went to the pty, not what the program did with them. Before every step the app checks the screen (see "Screen check"), and when the check fails the shortcut does nothing. The check is a heuristic: the program can change its input mode after the screen was read (see "What the check cannot see").
- No sound, toast or HUD when the shortcut has nothing to do.

## Constraints

- The input line belongs to the program in the pty, not to the terminal. The app only sees what the user sends: `bridge.js` posts every passed keydown as `userKeystroke` (physical `code`, `key`, modifiers) and every chunk xterm encodes as `data` (`src/AgTerm.Xterm/Assets/bridge.js:3470`, `:3560`). Both arrive on one message channel in order. The order is lost after that: `TerminalPane` writes `data` to the pty at once (`TerminalPane.cs:64`), a builtin chord is queued on the dispatcher first (`MainWindow.xaml.cs:1642`), and `session.type` writes on its own. `ConPtySession.Write` locks one write, not a sequence.
- The only way to change the line is to write to the pty: DEL (`0x7f`) for each character to remove, then the new text.
- The keymap grammar allows a single printable character or `tab`, `space`, `return`, `delete` and the arrows as a base key (`Keybinds.BindableNamedKeys`). `Pause` and the F keys cannot be bound today. Upstream added F1 to F20 after the pin (#619, not taken yet).
- ConPTY turns on win32-input-mode for a shell. A typed key then reaches `data` as a key record (`ESC[71;34;103;1;0;1_`), not as the character. The pane suspends that mode while a program has pushed the kitty keyboard protocol, which Claude Code does (`bridge.js:3581`).
- `BuiltinAction` names are part of the parity contract. New actions are Windows-only and go into `parity/windows-only.json` and PLATFORM-NOTES.
- TDD. The logic lives where xUnit reaches it without UI.

## Approaches

1. **Keystroke journal in the host, static ЙЦУКЕН/QWERTY table.** The journal and the conversion are plain C# in `AgTerm.Core`. Simple, but it serves one pair of layouts.
2. **Keystroke journal in the host, layout tables read from Windows.** The same journal. The table for a layout is built with `ToUnicodeEx`, the list of layouts comes from `GetKeyboardLayoutList`. Any simple pair works without configuration. Costs one thin P/Invoke class and a live test. **Chosen**: the repository is going public, and the difference from approach 1 is only where the table comes from.
3. **Journal in `bridge.js`.** Closest to the keyboard, but the logic lands in JavaScript, where the project has no unit tests, and the browser does not know the other layout either.

Dropped earlier: reading the text from the screen at the cursor (the Claude Code prompt is drawn by the program, with a frame and wrapped lines, so the screen does not show where the typed text ends) and an external layout switcher (a separate program, not a feature of agterm-win).

## Design

### Journal

Each pane has a journal: an ordered list of entries `(code, shift, char)`, one per character the user typed and the pty received.

- A `userKeystroke` whose `key` is one character, with no Ctrl, Alt or Meta, is a candidate. The next `data` message of the pane must be exactly that character. Then the entry is appended.
- A `data` message `0x7f` that follows a Backspace keystroke removes the last entry. An empty journal stays empty.
- Any other `data` message clears the journal: arrows, Tab, Enter, Escape, a paste, mouse reports, a `session.type`, a Ctrl chord. So does a write to the pty that does not come from the keyboard, and the end of the pane's process.
- Focus reports (`CSI I`, `CSI O`) do not clear the journal. *(my call: switching to another window and back should not lose the journal)*
- The journal has a cap. *(my call: 1000 entries; older entries are dropped from the left)*
- The journal is in memory only. It is not persisted and not exposed on the wire.

### Conversion

A layout table answers: which character does this physical key give in this layout, with and without Shift.

For one entry and a pair of layouts A and B:

- the character equals A's and differs from B's: the entry becomes B's character;
- the character equals B's and differs from A's: it becomes A's character;
- both give the same character (digits, space): it stays.

This needs no knowledge of which layout was active, and it handles a layout switch in the middle of a word.

The pair is the configured one, or, with exactly two installed layouts, those two. With three or more and no setting: the first installed layout that explains every character of the word, and the next installed layout after it in the Windows order. If no installed layout explains the whole word, the word is not converted.

A word can be mixed: with English and Russian, `gр` becomes `пh`, one key goes to Russian and the other to English. Such a word has no target layout. It is converted, but the system layout is not switched for it.

### Keys that are not converted

If an entry's character matches neither layout of the pair (a dead key, an AltGr level, Caps Lock producing a case the table does not predict), the word that holds it is not converted and the step stops there: the shortcut does nothing for this word and does not go past it.

A step is also refused when the text it would delete or the text it would write holds a character that joins the one before it into one grapheme (a combining mark, as `d` `j` in Thai Kedmanee give `ก่`). The step sends one DEL per journal entry, and a line editor that deletes by grapheme would remove more than that. Both sides are checked, so a conversion whose revert would be unsafe does not happen either.

### The series: a boundary that moves by words

A word is a run of entries between spaces. Quotes, brackets and punctuation belong to the word, because they are keys too.

- **`convert_layout`** moves the boundary one word to the left. The app writes to the pty: one DEL for each entry from the start of that word to the end of the journal, then the text of those entries with the words right of the new boundary converted. Spaces between words are kept.
- **`revert_layout`** moves the boundary one word to the right: the leftmost converted word goes back to what was typed. Outside a series it does nothing.
- The first `convert_layout` of a series switches the system input layout to the layout the converted word went to, when every changed key of the word went to the same layout. Further steps leave it. When `revert_layout` brings the boundary back to the end, the input profile that was active before the series is restored, but only if the app saw the layout change as the direct result of the series' own request, and that profile is still the active one. The profile is the exact Windows handle, not the layout id: the US keyboard under en-GB goes back to en-GB, not to en-US. This holds for ordinary keyboard layouts. The handle does not identify a profile of a TSF input method, so when an input method was active before the series, the revert restores its handle and Windows chooses the profile. A request alone is not a change: if it failed and the user then chose the same layout by hand (Win+Space), or chose another one, the layout is left alone and only the text goes back. The app requests the switch with a synchronous call and reads the layout right after it. When the read shows the requested layout, the switch is confirmed as the series' own (check 8). When it does not, the switch is not confirmed and a full revert restores the text only.
- The journal entries are updated to the converted characters, so the journal still describes the line.
- Any typed key after a step ends the series. The next `convert_layout` starts from the new last word.
- With an empty journal, or when the boundary is at the first entry, `convert_layout` does nothing.

```
typed:            git commit -m "ghbdtn vbh|
convert_layout:   git commit -m "ghbdtn мир|
convert_layout:   git commit -m Эпривет мир|
revert_layout:    git commit -m "ghbdtn мир|
```

### When the actions do nothing

- The journal is empty, or the boundary is at the first entry.
- The pane shows the alternate screen (vim, less, htop). Keys typed there are commands, not text. Entering or leaving the alternate screen clears the journal. *(my call: Claude Code draws on the normal screen, so it is still covered)*

- The screen check fails.

### Screen check

The chord message from the page carries the text left of the cursor on the cursor's line, read in the page at the moment of the key press. The step runs only when:

- that text ends with the text of the word the step would replace, followed by everything the journal holds to the right of it;
- the character before the word on the screen is a space or a no-break space, or the word starts in the first column of a line that xterm does not mark as wrapped (`isWrapped`). In the first column of a wrapped line the text can be the tail of a word from the line above.

The screen alone decides where a word starts. The journal does not know it: after a reset or after the cap dropped entries, its first entries can be the tail of a longer word. The space of the prompt marker counts, so the first word of a fresh prompt is converted. Claude Code 2.1.336 draws a no-break space (U+00A0) after `❯`, so a no-break space counts as a space here:

```
open Claude Code, type ghbdtn:   ❯ ghbdtn|
Pause:                           ❯ привет|
```

This is what catches the cases the journal cannot see: a key the program took without inserting it (`?` and `!` on an empty Claude Code prompt), a prompt that does not echo, a symbol typed with AltGr in the middle of a word (`foo€xyz` leaves `xyz` in the journal, and the screen shows `€` before it), a word whose start the cap dropped. When the echo has not reached the screen yet, the check fails and the user presses again.

A word that wraps to the next screen line fails the check in the first version. *(my call)*

Not caught, and not measured: a program that wraps its own input line by drawing the next line itself, with an indent. xterm does not mark such a line as wrapped, and the indent is a space before the tail. If only the tail of a word broken that way is in the journal, the check takes it for a whole word.

The check depends on the program keeping the terminal cursor at the editing position. Claude Code does (spike 6). A program that parks the cursor elsewhere fails the check, and the actions do nothing in it.

### What the check cannot see

The screen is read at the key press, and the DELs reach the program a moment later. In between the program can stop editing the line while the screen still shows it: Claude Code can open a permission dialog. The check passes, and the dialog receives the DELs and the text. Only the editor could close this gap, with one operation that checks the line and replaces the text, and Claude Code has none. The same gap exists for every key the user types at that moment.

So the first version is supported in the scenarios tested by hand in Claude Code: the prompt while idle, and the prompt while Claude Code works. The plan lists them as manual checks. Elsewhere the actions run when the check passes, without a promise.

*(my call: the step is not cancelled when the pane received output after the screen was read. It would narrow the gap, but Claude Code repaints all the time while it works, and the shortcut would miss most presses exactly when the user types a prompt during a run.)*

### Order of writes to the pty

A pane has one ordered input path. Typed `data`, `session.type`, paste and the replacement all go through it. A step reads the journal, checks the screen text and writes the DELs and the new text as one unit on that path, with no other write in between. The chord is handled in the order it arrived among the pane's `data` messages, not on a later dispatcher turn. The page still picks the winner of a key press the way it does for every chord (an armed custom sequence, the zoom passthrough, the manifest generation); only a key that resolved to one of the two actions becomes a step.

Every change of the journal goes through the same path: a key press, a clear after `session.type`, a switch between the normal and the alternate screen, the end of the pane's process.

The write reports whether the pty took the text. If it did not, the journal is cleared and the system layout is not switched. A step that writes nothing, because the screen check failed, is not a failed write: the journal stays, and a second press after the screen caught up converts the word.

### Surface

- Two Windows-only builtin actions: `convert_layout` and `revert_layout`.
- Default chords: `pause` and `shift+pause` (the owner's choice). `pause` becomes a named key of the keymap grammar on Windows only: upstream does not have it, so it goes into `parity/windows-only.json` and PLATFORM-NOTES. This changes what a program in a pane receives. In legacy mode Pause sends nothing. In win32-input-mode (a shell) it sends a key record, and under the kitty keyboard protocol (Claude Code) it sends the functional key 57362, with Shift as `57362;2` (spike 4). With the default binding the program no longer gets either. A user who needs Pause in a program rebinds the actions with a `map` line, and so does a keyboard without Pause.
- Considered and dropped: `ctrl+f12` (clean for parity once #619 is taken, but the step back becomes a three-key chord for an action pressed several times in a row) and `alt+scrolllock` (Scroll Lock toggles system state on every press).
- The actions act on the focused pane and run only from their chords. `keymap run` runs custom commands only (`ControlDispatcher.cs:1052`) and is not changed. No wire command and no CLI flag: a call from the CLI would have no screen text from the key press.
- One Windows-only setting, `layoutConversionPair`: an array of two Windows keyboard layout identifiers, for example `["00000409", "00000419"]`. A language tag is not enough: `en-US` is both QWERTY and Dvorak. Absent means automatic. A value that does not name two installed layouts is ignored and the automatic choice is used. *(my call on the name)*
- The Settings window shows the setting (the owner's choice): a choice between Automatic and a pair, and for a pair two lists of the installed layouts by their Windows display names. Automatic saves the key as absent. The two lists cannot hold the same layout. A saved layout that is no longer installed shows as Automatic. *(my call: the General tab, next to the other input settings; the builder moves it if another tab fits better)*
- `parity/windows-only.json` gets the two actions and the setting. The file has no section for actions yet, so this adds one, and the parity tests learn to read it; PLATFORM-NOTES section "Windows-only extensions" describes the feature.
- The agent skill describes the two actions and the setting, and the plugin version goes up.

### Where the code lives

- `AgTerm.Core`: the journal, the word boundary, the conversion and the layout-table interface. Tested with fake tables.
- A host project with P/Invoke: the Windows layout source (`GetKeyboardLayoutList`, `ToUnicodeEx`, a map from DOM `code` to scan code) and the layout switch.
- `XtermTerminal` / `TerminalPane` / `LiveControlHost`: feed `userKeystroke` and `data` to the journal, route the two actions, write the result to the pty.

## Second step: shell lines

Not in the first version. In a shell the journal must decode win32-input-mode records: a press record carries the character, a release record is ignored, a Backspace record removes the last entry. It also needs its own check that PSReadLine and cmd edit the line correctly when DEL and text are written raw into ConPTY. In the first version every key record clears the journal, so the actions do nothing in a shell line.

## Checked before the plan

The facts the design depends on, with what was measured. Two parts are still open: the `windows-latest` runner in 3 and the `code` of a real Pause key in 7.

1. **Done, 2026-12-03, Claude Code 2.1.336.** Claude Code accepts a burst of DEL characters followed by text and edits its prompt as if typed: `session type` with 15 DEL and `мир как дела` turned `ghbdtn vbh rfrпривет q` into `ghbdtn мир как дела`. No pacing is needed. Measured through `session type`; the replacement must reach the pty the same way.
2. **Done, 2026-12-03, isolated instance of the published app.** While a pane has the keyboard focus, the focus window is a `Chrome_WidgetWin_0` window that belongs to the `agterm-win` process and its UI thread, not to a WebView2 process. `GetKeyboardLayout` of that thread reads the active layout. `PostMessage(focusWindow, WM_INPUTLANGCHANGEREQUEST, 0, hkl)` switches it: after a request for Russian the handle read `0x04190419` and the physical G key, sent with `SendInput` as a scan code, typed `п`; after a request for English it read `0x04090409` and the key typed `g`. The layout switch stays in the first version.
3. **Done locally, 2026-12-03; the runner itself is not measured.** `LoadKeyboardLayout` with `KLF_NOTELLSHELL` loaded US Dvorak, which is not installed for the user, and `ToUnicodeEx` answered its characters. The layout then appears in `GetKeyboardLayoutList` for the whole session until `UnloadKeyboardLayout`, so the app itself must never load a layout the user has not installed: it uses the handles Windows already holds. A test loads and unloads. If `windows-latest` refuses the load, the live test of the Windows layout source runs only where the layout exists.
4. **Done, 2026-12-03, throwaway live test on the vendored xterm.js.** After the sequences Claude Code sends (`CSI ? 9001 h`, `CSI > 5 u`, `CSI > 4 ; 2 m`) a synthetic keydown of `g`, Shift+`G` and Cyrillic `п` reached `data` as that character, and Backspace as `0x7f`. With only mode 9001 on, the same keys arrived as win32 key records (`ESC[71;34;103;1;0;1_`), which is the shell case of the second step.
5. **Done, 2026-12-03.** A layout is stored as its `KLID`. The handle maps to it without switching anything: for an ordinary layout the high word of the `HKL` is the language of the layout (`0x04190419` is `00000419`); for a variant the high word is `0xF000` plus the `Layout Id` value of its registry key (US Dvorak, `00010409`, has `Layout Id` `0002` and the handle `0xF0020409`). So US QWERTY (`0x04090409`) and US Dvorak differ in the handle and in the `KLID`, while both are `en-US`. The display name is the `Layout Display Name` value under `HKLM\SYSTEM\CurrentControlSet\Control\Keyboard Layouts\<KLID>`, resolved with `SHLoadIndirectString` (`US`, `Russian`), with `Layout Text` as the fallback. `HKCU\Keyboard Layout\Preload` lists the user's `KLID`s; `Substitutes` was empty on the test machine and is not measured.
6. **Done, 2026-12-03, Claude Code 2.1.336.** In the Claude Code prompt the terminal cursor follows the editing position. `surface cursor` answered column 22 with `❯ ghbdtn vbh rfrпривет` on screen (22 cells), 24 after two more characters, 21 after the replacement above and 18 after three Left arrows. Only the column was read; the row is taken to be the prompt line. The screen check stands.
7. **Done in part, 2026-12-03, same instance.** The page receives Pause and Shift+Pause as keydown events with `key` `Pause`, the second with `shiftKey` true. The keys were sent with `SendInput` by virtual key, which leaves `code` empty, so `code` `Pause` from a real keyboard is not measured. The chord match must not depend on `code` alone until it is.
8. **Done, 2026-12-04, isolated instance of the published app.** Requests came from another process to the focus window `Chrome_WidgetWin_0` of the `agterm-win` UI thread, three rounds in each direction (en to ru, ru to en), six requests per method. `PostMessageW(focus, WM_INPUTLANGCHANGEREQUEST, 0, hkl)`: `GetKeyboardLayout` of the thread read in the next statement still gave the old layout in 6 of 6, and the G key sent with `SendInput` by scan code with no delay typed the character of the new layout in 6 of 6, because the posted message is handled before the injected key; 700 ms later the layout read the new value. `SendMessageTimeoutW(focus, WM_INPUTLANGCHANGEREQUEST, 0, hkl, SMTO_ABORTIFHUNG, 2000 ms)`: the next read gave the new layout in 6 of 6, and the G key typed the new character in 6 of 6. Not measured: the same call made by the app on its own UI thread, where it is a direct call of the window procedure and not a message sent across threads; `ActivateKeyboardLayout` called directly on the UI thread; a physical key press racing the request. The app requests the switch with `SendMessageTimeout` and reads the layout in the next statement. The same window procedure handles the request on both paths, so the app expects the read to show the new layout; when it does not, the switch is not confirmed and a full revert restores the text only.

## Left to the builder

- The type names and the project for the P/Invoke class.
- How Caps Lock is read (from the produced character or from the key state).
- The exact reset list beyond the rule "any `data` that is not the expected character".
- The order of the PRs. A natural split: the `pause` key in the grammar; the ordered input path of a pane; Core logic; Windows layout source; wiring and actions with the skill and notes; the setting with its Settings control last.
