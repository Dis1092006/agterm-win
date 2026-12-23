using AgTerm.Core.Keymap;

namespace AgTerm.Core.Tests.Ported;

/// <summary>
/// Ported from agtermCore/Tests/agtermCoreTests/KeymapTests.swift at c63e5158: function keys, `|`
/// alternatives and leader sequences on `map`, and the cross-section passes over them.
///
/// The mechanics are 1:1. Where a test leans on a shipped default, the chord is the Windows one
/// (opt+d for cmd+d, opt+n for cmd+n, opt+w for cmd+w, opt+o for cmd+o).
/// </summary>
public class KeymapAlternativesTests
{
    private static (AgTerm.Core.Keymap.Keymap Keymap, List<KeymapDiagnostic> Diagnostics) ParseKeymap(string text) =>
        KeymapParser.Parse(text);

    private static Chord? Shipped(BuiltinAction action) => WindowsDefaultChords.ShippedFor(action);

    private static void AssertSequences(AgTerm.Core.Keymap.Keymap keymap, BuiltinAction action, params string[] expected) =>
        Assert.Equal(expected, keymap.SequencesFor(action).Select(Keybinds.DisplayString));

    /// <summary>Every binding the keymap ended up with, in an order derived from the model rather than
    /// from the file, so two spellings of the same set compare equal.</summary>
    private static List<string> BindingSummary(AgTerm.Core.Keymap.Keymap keymap)
    {
        var builtins = BuiltinActions.All
            .Select(action => (action, Binds: (keymap.EquivalentFor(action) is { } chord ? [chord.DisplayString] : Array.Empty<string>())
                .Concat(keymap.SequencesFor(action).Select(Keybinds.DisplayString)).ToArray()))
            .Where(row => row.Binds.Length > 0)
            .Select(row => $"{row.action.WireName()}={string.Join('|', row.Binds)}");
        return builtins.Concat(keymap.Commands.Select(c => $"{c.Name}={c.Shortcut}").Order(StringComparer.Ordinal)).ToList();
    }

    [Theory]
    [InlineData("f5")]
    [InlineData("f20")]
    [InlineData("f5>x")]
    [InlineData("ctrl+f5>x")]
    [InlineData("shift+f6")]
    public void FunctionKeyCommands(string shortcut)
    {
        var (keymap, diagnostics) = ParseKeymap($"command \"Run\" {shortcut} echo hello");
        Assert.Empty(diagnostics);
        Assert.Equal(shortcut, keymap.Commands[0].Shortcut);
        Assert.Equal("echo hello", keymap.Commands[0].Command);
    }

    [Theory]
    [InlineData("f5")]
    [InlineData("f20")]
    public void BareFunctionKeyMapAndGlobalHotkey(string key)
    {
        var (keymap, diagnostics) = ParseKeymap($"map {key} toggle_sidebar\nglobal-hotkey {key}");
        Assert.Empty(diagnostics);
        Assert.Equal(new Chord(Modifiers.None, key), keymap.EquivalentFor(BuiltinAction.ToggleSidebar));
        Assert.Equal(new Chord(Modifiers.None, key), keymap.GlobalHotkey);
    }

    [Theory]
    [InlineData("cmd+s|f5", "f5")]
    [InlineData("cmd+s|f5>x", "f5>x")]
    [InlineData("f5>x", "f5>x")]
    public void BareFunctionKeyMapMonitorBindings(string shortcut, string expected)
    {
        var (keymap, diagnostics) = ParseKeymap($"map {shortcut} toggle_sidebar");
        Assert.Empty(diagnostics);
        AssertSequences(keymap, BuiltinAction.ToggleSidebar, expected);
    }

    [Theory]
    [InlineData("x")]
    [InlineData("left")]
    [InlineData("space")]
    public void OrdinaryBareFirstChordsStillRejected(string key)
    {
        var (commands, commandDiagnostics) = ParseKeymap($"command \"Run\" {key}>x echo hello");
        Assert.Equal("", commands.Commands[0].Shortcut);
        Assert.NotEmpty(commandDiagnostics);
        var (maps, mapDiagnostics) = ParseKeymap($"map {key}>x toggle_sidebar");
        Assert.Empty(maps.BuiltinSequences);
        Assert.NotEmpty(mapDiagnostics);
        var (global, globalDiagnostics) = ParseKeymap($"global-hotkey {key}");
        Assert.Null(global.GlobalHotkey);
        Assert.NotEmpty(globalDiagnostics);
    }

