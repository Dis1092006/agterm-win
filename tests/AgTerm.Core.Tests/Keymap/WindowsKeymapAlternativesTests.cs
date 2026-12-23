using AgTerm.Core.Keymap;
using AgTerm.Core.Protocol;
using KeymapModel = AgTerm.Core.Keymap.Keymap;

namespace AgTerm.Core.Tests.Keymap;

/// <summary>How `|` alternatives, built-in leader sequences and function keys land on Windows keys: the
/// router and its page manifest, the shadowing report, the shortcut texts and the keymap.list payload.</summary>
public sealed class WindowsKeymapAlternativesTests
{
    private static KeymapModel Parse(string text)
    {
        var (keymap, diagnostics) = KeymapParser.Parse(text);
        Assert.Empty(diagnostics);
        return keymap;
    }

    private static PhysicalChord Key(string key, bool ctrl = false, bool alt = false, bool shift = false) =>
        new(ctrl, alt, shift, key);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Function_keys_are_hotkeys_without_ctrl_or_alt(bool shift)
    {
        Assert.Equal([new Chord(shift ? Modifiers.Shift : Modifiers.None, "f5")],
            WindowsChordDecoder.Candidates(Key("f5", shift: shift)));
    }

    [Fact]
    public void Every_single_alternative_of_a_builtin_fires_and_is_intercepted()
    {
        var router = new HotkeyRouter(Parse("map cmd+shift+e|f5 toggle_split"));

        Assert.Equal(BuiltinAction.ToggleSplit, router.Handle(Key("e", ctrl: true, shift: true)));
        Assert.Equal(BuiltinAction.ToggleSplit, router.Handle(Key("f5")));
        Assert.Contains(Key("f5"), router.InterceptChords);
        Assert.Contains(Key("f5"), router.CreateManifest(0, _ => true).BuiltinSingles);
    }

    [Fact]
    public void A_builtin_sequence_goes_to_the_page_with_its_action()
    {
        var router = new HotkeyRouter(Parse("map ctrl+a>g|f7>g toggle_split"));

        Assert.Null(router.Handle(Key("a", ctrl: true)));
        var manifest = router.CreateManifest(0, _ => true);
        Assert.Collection(manifest.BuiltinSequences,
            first =>
            {
                Assert.Equal("toggle_split", first.Action);
                Assert.Equal([Key("a", ctrl: true), Key("g")], first.Chords);
            },
            second => Assert.Equal([Key("f7"), Key("g")], second.Chords));
        Assert.DoesNotContain(Key("a", ctrl: true), manifest.BuiltinSingles);
        Assert.Empty(router.CreateManifest(0, action => action != BuiltinAction.ToggleSplit).BuiltinSequences);
    }

    [Fact]
    public void A_sequence_of_a_layout_action_names_its_step()
    {
        var manifest = new HotkeyRouter(Parse("map ctrl+a>c convert_layout\nmap ctrl+a>r revert_layout"))
            .CreateManifest(0, _ => true);

        Assert.Equal(["convert", "revert"], manifest.BuiltinSequences.Select(sequence => sequence.LayoutStep));
    }

    [Fact]
    public void Every_alternative_of_a_command_goes_to_the_page()
    {
        var keymap = Parse("command \"Deploy\" cmd+shift+e|ctrl+a>d|f5 ./deploy.sh");
        var bindings = new HotkeyRouter(keymap).CreateManifest(0, _ => true).CustomBindings;

        Assert.All(bindings, binding => Assert.Equal(keymap.Commands[0].Id, binding.CommandId));
        Assert.Equal([1, 2, 1], bindings.Select(binding => binding.Chords.Count));
    }

    [Fact]
    public void A_sequence_never_starts_on_a_key_that_fires_at_once()
    {
        // cmd and ctrl are one key here, so the parser cannot see that these two collide.
        var keymap = Parse("map cmd+shift+e toggle_split\nmap ctrl+shift+e>g toggle_scratch\ncommand \"A\" cmd+k>g a\nmap ctrl+k>g new_session");
        var manifest = new HotkeyRouter(keymap).CreateManifest(0, _ => true);

        Assert.Empty(manifest.BuiltinSequences);
        Assert.Single(manifest.CustomBindings);
    }

    [Theory]
    [InlineData("ctrl+shift+e")]
    [InlineData("ctrl+shift+e>g")]
    public void Shadowing_reports_an_alternative_that_another_action_wins(string alternative)
    {
        var keymap = Parse($"map cmd+shift+e toggle_split\nmap f6|{alternative} toggle_scratch");

        Assert.Contains(WindowsChordShadowing.Diagnostics(keymap), d => d.Message ==
            $"effective Windows chord 'ctrl+shift+e' resolves to built-in 'toggle_split'; built-in 'toggle_scratch' chord '{alternative}' is shadowed");
    }

