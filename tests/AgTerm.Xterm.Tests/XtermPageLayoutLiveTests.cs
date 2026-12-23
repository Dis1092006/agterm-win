using System.Text;
using AgTerm.App;
using AgTerm.Core.Input;
using AgTerm.Core.Keymap;

namespace AgTerm.Xterm.Tests;

/// <summary>The layout conversion against the REAL page: the chord, the line snapshot, the paste report and the screen switch.</summary>
[Collection("webview2")]
public class XtermPageLayoutLiveTests
{
    private const string Del6 = "\u007f\u007f\u007f\u007f\u007f\u007f";
    private static readonly PhysicalChord Pause = new(false, false, false, "pause");

    private readonly WebView2Fixture _webView;

    public XtermPageLayoutLiveTests(WebView2Fixture webView)
    {
        _webView = webView;
    }

    private async Task<(XtermPage Page, Microsoft.Web.WebView2.WinForms.WebView2 View)> BootPageAsync()
    {
        var view = await _webView.CreateWebViewAsync();
        var page = await _webView.RunAsync(async _ =>
        {
            var p = new XtermPage(new Win32ScriptHost(view.CoreWebView2));
            await p.InitializeAsync();
            return p;
        });
        return (page, view);
    }

    private Task RunScriptAsync(Microsoft.Web.WebView2.WinForms.WebView2 view, string script) =>
        _webView.RunAsync(async _ => await view.CoreWebView2.ExecuteScriptAsync(script));

    private Task FeedAsync(XtermTerminal terminal, string text) =>
        _webView.RunAsync(_ =>
        {
            terminal.FeedOutput(Encoding.UTF8.GetBytes(text));
            return Task.FromResult(0);
        });

    private async Task WaitForTextAsync(XtermTerminal terminal, string contains)
    {
        var deadline = Environment.TickCount64 + 30000;
        var text = "";
        while (Environment.TickCount64 < deadline)
        {
            text = await _webView.RunAsync(_ => terminal.ReadTextAsync(all: true, lines: null));
            if (text.Contains(contains)) return;
            await Task.Delay(50);
        }
        Assert.Fail($"pane text never contained \"{contains}\"; buffer:\n{text}");
    }

    private static async Task WaitForCountAsync<T>(EventRecorder<T> recorder, int count)
    {
        var deadline = Environment.TickCount64 + 30000;
        while (recorder.Count < count && Environment.TickCount64 < deadline) await Task.Delay(25);
        Assert.True(recorder.Count >= count, $"expected {count} events, got {recorder.Count}");
    }

    private static string DispatchKeys(string pane, params (string Key, string Code, bool Shift, bool Ctrl)[] keys) =>
        "(() => {" + string.Concat(keys.Select(k =>
            $"agterm.dispatchKey(\"{pane}\", {{key:\"{k.Key}\", code:\"{k.Code}\", shiftKey:{(k.Shift ? "true" : "false")}, ctrlKey:{(k.Ctrl ? "true" : "false")}}});")) + "})()";

    private static (string, string, bool, bool) Plain(string key, string code) => (key, code, false, false);

    private static readonly (string, string, bool, bool)[] GhbdtnKeys =
    [
        Plain("g", "KeyG"), Plain("h", "KeyH"), Plain("b", "KeyB"), Plain("d", "KeyD"), Plain("t", "KeyT"), Plain("n", "KeyN"),
    ];

    private static HotkeyManifest LayoutManifest(long generation = 1, params LayoutChord[] chords) =>
        new(generation, 2000, [Pause], [], chords.Length > 0 ? chords : [new LayoutChord(false, false, false, "pause", "convert")]);

    [Fact]
    public async Task A_key_pressed_right_after_the_layout_chord_reaches_the_pty_after_the_replacement()
    {
        var (page, view) = await BootPageAsync();
        var terminal = await _webView.RunAsync(_ => page.OpenTerminalAsync("layout-order"));
        var writes = new EventRecorder<string>();
        var input = new PaneInput(text =>
        {
            writes.Add(text);
            return true;
        });
        var layouts = new FakeKeyboardLayouts();
        new PaneLayoutConversion(input, layouts, () => null).Attach(terminal);
        terminal.DataReceived += input.Typed;
        await _webView.RunAsync(_ => page.SetHotkeyManifestAsync(LayoutManifest()));
        await FeedAsync(terminal, "❯ ");

        await RunScriptAsync(view, DispatchKeys("layout-order", GhbdtnKeys));
        await WaitForCountAsync(writes, 6);
        await FeedAsync(terminal, "ghbdtn");
        await WaitForTextAsync(terminal, "❯ ghbdtn");
        await RunScriptAsync(view, DispatchKeys("layout-order", Plain("Pause", "Pause"), Plain("x", "KeyX")));
        await WaitForCountAsync(writes, 8);

        Assert.Equal(["g", "h", "b", "d", "t", "n", Del6 + "привет", "x"], writes);
        Assert.Equal(["activate:00000419"], layouts.Calls.Where(c => c.StartsWith("activate")));
    }