    [Theory]
    [InlineData("f0")]
    [InlineData("f21")]
    [InlineData("f")]
    [InlineData("f05")]
    public void OnlyF1ToF20AreFunctionKeys(string key) =>
        Assert.Equal(key == "f", Keybinds.Parse(key) is not null);

    [Fact]
    public void GlyphHintAppendsAlternativesAfterTheMenuChord()
    {
        var (keymap, diagnostics) = ParseKeymap("map cmd+t|ctrl+space>s|cmd+ctrl+y toggle_split");
        Assert.Empty(diagnostics);
        Assert.Equal("⌘T ⌃␣>S ⌃⌘Y", keymap.GlyphHint(BuiltinAction.ToggleSplit));
    }

    [Fact]
    public void GlyphHintReturnsAlternativesAloneWithoutAMenuChord()
    {
        var (keymap, diagnostics) = ParseKeymap("map ctrl+a>g|ctrl+a>h toggle_sidebar");
        Assert.Empty(diagnostics);
        Assert.Equal("⌃A>G ⌃A>H", keymap.GlyphHint(BuiltinAction.ToggleSidebar));
    }

    [Fact]
    public void ParseCommandAlternativeShortcutsAreKeptVerbatim()
    {
        var (keymap, diagnostics) = ParseKeymap("command \"Midnight Commander\" ctrl+a>m|cmd+a>m mc");
        Assert.Empty(diagnostics);
        Assert.Equal("ctrl+a>m|cmd+a>m", Assert.Single(keymap.Commands).Shortcut);
        Assert.Equal("mc", keymap.Commands[0].Command);
    }

    [Fact]
    public void ParseCommandDedupesIdenticalAlternatives()
    {
        var (keymap, diagnostics) = ParseKeymap("command \"X\" cmd+e|command+e echo hi");
        Assert.Empty(diagnostics);
        Assert.Equal("cmd+e", keymap.Commands[0].Shortcut);
        Assert.Equal("echo hi", keymap.Commands[0].Command);
    }

    [Theory]
    // a rule violation drops the offending alternative alone
    [InlineData("cmd+e|t echo hi", "cmd+e", "echo hi",
        "command 'X' shortcut 't' must include a modifier; alternative skipped")]
    [InlineData("t|y echo hi", "", "t|y echo hi",
        "command 'X' shortcut 't|y' must include a modifier; treating the line as palette-only")]
    // a typo beside a real alternative kills the binding and says so
    [InlineData("cmd+e|f21 echo hi", "", "cmd+e|f21 echo hi",
        "command 'X' shortcut 'cmd+e|f21' has an invalid alternative; treating the line as palette-only")]
    // the matcher fires the shorter bind, so the longer sibling is dead
    [InlineData("ctrl+a|ctrl+a>b echo hi", "ctrl+a", "echo hi",
        "custom command 'X' shortcut 'ctrl+a>b' conflicts with custom command 'X'; alternative dropped")]
    // accepted imperfection: two bare chords earn a diagnostic, the shell line is the same
    [InlineData("a|b echo hi", "", "a|b echo hi",
        "command 'X' shortcut 'a|b' must include a modifier; treating the line as palette-only")]
    [InlineData("ls|grep foo", "", "ls|grep foo", null)]
    public void ParseCommandAlternatives(string line, string shortcut, string shell, string? message)
    {
        var (keymap, diagnostics) = ParseKeymap($"command \"X\" {line}");
        var command = Assert.Single(keymap.Commands);
        Assert.Equal(shortcut, command.Shortcut);
        Assert.Equal(shell, command.Command);
        Assert.Equal(message is null ? [] : [message], diagnostics.Select(d => d.Message));
    }

