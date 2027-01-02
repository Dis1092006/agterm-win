namespace AgTerm.Core.Keymap;

/// <summary>
/// The parsed keymap: the built-in actions the user rebound (a menu chord, further alternatives, or
/// both), plus the custom commands defined in keymap.conf (each with a shortcut that may be empty —
/// palette-only — or hold several `|` alternatives, leader sequences included).
/// </summary>
public sealed class Keymap
{
    public Keymap(IReadOnlyDictionary<BuiltinAction, Chord> builtinOverrides, IReadOnlyList<CustomCommand> commands,
                  Chord? globalHotkey = null, IReadOnlySet<BuiltinAction>? unboundDefaults = null,
                  IReadOnlyDictionary<BuiltinAction, IReadOnlyList<Chord[]>>? builtinSequences = null,
                  IReadOnlySet<BuiltinAction>? builtinRepeating = null)
    {
        BuiltinOverrides = builtinOverrides;
        Commands = commands;
        GlobalHotkey = globalHotkey;
        UnboundDefaults = unboundDefaults ?? EmptyActions;
        BuiltinSequences = builtinSequences ?? EmptySequences;
        BuiltinRepeating = builtinRepeating ?? EmptyActions;
    }

    private static readonly IReadOnlyDictionary<BuiltinAction, IReadOnlyList<Chord[]>> EmptySequences =
        new Dictionary<BuiltinAction, IReadOnlyList<Chord[]>>();

    private static readonly IReadOnlySet<BuiltinAction> EmptyActions = new HashSet<BuiltinAction>();

    public IReadOnlyDictionary<BuiltinAction, Chord> BuiltinOverrides { get; }

    public IReadOnlyList<CustomCommand> Commands { get; }

    public Chord? GlobalHotkey { get; }

    /// <summary>Actions whose shipped default is off in this keymap: a `map` line binds them to
    /// something other than a menu chord, or an existing binding already holds their default (see
    /// <see cref="KeymapParser"/>). An override still binds them.</summary>
    public IReadOnlySet<BuiltinAction> UnboundDefaults { get; }

    /// <summary>The binds of each action beyond its menu chord, in file order: leader sequences and
    /// further single chords.</summary>
    public IReadOnlyDictionary<BuiltinAction, IReadOnlyList<Chord[]>> BuiltinSequences { get; }

    /// <summary>Actions whose `map` line carried --repeat and kept a leader sequence.</summary>
    public IReadOnlySet<BuiltinAction> BuiltinRepeating { get; }

    public IReadOnlyList<Chord[]> SequencesFor(BuiltinAction action) =>
        BuiltinSequences.TryGetValue(action, out var sequences) ? sequences : [];

    public static Keymap Empty { get; } =
        new(new Dictionary<BuiltinAction, Chord>(), Array.Empty<CustomCommand>());

    /// <summary>The active chord for a built-in action: the user override when one is present, else
    /// the Windows default, else the action's shipped default (null only for the keyless actions and
    /// the ones whose default the keymap vacated).
    /// See <see cref="WindowsDefaultChords"/> for why this platform has defaults of its own.</summary>
    public Chord? EquivalentFor(BuiltinAction action) =>
        BuiltinOverrides.TryGetValue(action, out var chord)
            ? chord
            : UnboundDefaults.Contains(action) ? null : WindowsDefaultChords.ShippedFor(action);

    /// <summary>The action's current shortcuts as a menu glyph string, the menu chord first, or null when
    /// the action has no shortcut at all.</summary>
    public string? GlyphHint(BuiltinAction action)
    {
        var hints = SequencesFor(action).Select(Keybinds.GlyphString);
        if (EquivalentFor(action) is { } chord) hints = hints.Prepend(chord.GlyphString);
        var text = string.Join(' ', hints);
        return text.Length == 0 ? null : text;
    }
}

/// <summary>A single problem found while parsing keymap.conf. Line is 1-based; 0 is reserved for a
/// whole-file or cross-section diagnostic that doesn't belong to a single line.</summary>
public readonly record struct KeymapDiagnostic(int Line, string Message);

/// <summary>
/// Host-free loader for the user keymap file. A missing file recovers as an empty keymap with no
/// diagnostics; an existing unreadable file recovers with a single line-0 diagnostic.
/// </summary>
public sealed class KeymapStore
{
    private readonly string _configDirectory;

    public KeymapStore(string configDirectory)
    {
        _configDirectory = configDirectory;
    }

    public string Path => System.IO.Path.Combine(_configDirectory, "keymap.conf");

    public (Keymap Keymap, List<KeymapDiagnostic> Diagnostics) Load()
    {
        try
        {
            return ParseFile(Path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException
                                      or System.Text.DecoderFallbackException)
        {
            if (!File.Exists(Path))
                return (Keymap.Empty, new List<KeymapDiagnostic>());
            return (Keymap.Empty, new List<KeymapDiagnostic>
            {
                new(0, $"could not read keymap.conf: {e.Message}"),
            });
        }
    }

    /// <summary>Reads and parses one keymap file. A missing, unreadable or non-UTF-8 file throws.</summary>
    public static (Keymap Keymap, List<KeymapDiagnostic> Diagnostics) ParseFile(string path)
    {
        // strict UTF-8 (no BOM sniffing, invalid bytes throw), matching Swift's
        // String(contentsOf:encoding:) — an unreadable file must fail, not silently decode with
        // replacement characters.
        var strictUtf8 = new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false,
            throwOnInvalidBytes: true);
        using var reader = new StreamReader(path, strictUtf8, detectEncodingFromByteOrderMarks: false);
        return KeymapParser.Parse(reader.ReadToEnd());
    }
}
