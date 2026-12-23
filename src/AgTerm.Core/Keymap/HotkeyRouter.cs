namespace AgTerm.Core.Keymap;

public sealed record CustomHotkeyBinding(
    Guid CommandId,
    IReadOnlyList<PhysicalChord> Chords,
    bool Repeats = false);

/// <summary>A leader sequence of a built-in action. LayoutStep is set for the two layout actions, whose
/// step the page answers with the text on the screen.</summary>
public sealed record BuiltinSequenceBinding(
    string Action,
    IReadOnlyList<PhysicalChord> Chords,
    string? LayoutStep = null,
    bool Repeats = false);

public sealed record HotkeyManifest(
    long Generation,
    int LeaderTimeoutMs,
    IReadOnlyList<PhysicalChord> BuiltinSingles,
    IReadOnlyList<CustomHotkeyBinding> CustomBindings,
    IReadOnlyList<LayoutChord>? LayoutChords = null)
{
    public IReadOnlyList<BuiltinSequenceBinding> BuiltinSequences { get; init; } = [];

    /// <summary>How long the prefix of a fired --repeat sequence stays live after its last key goes up.</summary>
    public int RepeatTimeoutMs { get; init; } = 500;
}

public sealed record CustomHotkeyEvent(
    string PaneId,
    Guid CommandId,
    long Generation,
    PhysicalChord Chord,
    bool Dashboard = false);

public sealed record BuiltinHotkeyEvent(
    string PaneId,
    long Generation,
    PhysicalChord Chord);

/// <summary>A finished leader sequence of a built-in action, by its keymap.conf name.</summary>
public sealed record BuiltinSequenceEvent(
    string PaneId,
    long Generation,
    string Action);

/// <summary>
/// Routes physical Windows presses to BuiltinAction fires: the active keymap's builtin single chords
/// (the menu chord and the single-chord alternatives) matched against the press's candidate
/// interpretations in WindowsChordDecoder priority order. It also projects the parsed custom-command
/// bindings and the leader sequences into an immutable page manifest; execution remains host-owned.
/// Host-free; the window's KeyDown and the terminal page's interception both feed this.
/// </summary>
public sealed class HotkeyRouter
{
    private readonly Dictionary<Chord, BuiltinAction> _binds = new();
    private readonly Keymap _keymap;

    public HotkeyRouter(Keymap keymap)
    {
        ArgumentNullException.ThrowIfNull(keymap);
        _keymap = keymap;
        foreach (var action in BuiltinActions.All)
        {
            if (keymap.EquivalentFor(action) is { } chord) _binds[chord] = action;
        }
        foreach (var (action, sequences) in keymap.BuiltinSequences)
        {
            foreach (var single in sequences.Where(sequence => sequence.Length == 1)) _binds.TryAdd(single[0], action);
        }
    }

    /// <summary>The action a press fires, or null when it belongs to the terminal/text field. The
    /// first candidate interpretation with a bind wins (the cmd-first collision rule).</summary>
    public BuiltinAction? Handle(PhysicalChord physical)
    {
        foreach (var candidate in WindowsChordDecoder.Candidates(physical))
        {
            if (_binds.TryGetValue(candidate, out var action)) return action;
        }
        return null;
    }

    /// <summary>The distinct physical chords the terminal page must intercept (keydown must NOT
    /// reach the shell, it must come back as a chord message). cmd/ctrl folds dedupe here.</summary>
    public IReadOnlyList<PhysicalChord> InterceptChords =>
        _binds.Keys.SelectMany(WindowsChordDecoder.Presses).Distinct().ToList();

