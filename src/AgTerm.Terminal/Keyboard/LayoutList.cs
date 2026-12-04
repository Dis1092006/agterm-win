namespace AgTerm.Terminal.Keyboard;

internal static class LayoutList
{
    /// <summary>The US keyboard installed under two languages has two handles and one KLID.</summary>
    public static IReadOnlyList<(nint Hkl, string Klid)> FirstPerKlid(IEnumerable<(nint Hkl, string Klid)> handles)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return handles.Where(h => seen.Add(h.Klid)).ToList();
    }

    public static string ChooseDisplayName(string? resolved, string? layoutText, string klid) =>
        new[] { resolved, layoutText }.FirstOrDefault(name => !string.IsNullOrWhiteSpace(name)) ?? klid;
}
