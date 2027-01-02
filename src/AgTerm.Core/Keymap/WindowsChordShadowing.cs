namespace AgTerm.Core.Keymap;

/// <summary>
/// The effective Windows chords of every built-in action, and which of them lose to another action.
/// Lives in Core so the app's router and the keymap.list payload report the same text.
/// </summary>
public static class WindowsChordShadowing
{
    /// <summary>Everything a loaded keymap reports: the parser diagnostics, then the Windows chord ones.</summary>
    public static IEnumerable<KeymapDiagnostic> WithParserDiagnostics(
        Keymap keymap, IReadOnlyList<KeymapDiagnostic> parserDiagnostics) =>
        parserDiagnostics.Concat(Diagnostics(keymap));

    /// <summary>The conflicts between the default chords of actions the keymap does not bind, so the
    /// keymap file did not cause them.</summary>
    public static IEnumerable<KeymapDiagnostic> Inherited(Keymap keymap) =>
        Shadowed(Keymap.Empty)
            .Where(item => !keymap.BuiltinOverrides.ContainsKey(item.Action))
            .Select(item => item.Diagnostic);

    public static IReadOnlyList<KeymapDiagnostic> Diagnostics(Keymap keymap) =>
        Shadowed(keymap).Select(item => item.Diagnostic).ToArray();

    private static List<(BuiltinAction Action, KeymapDiagnostic Diagnostic)> Shadowed(Keymap keymap)
    {
        ArgumentNullException.ThrowIfNull(keymap);

        var grouped = new Dictionary<PhysicalChord, List<BuiltinAction>>();
        var physicalOrder = new List<PhysicalChord>();

        foreach (var action in BuiltinActions.All)
        {
            var active = keymap.EquivalentFor(action);
            if (active is null)
            {
                continue;
            }

            var physical = WindowsChordDecoder.Effective(active.Value);
            if (!grouped.TryGetValue(physical, out var actions))
            {
                actions = new List<BuiltinAction>();
                grouped[physical] = actions;
                physicalOrder.Add(physical);
            }

            actions.Add(action);
        }

        var hotkeys = new HotkeyRouter(keymap);
        var diagnostics = new List<(BuiltinAction Action, KeymapDiagnostic Diagnostic)>();

        foreach (var physical in physicalOrder)
        {
            var actions = grouped[physical];
            var winner = hotkeys.Handle(physical);
            if (winner is null)
            {
                continue;
            }

            var winnerAction = winner.Value;
            var physicalText = Spelling(physical);
            var winnerWire = winnerAction.WireName();

            foreach (var action in actions)
            {
                if (action == winnerAction)
                {
                    continue;
                }

                diagnostics.Add((action, new KeymapDiagnostic(
                    0,
                    $"effective Windows chord '{physicalText}' resolves to built-in '{winnerWire}'; built-in '{action.WireName()}' is shadowed")));
            }
        }

        foreach (var action in BuiltinActions.All)
        {
            foreach (var sequence in keymap.SequencesFor(action))
            {
                var first = WindowsChordDecoder.Effective(sequence[0]);
                if (hotkeys.Handle(first) is not { } winner || (winner == action && sequence.Length == 1)) continue;
                diagnostics.Add((action, new KeymapDiagnostic(
                    0,
                    $"effective Windows chord '{Spelling(first)}' resolves to built-in '{winner.WireName()}'; built-in '{action.WireName()}' chord '{Keybinds.DisplayString(sequence)}' is shadowed")));
            }
        }

        return diagnostics;
    }

    public static string Spelling(IEnumerable<PhysicalChord> chords) => string.Join('>', chords.Select(Spelling));

    public static string Spelling(PhysicalChord chord)
    {
        var parts = new List<string>(4);
        if (chord.Ctrl)
        {
            parts.Add("ctrl");
        }

        if (chord.Alt)
        {
            parts.Add("alt");
        }

        if (chord.Shift)
        {
            parts.Add("shift");
        }

        parts.Add(chord.Key.ToLowerInvariant());
        return string.Join("+", parts);
    }
}