    public HotkeyManifest CreateManifest(
        long generation,
        Func<BuiltinAction, bool> canExecute,
        int leaderTimeoutMs = 1500)
    {
        ArgumentNullException.ThrowIfNull(canExecute);
        if (generation < 0)
            throw new ArgumentOutOfRangeException(nameof(generation));
        if (leaderTimeoutMs <= 0)
            throw new ArgumentOutOfRangeException(nameof(leaderTimeoutMs));

        var executable = _binds.Where(pair => canExecute(pair.Value)).Select(pair => pair.Key).ToArray();
        var builtinSet = executable.Select(WindowsChordDecoder.Effective).ToHashSet();
        var customBindings = new List<CustomHotkeyBinding>();

        var taken = new List<IReadOnlyList<PhysicalChord>>();

        bool Take(IReadOnlyList<PhysicalChord> physical)
        {
            if (builtinSet.Contains(physical[0]) || taken.Exists(other => PrefixesOverlap(other, physical))) return false;
            taken.Add(physical);
            return true;
        }

        foreach (var command in _keymap.Commands)
        {
            foreach (var physical in ShortcutsOf(command))
            {
                if (Take(physical)) customBindings.Add(new CustomHotkeyBinding(
                    command.Id, physical, command.Repeats && physical.Length > 1));
            }
        }

        var sequences = new List<BuiltinSequenceBinding>();
        foreach (var action in BuiltinActions.All.Where(canExecute))
        {
            foreach (var sequence in _keymap.SequencesFor(action).Where(sequence => sequence.Length > 1))
            {
                var physical = Physical(sequence);
                if (Take(physical))
                {
                    sequences.Add(new BuiltinSequenceBinding(action.WireName(), physical, LayoutStepOf(action),
                        _keymap.BuiltinRepeating.Contains(action)));
                }
            }
        }

        // a press a chord only stands for (plus on the equals key) never takes one a longer binding names
        var customFirsts = taken.Select(chords => chords[0]).ToHashSet();
        var builtinSingles = builtinSet
            .Concat(executable
                .SelectMany(WindowsChordDecoder.Presses)
                .Where(press => !customFirsts.Contains(press)))
            .Distinct()
            .ToArray();

        return new HotkeyManifest(
            generation,
            leaderTimeoutMs,
            builtinSingles,
            customBindings.ToArray(),
            LayoutChordsOf(builtinSingles).ToArray())
        {
            BuiltinSequences = sequences.ToArray(),
        };
    }

    /// <summary>The physical keys of every alternative of a command's shortcut.</summary>
    public static IEnumerable<PhysicalChord[]> ShortcutsOf(CustomCommand command) =>
        string.IsNullOrWhiteSpace(command.Shortcut) ? []
            : (Keybinds.ParseAlternatives(command.Shortcut) ?? []).Select(alternative => Physical(alternative.Keybind));

    /// <summary>The physical keys of every binding of an action, the menu chord first.</summary>
    public static IEnumerable<PhysicalChord[]> BindsOf(Keymap keymap, BuiltinAction action)
    {
        var binds = keymap.SequencesFor(action).Select(Physical);
        return keymap.EquivalentFor(action) is { } chord ? binds.Prepend([WindowsChordDecoder.Effective(chord)]) : binds;
    }

    private static PhysicalChord[] Physical(Chord[] keybind) => Array.ConvertAll(keybind, WindowsChordDecoder.Effective);

    private static string? LayoutStepOf(BuiltinAction action) =>
        LayoutSteps.Where(layout => layout.Action == action).Select(layout => layout.Step).FirstOrDefault();

    /// <summary>The presses that fire a layout action, out of the builtin singles the page already
    /// intercepts: a keymap reload moves both lists together, and a press another action wins (cmd
    /// before ctrl on the same physical key) stays that action's.</summary>
    private IEnumerable<LayoutChord> LayoutChordsOf(IReadOnlyCollection<PhysicalChord> builtinSingles) =>
        from layout in LayoutSteps
        from bind in _binds
        where bind.Value == layout.Action
        from press in WindowsChordDecoder.Presses(bind.Key)
        where builtinSingles.Contains(press) && Handle(press) == layout.Action
        select new LayoutChord(press.Ctrl, press.Alt, press.Shift, press.Key, layout.Step);

    private static readonly (BuiltinAction Action, string Step)[] LayoutSteps =
    {
        (BuiltinAction.ConvertLayout, "convert"),
        (BuiltinAction.RevertLayout, "revert"),
    };

    internal static bool PrefixesOverlap(
        IReadOnlyList<PhysicalChord> first,
        IReadOnlyList<PhysicalChord> second)
    {
        var commonLength = Math.Min(first.Count, second.Count);
        for (var index = 0; index < commonLength; index++)
        {
            if (first[index] != second[index])
                return false;
        }

        return true;
    }
}
