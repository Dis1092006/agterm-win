using AgTerm.Xterm;

namespace AgTerm.Xterm.Tests;

public class XtermPageLinkTests
{
    [Theory]
    [InlineData("""{"type":"terminalLink","paneId":"known","url":"https://example.com"}""", true)]
    [InlineData("""{"type":"terminalLink","paneId":"known","url":"C:\\files\\x.txt"}""", true)]
    [InlineData("""{"type":"terminalLink","paneId":"other","url":"https://example.com"}""", false)]
    [InlineData("""{"type":"terminalLink","url":"https://example.com"}""", false)]
    [InlineData("""{"type":"terminalLink","paneId":"known","url":""}""", false)]
    [InlineData("""{"type":"terminalLink","paneId":"known","url":null}""", false)]
    [InlineData("""{"type":"terminalLink","paneId":"known","url":123}""", false)]
    public async Task A_terminal_link_routes_only_for_a_known_pane(string json, bool expected)
    {
        var host = new FakeScriptHost();
        var page = new XtermPage(host);
        var ready = page.InitializeAsync();
        host.RaiseMessage("""{"type":"ready"}""");
        await ready;
        await page.OpenTerminalAsync("known");
        var seen = new List<(string PaneId, string Url)>();
        page.TerminalLinkRequested += (pane, url, fallback, browser) =>
        {
            Assert.False(fallback);
            Assert.False(browser);
            seen.Add((pane, url));
        };

        host.RaiseMessage(json);

        Assert.Equal(expected ? 1 : 0, seen.Count);
        if (expected)
            Assert.Equal("known", seen[0].PaneId);
        await page.ClosePaneAsync("known");
        seen.Clear();
        host.RaiseMessage(json);
        Assert.Empty(seen);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_internal_path_fallback_flag_routes_with_the_target(bool allowPathFallback)
    {
        var host = new FakeScriptHost();
        var page = new XtermPage(host);
        var ready = page.InitializeAsync();
        host.RaiseMessage("""{"type":"ready"}""");
        await ready;
        await page.OpenTerminalAsync("known");
        var seen = new List<(string PaneId, string Target, bool AllowPathFallback)>();
        page.TerminalLinkRequested += (pane, target, fallback, _) => seen.Add((pane, target, fallback));
        host.RaiseMessage(System.Text.Json.JsonSerializer.Serialize(new
        {
            type = "terminalLink", paneId = "known", url = @"C:\Program Files\x status", allowPathFallback,
        }));
        Assert.Equal(("known", @"C:\Program Files\x status", allowPathFallback), Assert.Single(seen));
        await page.ClosePaneAsync("known");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_browser_flag_of_a_ctrl_shift_click_routes_with_the_target(bool browser)
    {
        var host = new FakeScriptHost();
        var page = new XtermPage(host);
        var ready = page.InitializeAsync();
        host.RaiseMessage("""{"type":"ready"}""");
        await ready;
        await page.OpenTerminalAsync("known");
        var seen = new List<bool>();
        page.TerminalLinkRequested += (_, _, _, flag) => seen.Add(flag);
        host.RaiseMessage(System.Text.Json.JsonSerializer.Serialize(new
        {
            type = "terminalLink", paneId = "known", url = "https://example.com", browser,
        }));
        Assert.Equal(browser, Assert.Single(seen));
        await page.ClosePaneAsync("known");
    }

    [Fact]
    public async Task The_page_reports_a_pane_cwd_from_its_start_directory_then_its_last_cwd_message()
    {
        var host = new FakeScriptHost();
        var page = new XtermPage(host);
        var ready = page.InitializeAsync();
        host.RaiseMessage("""{"type":"ready"}""");
        await ready;
        var terminal = await page.OpenTerminalAsync("known");
        Assert.Null(page.PaneCwd("known"));
        terminal.SetStartDirectory(@"C:\start");
        Assert.Equal(@"C:\start", page.PaneCwd("known"));

        host.RaiseMessage("""{"type":"cwd","paneId":"known","uri":"file:///C:/repo"}""");
        Assert.Equal(@"C:\repo", page.PaneCwd("known"));
        host.RaiseMessage("""{"type":"cwd","paneId":"known","uri":"\"C:\\other\""}""");
        Assert.Equal(@"C:\other", page.PaneCwd("known"));
        Assert.Null(page.PaneCwd("unknown"));
        await page.ClosePaneAsync("known");
    }

    [Fact]
    public void The_app_wires_terminal_links_through_the_checked_launcher_and_failure_notice()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AgTerm.slnx")))
            directory = directory.Parent;
        var source = File.ReadAllText(Path.Combine(directory!.FullName, "src", "AgTerm.App", "MainWindow.xaml.cs"));
        Assert.Contains("page.TerminalLinkRequested +=", source, StringComparison.Ordinal);
        Assert.Contains("new TerminalLinkOpener().OpenAsync(target, allowPathFallback,", source, StringComparison.Ordinal);
        Assert.Contains("page.PaneCwd(paneId)", source, StringComparison.Ordinal);
        Assert.Contains("LinkCwdAsync(paneId, paneCwd)", source, StringComparison.Ordinal);
        var paneSource = File.ReadAllText(Path.Combine(directory.FullName, "src", "AgTerm.Xterm", "TerminalPane.cs"));
        Assert.Contains("terminal.SetStartDirectory(options.Cwd ?? Environment.CurrentDirectory)", paneSource, StringComparison.Ordinal);
        Assert.Contains("LinkPolicy.IsRelativeSpelling(target)", source, StringComparison.Ordinal);
        Assert.Contains("host.ShowImageLinkAsync(paneId, path)", source, StringComparison.Ordinal);
        Assert.Contains("host.ShowMarkdownLinkAsync(paneId, path)", source, StringComparison.Ordinal);
        Assert.Contains("host.ShowWebLinkAsync(paneId, url)", source, StringComparison.Ordinal);
        Assert.Contains("host.LinkOpenModeChangeRequested +=", source, StringComparison.Ordinal);
        Assert.Contains("host.Host.Actions.DisplayScale = ", source, StringComparison.Ordinal);
        Assert.Contains("\"Open terminal link failed\"", source, StringComparison.Ordinal);
        Assert.Contains("QueueFailureNotice(notice)", source, StringComparison.Ordinal);
    }
}
