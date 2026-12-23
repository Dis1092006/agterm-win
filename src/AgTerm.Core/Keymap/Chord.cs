namespace AgTerm.Core.Keymap;

/// <summary>The keyboard modifier flags a chord may require, host-free. The parser recognizes the
/// modifier words ctrl/control, cmd/command, opt/option/alt, and shift.</summary>
[Flags]
public enum Modifiers
{
    None = 0,
    Control = 1 << 0,
    Command = 1 << 1,
    Option = 1 << 2,
    Shift = 1 << 3,
}

/// <summary>
/// A single key press: zero or more modifiers plus a base key (a lowercased single character or one
/// of the bindable named keys). Chords compose into a keybind sequence.
/// </summary>
public readonly record struct Chord(Modifiers Mods, string Key)
{
    /// <summary>The chord rendered back to kitty syntax (e.g. cmd+shift+e), the same form the user
    /// writes in keymap.conf. Modifiers are emitted in a fixed ctrl+cmd+opt+shift order so the
    /// round-trip is stable.</summary>
    public string DisplayString
    {
        get
        {
            var parts = new List<string>();
            if (Mods.HasFlag(Modifiers.Control)) parts.Add("ctrl");
            if (Mods.HasFlag(Modifiers.Command)) parts.Add("cmd");
            if (Mods.HasFlag(Modifiers.Option)) parts.Add("opt");
            if (Mods.HasFlag(Modifiers.Shift)) parts.Add("shift");
            parts.Add(Key);
            return string.Join("+", parts);
        }
    }

    /// <summary>The chord rendered as macOS menu glyphs (e.g. ⌘N, ⌃P): modifiers in the macOS order
    /// ⌃⌥⇧⌘, then the key (single letters uppercased, the named keys as their symbols). Kept for
    /// display parity with upstream palette hints.</summary>
    public string GlyphString
    {
        get
        {
            var s = "";
            if (Mods.HasFlag(Modifiers.Control)) s += "⌃";
            if (Mods.HasFlag(Modifiers.Option)) s += "⌥";
            if (Mods.HasFlag(Modifiers.Shift)) s += "⇧";
            if (Mods.HasFlag(Modifiers.Command)) s += "⌘";
            s += Key switch
            {
                "tab" => "⇥",
                "space" => "␣",
                "return" => "↩",
                "delete" => "⌫",
                "left" => "←",
                "right" => "→",
                "up" => "↑",
                "down" => "↓",
                _ => Key.Length == 1 || Keybinds.BindableFunctionKeys.Contains(Key) ? Key.ToUpperInvariant() : Key,
            };
            return s;
        }
    }

    /// <summary>Whether a shortcut outside the built-in single-chord path may begin with this chord: it
    /// needs a modifier, or a function key, which types no text.</summary>
    public bool CanStartShortcut => Mods != Modifiers.None || Keybinds.BindableFunctionKeys.Contains(Key);
}

/// <summary>What a keybind fires: a custom command by id, or a built-in action.</summary>
public readonly record struct KeybindTarget(Guid CommandId, BuiltinAction? Action)
{
    public static KeybindTarget Command(Guid id) => new(id, null);
    public static KeybindTarget Builtin(BuiltinAction action) => new(Guid.Empty, action);
}

/// <summary>One `|` alternative of a binding: the user's own spelling and what it parsed to.</summary>
public readonly record struct KeybindAlternative(string Raw, Chord[] Keybind);

/// <summary>Keybind parsing and conflict analysis (a keybind is an ordered chord sequence: length 1
/// is a simple chord, longer is a leader sequence like ctrl+a &gt; b).</summary>
public static class Keybinds
{
    /// <summary>The four arrow keys — a subset of the named keys with one extra rule: a built-in map
    /// may not bind a modifier-less arrow (an always-on key-equivalent on a bare arrow would swallow
    /// the key in the terminal, the palettes, and every text field at once). Declared before
    /// BindableNamedKeys, whose initializer folds it in.</summary>
    public static readonly IReadOnlySet<string> BindableArrowKeys =
        new HashSet<string> { "left", "right", "up", "down" };

    /// <summary>The base keys a chord may name beyond a single printable character — exactly the
    /// named keys the app-side runner can produce, so the parser rejects any other name. esc is
    /// reserved as the leader abort and is intentionally NOT bindable.</summary>
    public static readonly IReadOnlySet<string> BindableNamedKeys =
        new HashSet<string>(new[] { "tab", "space", "return", "delete", "pause" }.Concat(BindableArrowKeys));

    /// <summary>f1 to f20. A function key types no text, so it is the one kind of key that may start a
    /// monitor-bound shortcut without a modifier.</summary>
    public static readonly IReadOnlySet<string> BindableFunctionKeys =
        new HashSet<string>(Enumerable.Range(1, 20).Select(n => $"f{n}"));