    [Fact]
    public async Task The_page_sends_the_text_before_the_cursor_with_its_trailing_space()
    {
        var (page, view) = await BootPageAsync();
        var terminal = await _webView.RunAsync(_ => page.OpenTerminalAsync("layout-space"));
        var steps = new EventRecorder<(LayoutStep Step, LineSnapshot Line)>();
        terminal.LayoutStepRequested += (step, line) => steps.Add((step, line));
        await _webView.RunAsync(_ => page.SetHotkeyManifestAsync(LayoutManifest()));
        await FeedAsync(terminal, "$ one\r\n❯ ghbdtn ");
        await WaitForTextAsync(terminal, "❯ ghbdtn");

        await RunScriptAsync(view, DispatchKeys("layout-space", Plain("Pause", "Pause")));
        await WaitForCountAsync(steps, 1);

        Assert.Equal((LayoutStep.Convert, new LineSnapshot("❯ ghbdtn ", false)), steps[0]);
    }

    [Fact]
    public async Task A_cursor_moved_past_the_text_is_reported_with_the_blank_cells_it_passed()
    {
        var (page, view) = await BootPageAsync();
        var terminal = await _webView.RunAsync(_ => page.OpenTerminalAsync("layout-padding"));
        var steps = new EventRecorder<LineSnapshot>();
        terminal.LayoutStepRequested += (_, line) => steps.Add(line);
        await _webView.RunAsync(_ => page.SetHotkeyManifestAsync(LayoutManifest()));
        await FeedAsync(terminal, "❯ gh\u001b[3C");
        await WaitForTextAsync(terminal, "❯ gh");
        var column = await _webView.RunAsync(_ => terminal.ReadCursorColumnAsync());
        Assert.Equal(7, column);

        await RunScriptAsync(view, DispatchKeys("layout-padding", Plain("Pause", "Pause")));
        await WaitForCountAsync(steps, 1);

        Assert.Equal(new LineSnapshot("❯ gh   ", false), steps[0]);
    }

    [Fact]
    public async Task A_wrapped_line_is_reported_as_wrapped()
    {
        var (page, view) = await BootPageAsync();
        var terminal = await _webView.RunAsync(_ => page.OpenTerminalAsync("layout-wrapped"));
        var steps = new EventRecorder<LineSnapshot>();
        terminal.LayoutStepRequested += (_, line) => steps.Add(line);
        await _webView.RunAsync(_ => page.SetHotkeyManifestAsync(LayoutManifest()));
        await FeedAsync(terminal, new string('a', terminal.Cols) + "tail");
        await WaitForTextAsync(terminal, "tail");

        await RunScriptAsync(view, DispatchKeys("layout-wrapped", Plain("Pause", "Pause")));
        await WaitForCountAsync(steps, 1);

        Assert.Equal(new LineSnapshot("tail", true), steps[0]);
    }

    [Fact]
    public async Task The_revert_chord_posts_a_revert_step_and_no_chord()
    {
        var (page, view) = await BootPageAsync();
        var terminal = await _webView.RunAsync(_ => page.OpenTerminalAsync("layout-revert"));
        var steps = new EventRecorder<LayoutStep>();
        var chords = new EventRecorder<PhysicalChord>();
        terminal.LayoutStepRequested += (step, _) => steps.Add(step);
        page.ChordPressed += (_, chord) => chords.Add(chord);
        await _webView.RunAsync(_ => page.SetHotkeyManifestAsync(new HotkeyManifest(
            1, 2000, [Pause, new(false, false, true, "pause")], [],
            [new LayoutChord(false, false, false, "pause", "convert"), new LayoutChord(false, false, true, "pause", "revert")])));

        await RunScriptAsync(view, DispatchKeys("layout-revert", ("Pause", "Pause", true, false), Plain("Pause", "Pause")));
        await WaitForCountAsync(steps, 2);
        await Task.Delay(200);

        Assert.Equal([LayoutStep.Revert, LayoutStep.Convert], steps);
        Assert.Empty(chords);
    }

