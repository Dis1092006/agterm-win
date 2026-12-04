using System.Text.Json;
using AgTerm.Core.Input;
using AgTerm.Core.Keymap;
using AgTerm.Core.Model;

namespace AgTerm.Xterm.Tests;

public class XtermTerminalLayoutMessagesTests
{
    private const string Pane = "p1";

    private static async Task<(FakeScriptHost Host, XtermPage Page, XtermTerminal Terminal)> BootAsync(bool pageAcceptsManifest = true)
    {
        var host = new FakeScriptHost();
        host.ScriptResult = script =>
            script.Contains("agterm.openPane") ? """{"cols":80,"rows":24}"""
            : script.Contains("agterm.setHotkeyManifest") ? (pageAcceptsManifest ? "true" : "false")
            : "null";
        var page = new XtermPage(host);
        var ready = page.InitializeAsync();
        host.RaiseMessage("""{"type":"ready"}""");
        await ready;
        var terminal = await page.OpenTerminalAsync(Pane);
        return (host, page, terminal);
    }

    private static Task<bool> PublishAsync(XtermPage page, long generation, IReadOnlyList<LayoutChord>? layoutChords = null) =>
        page.SetHotkeyManifestAsync(new HotkeyManifest(generation, 2000, [], [], layoutChords));

    private static string StepMessage(string step, string text, bool wrapped, long? generation) =>
        JsonSerializer.Serialize(new
        {
            type = "layoutStep", paneId = Pane, generation, step, textBeforeCursor = text, lineWrapped = wrapped,
        });

    [Fact]
    public async Task A_layout_step_of_the_current_generation_carries_the_line_untrimmed()
    {
        var (host, page, terminal) = await BootAsync();
        await PublishAsync(page, 7);
        var seen = new List<(LayoutStep, LineSnapshot)>();
        terminal.LayoutStepRequested += (step, line) => seen.Add((step, line));

        host.RaiseMessage(StepMessage("convert", "❯ ghbdtn ", true, 7));
        host.RaiseMessage(StepMessage("revert", "❯ привет", false, 7));

        Assert.Equal(
            [(LayoutStep.Convert, new LineSnapshot("❯ ghbdtn ", true)), (LayoutStep.Revert, new LineSnapshot("❯ привет", false))],
            seen);
    }

    [Theory]
    [InlineData(6)]
    [InlineData(8)]
    [InlineData(null)]
    public async Task A_layout_step_of_another_generation_is_dropped(int? generation)
    {
        var (host, page, terminal) = await BootAsync();
        await PublishAsync(page, 7);
        var seen = new List<LayoutStep>();
        terminal.LayoutStepRequested += (step, _) => seen.Add(step);

        host.RaiseMessage(StepMessage("convert", "❯ ghbdtn", false, generation));

        Assert.Empty(seen);
    }

    [Fact]
    public async Task The_generation_of_a_manifest_the_page_rejected_is_not_taken()
    {
        var (host, page, terminal) = await BootAsync(pageAcceptsManifest: false);
        await PublishAsync(page, 7);
        var seen = new List<LayoutStep>();
        terminal.LayoutStepRequested += (step, _) => seen.Add(step);

        host.RaiseMessage(StepMessage("convert", "❯ ghbdtn", false, 7));

        Assert.Equal(0, page.HotkeyGeneration);
        Assert.Empty(seen);
    }

    [Theory]
    [InlineData("""{"type":"layoutStep","paneId":"p1","generation":7,"step":"sideways","textBeforeCursor":"x","lineWrapped":false}""")]
    [InlineData("""{"type":"layoutStep","paneId":"p1","generation":7,"textBeforeCursor":"x","lineWrapped":false}""")]
    [InlineData("""{"type":"layoutStep","paneId":"p1","generation":7,"step":"convert","lineWrapped":false}""")]
    public async Task A_malformed_layout_step_is_dropped(string json)
    {
        var (host, page, terminal) = await BootAsync();
        await PublishAsync(page, 7);
        var seen = new List<LayoutStep>();
        terminal.LayoutStepRequested += (step, _) => seen.Add(step);

        host.RaiseMessage(json);

        Assert.Empty(seen);
    }