    [Fact]
    public void ParseLeaderOnBuiltinBindsTheMonitorAndUnbindsTheMenu()
    {
        var (keymap, diagnostics) = ParseKeymap("map ctrl+a>g toggle_split");
        Assert.Empty(diagnostics);
        Assert.Empty(keymap.BuiltinOverrides);
        AssertSequences(keymap, BuiltinAction.ToggleSplit, "ctrl+a>g");
        // the line declares the whole binding, so the shipped chord must not stay live behind the sequence.
        Assert.Null(keymap.EquivalentFor(BuiltinAction.ToggleSplit));
        Assert.Equal([BuiltinAction.ToggleSplit], keymap.UnboundDefaults);
        // an untouched action keeps its shipped default.
        Assert.Equal(Shipped(BuiltinAction.NewSession), keymap.EquivalentFor(BuiltinAction.NewSession));
    }

    [Theory]
    [InlineData("cmd+t|ctrl+space>s", "cmd+t", "ctrl+space>s")]
    [InlineData("cmd+t|cmd+y", "cmd+t", "cmd+y")]
    [InlineData("ctrl+a>s|cmd+t", "cmd+t", "ctrl+a>s")]
    [InlineData("cmd+t|cmd+t", "cmd+t", null)]
    public void MapAlternativesSplitBetweenMenuAndMonitor(string token, string menu, string? monitor)
    {
        var (keymap, diagnostics) = ParseKeymap($"map {token} toggle_split");
        Assert.Empty(diagnostics);
        Assert.Equal(menu, keymap.EquivalentFor(BuiltinAction.ToggleSplit)?.DisplayString);
        AssertSequences(keymap, BuiltinAction.ToggleSplit, monitor is null ? [] : [monitor]);
        Assert.Empty(keymap.UnboundDefaults);
    }

    [Theory]
    [InlineData("map cmd+t|y>s toggle_split", "cmd+t", "", 1,
        "chord 'y>s' needs a modifier on its first key; alternative skipped")]
    [InlineData("map y>s toggle_split", "opt+d", "", 1,
        "chord 'y>s' needs a modifier on its first key; map skipped")]
    [InlineData("map ctrl+1|ctrl+a>s toggle_split", null, "ctrl+a>s", 1,
        "chord 'ctrl+1' is a reserved shortcut; alternative skipped")]
    [InlineData("map cmd+t|ctrl+a>ctrl+tab toggle_split", "cmd+t", "", 1,
        "chord 'ctrl+a>ctrl+tab' is a reserved shortcut; alternative skipped")]
    [InlineData("map left|cmd+opt+shift+left toggle_split", "cmd+opt+shift+left", "", 1,
        "bare arrow chord 'left' needs a modifier; alternative skipped")]
    [InlineData("map cmd+t|cmd+f21 toggle_split", "opt+d", "", 1, "invalid chord 'cmd+t|cmd+f21'")]
    // the menu half losing a collision leaves the alternatives firing, so the line was not skipped.
    [InlineData("map opt+w|ctrl+a>w toggle_split", "opt+d", "ctrl+a>w", 1,
        "chord conflicts with built-in 'close_session'; alternative skipped")]
    [InlineData("map opt+w toggle_split", "opt+d", "", 1,
        "chord conflicts with built-in 'close_session'; map skipped")]
    // the monitor would arm on the very chord this line puts on the menu, suppressing it.
    [InlineData("map cmd+t|cmd+t>s toggle_split", "cmd+t", "", 1,
        "built-in 'toggle_split' chord 'cmd+t>s' conflicts with a built-in; alternative dropped")]
    public void MapAlternativeRejections(string line, string? menu, string monitor, int lineNumber, string message)
    {
        var (keymap, diagnostics) = ParseKeymap(line);
        Assert.Equal(menu, keymap.EquivalentFor(BuiltinAction.ToggleSplit)?.DisplayString);
        AssertSequences(keymap, BuiltinAction.ToggleSplit, monitor.Length == 0 ? [] : [monitor]);
        Assert.Equal([new KeymapDiagnostic(lineNumber, message)], diagnostics);
    }

    [Fact]
    public void MapWhoseOnlyAlternativeIsShadowedByABuiltinKeepsTheShippedDefault()
    {
        var (keymap, diagnostics) = ParseKeymap("map ctrl+a new_session\nmap ctrl+a>s toggle_split");
        Assert.Equal(Shipped(BuiltinAction.ToggleSplit), keymap.EquivalentFor(BuiltinAction.ToggleSplit));
        AssertSequences(keymap, BuiltinAction.ToggleSplit);
        Assert.Empty(keymap.UnboundDefaults);
        Assert.Equal("built-in 'toggle_split' chord 'ctrl+a>s' conflicts with a built-in; keybind dropped",
            Assert.Single(diagnostics).Message);
    }