    [Fact]
    public async Task A_held_layout_chord_is_consumed_but_runs_one_step_per_press()
    {
        var (page, view) = await BootPageAsync();
        var terminal = await _webView.RunAsync(_ => page.OpenTerminalAsync("layout-repeat"));
        var steps = new EventRecorder<LayoutStep>();
        var chords = new EventRecorder<PhysicalChord>();
        var typed = new EventRecorder<string>();
        var keystrokes = new EventRecorder<string>();
        terminal.LayoutStepRequested += (step, _) => steps.Add(step);
        terminal.DataReceived += typed.Add;
        terminal.KeyTyped += (code, _, _, _, _, _) => keystrokes.Add(code);
        page.ChordPressed += (_, chord) => chords.Add(chord);
        await _webView.RunAsync(_ => page.SetHotkeyManifestAsync(LayoutManifest()));

        await RunScriptAsync(view,
            "(() => {" +
            "agterm.dispatchKey(\"layout-repeat\", {key:\"Pause\", code:\"Pause\", repeat:true});" +
            "agterm.dispatchKey(\"layout-repeat\", {key:\"Pause\", code:\"Pause\", repeat:true});" +
            "agterm.dispatchKey(\"layout-repeat\", {key:\"Pause\", code:\"Pause\"});" +
            "agterm.dispatchKey(\"layout-repeat\", {key:\"Pause\", code:\"Pause\", repeat:true});" +
            "})()");
        await WaitForCountAsync(steps, 1);
        await Task.Delay(300);

        Assert.Equal([LayoutStep.Convert], steps);
        Assert.Empty(chords);
        Assert.Empty(typed);
        Assert.Empty(keystrokes);
    }

    [Fact]
    public async Task A_layout_chord_during_an_input_method_composition_is_consumed_and_runs_no_step()
    {
        var (page, view) = await BootPageAsync();
        var terminal = await _webView.RunAsync(_ => page.OpenTerminalAsync("layout-compose"));
        var steps = new EventRecorder<LayoutStep>();
        var chords = new EventRecorder<PhysicalChord>();
        var typed = new EventRecorder<string>();
        terminal.LayoutStepRequested += (step, _) => steps.Add(step);
        terminal.DataReceived += typed.Add;
        page.ChordPressed += (_, chord) => chords.Add(chord);
        await _webView.RunAsync(_ => page.SetHotkeyManifestAsync(LayoutManifest()));

        await RunScriptAsync(view,
            "(() => {" +
            "agterm.dispatchKey(\"layout-compose\", {key:\"Pause\", code:\"Pause\", isComposing:true});" +
            "agterm.dispatchKey(\"layout-compose\", {key:\"Pause\", code:\"Pause\"});" +
            "})()");
        await WaitForCountAsync(steps, 1);
        await Task.Delay(300);

        Assert.Equal([LayoutStep.Convert], steps);
        Assert.Empty(chords);
        Assert.Empty(typed);
    }

    [Fact]
    public async Task A_composition_resets_the_journal_before_a_layout_chord_pressed_ahead_of_its_text()
    {
        var (page, view) = await BootPageAsync();
        var terminal = await _webView.RunAsync(_ => page.OpenTerminalAsync("layout-commit"));
        var sequence = new EventRecorder<string>();
        terminal.Pasted += () => sequence.Add("reset");
        terminal.LayoutStepRequested += (_, _) => sequence.Add("step");
        terminal.DataReceived += _ => sequence.Add("data");
        await _webView.RunAsync(_ => page.SetHotkeyManifestAsync(LayoutManifest()));

        // xterm sends the composed text from a timer after compositionend: the chord in the same script call runs first
        await RunScriptAsync(view,
            "(() => {" +
            "const ta = document.querySelector('[data-pane-id=\"layout-commit\"] .xterm-helper-textarea');" +
            "ta.focus();" +
            "ta.dispatchEvent(new CompositionEvent('compositionstart', { bubbles: true, data: '' }));" +
            "ta.value = '\\u6f22';" +
            "ta.dispatchEvent(new CompositionEvent('compositionupdate', { bubbles: true, data: '\\u6f22' }));" +
            "ta.dispatchEvent(new CompositionEvent('compositionend', { bubbles: true, data: '\\u6f22' }));" +
            "agterm.dispatchKey(\"layout-commit\", {key:\"Pause\", code:\"Pause\"});" +
            "})()");
        await WaitForCountAsync(sequence, 3);

        Assert.Equal(["reset", "step", "data"], sequence);
    }

