using System.Text.Json.Serialization;
using AgTerm.Core.Keymap;
using AgTerm.Core.Model;

namespace AgTerm.Core.Protocol;

/// <summary>One rebindable built-in and the Windows chords the keymap resolves it to: the one the menu
/// shows, and in alternates every other one, a leader sequence joined with '&gt;'.</summary>
public sealed record ControlKeymapAction
{
    [JsonPropertyName("action")]
    public required string Action { get; init; }

    [JsonPropertyName("chord")]
    public string? Chord { get; init; }

    [JsonPropertyName("alternates")]
    public string[]? Alternates { get; init; }

    [JsonPropertyName("overridden")]
    public bool? Overridden { get; init; }

    /// <summary>True when the map line carried --repeat and kept a leader sequence; omitted otherwise.</summary>
    [JsonPropertyName("repeats")]
    public bool? Repeats { get; init; }
}

public sealed record ControlKeymapCommand
{
    [JsonPropertyName("name")]
    public required string Name { get; init; }

    [JsonPropertyName("shortcut")]
    public string? Shortcut { get; init; }

    // Upstream encodes errorHud and errorPosition as non-optional fields, so both are written even
    // at their defaults.
    [JsonPropertyName("errorHud")]
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public bool ErrorHud { get; init; }

    [JsonPropertyName("errorPosition")]
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public string ErrorPosition { get; init; } = HudPositions.Wire(HudPositions.Default);

    [JsonPropertyName("errorPane")]
    public string? ErrorPane { get; init; }

    // Upstream encodes this as a non-optional Bool, so it is written even when false.
    [JsonPropertyName("repeats")]
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public bool Repeats { get; init; }
}

public sealed record ControlKeymapDiagnostic
{
    [JsonPropertyName("line")]
    public required int Line { get; init; }

    [JsonPropertyName("message")]
    public required string Message { get; init; }
}

/// <summary>The keymap.list payload.</summary>
public sealed record ControlKeymap
{
    [JsonPropertyName("path")]
    public required string Path { get; init; }

    [JsonPropertyName("actions")]
    public required ControlKeymapAction[] Actions { get; init; }

    [JsonPropertyName("commands")]
    public required ControlKeymapCommand[] Commands { get; init; }

    [JsonPropertyName("diagnostics")]
    public required ControlKeymapDiagnostic[] Diagnostics { get; init; }
}

public static class ControlKeymapProjection
{
    public static ControlKeymap Project(Keymap.Keymap keymap, IReadOnlyList<KeymapDiagnostic> parserDiagnostics, string path)
    {
        ArgumentNullException.ThrowIfNull(keymap);
        ArgumentNullException.ThrowIfNull(parserDiagnostics);

        return new ControlKeymap
        {
            Path = path,
            Actions = BuiltinActions.All.Select(action => ActionRow(keymap, action)).ToArray(),
            Commands = keymap.Commands
                .Select(c => new ControlKeymapCommand
                {
                    Name = c.Name,
                    Shortcut = c.Shortcut.Length == 0 ? null : c.Shortcut,
                    ErrorHud = c.ErrorHud,
                    ErrorPosition = HudPositions.Wire(c.ErrorPosition),
                    ErrorPane = c.ErrorPane is { } pane ? OverlayPanes.Wire(pane) : null,
                    Repeats = c.Repeats,
                })
                .ToArray(),
            Diagnostics = parserDiagnostics
                .Concat(WindowsChordShadowing.Diagnostics(keymap))
                .Select(d => new ControlKeymapDiagnostic { Line = d.Line, Message = d.Message })
                .ToArray(),
        };
    }

    private static ControlKeymapAction ActionRow(Keymap.Keymap keymap, BuiltinAction action)
    {
        var resolved = keymap.EquivalentFor(action);
        var alternates = keymap.SequencesFor(action)
            .Select(sequence => WindowsChordShadowing.Spelling(sequence.Select(WindowsChordDecoder.Effective)))
            .ToArray();
        return new ControlKeymapAction
        {
            Action = action.WireName(),
            Chord = resolved is null ? null : WindowsChordShadowing.Spelling(WindowsChordDecoder.Effective(resolved.Value)),
            Alternates = alternates.Length == 0 ? null : alternates,
            Overridden = MovedFromShipped(resolved, WindowsDefaultChords.ShippedFor(action)) ? true : null,
            Repeats = keymap.BuiltinRepeating.Contains(action) ? true : null,
        };
    }

    private static bool MovedFromShipped(Chord? resolved, Chord? shipped)
    {
        if (resolved is null || shipped is null)
        {
            return resolved is null != shipped is null;
        }

        return WindowsChordDecoder.Effective(resolved.Value) != WindowsChordDecoder.Effective(shipped.Value);
    }
}
