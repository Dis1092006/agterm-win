using System.Text;
using AgTerm.App;
using AgTerm.Core.Keymap;

namespace AgTerm.Xterm.Tests;

/// <summary>The --repeat window of a leader sequence against the REAL page, with key presses and releases.</summary>
[Collection("webview2")]
public class XtermPageRepeatLiveTests(WebView2Fixture webView)
{
    private const int Long = 600_000;
    private static readonly PhysicalChord Leader = new(true, false, false, "a");
    private static readonly Guid Repeating = Guid.NewGuid();

    private sealed class Rig
    {
        public required XtermPage Page { get; init; }
        public EventRecorder<string> Log { get; } = new();
        public required Func<string, Task<string>> Script { get; init; }

        /// <summary>Keys as "ctrl+a", "n"; "-n" is a release, "~n" an autorepeat, "!n" a press without its release.</summary>
        public Task KeysAsync(string keys, string pane = "repeat-one") => Script(
            $$"""
            (() => {
              for (const item of "{{keys}}".split(" ")) {
                const mark = "-~!".includes(item[0]) ? item[0] : "";
                const parts = item.slice(mark.length).split("+");
                const name = parts.pop();
                const key = { esc: "Escape", left: "ArrowLeft" }[name] || name;
                const code = key.length === 1 ? "Key" + key.toUpperCase() : key;
                const send = (type, repeat) => {
                  const ev = new KeyboardEvent(type, {
                    key, code, repeat, ctrlKey: parts.includes("ctrl"), bubbles: true, cancelable: true,
                  });
                  const keyCode = agterm.syntheticKeyCodeFromKey(key);
                  Object.defineProperty(ev, "keyCode", { value: keyCode });
                  Object.defineProperty(ev, "which", { value: keyCode });
                  agterm.textareaFor("{{pane}}").dispatchEvent(ev);
                };
                if (mark !== "-") send("keydown", mark === "~");
                if (mark === "-" || mark === "") send("keyup", false);
              }
              return true;
            })()
            """);

        /// <summary>The whole log, with a pause for an event that must not come.</summary>
        public async Task ExpectAsync(params string[] expected)
        {
            var deadline = Environment.TickCount64 + 5000;
            while (Log.Count < expected.Length && Environment.TickCount64 < deadline) await Task.Delay(20);
            await Task.Delay(100);
            Assert.Equal(expected, Log);
        }
    }

    private static BuiltinSequenceBinding Sequence(string action, PhysicalChord tail, bool repeats = true) =>
        new(action, [Leader, tail], null, repeats);

    private static PhysicalChord Key(string key, bool ctrl = false) => new(ctrl, false, false, key);

    private static HotkeyManifest Manifest(int repeatMs = Long, long generation = 1) =>
        new(generation, Long, [Key("n", ctrl: true)], [new(Repeating, [Leader, Key("r")], true)])
        {
            RepeatTimeoutMs = repeatMs,
            BuiltinSequences =
            [
                Sequence("next", Key("n")),
                Sequence("previous", Key("p")),
                Sequence("menu", Key("n", ctrl: true)),
                Sequence("arrow", Key("left")),
                Sequence("once", Key("x"), repeats: false),
            ],
        };

    private async Task<Rig> BootAsync(HotkeyManifest? manifest = null)
    {
        var page = await webView.CreatePageAsync();
        var rig = new Rig { Page = page, Script = script => webView.RunAsync(_ => page.ExecuteScriptAsync(script)) };
        foreach (var pane in new[] { "repeat-one", "repeat-two" })
        {
            var terminal = await webView.RunAsync(_ => page.OpenTerminalAsync(pane));
            terminal.DataReceived += data => rig.Log.Add("data " + data.Replace("\u001b", "ESC"));
        }
        page.BuiltinSequencePressed += hit => rig.Log.Add(hit.Action);
        page.CustomCommandPressed += hit => rig.Log.Add("command " + (hit.CommandId == Repeating));
        page.ChordPressed += (_, chord) => rig.Log.Add("chord " + chord.Key);
        page.DashboardClosed += () => rig.Log.Add("dashboard closed");
        page.DashboardHighlighted += cell => rig.Log.Add("highlight " + cell);
        await webView.RunAsync(_ => page.SetHotkeyManifestAsync(manifest ?? Manifest()));
        return rig;
    }

    [Fact]
    public async Task The_last_key_of_any_repeating_sequence_under_the_prefix_fires_again_alone()
    {
        var rig = await BootAsync();

        await rig.KeysAsync("ctrl+a n n p r n");

        await rig.ExpectAsync("next", "next", "previous", "command True", "next");
    }

    [Fact]
    public async Task Another_key_closes_the_window_and_is_matched_afresh()
    {
        var rig = await BootAsync();

        await rig.KeysAsync("ctrl+a n x n ctrl+a n ctrl+a x n");

        await rig.ExpectAsync("next", "data x", "data n", "next", "once", "data n");
    }

