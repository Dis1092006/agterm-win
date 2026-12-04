using AgTerm.Core.Keymap;
using KeymapTable = AgTerm.Core.Keymap.Keymap;

namespace AgTerm.Core.Tests.Keymap;

/// <summary>
/// HotkeyRouter — physical Windows presses → BuiltinAction fires, through the candidate decoding
/// (cmd interpretation first) and the leader state machine. Also produces the interception list
/// the terminal page needs (which physical chords must NOT reach the shell).
/// </summary>
public class HotkeyRouterTests
{
    private static PhysicalChord Press(string key, bool ctrl = false, bool alt = false, bool shift = false) =>
        new(ctrl, alt, shift, key);

    [Fact]
    public void Default_cmd_chords_fire_from_physical_ctrl()
    {
        // only the cmd chords that keep a Ctrl default arrive this way: the ones that would sit on
        // BARE Ctrl ship on Alt instead (WindowsDefaultChords).
        var router = new HotkeyRouter(KeymapTable.Empty);
        Assert.Equal(BuiltinAction.ToggleFlag, router.Handle(Press("f", ctrl: true, shift: true)));
        Assert.Equal(BuiltinAction.PreviousSession, router.Handle(Press("up", ctrl: true, alt: true)));
        Assert.Equal(BuiltinAction.NewWindow, router.Handle(Press("n", ctrl: true, alt: true)));
    }

    [Fact]
    public void Shortcuts_moved_off_bare_ctrl_fire_from_alt()
    {
        var router = new HotkeyRouter(KeymapTable.Empty);
        Assert.Equal(BuiltinAction.NewSession, router.Handle(Press("n", alt: true)));
        Assert.Equal(BuiltinAction.CloseSession, router.Handle(Press("w", alt: true)));
        Assert.Equal(BuiltinAction.ToggleSplit, router.Handle(Press("d", alt: true)));
        Assert.Equal(BuiltinAction.SessionPalette, router.Handle(Press("p", alt: true)));
    }

    [Fact]
    public void Bare_ctrl_belongs_to_the_shell()
    {
        // the point of the Windows defaults: Ctrl+D ends input, Ctrl+W deletes a word, Ctrl+P walks
        // history. The router must claim none of them.
        var router = new HotkeyRouter(KeymapTable.Empty);
        foreach (var key in new[] { "n", "o", "w", "z", "d", "j", "f", "s", "p", "0", "-" })
            Assert.Null(router.Handle(Press(key, ctrl: true)));
    }

    [Fact]
    public void Ctrl_only_defaults_fire_through_the_ctrl_fallback()
    {
        // the second candidate interpretation. session_palette and quick_terminal used to prove it
        // and now ship on Alt, so the keymap-ctrl actions that keep their chord stand in.
        var router = new HotkeyRouter(KeymapTable.Empty);
        Assert.Equal(BuiltinAction.CommandPalette, router.Handle(Press("p", ctrl: true, shift: true)));
        Assert.Equal(BuiltinAction.ShowAttention, router.Handle(Press("i", ctrl: true, shift: true)));
    }

    [Fact]
    public void Ctrl_cmd_defaults_fire_through_the_fold()
    {
        // the third candidate interpretation, ctrl+cmd. toggle_sidebar proved it on Ctrl+S and now
        // ships on Alt+S, so no shipped default exercises the fold any more; an override does.
        var (keymap, diagnostics) = KeymapParser.Parse("map ctrl+cmd+k toggle_sidebar");
        Assert.Empty(diagnostics);
        Assert.Equal(BuiltinAction.ToggleSidebar,
            new HotkeyRouter(keymap).Handle(Press("k", ctrl: true)));
    }

    [Fact]
    public void The_documented_collision_resolves_to_the_cmd_interpretation()
    {
        var router = new HotkeyRouter(KeymapTable.Empty);
        // ⌘F (toggle_search) and ⌃⌘F (toggle_fullscreen) both landed on Ctrl+F and cmd won, which
        // left fullscreen unreachable; the Windows defaults separate them.
        Assert.Equal(BuiltinAction.ToggleSearch, router.Handle(Press("f", alt: true)));
        Assert.Equal(BuiltinAction.ToggleFullscreen, router.Handle(Press("return", alt: true)));
        // ⌘⌥↑↓ (prev/next session) still shadow ⌃⌥↑↓ (attention navigation): both carry Alt, so a
        // shell never sees them and the Windows defaults leave the pair alone — remap in
        // keymap.conf to reach it (the PLATFORM-NOTES collision table)
        Assert.Equal(BuiltinAction.NextSession, router.Handle(Press("down", ctrl: true, alt: true)));

        // ...and a remap makes the shadowed action reachable again
        var (remapped, diagnostics) = KeymapParser.Parse("map ctrl+shift+down next_attention_session");
        Assert.Empty(diagnostics);
        Assert.Equal(BuiltinAction.NextAttentionSession,
            new HotkeyRouter(remapped).Handle(Press("down", ctrl: true, shift: true)));
    }