    [Fact]
    public void MapWhoseOnlyAlternativeLosesAConflictKeepsTheShippedDefault()
    {
        var (keymap, diagnostics) = ParseKeymap("map ctrl+a>s toggle_split\ncommand \"X\" ctrl+a>s echo x");
        Assert.Equal(Shipped(BuiltinAction.ToggleSplit), keymap.EquivalentFor(BuiltinAction.ToggleSplit));
        AssertSequences(keymap, BuiltinAction.ToggleSplit);
        Assert.Equal("", keymap.Commands[0].Shortcut);
        Assert.Equal(2, diagnostics.Count);
    }

    [Fact]
    public void AStrandedActionStaysUnboundWhenAnotherBuiltinTookItsDefault()
    {
        var (keymap, diagnostics) = ParseKeymap(
            "map ctrl+a>d toggle_split\nmap opt+d new_session\nmap ctrl+a quick_terminal");
        Assert.Equal(new Chord(Modifiers.Option, "d"), keymap.EquivalentFor(BuiltinAction.NewSession));
        Assert.Null(keymap.EquivalentFor(BuiltinAction.ToggleSplit));
        AssertSequences(keymap, BuiltinAction.ToggleSplit);
        Assert.Contains("conflicts with a built-in", Assert.Single(diagnostics).Message);
    }

    [Fact]
    public void LaterMapLineReplacesTheWholeEarlierBinding()
    {
        var (sequence, sequenceDiagnostics) = ParseKeymap(
            "map cmd+t|ctrl+space>s toggle_split\nmap ctrl+a>d toggle_split");
        Assert.Empty(sequenceDiagnostics);
        Assert.Null(sequence.EquivalentFor(BuiltinAction.ToggleSplit));
        AssertSequences(sequence, BuiltinAction.ToggleSplit, "ctrl+a>d");

        var (single, singleDiagnostics) = ParseKeymap("map ctrl+a>d toggle_split\nmap cmd+t toggle_split");
        Assert.Empty(singleDiagnostics);
        Assert.Equal(new Chord(Modifiers.Command, "t"), single.EquivalentFor(BuiltinAction.ToggleSplit));
        AssertSequences(single, BuiltinAction.ToggleSplit);
        Assert.Empty(single.UnboundDefaults);
    }

    [Fact]
    public void RestoredDefaultShadowingItsOwnAlternativeKeepsGenericDiagnostic()
    {
        var (keymap, diagnostics) = ParseKeymap("map opt+o|opt+d toggle_split");
        Assert.Equal(Shipped(BuiltinAction.ToggleSplit), keymap.EquivalentFor(BuiltinAction.ToggleSplit));
        AssertSequences(keymap, BuiltinAction.ToggleSplit);
        Assert.Equal(2, diagnostics.Count);
        Assert.Equal("built-in 'toggle_split' chord 'opt+d' conflicts with a built-in; alternative dropped",
            diagnostics[1].Message);
    }

    [Fact]
    public void UnboundActionFreesItsDefaultChord()
    {
        var (command, commandDiagnostics) = ParseKeymap(
            "map ctrl+a>d toggle_split\ncommand \"Split\" opt+d echo split");
        Assert.Empty(commandDiagnostics);
        Assert.Equal("opt+d", command.Commands[0].Shortcut);

        var (builtin, builtinDiagnostics) = ParseKeymap("map ctrl+a>d toggle_split\nmap opt+d new_session");
        Assert.Empty(builtinDiagnostics);
        Assert.Equal(new Chord(Modifiers.Option, "d"), builtin.BuiltinOverrides[BuiltinAction.NewSession]);
        Assert.Null(builtin.EquivalentFor(BuiltinAction.ToggleSplit));
        AssertSequences(builtin, BuiltinAction.ToggleSplit, "ctrl+a>d");
    }