    /// <summary>
    /// Whether a chord is owned by the app's always-on key monitors (not a menu equivalent), so a
    /// keybind that starts with it would dead-race the monitor and must be rejected. Mirrors the
    /// monitors' real predicates: the MRU switcher consumes Tab whenever Control is held with ANY
    /// other modifiers; the pane shortcuts consume 1/2 only when Control is the SOLE modifier.
    /// Windows adds Ctrl+Shift+F1, which opens Keyboard Shortcuts in every window before any other
    /// binding is looked up; keymap cmd is the same physical Ctrl.
    /// </summary>
    public static bool IsReservedMonitorChord(Chord chord)
    {
        if (chord.Mods.HasFlag(Modifiers.Control) && chord.Key == "tab") return true;
        if (chord.Mods == Modifiers.Control && chord.Key is "1" or "2") return true;
        if (chord.Key == "f1" && chord.Mods.HasFlag(Modifiers.Shift) && !chord.Mods.HasFlag(Modifiers.Option)
            && (chord.Mods & (Modifiers.Control | Modifiers.Command)) != 0) return true;
        return false;
    }

    /// <summary>
    /// Parse a keybind string, or null when it is empty, malformed, or names an unknown modifier.
    /// The grammar is chords separated by '&gt;', each chord a '+'-joined list of modifier words and a
    /// final base key, case-insensitive. The base key is a single printable character, one of the
    /// bindable named keys, or f1 to f20; any other multi-char word (esc, f21) is rejected.
    /// </summary>
    public static Chord[]? Parse(string s)
    {
        var chordStrings = s.Split('>');
        var keybind = new Chord[chordStrings.Length];
        for (var i = 0; i < chordStrings.Length; i++)
        {
            if (ParseChord(chordStrings[i]) is not { } chord) return null;
            keybind[i] = chord;
        }
        return keybind;
    }

    /// <summary>
    /// Parse a binding token of one or more keybinds separated by '|', without duplicates, or null when
    /// any of them is malformed. '|' binds looser than '&gt;', which binds looser than '+'.
    /// </summary>
    public static IReadOnlyList<KeybindAlternative>? ParseAlternatives(string token)
    {
        var alternatives = new List<KeybindAlternative>();
        foreach (var raw in token.Split('|'))
        {
            if (Parse(raw) is not { } keybind) return null;
            if (!alternatives.Exists(known => known.Keybind.SequenceEqual(keybind)))
                alternatives.Add(new KeybindAlternative(raw, keybind));
        }
        return alternatives;
    }

    /// <summary>Whether a token mixes a real keybind with a malformed one: a typo, not a shell line.</summary>
    public static bool HasMalformedAlternative(string token)
    {
        var parts = token.Split('|');
        return parts.Length > 1 && parts.Any(part => Parse(part) is null) && parts.Any(part => Parse(part) is not null);
    }

    /// <summary>A keybind in keymap.conf syntax: its chords joined with '&gt;'.</summary>
    public static string DisplayString(IReadOnlyList<Chord> keybind) =>
        string.Join('>', keybind.Select(chord => chord.DisplayString));

    /// <summary>A keybind as menu glyphs: its chords joined with '&gt;'.</summary>
    public static string GlyphString(IReadOnlyList<Chord> keybind) =>
        string.Join('>', keybind.Select(chord => chord.GlyphString));

    private static Chord? ParseChord(string s)
    {
        var tokens = s.Split('+').Select(t => t.Trim().ToLowerInvariant()).ToArray();
        if (tokens.Length == 0 || tokens.Any(t => t.Length == 0)) return null;

        var mods = Modifiers.None;
        string? key = null;
        foreach (var token in tokens)
        {
            if (ModifierFor(token) is { } mod)
            {
                mods |= mod;
                continue;
            }
            // a non-modifier token is the base key; only one is allowed per chord.
            if (key is not null) return null;
            key = token;
        }

        // the base key must be a single character or a named key the runner can produce.
        if (key is null || (key.Length != 1 && !BindableNamedKeys.Contains(key) && !BindableFunctionKeys.Contains(key)))
            return null;
        return new Chord(mods, key);
    }

    private static Modifiers? ModifierFor(string token) => token switch
    {
        "ctrl" or "control" => Modifiers.Control,
        "cmd" or "command" => Modifiers.Command,
        "opt" or "option" or "alt" => Modifiers.Option,
        "shift" => Modifiers.Shift,
        _ => null,
    };

    /// <summary>
    /// The pairs of binds, by index, that cannot both work: two binds conflict when one keybind is a prefix
    /// of the other (a duplicate is the equal-length case), because the shorter one fires, or has to wait,
    /// while the longer one is still being typed.
    /// </summary>
    public static IReadOnlyList<(int First, int Second)> Conflicts(IReadOnlyList<Chord[]> keybinds)
    {
        var conflicts = new List<(int, int)>();
        for (var i = 0; i < keybinds.Count; i++)
        for (var j = i + 1; j < keybinds.Count; j++)
        {
            if (IsPrefix(keybinds[i], keybinds[j])) conflicts.Add((i, j));
        }
        return conflicts;
    }

    /// <summary>Whether one keybind is a prefix of another (equal length counts). Order-independent:
    /// sorts the two by length itself.</summary>
    private static bool IsPrefix(Chord[] a, Chord[] b)
    {
        var (shorter, longer) = a.Length <= b.Length ? (a, b) : (b, a);
        return longer.Take(shorter.Length).SequenceEqual(shorter);
    }
}
