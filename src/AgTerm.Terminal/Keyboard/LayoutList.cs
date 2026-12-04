namespace AgTerm.Terminal.Keyboard;

internal static class LayoutList
{
    public static IReadOnlyList<LayoutHandle> Describe(IEnumerable<nint> hkls, Func<string, string?> layoutIdLookup) =>
        hkls.Select(hkl => Describe(hkl, layoutIdLookup)).ToList();

    /// <summary>No IMEs and one handle per KLID: input through an IME is outside the feature, and an IME must not take the place of a working layout in the automatic pair.</summary>
    public static IReadOnlyList<LayoutHandle> Selectable(IEnumerable<LayoutHandle> handles) =>
        FirstPerKlid(handles.Where(h => !InputMethods.IsImeHandle(h.Hkl)));

    /// <summary>Settings saves ids from this list, so an id that may change after a restart is left out.</summary>
    public static IReadOnlyList<LayoutHandle> Offered(IEnumerable<LayoutHandle> handles) =>
        handles.Where(h => h.IsKlid).ToList();

    public static nint? HandleForKlid(IEnumerable<LayoutHandle> handles, string klid) =>
        handles.Where(h => string.Equals(h.Klid, klid, StringComparison.OrdinalIgnoreCase)).Select(h => (nint?)h.Hkl).FirstOrDefault();

    /// <summary>Among the layouts the conversion tables come from: a profile dropped as an input method must not be the one that is switched to.</summary>
    public static nint? HandleForSelectableKlid(IEnumerable<LayoutHandle> handles, string klid) =>
        HandleForKlid(Selectable(handles), klid);

    public static nint? HandleForProfile(IEnumerable<LayoutHandle> handles, string profile) =>
        handles.Where(h => string.Equals(h.Profile, profile, StringComparison.OrdinalIgnoreCase)).Select(h => (nint?)h.Hkl).FirstOrDefault();
    /// <summary>The US keyboard installed under two languages has two handles and one KLID.</summary>
    public static IReadOnlyList<LayoutHandle> FirstPerKlid(IEnumerable<LayoutHandle> handles)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return handles.Where(h => seen.Add(h.Klid)).ToList();
    }

    public static string ChooseDisplayName(string? resolved, string? layoutText, string klid) =>
        new[] { resolved, layoutText }.FirstOrDefault(name => !string.IsNullOrWhiteSpace(name)) ?? klid;

    private static LayoutHandle Describe(nint hkl, Func<string, string?> layoutIdLookup)
    {
        var id = Klid.Resolve(unchecked((uint)hkl), layoutIdLookup);
        return new LayoutHandle(hkl, id.Value, id.IsKlid);
    }
}
