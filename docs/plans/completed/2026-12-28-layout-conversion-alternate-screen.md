# Layout conversion on the alternate screen

## Intent

Claude Code with `"tui": "fullscreen"` draws on the terminal's alternate screen. `convert_layout` and
`revert_layout` refuse every step there (`PaneLayoutConversion.RunStep` returns nothing while
`_alternateScreen` is set), so a user who keeps Claude Code in fullscreen has no layout conversion at all,
whatever key the action is bound to. The 2026-12-03 design excluded the alternate screen on the assumption
that only vim, less and htop live there and that Claude Code always draws on the normal screen. That
assumption no longer holds.

## Goals

- A step runs on the alternate screen under the same rules as on the normal screen: the typing journal and
  the screen check decide.
- Claude Code in fullscreen converts the prompt word as it does in the normal TUI. Seen in a live pane on
  2026-12-26 (Claude Code 2.1.358): the cursor sits right after `❯` and a no-break space, as the screen
  check expects.

## Non-goals

- No detection of the program in the pane, no new setting.
- No change to the journal rules: entering or leaving the alternate screen still empties the journal, so
  text typed on one screen never converts on the other.

## Approaches

1. **Allow the step on the alternate screen for every program** (chosen by the user). Delete the guard. The
   screen check is the protection it already is on the normal screen: vim in normal mode does not draw the
   typed keys at the cursor, and the less search line has `/` before the word, so both fail the check and
   nothing is written. vim in insert mode now converts, which is correct there. Risk: a program that draws
   the typed word after a space at the cursor and reads DEL as something other than erase.
2. Allow it only while Claude Code runs in the pane, by walking the pane's process tree on each press.
   Narrower, but more code, and Claude Code under node or a wrapper is easy to miss, which fails silently.
3. An opt-in setting. Safe by default, but one more switch to know about, and when on it is approach 1.

## Design

- `PaneLayoutConversion`: drop `_alternateScreen` and the guard in `RunStep`. `BufferChanged` keeps clearing
  the journal.
- Tests: `A_step_in_the_alternate_screen_writes_nothing` becomes a test that a word typed on the alternate
  screen converts; the journal-clearing tests stay.
- Docs: PLATFORM-NOTES "Layout conversion" (the alternate screen bullet and the supported scenarios), the
  skill (`SKILL.md`, `reference.md`) drops "on the alternate screen (vim, less)" from the cases that do
  nothing. App version and plugin version go up.

## Left to check by hand

- Claude Code fullscreen: `ghbdtn` + the bound key gives `привет`, revert brings it back, the layout switches.
  Confirmed by the user on 2026-12-28 with the pointer still.
- Whether mouse reports in fullscreen Claude Code reset the journal when the pointer moves over the pane.
  Confirmed by the user on 2026-12-28: they did. Added as Task 2.

## Plan

One task, one PR, executed inline.

**Review focus**
- A step on the alternate screen when the typed keys are not drawn at the cursor (vim normal mode) writes nothing: pinned by `A_step_on_the_alternate_screen_needs_the_word_on_screen`.
- Text typed on one screen never converts on the other: the existing `Typing_in_the_alternate_screen_does_not_come_back_to_the_normal_screen` and `Entering_the_alternate_screen_empties_the_journal` stay.

### Task 1: allow layout steps on the alternate screen

Files: `src/AgTerm.Xterm/PaneLayoutConversion.cs`, `tests/AgTerm.Xterm.Tests/TerminalPaneLayoutConversionTests.cs`,
`docs/PLATFORM-NOTES.md`, `plugins/agterm/skills/agterm/SKILL.md`, `plugins/agterm/skills/agterm/reference.md`,
`Directory.Build.props`, the three plugin version strings.

- [x] Replace `A_step_in_the_alternate_screen_writes_nothing` with `A_word_typed_on_the_alternate_screen_converts`:
      after `BufferChanged(true)`, `Type("ghbdtn")`, `Convert("❯ ghbdtn")` is `Written`, the last write is
      `Del6 + "привет"` and `_layouts.Calls` has `activate:00000419`. Add `A_step_on_the_alternate_screen_can_be_reverted`
      (convert, then `Revert("❯ привет")` is `Written` and writes six DEL + `ghbdtn`) and
      `A_step_on_the_alternate_screen_needs_the_word_on_screen` (`Convert("")` is `Nothing`, no new write).
- [x] Run `dotnet test tests/AgTerm.Xterm.Tests --filter FullyQualifiedName~TerminalPaneLayoutConversionTests`: the two step tests fail.
- [x] Remove `_alternateScreen` and the guard in `RunStep`; `BufferChanged` only clears the journal (its parameter stays).
- [x] Rerun the filter: all pass.
- [x] Update the docs and skill text, raise the app version (0.2.7 → 0.2.8) and the plugin version (0.1.102 → 0.1.103); run `AgTerm.Cli.Tests` (`SkillTextTests`).
- [x] Full build with `--no-incremental` and `dotnet test AgTerm.slnx -m:1`; commit.

### Task 2: a pointer move does not reset the journal

Files: `src/AgTerm.Core/Input/TypingJournal.cs`, `tests/AgTerm.Core.Tests/Input/TypingJournalTests.cs`, `docs/PLATFORM-NOTES.md`.

- [x] Tests: `A_pointer_move_without_a_button_changes_nothing` and `A_pointer_move_does_not_consume_the_pending_keystroke`
      for `ESC[<35;10;5M`, `ESC[<51;120;40M` and the default encoding of button 35; `Other_mouse_reports_empty_the_journal`
      for a press, a release, a left-button drag (`32`), the wheel (`64`) and an unterminated report. Watched the first two fail.
- [x] `TypingJournal.Data` skips a report whose button code has the motion bit 32, low bits 3 and is below 64, the way it
      skips focus reports: the pending keystroke stays.
- [x] PLATFORM-NOTES: the journal-reset bullet names the exception.