    [Fact]
    public async Task Holding_a_live_tail_fires_it_again_and_any_other_consumed_key_only_once()
    {
        var rig = await BootAsync();

        await rig.KeysAsync("!ctrl+a ~ctrl+a -a !n ~n ~n -n ctrl+a !x ~x ~x -x");

        await rig.ExpectAsync("next", "next", "next", "once");
    }

    [Fact]
    public async Task The_window_times_out_after_the_release_not_after_the_press()
    {
        var rig = await BootAsync(Manifest(repeatMs: 200));

        await rig.KeysAsync("ctrl+a !n");
        await Task.Delay(500);
        await rig.KeysAsync("~n -n");
        await Task.Delay(500);
        await rig.KeysAsync("n");

        await rig.ExpectAsync("next", "next", "data n");
    }

    [Fact]
    public async Task Escape_closes_the_window_and_still_reaches_the_program_but_an_armed_leader_eats_it()
    {
        var rig = await BootAsync();

        await rig.KeysAsync("ctrl+a n esc n ctrl+a !esc ~esc -Escape n");

        await rig.ExpectAsync("next", "data ESC", "data n", "data n");
    }

    [Fact]
    public async Task A_tail_equal_to_a_built_in_chord_repeats_until_the_window_closes()
    {
        var rig = await BootAsync();

        await rig.KeysAsync("ctrl+n ctrl+a ctrl+n ctrl+n esc ctrl+n");

        await rig.ExpectAsync("chord n", "menu", "menu", "data ESC", "chord n");
    }

    [Fact]
    public async Task A_bare_modifier_leaves_the_window_open()
    {
        var rig = await BootAsync();

        await rig.KeysAsync("ctrl+a n Control Shift n");

        await rig.ExpectAsync("next", "next");
    }

    [Fact]
    public async Task On_the_dashboard_a_live_tail_wins_over_the_grid_and_escape_closes_the_grid()
    {
        var rig = await BootAsync();
        Assert.True(await webView.RunAsync(_ => rig.Page.ApplyLayoutAsync(new TerminalLayout.Dashboard(1,
            [new("repeat-one", "A:left"), new("repeat-two", "B:left")], "B:left"))));

        await rig.KeysAsync("ctrl+a left left ctrl+a ctrl+n ctrl+n esc left");

        await rig.ExpectAsync("arrow", "arrow", "menu", "menu", "dashboard closed", "highlight A:left");
    }

    [Fact]
    public async Task The_release_of_a_consumed_key_does_not_reach_a_pane_the_action_moved_the_focus_to()
    {
        var rig = await BootAsync();
        var second = await webView.RunAsync(_ => rig.Page.OpenTerminalAsync("repeat-win32"));
        second.DataReceived += data => rig.Log.Add("second " + data.Replace("\u001b", "ESC"));
        await webView.RunAsync(_ =>
        {
            second.FeedOutput(Encoding.UTF8.GetBytes("\u001b[?9001hready"));
            return Task.FromResult(0);
        });
        var deadline = Environment.TickCount64 + 10000;
        while (await rig.Script("agterm.win32InputModeEncodes('repeat-win32')") != "true"
               && Environment.TickCount64 < deadline) await Task.Delay(20);

        await rig.KeysAsync("ctrl+a !n");
        await rig.KeysAsync("-n n", "repeat-win32");

        await rig.ExpectAsync("next", "next");
    }

    [Theory]
    [InlineData("ctrl+n", "n", "chord n")]
    [InlineData("ctrl+Tab", "Tab", "switcher Tab")]
    public async Task The_release_and_repeats_of_an_app_chord_do_not_reach_the_pane_it_moved_the_focus_to(
        string chord, string key, string fired)
    {
        var rig = await BootAsync();
        rig.Page.SwitcherKeyPressed += switcherKey => rig.Log.Add("switcher " + switcherKey);
        await OpenWin32PaneAsync(rig);

        await rig.KeysAsync("!" + chord);
        await rig.KeysAsync($"~{key} ~{key} -{key}", "repeat-win32");

        await rig.ExpectAsync(fired);
    }

    [Fact]
    public async Task A_key_held_before_the_chord_keeps_its_repeats_and_release_in_the_pane_that_saw_its_press()
    {
        var rig = await BootAsync();
        await OpenWin32PaneAsync(rig);

        await rig.KeysAsync("!n", "repeat-win32");
        await rig.KeysAsync("~ctrl+n");
        await rig.KeysAsync("~n -n", "repeat-win32");

        await rig.ExpectAsync(
            "second ESC[78;49;110;1;0;1_", "chord n", "second ESC[78;49;110;1;0;1_", "second ESC[78;49;110;0;0;1_");
    }

