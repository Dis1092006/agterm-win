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
        await WaitForAsync(() => string.Concat(surface.Pane.History.Replay().Select(segment => Encoding.UTF8.GetString(segment.Output))).Contains("while-dead"),
            "the output behind the dead page");

        await MoveAsync(surface);

        await WaitForTextAsync(surface, "while-dead");
        Assert.True(surface.Inject("echo after-the-move\n"));
        await WaitForTextAsync(surface, "after-the-move");
    }

    [Fact]
    public async Task The_replay_repeats_no_answer_and_no_notification_and_reports_the_last_title_once()
    {
        using var surface = await OpenAsync(Cmd, "/q", "/k", "echo ready");
        await WaitForTextAsync(surface, "ready");
        Record(surface, "\x1b[c\x1b[6n\x1b]0;first title\x07\x1b]0;last title\x07\x1b]9;old notification\x07");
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

        Assert.Equal(["last title", "new title"], reports);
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
        Record(surface, "\x1b[?1049h");
        Record(surface, new string('\0', TerminalHistory.DefaultCapacity));
        var rows = surface.Pane.Terminal.Rows;
        var resizes = new List<int>();
        surface.Pane.PtyResized += (_, r) => resizes.Add(r);

        await MoveAsync(surface);

        Assert.Equal([rows - 1, rows], resizes.Take(2));
    }

    [Fact]
    public async Task The_directory_and_the_screen_the_dead_page_never_reported_reach_the_host()
    {
        using var surface = await OpenAsync(Cmd, "/q", "/k", "echo ready");
        await WaitForTextAsync(surface, "ready");
        Record(surface, "\x1b]9;9;C:\\Users\x07\x1b]9;9;C:\\Windows\x07\x1b]7;file://remote-host/home/user\x07\x1b[?1049h");
        var directories = new List<string>();
        var alternate = new List<bool>();
        surface.Pane.CwdChanged += directories.Add;
        surface.Pane.Terminal.BufferChanged += alternate.Add;

        await MoveAsync(surface);

        await WaitForAsync(() => alternate.Count > 0, "the screen in use");
        Assert.Equal(["C:\\Windows"], directories);
        Assert.Equal([true], alternate);
    }

    // the two tests below have no child: ConPTY paints its screen again after a resize

    [Fact]
    public async Task Output_from_before_a_resize_is_shown_as_it_was()
    {
        var oldPage = await webView.CreatePageAsync();
        var history = new TerminalHistory();
        var terminal = await webView.RunAsync(_ => oldPage.OpenTerminalAsync("resized"));
        var rows = terminal.Rows;
        await WriteAsync($"\x1b[{rows};1Hbottom-line\x1b[Htop-line");
        await WaitForAsync(async () => (await ReadAsync()).Contains("bottom-line"), "the bottom line");
        await webView.RunAsync(_ => terminal.SetFontSizeAsync(28));
        await WaitForAsync(() => terminal.Rows < rows, "fewer rows");
        await WriteAsync("\r\nafter-resize");
        await WaitForAsync(async () => (await ReadAsync()).Contains("after-resize"), "the output after the resize");
        var before = await ReadAsync();
        Assert.DoesNotContain("bottom-line", before);
        var newPage = await webView.CreatePageAsync();

        await webView.RunAsync(async _ =>
        {
            await newPage.AdoptTerminalAsync(terminal, 28, theme: null, readlineMarker: false);
            terminal.MoveTo(newPage);
            terminal.Replay(history.Replay());
        });

        await WaitForAsync(async () => (await ReadAsync()).Contains("after-resize"), "the replay");
        Assert.Equal(before, await ReadAsync());

        Task<bool> WriteAsync(string output) => webView.RunAsync(_ =>
        {
            var bytes = Encoding.UTF8.GetBytes(output);
            history.Append(bytes, terminal.Cols, terminal.Rows);
            terminal.FeedOutput(bytes);
            return Task.FromResult(true);
        });
        Task<string> ReadAsync() => webView.RunAsync(_ => terminal.ReadTextAsync(all: true, lines: null));
    }

    [Fact]
    public async Task A_pane_already_laid_out_at_another_size_shows_the_output_once()
    {
        var page = await webView.CreatePageAsync();

        var text = await webView.RunAsync(async _ =>
        {
            var terminal = await page.OpenTerminalAsync("laid-out");
            var fitted = new TaskCompletionSource();
            // the replay reports the screen in use and then fits; an earlier size report is from the first layout
            terminal.BufferChanged += _ => terminal.Resized += (_, _) => fitted.TrySetResult();
            terminal.Replay([new ReplaySegment(terminal.Cols - 7, terminal.Rows - 3, "only-once\r\n"u8.ToArray())]);
            await fitted.Task.WaitAsync(TimeSpan.FromSeconds(20));
            return await terminal.ReadTextAsync(all: true, lines: null);
        });

        Assert.Equal(2, text.Split("only-once").Length);
    }

    [Fact]
    public async Task A_paste_right_after_the_move_reaches_the_shell_once()
    {
        using var surface = await OpenAsync(Cmd, "/q", "/k", "echo ready");
        await WaitForTextAsync(surface, "ready");
        Record(surface, string.Concat(Enumerable.Repeat("\x1b[31mline\x1b[0m\r\n", 20_000)) + "\x1b[c");
        var typed = new List<string>();
        surface.Pane.Terminal.DataReceived += typed.Add;
        var page = await webView.CreatePageAsync();

        await webView.RunAsync(async _ =>
        {
            await surface.ReattachAsync(page, theme: null);
            await surface.Pane.Terminal.PasteAsync("pasted-text");
        });

        await WaitForAsync(() => typed.Count > 0, "the paste");
        Assert.Equal(["pasted-text"], typed);
    }

    private static void Record(XtermPaneSurface surface, string output) => surface.Pane.History.Append(
        Encoding.UTF8.GetBytes(output), surface.Pane.Terminal.Cols, surface.Pane.Terminal.Rows);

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