    [Fact]
    public void Unbound_presses_fall_through_as_null()
    {
        var router = new HotkeyRouter(KeymapTable.Empty);
        Assert.Null(router.Handle(Press("q", ctrl: true, alt: true, shift: true)));
        Assert.Null(router.Handle(Press("a")));
    }

    [Fact]
    public void An_override_replaces_the_default()
    {
        var (keymap, diagnostics) = KeymapParser.Parse("map ctrl+shift+z new_session");
        Assert.Empty(diagnostics);
        var router = new HotkeyRouter(keymap);
        Assert.Equal(BuiltinAction.NewSession, router.Handle(Press("z", ctrl: true, shift: true)));
        Assert.Null(router.Handle(Press("n", alt: true))); // the default chord no longer fires it
    }

    [Fact]
    public void Intercept_chords_cover_every_bound_first_chord_exactly_once()
    {
        var router = new HotkeyRouter(KeymapTable.Empty);
        var chords = router.InterceptChords;
        Assert.Contains(new PhysicalChord(false, true, false, "n"), chords);   // Alt+N (upstream ⌘N)
        Assert.Contains(new PhysicalChord(false, true, false, "p"), chords);   // Alt+P (upstream ⌃P)
        Assert.Contains(new PhysicalChord(true, true, false, "up"), chords);   // ⌘⌥↑, unmoved
        Assert.Equal(chords.Count, chords.Distinct().Count());
        // nothing unmodified, except Pause: it types no text
        Assert.DoesNotContain(chords, c => c is { Ctrl: false, Alt: false } && !WindowsChordDecoder.TypesNoText(c.Key));
        // the shell keeps every bare Ctrl chord: none of them is intercepted on the way
        Assert.DoesNotContain(chords, c => c is { Ctrl: true, Alt: false, Shift: false });
    }

    [Fact]
    public void A_parsed_pause_binding_fires_bare_and_with_shift()
    {
        var (keymap, diagnostics) = KeymapParser.Parse("map pause toggle_split\nmap shift+pause toggle_scratch");
        var router = new HotkeyRouter(keymap);

        Assert.Empty(diagnostics);
        Assert.DoesNotContain(WindowsChordShadowing.Diagnostics(keymap), d => d.Message.Contains("pause"));
        Assert.Equal(BuiltinAction.ToggleSplit, router.Handle(Press("pause")));
        Assert.Equal(BuiltinAction.ToggleScratch, router.Handle(Press("pause", shift: true)));
    }

    [Fact]
    public void A_parsed_pause_binding_reaches_the_page_in_both_intercept_lists()
    {
        var (keymap, _) = KeymapParser.Parse("map pause toggle_split");
        var router = new HotkeyRouter(keymap);

        Assert.Contains(Press("pause"), router.InterceptChords);
        Assert.Contains(Press("pause"), router.CreateManifest(1, _ => true).BuiltinSingles);
    }

    private static IReadOnlyList<LayoutChord> LayoutChordsOf(string keymapText, Func<BuiltinAction, bool>? canExecute = null)
    {
        var (keymap, _) = KeymapParser.Parse(keymapText);
        return new HotkeyRouter(keymap).CreateManifest(1, canExecute ?? (_ => true)).LayoutChords!;
    }

    // the keymap grammar cannot write a chord on the plus key (the line splits on every plus)
    private static KeymapTable KeymapWithLayoutChords(Chord convert, Chord? revert)
    {
        var overrides = new Dictionary<BuiltinAction, Chord> { [BuiltinAction.ConvertLayout] = convert };
        if (revert is { } chord) overrides[BuiltinAction.RevertLayout] = chord;
        return new KeymapTable(overrides, new List<CustomCommand>());
    }

