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
        var boundary = series?.Boundary ?? entries.Count;
        var (start, end) = WordBefore(entries, boundary);
        if (start == end)
        {
            return null;
        }

        var word = entries.Skip(start).Take(end - start).ToArray();
        var pair = LayoutPairChooser.Choose(installed, configuredPair, word);
        if (pair is null || !ScreenMatches(line, TextFrom(entries, start)))
        {
            return null;
        }

        var converted = ConvertWord(word, pair);
        if (converted is null)
        {
            return null;
        }

        var rewritten = converted.Entries.Concat(entries.Skip(end)).ToArray();
        var deleted = TextFrom(entries, start);
        var written = TextOf(rewritten);
        if (HasMultiCharGrapheme(deleted) || HasMultiCharGrapheme(written))
        {
            return null;
        }

        var result = new LayoutStepResult(entries.Count - start, written, null, null);

        var current = series ?? new Series(entries.ToArray(), active);
        var activate = series is null ? LayoutToActivate(converted.Targets, active?.Id) : null;
        current.RequestedLayoutId ??= activate;
        current.Boundary = start;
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
        var start = current.Boundary;
        if (!ScreenMatches(line, TextFrom(entries, start)))
        {
            return null;
        }

        var wordEnd = WordEndFrom(entries, start);
        var next = SkipSpaces(entries, wordEnd);
        var restored = current.Originals.Skip(start).Take(wordEnd - start).Concat(entries.Skip(wordEnd)).ToArray();
        var result = new LayoutStepResult(entries.Count - start, TextOf(restored), null, null);

        journal.ReplaceTail(start, restored);
        if (next < entries.Count)
        {
            current.Boundary = next;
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

    private static string? LayoutToActivate(IReadOnlyList<ILayoutTable> targets, string? activeLayoutId)
    {
        var ids = targets.Select(t => t.Id).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        return ids is [var only] && !SameLayout(only, activeLayoutId) ? only : null;
    }

    private static Converted? ConvertWord(IReadOnlyList<KeyEntry> word, LayoutPair pair)
    {
        var entries = new List<KeyEntry>(word.Count);
        var targets = new List<ILayoutTable>();
        foreach (var entry in word)
        {
            if (LayoutConverter.Convert(entry, pair) is not var (converted, target))
            {
                return null;
            }

            entries.Add(converted);
            if (target is not null)
            {
                targets.Add(target);
            }
        }

        return new Converted(entries, targets);
    }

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

    private static int WordEndFrom(IReadOnlyList<KeyEntry> entries, int start)
    {
        var end = start;
        while (end < entries.Count && !IsSpace(entries[end]))
        {
            end++;
        }

        return end;
    }

    private static int SkipSpaces(IReadOnlyList<KeyEntry> entries, int from)
    {
        var next = from;
        while (next < entries.Count && IsSpace(entries[next]))
        {
            next++;
        }

        return next;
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
    /// The text is judged after a preceding char, because a leading combining mark joins what stands before it on screen.
    /// </summary>
    private static bool HasMultiCharGrapheme(string text) =>
        new System.Globalization.StringInfo(PrecedingChar + text).LengthInTextElements != text.Length + 1;

    private static bool IsSpace(KeyEntry entry) => entry.Char == ' ';

    private static bool SameLayout(string a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static string TextFrom(IReadOnlyList<KeyEntry> entries, int start) => TextOf(entries.Skip(start));

    private static string TextOf(IEnumerable<KeyEntry> entries) => new(entries.Select(e => e.Char).ToArray());

    private sealed record Converted(IReadOnlyList<KeyEntry> Entries, IReadOnlyList<ILayoutTable> Targets);

    private sealed class Series(KeyEntry[] originals, ActiveLayout? activeBefore)
    {
        public KeyEntry[] Originals { get; } = originals;

        public ActiveLayout? ActiveBefore { get; } = activeBefore;

        public int Boundary { get; set; }

        public string? RequestedLayoutId { get; set; }

        public string? ConfirmedProfile { get; set; }
    }
}
