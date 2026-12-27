using System.Text;

namespace AgTerm.Xterm.Tests;

/// <summary>A pane moves from one real page to another while its ConPTY child keeps running.</summary>
[Collection("webview2")]
public sealed class TerminalPaneReattachTests(WebView2Fixture webView)
{
    private static readonly string Cmd = Environment.GetEnvironmentVariable("COMSPEC") ?? "cmd.exe";

    [Fact]
    public async Task The_shell_its_screen_and_its_input_survive_the_move_to_a_new_page()
    {
        using var surface = await OpenAsync(Cmd, "/q", "/k", "set KEPT=same-shell& echo before-the-crash");
        await WaitForTextAsync(surface, "before-the-crash");
        var token = surface.PaneToken;
        var oldPage = surface.Pane.Page;

        await MoveAsync(surface);

        Assert.NotSame(oldPage, surface.Pane.Page);
        Assert.Equal(token, surface.PaneToken);
        await WaitForTextAsync(surface, "before-the-crash");
        Assert.True(surface.Inject("echo [%KEPT%]\n"));
        await WaitForTextAsync(surface, "[same-shell]");
    }

    [Fact]
    public async Task Output_written_while_the_page_is_dead_is_shown_on_the_new_page()
    {
        var host = new FakeScriptHost();
        using var surface = await webView.RunAsync(async _ => await XtermPaneSurface.OpenAsync(
            await BootedAsync(host), new XtermSurfaceOptions { Argv = [Cmd, "/q", "/k", "echo first"] }));
        await WaitForAsync(() => Fed(host).Contains("first"), "the first output");
        host.PostFailure = new InvalidOperationException("the browser process is gone");
        Assert.True(surface.Inject("echo while-dead\n"));
        await WaitForAsync(() => Encoding.UTF8.GetString(surface.Pane.History.Replay()).Contains("while-dead"),
            "the output behind the dead page");

        await MoveAsync(surface);

        await WaitForTextAsync(surface, "while-dead");
        Assert.True(surface.Inject("echo after-the-move\n"));
        await WaitForTextAsync(surface, "after-the-move");
    }

    [Fact]
    public async Task Queries_in_the_replayed_output_are_not_answered_again()
    {
        using var surface = await OpenAsync(Cmd, "/q", "/k", "echo ready");
        await WaitForTextAsync(surface, "ready");
        surface.Pane.History.Append("\x1b[c\x1b[6n\x1b]0;old title\x07\x1b]9;old notification\x07"u8);
        var typed = new List<string>();
        var reports = new List<string>();
        surface.Pane.Terminal.DataReceived += typed.Add;
        surface.Pane.TitleChanged += reports.Add;
        surface.Pane.Terminal.TerminalNotificationReceived += report => reports.Add(report.Data);

        await MoveAsync(surface);
        await WaitForTextAsync(surface, "ready");
        await webView.RunAsync(async _ =>
        {
            surface.Pane.Terminal.FeedOutput("\x1b]0;new title\x07"u8.ToArray());
            await Task.CompletedTask;
        });
        await WaitForAsync(() => reports.Contains("new title"), "a title after the replay");

        Assert.Equal(["new title"], reports);
        Assert.DoesNotContain(typed, text => text.StartsWith("\x1b[?") || text.EndsWith('R'));
    }

    [Fact]
    public async Task The_font_size_and_the_grid_of_the_pane_survive()
    {
        using var surface = await OpenAsync(Cmd, "/q", "/k", "echo ready");
        await WaitForTextAsync(surface, "ready");
        Assert.True(await Task.Run(() => surface.PerformBindingAction("increase_font_size:4")));
        var grid = (surface.Pane.Terminal.Cols, surface.Pane.Terminal.Rows);

        var page = await MoveAsync(surface);

        var size = await webView.RunAsync(_ => page.ExecuteScriptAsync($"agterm.getFontSize('{surface.PaneToken}')"));
        Assert.Equal("18", size);
        Assert.Equal(grid, (surface.Pane.Terminal.Cols, surface.Pane.Terminal.Rows));
    }

    [Fact]
    public async Task A_full_screen_program_whose_first_paint_was_dropped_is_asked_to_paint_again()
    {
        using var surface = await OpenAsync(Cmd, "/q", "/k", "echo ready");
        await WaitForTextAsync(surface, "ready");
        surface.Pane.History.Append("\x1b[?1049h"u8);
        surface.Pane.History.Append(new byte[TerminalHistory.DefaultCapacity]);
        var rows = surface.Pane.Terminal.Rows;
        var resizes = new List<int>();
        surface.Pane.PtyResized += (_, r) => resizes.Add(r);

        await MoveAsync(surface);

        Assert.Equal([rows - 1, rows], resizes.Take(2));
    }

    private async Task<XtermPaneSurface> OpenAsync(params string[] argv)
    {
        var page = await webView.CreatePageAsync();
        return await webView.RunAsync(async _ =>
            await XtermPaneSurface.OpenAsync(page, new XtermSurfaceOptions { Argv = argv }));
    }

    private async Task<XtermPage> MoveAsync(XtermPaneSurface surface)
    {
        var page = await webView.CreatePageAsync();
        await webView.RunAsync(async _ => await surface.ReattachAsync(page, theme: null));
        return page;
    }

    private static async Task<XtermPage> BootedAsync(FakeScriptHost host)
    {
        var page = new XtermPage(host);
        var ready = page.InitializeAsync();
        host.RaiseMessage("""{"type":"ready"}""");
        await ready;
        return page;
    }

    private static string Fed(FakeScriptHost host)
    {
        lock (host.PostedJson)
            return string.Concat(host.PostedJson
                .Select(json => System.Text.Json.JsonDocument.Parse(json).RootElement)
                .Where(message => message.GetProperty("type").GetString() == "output")
                .Select(message => Encoding.UTF8.GetString(message.GetProperty("data").GetBytesFromBase64())));
    }

    private Task WaitForTextAsync(XtermPaneSurface surface, string contains) => WaitForAsync(
        () => Task.Run(() => surface.ReadScreenText(all: true, lines: null)?.Contains(contains) == true),
        $"\"{contains}\" on the screen");

    private static Task WaitForAsync(Func<bool> condition, string what) =>
        WaitForAsync(() => Task.FromResult(condition()), what);

    private static async Task WaitForAsync(Func<Task<bool>> condition, string what)
    {
        var deadline = Environment.TickCount64 + 20_000;
        while (!await condition())
        {
            Assert.True(Environment.TickCount64 < deadline, $"timed out waiting for {what}");
            await Task.Delay(50);
        }
    }
}