    [Fact]
    public void The_default_manifest_names_pause_and_shift_pause_as_layout_chords()
    {
        Assert.Equal(
            [new LayoutChord(false, false, false, "pause", "convert"), new LayoutChord(false, false, true, "pause", "revert")],
            LayoutChordsOf(""));
    }

    [Fact]
    public void A_remap_moves_the_layout_chord()
    {
        Assert.Equal(
            [new LayoutChord(false, true, false, "l", "convert"), new LayoutChord(false, false, true, "pause", "revert")],
            LayoutChordsOf("map alt+l convert_layout"));
    }

    [Fact]
    public void A_vacated_layout_action_has_no_layout_chord()
    {
        Assert.Equal(
            [new LayoutChord(false, false, true, "pause", "revert")],
            LayoutChordsOf("map pause toggle_split"));
    }

    [Fact]
    public void Layout_chords_are_a_subset_of_the_builtin_singles()
    {
        var manifest = new HotkeyRouter(KeymapWithLayoutChords(
            new Chord(Modifiers.Option, "l"), new Chord(Modifiers.Control | Modifiers.Option, "+"))).CreateManifest(1, _ => true);

        Assert.All(manifest.LayoutChords!, chord =>
            Assert.Contains(new PhysicalChord(chord.Ctrl, chord.Alt, chord.Shift, chord.Key), manifest.BuiltinSingles));
    }

    [Fact]
    public void A_layout_action_the_window_cannot_execute_has_no_layout_chord()
    {
        var chords = LayoutChordsOf("", action => action != BuiltinAction.ConvertLayout);

        Assert.Equal([new LayoutChord(false, false, true, "pause", "revert")], chords);
    }

    [Fact]
    public void A_chord_that_stands_for_plus_gives_a_layout_chord_for_each_press()
    {
        var keymap = KeymapWithLayoutChords(new Chord(Modifiers.Control | Modifiers.Option, "+"), null);
        var chords = new HotkeyRouter(keymap).CreateManifest(1, _ => true).LayoutChords!;

        Assert.Equal(
            [new LayoutChord(true, true, false, "+", "convert"), new LayoutChord(true, true, false, "=", "convert"),
                new LayoutChord(true, true, true, "=", "convert"), new LayoutChord(false, false, true, "pause", "revert")],
            chords);
    }

    [Fact]
    public void A_press_another_action_wins_is_not_a_layout_chord()
    {
        // ctrl+shift+n and cmd+shift+n fold onto the same physical key, and cmd is tried first
        var chords = LayoutChordsOf("map ctrl+shift+n convert_layout");

        Assert.Equal([new LayoutChord(false, false, true, "pause", "revert")], chords);
    }

    [Fact]
    public void A_press_a_custom_command_names_is_not_a_layout_chord()
    {
        var overrides = new Dictionary<BuiltinAction, Chord>
        {
            [BuiltinAction.ConvertLayout] = new Chord(Modifiers.Control | Modifiers.Option, "+"),
        };
        var command = new CustomCommand("equals", "echo equals", "ctrl+alt+=", Guid.NewGuid());
        var manifest = new HotkeyRouter(new KeymapTable(overrides, [command])).CreateManifest(1, _ => true);

        Assert.DoesNotContain(manifest.LayoutChords!, chord => chord == new LayoutChord(true, true, false, "=", "convert"));
        Assert.Contains(manifest.LayoutChords!, chord => chord == new LayoutChord(true, true, true, "=", "convert"));
        Assert.All(manifest.LayoutChords!, chord =>
            Assert.Contains(new PhysicalChord(chord.Ctrl, chord.Alt, chord.Shift, chord.Key), manifest.BuiltinSingles));
    }