    [Fact]
    public void CollidingBuiltinLineOrderCannotSilentlyChangeACustomShortcut()
    {
        var forward = ParseKeymap(
            "map cmd+shift+x toggle_split\nmap cmd+shift+x new_session\ncommand \"C\" opt+d echo c");
        var reversed = ParseKeymap(
            "map cmd+shift+x new_session\nmap cmd+shift+x toggle_split\ncommand \"C\" opt+d echo c");
        foreach (var (keymap, diagnostics) in new[] { forward, reversed })
        {
            Assert.Empty(keymap.BuiltinOverrides);
            Assert.Equal("", keymap.Commands[0].Shortcut);
            Assert.Equal(3, diagnostics.Count);
            Assert.Equal(new KeymapDiagnostic(0,
                    "custom command 'C' shortcut 'opt+d' conflicts with built-in 'toggle_split'; keybind dropped"),
                diagnostics[^1]);
        }
        Assert.Equal(BindingSummary(forward.Keymap), BindingSummary(reversed.Keymap));
    }

    [Fact]
    public void CommandAlternativeShadowedByABuiltinDropsAloneAndKeepsTheSiblingsRawSpelling()
    {
        var (keymap, diagnostics) = ParseKeymap("command \"Boom\" opt+d|COMMAND+Shift+A echo boom");
        Assert.Equal("COMMAND+Shift+A", Assert.Single(keymap.Commands).Shortcut);
        Assert.Equal([new KeymapDiagnostic(0,
            "custom command 'Boom' shortcut 'opt+d' conflicts with a built-in; alternative dropped")], diagnostics);
    }

    [Fact]
    public void CommandWithEveryAlternativeShadowedEndsUpPaletteOnly()
    {
        var (keymap, diagnostics) = ParseKeymap("command \"Boom\" opt+d|opt+n echo boom");
        Assert.Equal("echo boom", Assert.Single(keymap.Commands).Command);
        Assert.Equal("", keymap.Commands[0].Shortcut);
        Assert.Equal(2, diagnostics.Count);
        Assert.All(diagnostics, d => Assert.Contains("conflicts with a built-in", d.Message));
    }

    [Fact]
    public void CommandAlternativeConflictingWithABuiltinAlternativeLosesOnlyThatKey()
    {
        var (keymap, diagnostics) = ParseKeymap(
            "map cmd+t|ctrl+a>s toggle_split\ncommand \"Boom\" ctrl+a>s|ctrl+b>s echo boom");
        Assert.Equal(new Chord(Modifiers.Command, "t"), keymap.EquivalentFor(BuiltinAction.ToggleSplit));
        AssertSequences(keymap, BuiltinAction.ToggleSplit);
        Assert.Equal("ctrl+b>s", keymap.Commands[0].Shortcut);
        Assert.Equal(
        [
            new KeymapDiagnostic(0,
                "custom command 'Boom' shortcut 'ctrl+a>s' conflicts with built-in 'toggle_split'; alternative dropped"),
            new KeymapDiagnostic(1,
                "built-in 'toggle_split' chord 'ctrl+a>s' conflicts with custom command 'Boom'; alternative dropped"),
        ], diagnostics);
    }

    [Fact]
    public void BuiltinVersusBuiltinAlternativesDropBothAndKeepTheirMenuChords()
    {
        var (keymap, diagnostics) = ParseKeymap(
            "map cmd+t|ctrl+a>s toggle_split\nmap cmd+y|ctrl+a>s new_session");
        Assert.Equal(new Chord(Modifiers.Command, "t"), keymap.EquivalentFor(BuiltinAction.ToggleSplit));
        Assert.Equal(new Chord(Modifiers.Command, "y"), keymap.EquivalentFor(BuiltinAction.NewSession));
        Assert.Empty(keymap.BuiltinSequences);
        Assert.Equal(2, diagnostics.Count);
        Assert.Contains(diagnostics, d => d.Line == 1 && d.Message.Contains("conflicts with built-in 'new_session'"));
        Assert.Contains(diagnostics, d => d.Line == 2 && d.Message.Contains("conflicts with built-in 'toggle_split'"));
    }

    [Fact]
    public void PrefixConflictBetweenAlternativesDropsBothSidesAndKeepsSiblings()
    {
        var (keymap, diagnostics) = ParseKeymap(
            "command \"Lead\" ctrl+space|cmd+y echo lead\ncommand \"Seq\" ctrl+space>s|cmd+u echo seq");
        Assert.Equal(["cmd+y", "cmd+u"], keymap.Commands.Select(c => c.Shortcut));
        Assert.Equal(2, diagnostics.Count);
        Assert.Contains(diagnostics, d => d.Message.Contains("shortcut 'ctrl+space'") && d.Message.Contains("'Seq'"));
        Assert.Contains(diagnostics, d => d.Message.Contains("shortcut 'ctrl+space>s'") && d.Message.Contains("'Lead'"));
    }