    [Fact]
    public async Task A_key_held_before_a_chord_that_keeps_the_focus_keeps_its_release()
    {
        var rig = await BootAsync();
        await OpenWin32PaneAsync(rig);

        await rig.KeysAsync("!n ~ctrl+n -ctrl+n", "repeat-win32");

        // the release comes while Ctrl is down, so its record carries Ctrl+N and the left Ctrl state
        await rig.ExpectAsync("second ESC[78;49;110;1;0;1_", "chord n", "second ESC[78;49;14;0;8;1_");
    }

    [Fact]
    public async Task The_release_and_repeats_of_a_chord_the_dashboard_took_do_not_reach_the_pane_after_it()
    {
        var rig = await BootAsync();
        await OpenWin32PaneAsync(rig);
        await webView.RunAsync(_ => rig.Page.SetHotkeyManifestAsync(Manifest(), dashboardPassthroughSingles: [Key("n", ctrl: true)]));
        Assert.True(await webView.RunAsync(_ => rig.Page.ApplyLayoutAsync(new TerminalLayout.Dashboard(1,
            [new("repeat-one", "A:left"), new("repeat-two", "B:left")], "B:left"))));

        await rig.KeysAsync("!ctrl+n");
        Assert.True(await webView.RunAsync(_ => rig.Page.ApplyLayoutAsync(new TerminalLayout.Single(2, "repeat-win32", "win32"))));
        await rig.KeysAsync("~n -n", "repeat-win32");

        await rig.ExpectAsync("chord n");
    }

    [Fact]
    public async Task Holding_the_escape_that_cancelled_the_switcher_sends_nothing()
    {
        var rig = await BootAsync();
        rig.Page.SwitcherKeyPressed += switcherKey => rig.Log.Add("switcher " + switcherKey);
        await OpenWin32PaneAsync(rig);

        await rig.KeysAsync("!ctrl+Tab -ctrl+Tab !esc ~esc ~esc -esc", "repeat-win32");

        await rig.ExpectAsync("switcher Tab", "switcher Escape");
    }

    private async Task<XtermTerminal> OpenWin32PaneAsync(Rig rig)
    {
        var second = await webView.RunAsync(_ => rig.Page.OpenTerminalAsync("repeat-win32"));
        second.DataReceived += data => rig.Log.Add("second " + data.Replace("\u001b", "ESC"));
        await webView.RunAsync(_ =>
        {
            second.FeedOutput(Encoding.UTF8.GetBytes("\u001b[?9001hready"));
            return Task.FromResult(0);
        });
        var deadline = Environment.TickCount64 + 10000;
        while (await rig.Script("agterm.win32InputModeEncodes('repeat-win32')") != "true"
               && Environment.TickCount64 < deadline) await Task.Delay(20);
        return second;
    }

    [Fact]
    public async Task Leaving_the_window_or_typing_in_the_search_field_closes_the_repeat_window()
    {
        var rig = await BootAsync();

        await rig.KeysAsync("ctrl+a !n");
        await rig.Script("window.dispatchEvent(new Event('blur'))");
        await rig.KeysAsync("-n n ctrl+a n");
        await rig.Script(
            "document.getElementById('search-input').dispatchEvent(new KeyboardEvent('keydown', {key:'q', code:'KeyQ', bubbles:true}))");
        await rig.KeysAsync("n ctrl+a");
        await rig.Script("window.dispatchEvent(new Event('blur'))");
        await rig.KeysAsync("n");

        await rig.ExpectAsync("next", "data n", "next", "data n", "next");
    }

    [Fact]
    public async Task The_window_survives_a_manifest_with_the_same_sequences_and_not_a_reloaded_keymap()
    {
        var rig = await BootAsync();

        await rig.KeysAsync("ctrl+a n");
        await webView.RunAsync(_ => rig.Page.SetHotkeyManifestAsync(Manifest(generation: 2)));
        await rig.KeysAsync("n");
        await webView.RunAsync(_ => rig.Page.SetHotkeyManifestAsync(Manifest(generation: 3) with { BuiltinSequences = [] }));
        await rig.KeysAsync("r");

        await rig.ExpectAsync("next", "next", "data r");
    }

    [Theory]
    [InlineData("repeatTimeoutMs:0,customBindings:[]")]
    [InlineData("repeatTimeoutMs:'500',customBindings:[]")]
    [InlineData("customBindings:[{commandId:'c',repeats:1,chords:[{ctrl:true,alt:false,shift:false,key:'a'}]}]")]
    [InlineData("customBindings:[],builtinSequences:[{action:'next',repeats:'yes',chords:[{ctrl:true,alt:false,shift:false,key:'a'}]}]")]
    public async Task A_manifest_with_a_malformed_repeat_field_is_refused(string fields)
    {
        var rig = await BootAsync();

        Assert.Equal("false", await rig.Script(
            $"agterm.setHotkeyManifest({{generation:5,leaderTimeoutMs:1000,builtinSingles:[],{fields}}})"));
    }
}
