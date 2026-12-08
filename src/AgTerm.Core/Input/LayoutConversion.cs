namespace AgTerm.Core.Input;

/// <summary>
/// The series of conversion steps over one pane's journal. Not thread-safe: the pane calls it under its input gate.
/// </summary>
public sealed class LayoutConversion
{
    private const string PrecedingChar = "a";

    private readonly TypingJournal journal;
    private Series? series;

    public LayoutConversion(TypingJournal journal)
    {
        this.journal = journal;
        journal.Changed += () => series = null;
    }

    /// <summary>Null: do nothing. installed and active are read by the caller at the key press.</summary>
    public LayoutStepResult? Step(LayoutStep step, LineSnapshot line, IReadOnlyList<ILayoutTable> installed,
        IReadOnlyList<string>? configuredPair, ActiveLayout? active) =>
        step == LayoutStep.Convert
            ? Convert(line, installed, configuredPair, active)
            : Revert(line, active);

    /// <summary>The caller read the system layout right after its request and it is the layout this series asked for.</summary>
    public void SwitchConfirmed(ActiveLayout now)
    {
        if (series is { RequestedLayoutId: { } requested } current && SameLayout(requested, now.Id))
        {
            current.ConfirmedProfile = now.Profile;
        }
    }

    private LayoutStepResult? Convert(LineSnapshot line, IReadOnlyList<ILayoutTable> installed,
        IReadOnlyList<string>? configuredPair, ActiveLayout? active)
    {
        var entries = journal.Entries;
        var boundary = series?.Steps.Peek().Start ?? entries.Count;
        var (wordStart, end) = WordBefore(entries, boundary);
        if (wordStart == end)
        {
            return null;
        }

        var word = entries.Skip(wordStart).Take(end - wordStart).ToArray();
        var pair = LayoutPairChooser.Choose(installed, configuredPair, word);
        if (pair is null || !ScreenMatches(line, TextFrom(entries, wordStart)))
        {
            return null;
        }

        var keys = ConvertWord(word, pair);
        if (keys is null)
        {
            return null;
        }

        // a word that an earlier step of the series split is finished in one press, however many layouts are left in it
        var resumesWord = series is not null && end == boundary;
        var mistyped = keys.Skip(resumesWord ? 0 : MistypedStart(word, keys)).ToArray();
        var start = end - mistyped.Length;
        var rewritten = mistyped.Select(k => k.Entry).Concat(entries.Skip(end)).ToArray();
        var untouched = TextOf(entries.Skip(wordStart).Take(start - wordStart));
        var written = TextOf(rewritten);
        if (HasMultiCharGrapheme(untouched, TextFrom(entries, start)) || HasMultiCharGrapheme(untouched, written))
        {
            return null;
        }

        var result = new LayoutStepResult(entries.Count - start, written, null, null);

        var current = series ?? new Series(entries.ToArray(), active);
        var activate = series is null ? LayoutToActivate(mistyped, active?.Id) : null;
        current.RequestedLayoutId ??= activate;
        current.Steps.Push((start, end));
        series = current;
        journal.ReplaceTail(start, rewritten);
        return result with { ActivateLayoutId = activate };
    }

    private LayoutStepResult? Revert(LineSnapshot line, ActiveLayout? active)
    {
        if (series is not { } current)
        {
            return null;
        }

        var entries = journal.Entries;
        var (start, end) = current.Steps.Peek();
        if (!ScreenMatches(line, TextFrom(entries, WordStartBefore(entries, start))))
        {
            return null;
        }

        var restored = current.Originals.Skip(start).Take(end - start).Concat(entries.Skip(end)).ToArray();
        var result = new LayoutStepResult(entries.Count - start, TextOf(restored), null, null);

        journal.ReplaceTail(start, restored);
        current.Steps.Pop();
        if (current.Steps.Count > 0)
        {
            return result;
        }

        series = null;
        return result with { RestoreProfile = ProfileBeforeSeries(current, active) };
    }

    /// <summary>Compared by profile, not by layout: another profile of the same layout is a choice of the user that a restore must not undo.</summary>
    private static string? ProfileBeforeSeries(Series finished, ActiveLayout? active) =>
        finished.ConfirmedProfile is { } confirmed && SameLayout(confirmed, active?.Profile)
            ? finished.ActiveBefore?.Profile
            : null;

    private static string? LayoutToActivate(IReadOnlyList<ConvertedKey> keys, string? activeLayoutId)
    {
        var ids = keys.Where(k => k.Target is not null).Select(k => k.Target!.Id)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        return ids is [var only] && !SameLayout(only, activeLayoutId) ? only : null;
    }