    [Fact]
    public async Task The_release_of_a_layout_chord_is_consumed_even_after_its_modifier_was_released()
    {
        var (page, view) = await BootPageAsync();
        var terminal = await _webView.RunAsync(_ => page.OpenTerminalAsync("layout-release"));
        var steps = new EventRecorder<LayoutStep>();
        var typed = new EventRecorder<string>();
        terminal.LayoutStepRequested += (step, _) => steps.Add(step);
        terminal.DataReceived += typed.Add;
        var altL = new PhysicalChord(false, true, false, "l");
        await _webView.RunAsync(_ => page.SetHotkeyManifestAsync(new HotkeyManifest(
            1, 2000, [altL], [], [new LayoutChord(false, true, false, "l", "convert")])));
        // in win32 input mode xterm encodes a key release as a record of its own
        await FeedAsync(terminal, "\u001b[?9001hready");
        await WaitForTextAsync(terminal, "ready");

        await RunScriptAsync(view,
            "(() => {" +
            "agterm.dispatchKey(\"layout-release\", {key:\"l\", code:\"KeyL\", altKey:true});" +
            "agterm.dispatchKey(\"layout-release\", {key:\"l\", code:\"KeyL\", altKey:true, repeat:true});" +
            "agterm.textareaFor(\"layout-release\").dispatchEvent(new KeyboardEvent(\"keyup\", " +
            "{key:\"l\", code:\"KeyL\", cancelable:true}));" +
            "})()");
        await WaitForCountAsync(steps, 1);
        await Task.Delay(300);

        Assert.Equal([LayoutStep.Convert], steps);
        Assert.Empty(typed);
    }

    [Fact]
    public async Task A_builtin_chord_that_is_not_a_layout_chord_still_posts_chord()
    {
        var (page, view) = await BootPageAsync();
        var terminal = await _webView.RunAsync(_ => page.OpenTerminalAsync("layout-other"));
        var steps = new EventRecorder<LayoutStep>();
        var chords = new EventRecorder<PhysicalChord>();
        terminal.LayoutStepRequested += (step, _) => steps.Add(step);
        page.ChordPressed += (_, chord) => chords.Add(chord);
        var other = new PhysicalChord(false, true, false, "n");
        await _webView.RunAsync(_ => page.SetHotkeyManifestAsync(new HotkeyManifest(
            1, 2000, [Pause, other], [], [new LayoutChord(false, false, false, "pause", "convert")])));

        await RunScriptAsync(view, "agterm.dispatchKey(\"layout-other\", {key:\"n\", code:\"KeyN\", altKey:true})");
        await WaitForCountAsync(chords, 1);
        await Task.Delay(200);

        Assert.Equal([other], chords);
        Assert.Empty(steps);
    }

    [Fact]
    public async Task Without_layout_chords_the_layout_key_posts_chord_as_before()
    {
        var (page, view) = await BootPageAsync();
        var terminal = await _webView.RunAsync(_ => page.OpenTerminalAsync("layout-none"));
        var steps = new EventRecorder<LayoutStep>();
        var chords = new EventRecorder<PhysicalChord>();
        terminal.LayoutStepRequested += (step, _) => steps.Add(step);
        page.ChordPressed += (_, chord) => chords.Add(chord);
        await _webView.RunAsync(_ => page.SetHotkeyManifestAsync(new HotkeyManifest(1, 2000, [Pause], [])));

        await RunScriptAsync(view, DispatchKeys("layout-none", Plain("Pause", "Pause")));
        await WaitForCountAsync(chords, 1);
        await Task.Delay(200);

        Assert.Equal([Pause], chords);
        Assert.Empty(steps);
    }