    [Fact]
    public void EveryAlternativeShadowedByItsOwnShorterSiblingIsDropped()
    {
        var (keymap, diagnostics) = ParseKeymap("command \"X\" ctrl+a>b|ctrl+a|ctrl+a>c echo hi");
        Assert.Equal("ctrl+a", keymap.Commands[0].Shortcut);
        Assert.Equal(
        [
            "custom command 'X' shortcut 'ctrl+a>b' conflicts with custom command 'X'; alternative dropped",
            "custom command 'X' shortcut 'ctrl+a>c' conflicts with custom command 'X'; alternative dropped",
        ], diagnostics.Select(d => d.Message));
    }

    [Theory]
    [InlineData("ctrl+a>b|ctrl+a", "ctrl+a|ctrl+a>b", "ctrl+a>c")]
    [InlineData("ctrl+a>b|ctrl+a", "ctrl+a|ctrl+a>b", "ctrl+a")]
    public void AlternativeOrderInsideOneBindingDoesNotDecideAnotherBindingsFate(string one, string other, string second)
    {
        (string[] Shortcuts, HashSet<string> Messages) Run(string alternatives)
        {
            var (keymap, diagnostics) = ParseKeymap($"command \"A\" {alternatives} echo a\ncommand \"B\" {second} echo b");
            return (keymap.Commands.Select(c => c.Shortcut).ToArray(), diagnostics.Select(d => d.Message).ToHashSet());
        }
        Assert.Equal(["", ""], Run(one).Shortcuts);
        Assert.Equal(["", ""], Run(other).Shortcuts);
        Assert.Equal(Run(one).Messages.Order(), Run(other).Messages.Order());
    }

    [Fact]
    public void SiblingOrderDoesNotDecideWhichThirdBindingSurvives()
    {
        static string[] Run(string alternatives) => ParseKeymap(
                $"command \"A\" {alternatives} echo a\ncommand \"B\" ctrl+x echo b\ncommand \"C\" ctrl+x>2 echo c")
            .Keymap.Commands.Select(c => c.Shortcut).ToArray();
        Assert.Equal(Run("ctrl+x>1|ctrl+x>2"), Run("ctrl+x>2|ctrl+x>1"));
    }

    [Fact]
    public void ABindConflictingWithTwoOthersDropsBothOfThemInEitherLineOrder()
    {
        string[] lines = ["command \"A\" ctrl+a>b echo a", "command \"B\" ctrl+a echo b", "command \"C\" ctrl+a>c echo c"];
        foreach (var text in new[] { string.Join('\n', lines), string.Join('\n', lines.Reverse()) })
        {
            var (keymap, diagnostics) = ParseKeymap(text);
            Assert.Equal(["", "", ""], keymap.Commands.Select(c => c.Shortcut));
            Assert.Equal(3, diagnostics.Count);
        }
    }

    [Fact]
    public void LineOrderDoesNotDecideWhichBindingsSurvive()
    {
        string[] lines =
        [
            "map cmd+t|ctrl+a>t toggle_split",
            "command \"Boom\" ctrl+a>t|ctrl+b>t echo boom",
            "command \"Lead\" ctrl+c echo lead",
            "command \"Seq\" ctrl+c>s echo seq",
            "map cmd+y|ctrl+d>n new_session",
        ];
        List<string> Run(params int[] order) =>
            BindingSummary(ParseKeymap(string.Join('\n', order.Select(i => lines[i]))).Keymap);

        var forward = Run(0, 1, 2, 3, 4);
        Assert.Contains("toggle_split=cmd+t", forward);
        Assert.Contains("new_session=cmd+y|ctrl+d>n", forward);
        Assert.Contains("Boom=ctrl+b>t", forward);
        Assert.Contains("Lead=", forward);
        Assert.Contains("Seq=", forward);
        Assert.Equal(forward, Run(4, 3, 2, 1, 0));
        Assert.Equal(forward, Run(2, 4, 0, 3, 1));
    }

