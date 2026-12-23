namespace AgTerm.Core.Keymap;

/// <summary>
/// Upstream's helpHint ("Dashboard (⌘⇧D)") for Windows: the physical chord that actually runs an
/// action on this platform, written the way Windows writes shortcuts ("Ctrl+Shift+D").
/// </summary>
public static class WindowsShortcutText
{
    public static string Format(PhysicalChord chord)
    {
        var parts = new List<string>(4);
        if (chord.Ctrl) parts.Add("Ctrl");
        if (chord.Alt) parts.Add("Alt");
        if (chord.Shift) parts.Add("Shift");
        parts.Add(chord.Key switch
        {
            "return" => "Enter",
            "delete" => "Backspace", // the macOS delete key is the one Windows calls Backspace
            "+" => "Plus",
            "-" => "Minus",
            { Length: 1 } key => key.ToUpperInvariant(),
            var key => char.ToUpperInvariant(key[0]) + key[1..],
        });
        return string.Join("+", parts);
    }

    /// <summary>A leader sequence, one key after another: "Ctrl+A > G".</summary>
    public static string Format(IEnumerable<PhysicalChord> chords) => string.Join(" > ", chords.Select(Format));

    /// <summary>The keys that run the action: its first binding that does not resolve to another action
    /// (the cmd and ctrl fold onto one Ctrl key), or null when it has none.</summary>
    public static string? For(Keymap keymap, BuiltinAction action)
    {
        var router = new HotkeyRouter(keymap);
        HotkeyManifest? manifest = null;
        return HotkeyRouter.BindsOf(keymap, action)
            .Where(chords => chords.Length == 1
                ? router.Handle(chords[0]) == action
                : (manifest ??= router.CreateManifest(0, _ => true)).BuiltinSequences.Any(sequence =>
                    sequence.Action == action.WireName() && sequence.Chords.SequenceEqual(chords)))
            .Select(Format)
            .FirstOrDefault();
    }

    public static string Hint(string text, Keymap keymap, BuiltinAction action) =>
        For(keymap, action) is { } shortcut ? $"{text} ({shortcut})" : text;
}