    [Theory]
    [InlineData("""[{ctrl:false,alt:false,shift:false,key:"pause",step:"sideways"}]""", "false")]
    [InlineData("""[{ctrl:false,alt:false,shift:false,key:"pause"}]""", "false")]
    [InlineData("""[{ctrl:false,alt:false,key:"pause",step:"convert"}]""", "false")]
    [InlineData("\"pause\"", "false")]
    [InlineData("""[{ctrl:false,alt:false,shift:false,key:"pause",step:"revert"}]""", "true")]
    public async Task The_page_accepts_a_manifest_only_when_every_layout_chord_is_well_formed(string layoutChords, string accepted)
    {
        var (_, view) = await BootPageAsync();

        var result = await _webView.RunAsync(async _ => await view.CoreWebView2.ExecuteScriptAsync(
            "agterm.setHotkeyManifest({generation:5,leaderTimeoutMs:1000,builtinSingles:[],customBindings:[]," +
            $"layoutChords:{layoutChords}}})"));

        Assert.Equal(accepted, result);
    }

    [Fact]
    public async Task The_compatibility_chord_table_drops_the_layout_chords()
    {
        var (page, view) = await BootPageAsync();
        var terminal = await _webView.RunAsync(_ => page.OpenTerminalAsync("layout-compat"));
        var steps = new EventRecorder<LayoutStep>();
        var chords = new EventRecorder<PhysicalChord>();
        terminal.LayoutStepRequested += (step, _) => steps.Add(step);
        page.ChordPressed += (_, chord) => chords.Add(chord);
        await _webView.RunAsync(_ => page.SetHotkeyManifestAsync(LayoutManifest()));
        await _webView.RunAsync(_ => page.SetInterceptChordsAsync([Pause]));

        await RunScriptAsync(view, DispatchKeys("layout-compat", Plain("Pause", "Pause")));
        await WaitForCountAsync(chords, 1);
        await Task.Delay(200);

        Assert.Empty(steps);
    }

    [Fact]
    public async Task A_layout_chord_that_completes_a_custom_sequence_runs_the_custom_command()
    {
        var (page, view) = await BootPageAsync();
        var terminal = await _webView.RunAsync(_ => page.OpenTerminalAsync("layout-sequence"));
        var custom = new EventRecorder<CustomHotkeyEvent>();
        var steps = new EventRecorder<LayoutStep>();
        var chords = new EventRecorder<PhysicalChord>();
        page.CustomCommandPressed += custom.Add;
        terminal.LayoutStepRequested += (step, _) => steps.Add(step);
        page.ChordPressed += (_, chord) => chords.Add(chord);
        var l = new PhysicalChord(false, false, false, "l");
        await _webView.RunAsync(_ => page.SetHotkeyManifestAsync(new HotkeyManifest(
            1, 5000, [l], [new(Guid.NewGuid(), [new(true, false, false, "a"), l])],
            [new LayoutChord(false, false, false, "l", "convert")])));

        await RunScriptAsync(view, DispatchKeys("layout-sequence", ("a", "KeyA", false, true), Plain("l", "KeyL")));
        await WaitForCountAsync(custom, 1);
        await Task.Delay(200);
        Assert.Empty(steps);
        Assert.Empty(chords);

        await RunScriptAsync(view, DispatchKeys("layout-sequence", Plain("l", "KeyL")));
        await WaitForCountAsync(steps, 1);
        await Task.Delay(200);

        Assert.Single(custom);
        Assert.Single(steps);
        Assert.Empty(chords);
    }

    [Fact]
    public async Task A_leader_sequence_of_a_layout_action_runs_the_step_with_the_text_on_the_line()
    {
        var (page, view) = await BootPageAsync();
        var terminal = await _webView.RunAsync(_ => page.OpenTerminalAsync("layout-leader"));
        var steps = new EventRecorder<LayoutStep>();
        var sequences = new EventRecorder<BuiltinSequenceEvent>();
        terminal.LayoutStepRequested += (step, _) => steps.Add(step);
        page.BuiltinSequencePressed += sequences.Add;
        await _webView.RunAsync(_ => page.SetHotkeyManifestAsync(new HotkeyManifest(1, 5000, [], [])
        {
            BuiltinSequences = [new("revert_layout", [new(false, false, false, "f6"), new(false, false, false, "l")], "revert")],
        }));

        await RunScriptAsync(view, DispatchKeys("layout-leader", Plain("F6", "F6"), Plain("l", "KeyL")));
        await WaitForCountAsync(steps, 1);
        await Task.Delay(200);

        Assert.Single(steps);
        Assert.Empty(sequences);
    }