    private static ConvertedKey[]? ConvertWord(IReadOnlyList<KeyEntry> word, LayoutPair pair)
    {
        var keys = new ConvertedKey[word.Count];
        for (var i = 0; i < word.Count; i++)
        {
            if (LayoutConverter.Convert(word[i], pair) is not var (converted, target))
            {
                return null;
            }

            keys[i] = new ConvertedKey(converted, target);
        }

        return keys;
    }

    /// <summary>
    /// A word typed in both layouts was right until the user forgot to switch back, so only its tail is the
    /// mistake: the keys typed in the layout of the last key. A sign at the start of that tail that is a sign in
    /// both layouts (a slash between two names) was typed on purpose after the switch, so it stays.
    /// Zero when the word is in one layout, or when nothing but such signs is left: then the whole word is the step.
    /// </summary>
    private static int MistypedStart(IReadOnlyList<KeyEntry> word, IReadOnlyList<ConvertedKey> keys)
    {
        var last = keys.LastOrDefault(k => k.Target is not null)?.Target;
        if (last is null || keys.All(k => InLayoutOf(k, last)))
        {
            return 0;
        }

        var start = keys.Count;
        while (InLayoutOf(keys[start - 1], last))
        {
            start--;
        }

        while (start < keys.Count && !char.IsLetter(word[start].Char) && !char.IsLetter(keys[start].Entry.Char))
        {
            start++;
        }

        return start == keys.Count ? 0 : start;
    }

    /// <summary>A key both layouts give the same has no target and does not show a layout switch.</summary>
    private static bool InLayoutOf(ConvertedKey key, ILayoutTable target) =>
        key.Target is null || ReferenceEquals(key.Target, target);

    private static (int Start, int End) WordBefore(IReadOnlyList<KeyEntry> entries, int boundary)
    {
        var end = boundary;
        while (end > 0 && IsSpace(entries[end - 1]))
        {
            end--;
        }

        var start = end;
        while (start > 0 && !IsSpace(entries[start - 1]))
        {
            start--;
        }

        return (start, end);
    }

    private static int WordStartBefore(IReadOnlyList<KeyEntry> entries, int index)
    {
        var start = index;
        while (start > 0 && !IsSpace(entries[start - 1]))
        {
            start--;
        }

        return start;
    }

    /// <summary>
    /// The screen, not the journal, decides where a word starts: after a reset or after the cap dropped entries
    /// the first journal entries can be the tail of a longer word. In the first column of a wrapped line the text
    /// can be the tail of a word from the line above.
    /// </summary>
    private static bool ScreenMatches(LineSnapshot line, string replaced)
    {
        var screen = line.TextBeforeCursor;
        if (!screen.EndsWith(replaced, StringComparison.Ordinal))
        {
            return false;
        }

        var before = screen.Length - replaced.Length;
        return before == 0 ? !line.LineIsWrapped : IsSpaceOnScreen(screen[before - 1]);
    }

    /// <summary>Claude Code draws a no-break space after its prompt marker, so the first word of a prompt follows U+00A0.</summary>
    private static bool IsSpaceOnScreen(char c) => c is ' ' or '\u00A0';

    /// <summary>
    /// A line editor may delete a whole grapheme with one DEL, while the journal counts one DEL per char.
    /// Both sides are checked, so a conversion whose revert would be unsafe is never made.
    /// A step inside a word is judged after the untouched start of the word, because its first char can join the char
    /// left of it. A grapheme that lies whole in that start gets no DEL, so it does not count. A step at the start of
    /// a word is judged after a stand-in char, because a leading combining mark joins what stands before it on screen.
    /// </summary>
    private static bool HasMultiCharGrapheme(string untouched, string step)
    {
        var before = untouched.Length == 0 ? PrecedingChar : untouched;
        var graphemeStarts = System.Globalization.StringInfo.ParseCombiningCharacters(before + step);
        return graphemeStarts.Count(index => index >= before.Length) != step.Length;
    }

    private static bool IsSpace(KeyEntry entry) => entry.Char == ' ';

    private static bool SameLayout(string a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static string TextFrom(IReadOnlyList<KeyEntry> entries, int start) => TextOf(entries.Skip(start));

    private static string TextOf(IEnumerable<KeyEntry> entries) => new(entries.Select(e => e.Char).ToArray());

    /// <summary>Target is null when both layouts of the pair give the same character for the key.</summary>
    private sealed record ConvertedKey(KeyEntry Entry, ILayoutTable? Target);

    private sealed class Series(KeyEntry[] originals, ActiveLayout? activeBefore)
    {
        public KeyEntry[] Originals { get; } = originals;

        public ActiveLayout? ActiveBefore { get; } = activeBefore;

        /// <summary>The converted ranges of the journal, the last step on top. A step can be the tail of a word, so its start is not always a word start.</summary>
        public Stack<(int Start, int End)> Steps { get; } = new();

        public string? RequestedLayoutId { get; set; }

        public string? ConfirmedProfile { get; set; }
    }
}