    [Fact]
    public async Task A_missing_wrapped_flag_reads_as_not_wrapped()
    {
        var (host, page, terminal) = await BootAsync();
        await PublishAsync(page, 7);
        var seen = new List<LineSnapshot>();
        terminal.LayoutStepRequested += (_, line) => seen.Add(line);

        host.RaiseMessage("""{"type":"layoutStep","paneId":"p1","generation":7,"step":"convert","textBeforeCursor":"x"}""");

        Assert.Equal(new LineSnapshot("x", false), Assert.Single(seen));
    }

    [Fact]
    public async Task The_manifest_carries_the_layout_chords()
    {
        var (host, page, _) = await BootAsync();

        await PublishAsync(page, 7, [new LayoutChord(false, false, false, "pause", "convert"), new LayoutChord(false, false, true, "pause", "revert")]);

        var script = host.Scripts.Last(s => s.Contains("agterm.setHotkeyManifest"));
        var json = script["agterm.setHotkeyManifest(".Length..^1];
        using var document = JsonDocument.Parse(json);
        var chords = document.RootElement.GetProperty("layoutChords").EnumerateArray()
            .Select(c => (c.GetProperty("ctrl").GetBoolean(), c.GetProperty("alt").GetBoolean(), c.GetProperty("shift").GetBoolean(),
                c.GetProperty("key").GetString(), c.GetProperty("step").GetString()))
            .ToArray();
        Assert.Equal([(false, false, false, "pause", "convert"), (false, false, true, "pause", "revert")], chords);
    }

    [Fact]
    public async Task A_manifest_without_layout_chords_sends_an_empty_list()
    {
        var (host, page, _) = await BootAsync();

        await PublishAsync(page, 7);

        var script = host.Scripts.Last(s => s.Contains("agterm.setHotkeyManifest"));
        using var document = JsonDocument.Parse(script["agterm.setHotkeyManifest(".Length..^1]);
        Assert.Equal(0, document.RootElement.GetProperty("layoutChords").GetArrayLength());
    }

    [Fact]
    public async Task A_user_keystroke_reaches_the_journal_with_its_modifiers_and_still_reaches_the_status_listeners()
    {
        var (host, _, terminal) = await BootAsync();
        var typed = new List<(string, string, bool, bool, bool, bool)>();
        var statuses = new List<StatusKeystroke>();
        terminal.KeyTyped += (code, key, shift, ctrl, alt, meta) => typed.Add((code, key, shift, ctrl, alt, meta));
        terminal.UserKeystroke += statuses.Add;

        host.RaiseMessage("""{"type":"userKeystroke","paneId":"p1","code":"KeyG","key":"G","shift":true,"ctrl":false,"alt":true,"meta":false}""");

        Assert.Equal(("KeyG", "G", true, false, true, false), Assert.Single(typed));
        Assert.Single(statuses);
    }

    [Fact]
    public async Task A_paste_report_raises_Pasted()
    {
        var (host, _, terminal) = await BootAsync();
        var pastes = 0;
        terminal.Pasted += () => pastes++;

        host.RaiseMessage("""{"type":"pasted","paneId":"p1"}""");

        Assert.Equal(1, pastes);
    }

    [Fact]
    public async Task A_buffer_change_reports_the_direction()
    {
        var (host, _, terminal) = await BootAsync();
        var seen = new List<bool>();
        terminal.BufferChanged += seen.Add;

        host.RaiseMessage("""{"type":"bufferChanged","paneId":"p1","alternate":true}""");
        host.RaiseMessage("""{"type":"bufferChanged","paneId":"p1","alternate":false}""");
        host.RaiseMessage("""{"type":"bufferChanged","paneId":"p1"}""");

        Assert.Equal([true, false], seen);
    }
}