    [Fact]
    public void CreateManifest_maps_custom_single_and_leader_with_generation_and_timeout()
    {
        var single = new CustomCommand("single", "echo single", "ctrl+k", Guid.NewGuid());
        var leader = new CustomCommand("leader", "echo leader", "ctrl+a>b", Guid.NewGuid());
        var paletteOnly = new CustomCommand("palette", "echo palette", "", Guid.NewGuid());
        var keymap = new KeymapTable(
            new Dictionary<BuiltinAction, Chord>(),
            [single, leader, paletteOnly]);

        var manifest = new HotkeyRouter(keymap).CreateManifest(
            generation: 9,
            canExecute: action => action == BuiltinAction.NewSession,
            leaderTimeoutMs: 275);

        Assert.Equal(9, manifest.Generation);
        Assert.Equal(275, manifest.LeaderTimeoutMs);
        Assert.Equal([Press("n", alt: true)], manifest.BuiltinSingles);
        Assert.Equal(2, manifest.CustomBindings.Count);
        Assert.Equal([Press("k", ctrl: true)],
            manifest.CustomBindings.Single(binding => binding.CommandId == single.Id).Chords);
        Assert.Equal([Press("a", ctrl: true), Press("b")],
            manifest.CustomBindings.Single(binding => binding.CommandId == leader.Id).Chords);
        Assert.DoesNotContain(manifest.CustomBindings, binding => binding.CommandId == paletteOnly.Id);
    }

    [Fact]
    public void CreateManifest_prunes_custom_first_chord_shadowed_by_active_builtin_after_Windows_fold()
    {
        // new_session ships on opt+n, so opt+n is the chord a custom command gets shadowed on.
        var command = new CustomCommand("shadowed", "echo shadowed", "opt+n", Guid.NewGuid());
        var keymap = new KeymapTable(new Dictionary<BuiltinAction, Chord>(), [command]);

        var manifest = new HotkeyRouter(keymap).CreateManifest(
            1,
            action => action == BuiltinAction.NewSession);

        Assert.Empty(manifest.CustomBindings);
        Assert.Equal([Press("n", alt: true)], manifest.BuiltinSingles);
    }

    [Fact]
    public void CreateManifest_prunes_later_custom_binding_with_effective_prefix_conflict()
    {
        var first = new CustomCommand("first", "echo first", "ctrl+a>b", Guid.NewGuid());
        var later = new CustomCommand("later", "echo later", "cmd+a", Guid.NewGuid());
        var keymap = new KeymapTable(new Dictionary<BuiltinAction, Chord>(), [first, later]);

        var manifest = new HotkeyRouter(keymap).CreateManifest(1, _ => false);

        var binding = Assert.Single(manifest.CustomBindings);
        Assert.Equal(first.Id, binding.CommandId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Plus_fires_from_the_equals_key_with_or_without_shift(bool shift)
    {
        var router = new HotkeyRouter(KeymapTable.Empty);

        Assert.Equal(BuiltinAction.IncreaseFontSize, router.Handle(Press("=", alt: true, shift: shift)));
    }

    [Fact]
    public void Plus_fires_from_the_numpad_plus()
    {
        var router = new HotkeyRouter(KeymapTable.Empty);

        Assert.Equal(BuiltinAction.IncreaseFontSize, router.Handle(Press("+", alt: true)));
        Assert.Equal(BuiltinAction.DecreaseFontSize, router.Handle(Press("-", alt: true)));
    }

    [Fact]
    public void A_map_on_the_equals_key_wins_over_plus()
    {
        var (keymap, _) = KeymapParser.Parse("map alt+= toggle_split");
        var router = new HotkeyRouter(keymap);

        Assert.Equal(BuiltinAction.ToggleSplit, router.Handle(Press("=", alt: true)));
        Assert.Equal(BuiltinAction.IncreaseFontSize, router.Handle(Press("=", alt: true, shift: true)));
    }

    [Fact]
    public void The_page_intercepts_every_press_plus_stands_for()
    {
        var manifest = new HotkeyRouter(KeymapTable.Empty).CreateManifest(1, _ => true);

        Assert.Contains(Press("=", alt: true), manifest.BuiltinSingles);
        Assert.Contains(Press("=", alt: true, shift: true), manifest.BuiltinSingles);
        Assert.Contains(Press("+", alt: true), manifest.BuiltinSingles);
    }

    [Fact]
    public void A_custom_command_on_the_equals_key_keeps_it_from_plus()
    {
        var (keymap, _) = KeymapParser.Parse("command \"Probe\" alt+= echo probe");
        var command = Assert.Single(keymap.Commands);

        var manifest = new HotkeyRouter(keymap).CreateManifest(1, _ => true);

        var binding = Assert.Single(manifest.CustomBindings);
        Assert.Equal(command.Id, binding.CommandId);
        Assert.Equal([Press("=", alt: true)], binding.Chords);
        Assert.DoesNotContain(Press("=", alt: true), manifest.BuiltinSingles);
        Assert.Contains(Press("=", alt: true, shift: true), manifest.BuiltinSingles);
    }
}
