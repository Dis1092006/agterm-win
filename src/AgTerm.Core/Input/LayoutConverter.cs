namespace AgTerm.Core.Input;

public static class LayoutConverter
{
    /// <summary>The entry in the other layout of the pair and the layout it went to. Target is null when both layouts give the same character. The result is null when neither explains the entry.</summary>
    public static (KeyEntry Entry, ILayoutTable? Target)? Convert(KeyEntry entry, LayoutPair pair)
    {
        var inA = Explains(pair.A, entry);
        var inB = Explains(pair.B, entry);

        if (inA && inB)
        {
            return (entry, null);
        }
        if (inA)
        {
            return Moved(entry, pair.B);
        }
        if (inB)
        {
            return Moved(entry, pair.A);
        }
        return null;
    }

    internal static bool Explains(ILayoutTable table, KeyEntry entry) =>
        table.CharFor(entry.Code, entry.Shift) == entry.Char;

    private static (KeyEntry Entry, ILayoutTable? Target)? Moved(KeyEntry entry, ILayoutTable target)
    {
        var converted = target.CharFor(entry.Code, entry.Shift);
        if (converted is null)
        {
            return null;
        }
        return (entry with { Char = converted.Value }, target);
    }
}
