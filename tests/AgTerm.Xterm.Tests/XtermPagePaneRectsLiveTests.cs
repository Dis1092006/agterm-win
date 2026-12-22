using System.Collections.Concurrent;
using AgTerm.Core.Model;
using AgTerm.Xterm;

namespace AgTerm.Xterm.Tests;

// the window draws a pane's page natively, so it needs to know where the page draws each pane
[Collection("webview2")]
public class XtermPagePaneRectsLiveTests
{
    private readonly WebView2Fixture _webView;

    public XtermPagePaneRectsLiveTests(WebView2Fixture webView)
    {
        _webView = webView;
    }

    private async Task<(XtermPage Page, ConcurrentQueue<IReadOnlyList<PaneRect>> Reports)> BootPageAsync()
    {
        var view = await _webView.CreateWebViewAsync();
        var page = await _webView.RunAsync(async _ =>
        {
            var p = new XtermPage(new Win32ScriptHost(view.CoreWebView2));
            await p.InitializeAsync();
            return p;
        });
        var reports = new ConcurrentQueue<IReadOnlyList<PaneRect>>();
        page.PaneRectsReceived += reports.Enqueue;
        return (page, reports);
    }

    private static async Task<IReadOnlyList<PaneRect>> WaitForAsync(
        ConcurrentQueue<IReadOnlyList<PaneRect>> reports, Func<IReadOnlyList<PaneRect>, bool> condition)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (true)
        {
            if (reports.LastOrDefault() is { } last && condition(last)) return last;
            if (DateTime.UtcNow >= deadline) throw new TimeoutException("The pane rects never matched.");
            await Task.Delay(25);
        }
    }

    [Fact]
    public async Task A_split_reports_where_each_pane_is_drawn()
    {
        var (page, reports) = await BootPageAsync();
        await _webView.RunAsync(_ => page.OpenTerminalAsync("left"));
        await _webView.RunAsync(_ => page.OpenTerminalAsync("right"));

        await _webView.RunAsync(_ => page.ApplyLayoutAsync(new TerminalLayout.Split(1, "left", "right", 0.5, "left")));

        var rects = await WaitForAsync(reports, list => list.Count == 2);
        var left = Assert.Single(rects, r => r.PaneId == "left");
        var right = Assert.Single(rects, r => r.PaneId == "right");
        Assert.True(left.Width > 0 && left.Height > 0);
        Assert.True(right.X >= left.X + left.Width, $"right pane at {right.X} overlaps the left one");
        Assert.Equal(left.Y, right.Y, 3);
        Assert.Equal(left.Height, right.Height, 3);
    }

    [Fact]
    public async Task A_zoom_reports_the_zoomed_pane_and_the_dashboard_reports_none()
    {
        var (page, reports) = await BootPageAsync();
        await _webView.RunAsync(_ => page.OpenTerminalAsync("left"));
        await _webView.RunAsync(_ => page.OpenTerminalAsync("right"));
        await _webView.RunAsync(_ => page.ApplyLayoutAsync(new TerminalLayout.Split(1, "left", "right", 0.5, "left")));
        await WaitForAsync(reports, list => list.Count == 2);

        await _webView.RunAsync(_ => page.ApplyLayoutAsync(new TerminalLayout.Zoomed(2, "right")));
        Assert.Equal("right", Assert.Single(await WaitForAsync(reports, list => list.Count == 1)).PaneId);

        await _webView.RunAsync(_ => page.ApplyLayoutAsync(new TerminalLayout.Empty(3)));
        await WaitForAsync(reports, list => list.Count == 0);
    }

    [Fact]
    public async Task A_layer_over_a_split_reports_the_panes_under_it()
    {
        var (page, reports) = await BootPageAsync();
        await _webView.RunAsync(_ => page.OpenTerminalAsync("left"));
        await _webView.RunAsync(_ => page.OpenTerminalAsync("right"));
        await _webView.RunAsync(_ => page.OpenTerminalAsync("overlay"));

        await _webView.RunAsync(_ => page.ApplyLayoutAsync(new TerminalLayout.Layered(
            1, new TerminalLayout.Split(1, "left", "right", 0.5, "left"), new TerminalLayer("overlay", 50))));

        var rects = await WaitForAsync(reports, list => list.Count == 2);
        Assert.Equal(new[] { "left", "right" }, rects.Select(r => r.PaneId).Order());
    }
}
