# Layout conversion: convert only the mistyped tail of a mixed word

This changes one rule of `2026-12-03-layout-conversion-design.md`, section "The pair of layouts": the paragraph that starts "A word can be mixed". The rest of that design holds.

## The case

The user types `регионов` in Russian, switches to English, types `/`, forgets to switch back and types `jhufybpfwbq`. The prompt holds `регионов/jhufybpfwbq`. The user presses Pause and expects `регионов/организаций`.

Before this change every key of the word went to the other layout of the pair, so the result was `htubjyjd.организаций`: the part that was right became wrong.

## The rule

A word is still a run of journal entries between spaces. The pair is chosen as before.

A word is mixed when it holds a key that only layout A explains and a key that only layout B explains. A key both layouts give the same character for (a digit, for example) shows no layout.

For a mixed word the step is the tail, not the word:

1. The tail is the keys at the end of the word typed in the layout of the last key that shows a layout. A key that shows no layout does not end the tail.
2. Characters at the start of the tail that are not letters as typed and would not be letters after the conversion are left out of the tail. With English and Russian `/` would become `.`, so it stays. `'` becomes `э`, so it is converted.
3. When step 2 leaves nothing, the whole word is the step, as for a word in one layout.

A word typed in one layout is converted whole, signs included: `ыкс.фпеукь` becomes `src/agterm`.

The journal already holds the key code, the Shift state and the character of each entry. That is enough to tell which layout of the pair typed it.

## Approaches

- **Tail of the last layout, signs at its start kept (chosen).** Gives `регионов/организаций`.
- **Tail of the last layout, every key converted.** Gives `регионов.организаций`: the slash was typed on purpose after the switch and is lost.
- **Signs split a word everywhere.** Breaks words whose letters sit on sign keys in the other layout: `,elen` (`будет`) would become `,удет`, and `ыкс.фпеукь` would become `src.agterm`.

The chosen rule assumes the mistake is in what was typed last. When the first part of the word is the wrong one (`jhufybpfwbq/регионов`), the step converts the second part. The old rule gave a wrong result there too, and the app has no way to know which part was meant.

## The series

- The step starts inside the word, so the series keeps its steps as ranges of the journal instead of one boundary. `revert_layout` takes the last range back.
- The next `convert_layout` converts all that is left of the word in one step, whatever layouts it holds: `регионов/` becomes `htubjyjd.`. The tail rule applies only to the first step in a word, so a word takes two presses at most.
- The screen check still reads from the start of the whole word: the character before the word must be a space or the word must start an unwrapped line. Only the keys of the step are deleted and written.
- The check for a character that joins the one before it reads the step together with the start of its word, because the first character of the step can join the untouched character left of it.
- The first step switches the system layout when every changed key of the step went to one layout. A mixed word now gets a switch, because its tail goes to one layout.

## Limit

With three or more installed layouts and no configured pair, the pair is the first layout that explains every character of the word and the one after it. No layout explains a mixed word, so it is not converted. This is unchanged.