    [Fact]
    public async Task A_layout_chord_in_a_zoomed_pane_follows_the_zoom_passthrough()
    {
        var (page, view) = await BootPageAsync();
        var terminal = await _webView.RunAsync(_ => page.OpenTerminalAsync("layout-zoom"));
        var steps = new EventRecorder<LayoutStep>();
        var typed = new EventRecorder<string>();
        terminal.LayoutStepRequested += (step, _) => steps.Add(step);
        terminal.KeyTyped += (_, key, _, _, _, _) => typed.Add(key);
        await _webView.RunAsync(_ => page.ApplyLayoutAsync(new TerminalLayout.Zoomed(1, "layout-zoom")));
        await _webView.RunAsync(_ => page.SetHotkeyManifestAsync(LayoutManifest(), zoomPassthroughSingles: [Pause]));

        await RunScriptAsync(view, DispatchKeys("layout-zoom", Plain("Pause", "Pause")));
        await WaitForCountAsync(typed, 1);
        await Task.Delay(200);

        Assert.Equal(["Pause"], typed);
        Assert.Empty(steps);
    }

    [Fact]
    public async Task Leaving_the_alternate_screen_posts_a_buffer_change()
    {
        var (page, _) = await BootPageAsync();
        var terminal = await _webView.RunAsync(_ => page.OpenTerminalAsync("layout-buffer"));
        var changes = new EventRecorder<bool>();
        terminal.BufferChanged += changes.Add;

        await FeedAsync(terminal, "\u001b[?1049h");
        await FeedAsync(terminal, "\u001b[?1049l");
        await WaitForCountAsync(changes, 2);

        Assert.Equal([true, false], changes);
    }

    [Theory]
    [InlineData("agterm.paste")]
    [InlineData("paste event on the textarea")]
    [InlineData("right-click with PSReadLine")]
    [InlineData("Shift+Insert with PSReadLine")]
    [InlineData("Ctrl+V with PSReadLine")]
    public async Task Every_paste_path_reports_the_paste_before_its_data(string path)
    {
        var (page, view) = await BootPageAsync();
        var terminal = await _webView.RunAsync(_ => page.OpenTerminalAsync("layout-paste", readlineMarker: true));
        var sequence = new EventRecorder<string>();
        terminal.Pasted += () => sequence.Add("pasted");
        terminal.DataReceived += data => sequence.Add("data");
        await PrepareReadlineAsync(terminal, view, path);

        await RunScriptAsync(view, PasteScript(path));
        await WaitForCountAsync(sequence, 2);

        Assert.Equal("pasted", sequence[0]);
        Assert.Equal("data", sequence[1]);
    }

    private async Task PrepareReadlineAsync(XtermTerminal terminal, Microsoft.Web.WebView2.WinForms.WebView2 view, string path)
    {
        if (!path.Contains("PSReadLine")) return;
        var mode = path.StartsWith("Ctrl+V", StringComparison.Ordinal) ? "ctrl-v" : "shift-insert";
        await FeedAsync(terminal, $"\u001b[?9001h\u001b]7777;agterm-readline=1;paste={mode}\u0007");
        var deadline = Environment.TickCount64 + 30000;
        while (Environment.TickCount64 < deadline)
        {
            var state = await _webView.RunAsync(async _ => await view.CoreWebView2.ExecuteScriptAsync(
                "JSON.stringify(agterm.readlineState(\"layout-paste\"))"));
            if (state.Contains("\\\"reading\\\":true")) return;
            await Task.Delay(50);
        }
        Assert.Fail("the pane never started reading a line");
    }

    private static string PasteScript(string path) => path switch
    {
        "agterm.paste" => "agterm.paste(\"layout-paste\", \"hello\")",
        "paste event on the textarea" =>
            """
            (() => {
              const data = new DataTransfer();
              data.setData('text/plain', 'hello');
              agterm.textareaFor("layout-paste").dispatchEvent(new ClipboardEvent('paste', { clipboardData: data, bubbles: true, cancelable: true }));
            })()
            """,
        "right-click with PSReadLine" =>
            "document.querySelector('[data-pane-id=\"layout-paste\"]').dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, cancelable: true }))",
        "Shift+Insert with PSReadLine" =>
            "agterm.dispatchKey(\"layout-paste\", {key:\"Insert\", code:\"Insert\", shiftKey:true})",
        "Ctrl+V with PSReadLine" =>
            "agterm.dispatchKey(\"layout-paste\", {key:\"v\", code:\"KeyV\", ctrlKey:true})",
        _ => throw new ArgumentOutOfRangeException(nameof(path)),
    };
}