    [Fact]
    public void SingleAlternativeConflictDiagnosticsKeepTheirWording()
    {
        Assert.Equal(["custom command 'Boom' shortcut 'opt+d' conflicts with a built-in; keybind dropped"],
            ParseKeymap("command \"Boom\" opt+d echo boom").Diagnostics.Select(d => d.Message));
        Assert.Equal(["custom command 'Boom' shortcut 'ctrl+1' conflicts with a reserved shortcut; keybind dropped"],
            ParseKeymap("command \"Boom\" ctrl+1 echo boom").Diagnostics.Select(d => d.Message));
    }

    /// <summary>A realistic keymap.conf with no `|` and no multi-chord `map`: what it did before
    /// alternatives existed must not change.</summary>
    [Fact]
    public void PipeFreeKeymapParsesExactlyAsItDidBeforeAlternatives()
    {
        var (keymap, diagnostics) = ParseKeymap("""
            # regression fixture: no `|` anywhere, no multi-chord map
            map cmd+shift+e toggle_split
            map t toggle_sidebar
            map ctrl+cmd+left focus_left_pane
            map opt+w new_session

            command "Deploy" cmd+shift+y ./deploy.sh
            command "Open Notes" vim {AGT_SESSION_PWD}/notes.md
            command "Clash" command+shift+e echo clash
            command "First" control+shift+g echo one
            command "Second" ctrl+shift+g echo two
            """);

        Assert.Equal(new Dictionary<BuiltinAction, Chord>
        {
            [BuiltinAction.ToggleSplit] = new(Modifiers.Command | Modifiers.Shift, "e"),
            [BuiltinAction.ToggleSidebar] = new(Modifiers.None, "t"),
            [BuiltinAction.FocusLeftPane] = new(Modifiers.Control | Modifiers.Command, "left"),
        }, keymap.BuiltinOverrides.ToDictionary());
        Assert.Empty(keymap.BuiltinSequences);
        Assert.Empty(keymap.UnboundDefaults);
        Assert.Equal(["cmd+shift+y", "", "", "", ""], keymap.Commands.Select(c => c.Shortcut));
        Assert.Equal(["./deploy.sh", "vim {AGT_SESSION_PWD}/notes.md", "echo clash", "echo one", "echo two"],
            keymap.Commands.Select(c => c.Command));
        Assert.Equal(
        [
            new KeymapDiagnostic(5, "chord conflicts with built-in 'close_session'; map skipped"),
            new KeymapDiagnostic(0, "custom command 'Clash' shortcut 'command+shift+e' conflicts with a built-in; keybind dropped"),
            new KeymapDiagnostic(0, "custom command 'First' shortcut 'control+shift+g' conflicts with custom command 'Second'; keybind dropped"),
            new KeymapDiagnostic(0, "custom command 'Second' shortcut 'ctrl+shift+g' conflicts with custom command 'First'; keybind dropped"),
        ], diagnostics);
    }

    [Theory]
    [InlineData("map ctrl+shift+f1 toggle_split")]
    [InlineData("map cmd+shift+f1 toggle_split")]
    [InlineData("map ctrl+cmd+shift+f1 toggle_split")]
    public void TheKeyboardShortcutsChordIsReservedOnWindows(string line)
    {
        // Ctrl+Shift+F1 opens Keyboard Shortcuts in every window, and cmd folds onto Ctrl.
        var (keymap, diagnostics) = ParseKeymap(line);
        Assert.Equal(Shipped(BuiltinAction.ToggleSplit), keymap.EquivalentFor(BuiltinAction.ToggleSplit));
        Assert.EndsWith("is a reserved shortcut; map skipped", Assert.Single(diagnostics).Message);
    }

    [Fact]
    public void ALateDefaultIsVacatedForAnAlternativeOfAnotherBinding()
    {
        // cmd+shift+g ships on dashboard; a monitor alternative that starts with it keeps it.
        var (keymap, diagnostics) = ParseKeymap("map cmd+t|cmd+shift+g>x toggle_split");
        Assert.Empty(diagnostics);
        AssertSequences(keymap, BuiltinAction.ToggleSplit, "cmd+shift+g>x");
        Assert.Null(keymap.EquivalentFor(BuiltinAction.Dashboard));
    }
}