    [Fact]
    public void Shadowing_reports_a_menu_chord_that_an_alternative_wins()
    {
        var keymap = Parse("map f6|cmd+shift+e toggle_scratch\nmap ctrl+shift+e toggle_split");

        Assert.Contains(WindowsChordShadowing.Diagnostics(keymap), d => d.Message ==
            "effective Windows chord 'ctrl+shift+e' resolves to built-in 'toggle_scratch'; built-in 'toggle_split' is shadowed");
    }

    [Theory]
    [InlineData("map ctrl+a>g toggle_split", "Ctrl+A > G")]
    [InlineData("map cmd+shift+e|f5 toggle_split", "Ctrl+Shift+E")]
    [InlineData("map f5 toggle_split", "F5")]
    [InlineData("map cmd+shift+e toggle_scratch\nmap ctrl+shift+e|f5 toggle_split", "F5")]
    [InlineData("map cmd+shift+e toggle_scratch\nmap ctrl+shift+e|ctrl+a>g toggle_split", "Ctrl+A > G")]
    public void The_hint_is_the_first_bind_that_runs_the_action(string text, string expected)
    {
        Assert.Equal(expected, WindowsShortcutText.For(Parse(text), BuiltinAction.ToggleSplit));
    }

    [Fact]
    public void The_shortcut_list_shows_every_alternative()
    {
        var keymap = Parse("map cmd+shift+e|ctrl+a>g toggle_split\nmap f6>g toggle_scratch\ncommand \"Deploy\" f5|ctrl+a>d ./deploy.sh");
        var rows = KeybindingsCatalog.Create(keymap).SelectMany(group => group.Items).ToList();

        Assert.Equal(("Ctrl+Shift+E | Ctrl+A > G", "Override"), Row("toggle_split"));
        Assert.Equal(("F6 > G", "Override"), Row("toggle_scratch"));
        Assert.Equal(("F5 | Ctrl+A > D", "Custom"), Row($"custom-{keymap.Commands[0].Id:D}"));

        (string, string) Row(string id) => rows.Where(row => row.Id == id).Select(row => (row.Shortcut, row.Status)).Single();
    }

    [Fact]
    public void The_shortcut_list_names_the_alternative_that_does_not_run()
    {
        var keymap = Parse("map cmd+shift+e toggle_scratch\nmap f5|ctrl+shift+e>g toggle_split\ncommand \"A\" f6|ctrl+shift+e>d a");
        var rows = KeybindingsCatalog.Create(keymap).SelectMany(group => group.Items).ToList();

        Assert.Equal("Override; conflict: Ctrl+Shift+E > G runs toggle_scratch", rows.Single(row => row.Id == "toggle_split").Status);
        Assert.Equal("Custom; conflict: Ctrl+Shift+E > D runs toggle_scratch", rows.Single(row => row.Title == "A").Status);
    }

    [Theory]
    [InlineData("map ctrl+,>x new_session")]
    [InlineData("map f5|ctrl+, new_session")]
    [InlineData("command \"A\" f5|ctrl+,>x a")]
    public void Any_alternative_takes_a_settings_key(string text)
    {
        Assert.False(SettingsShortcuts.Opens(Parse(text), Key(",", ctrl: true)));
    }

    [Fact]
    public void Keymap_list_puts_the_other_binds_in_alternates()
    {
        var payload = ControlKeymapProjection.Project(Parse("map cmd+shift+e|ctrl+a>g|f5 toggle_split\nmap f6>g toggle_scratch"), [], "k");

        var split = payload.Actions.Single(action => action.Action == "toggle_split");
        Assert.Equal("ctrl+shift+e", split.Chord);
        Assert.Equal(["ctrl+a>g", "f5"], split.Alternates!);
        var scratch = payload.Actions.Single(action => action.Action == "toggle_scratch");
        Assert.Null(scratch.Chord);
        Assert.Equal(["f6>g"], scratch.Alternates!);
        Assert.True(scratch.Overridden);
        Assert.Null(payload.Actions.Single(action => action.Action == "new_session").Alternates);
    }

    [Fact]
    public void The_page_learns_which_sequences_repeat()
    {
        var keymap = Parse("""
            map f5|ctrl+a>g --repeat next_session
            map ctrl+a>h previous_session
            command "Grow" cmd+shift+f9|ctrl+a>x --repeat ./grow.sh
            command "Once" ctrl+a>y ./once.sh
            """);
        var manifest = new HotkeyRouter(keymap).CreateManifest(0, _ => true);

        Assert.Equal(500, manifest.RepeatTimeoutMs);
        Assert.Equal([("next_session", true), ("previous_session", false)],
            manifest.BuiltinSequences.OrderBy(s => s.Action).Select(s => (s.Action, s.Repeats)));
        Assert.Equal([(1, false), (2, true), (2, false)],
            manifest.CustomBindings.Select(binding => (binding.Chords.Count, binding.Repeats)));
    }
}
