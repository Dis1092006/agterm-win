namespace AgTerm.Core.Input;

public static class LayoutPairChooser
{
    /// <summary>configured: two KLIDs from settings, or null. Null result: the word is not converted.</summary>
    public static LayoutPair? Choose(IReadOnlyList<ILayoutTable> installed, IReadOnlyList<string>? configured, IReadOnlyList<KeyEntry> word)
    {
        if (installed.Count < 2)
        {
            return null;
        }
        return ConfiguredPair(installed, configured) ?? AutomaticPair(installed, word);
    }

    private static LayoutPair? ConfiguredPair(IReadOnlyList<ILayoutTable> installed, IReadOnlyList<string>? configured)
    {
        if (configured is not { Count: 2 })
        {
            return null;
        }
        var a = Find(installed, configured[0]);
        var b = Find(installed, configured[1]);
        return a is null || b is null || ReferenceEquals(a, b) ? null : new LayoutPair(a, b);
    }

    private static ILayoutTable? Find(IReadOnlyList<ILayoutTable> installed, string klid) =>
        installed.FirstOrDefault(t => string.Equals(t.Id, klid, StringComparison.OrdinalIgnoreCase));

    private static LayoutPair? AutomaticPair(IReadOnlyList<ILayoutTable> installed, IReadOnlyList<KeyEntry> word)
    {
        if (installed.Count == 2)
        {
            return new LayoutPair(installed[0], installed[1]);
        }
        var source = IndexOfFirstExplaining(installed, word);
        if (source < 0)
        {
            return null;
        }
        return new LayoutPair(installed[source], installed[(source + 1) % installed.Count]);
    }

    private static int IndexOfFirstExplaining(IReadOnlyList<ILayoutTable> installed, IReadOnlyList<KeyEntry> word)
    {
        for (var i = 0; i < installed.Count; i++)
        {
            if (word.All(entry => LayoutConverter.Explains(installed[i], entry)))
            {
                return i;
            }
        }
        return -1;
    }
}
