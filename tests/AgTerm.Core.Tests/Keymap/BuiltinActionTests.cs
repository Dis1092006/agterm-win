using System.Text.Json;
using AgTerm.Core.Keymap;
using AgTerm.Core.Tests.TestSupport;

namespace AgTerm.Core.Tests.Keymap;

public class BuiltinActionTests
{
    // the pin's actions plus the ones parity/adopted.json takes from upstream, with upstream's chord;
    // a pin action listed under keymapChords moved to upstream's chord; the Windows-only actions have
    // no surface chord, their default lives in WindowsDefaultChords
    private static List<(string Wire, string? DefaultChord)> SurfaceActions()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Repo.File("parity/surface.json")));
        var pin = doc.RootElement.GetProperty("keymap").GetProperty("actions")
            .EnumerateArray()
            .Select(a => (a.GetProperty("wire").GetString()!,
                a.GetProperty("defaultChord").ValueKind == JsonValueKind.Null
                    ? null
                    : a.GetProperty("defaultChord").GetString()))
            .ToList();
        var upstream = ParitySurface.UpstreamKeymapActions().ToDictionary(a => a.Wire, a => a.DefaultChord);
        var moved = ParitySurface.Adopted("keymapChords").ToHashSet(StringComparer.Ordinal);
        var adopted = ParitySurface.Adopted("keymapActions").ToHashSet(StringComparer.Ordinal);
        return pin.Select(a => moved.Contains(a.Item1) ? (a.Item1, upstream[a.Item1]) : a)
            .Concat(ParitySurface.UpstreamKeymapActions().Where(a => adopted.Contains(a.Wire)))
            .Concat(ParitySurface.WindowsOnly("keymapActions").Select(wire => (wire, (string?)null))).ToList();
    }

    [Fact]
    public void EveryAdoptedChordMoveIsAPinActionUpstreamHas()
    {
        var pinWires = BuiltinActionsInPin();
        Assert.All(ParitySurface.Adopted("keymapChords"), wire =>
        {
            Assert.Contains(wire, pinWires);
            Assert.Contains(wire, ParitySurface.UpstreamKeymapActions().Select(a => a.Wire));
        });
    }

    private static HashSet<string> BuiltinActionsInPin()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Repo.File("parity/surface.json")));
        return doc.RootElement.GetProperty("keymap").GetProperty("actions").EnumerateArray()
            .Select(a => a.GetProperty("wire").GetString()!).ToHashSet(StringComparer.Ordinal);
    }

    [Fact]
    public void EveryAdoptedActionExistsUpstream()
    {
        var upstream = ParitySurface.UpstreamKeymapActions().Select(a => a.Wire).ToHashSet(StringComparer.Ordinal);
        Assert.All(ParitySurface.Adopted("keymapActions"), wire => Assert.Contains(wire, upstream));
    }

    [Fact]
    public void ActionSetMatchesParitySurface()
    {
        var expected = SurfaceActions().Select(a => a.Wire).OrderBy(w => w, StringComparer.Ordinal);
        var actual = BuiltinActions.All.Select(a => a.WireName()).OrderBy(w => w, StringComparer.Ordinal);
        Assert.Equal(expected, actual);
        Assert.Equal(57, BuiltinActions.All.Count);
    }

    // upstream 078c2829: File ▸ New Top-Level Session, keyless, listed right after new_session
    [Fact]
    public void New_root_session_is_adopted_from_upstream_and_ships_without_a_chord()
    {
        Assert.True(BuiltinActions.TryParse("new_root_session", out var action));
        Assert.Equal(BuiltinAction.NewRootSession, action);
        Assert.Null(action.DefaultChord());
        Assert.Null(WindowsDefaultChords.ShippedFor(action));
        Assert.Contains(("new_root_session", (string?)null), ParitySurface.UpstreamKeymapActions());
        var all = BuiltinActions.All.ToList();
        Assert.Equal(all.IndexOf(BuiltinAction.NewSession) + 1, all.IndexOf(action));

        using var doc = JsonDocument.Parse(File.ReadAllText(Repo.File("parity/adopted.json")));
        var entry = Assert.Single(doc.RootElement.GetProperty("keymapActions").EnumerateArray(),
            e => e.GetProperty("wire").GetString() == "new_root_session");
        Assert.Equal("078c2829", entry.GetProperty("upstream").GetString());
    }

    [Fact]
    public void DefaultChordsMatchParitySurface()
    {
        foreach (var (wire, defaultChord) in SurfaceActions())
        {
            Assert.True(BuiltinActions.TryParse(wire, out var action), $"unparsed action {wire}");
            var chord = action.DefaultChord();

            if (defaultChord is null)
            {
                Assert.Null(chord);
                continue;
            }

            // surface.json spells modifiers in Swift declaration order; compare set-wise.
            var parts = defaultChord.Split('+');
            // "control+`" splits to ["control", "`"]; "command++" to ["command", "", ""] (key "+").
            var key = defaultChord.EndsWith("++", StringComparison.Ordinal) ? "+" : parts[^1];
            var expectedMods = parts[..^1].Where(p => p.Length > 0).Select(p => p switch
            {
                "command" => Modifiers.Command,
                "control" => Modifiers.Control,
                "option" => Modifiers.Option,
                "shift" => Modifiers.Shift,
                _ => throw new InvalidOperationException($"unknown modifier {p} in {defaultChord}"),
            }).Aggregate(Modifiers.None, (acc, m) => acc | m);

            Assert.NotNull(chord);
            Assert.Equal(key, chord!.Value.Key);
            Assert.Equal(expectedMods, chord.Value.Mods);
        }
    }

    [Fact]
    public void ShippedDefaultsAreAllDistinct()
    {
        // The order-independent conflict resolution relies on this upstream invariant.
        var defaults = BuiltinActions.All
            .Select(a => a.DefaultChord()).Where(c => c is not null).Select(c => c!.Value).ToList();
        Assert.Equal(defaults.Count, defaults.Distinct().Count());
    }

    [Fact]
    public void The_layout_actions_have_wire_names_and_no_surface_chord()
    {
        Assert.Equal("convert_layout", BuiltinAction.ConvertLayout.WireName());
        Assert.Equal("revert_layout", BuiltinAction.RevertLayout.WireName());
        Assert.True(BuiltinActions.TryParse("convert_layout", out var convert));
        Assert.Equal(BuiltinAction.ConvertLayout, convert);
        Assert.True(BuiltinActions.TryParse("revert_layout", out var revert));
        Assert.Equal(BuiltinAction.RevertLayout, revert);
        Assert.Null(BuiltinAction.ConvertLayout.DefaultChord());
        Assert.Null(BuiltinAction.RevertLayout.DefaultChord());
    }

    [Fact]
    public void A_map_line_rebinds_a_layout_action_over_its_default()
    {
        var (keymap, diagnostics) = KeymapParser.Parse("map alt+l convert_layout");

        Assert.Empty(diagnostics);
        Assert.Equal(new Chord(Modifiers.Option, "l"), keymap.EquivalentFor(BuiltinAction.ConvertLayout));
        Assert.Equal(new Chord(Modifiers.Shift, "pause"), keymap.EquivalentFor(BuiltinAction.RevertLayout));
    }

    // an accidental quit ends every running program, so the user binds it
    [Fact]
    public void Quit_ships_without_a_chord_and_a_map_line_binds_it()
    {
        Assert.True(BuiltinActions.TryParse("quit", out var quit));
        Assert.Equal(BuiltinAction.Quit, quit);
        Assert.Equal("quit", BuiltinAction.Quit.WireName());
        Assert.Null(WindowsDefaultChords.ShippedFor(BuiltinAction.Quit));

        var (keymap, diagnostics) = KeymapParser.Parse("map ctrl+shift+q quit");

        Assert.Empty(diagnostics);
        Assert.Equal(new Chord(Modifiers.Control | Modifiers.Shift, "q"), keymap.EquivalentFor(BuiltinAction.Quit));
    }

    [Fact]
    public void UnknownActionNameDoesNotParse()
    {
        Assert.False(BuiltinActions.TryParse("explode_session", out _));
    }

    [Fact]
    public void KeymapEquivalentPrefersTheOverride()
    {
        var overrideChord = new Chord(Modifiers.Command, "e");
        var keymap = new AgTerm.Core.Keymap.Keymap(
            new Dictionary<BuiltinAction, Chord> { [BuiltinAction.NewSession] = overrideChord },
            new List<CustomCommand>());

        Assert.Equal(overrideChord, keymap.EquivalentFor(BuiltinAction.NewSession));
        // close_session ships on opt+w here, cmd+w upstream (WindowsDefaultChords).
        Assert.Equal(new Chord(Modifiers.Option, "w"), keymap.EquivalentFor(BuiltinAction.CloseSession));
        Assert.Null(keymap.EquivalentFor(BuiltinAction.RenameSession)); // keyless by default
    }
}
