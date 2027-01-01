using System.Text;
using AgTerm.Xterm;

namespace AgTerm.Xterm.Tests;

/// <summary>
/// A pane that grows taller against the REAL page. ConPTY repaints the whole screen for the new
/// size, so xterm.js must add blank rows below the output: rows pulled back from the scrollback
/// are painted over, and those lines are gone from the history.
/// </summary>
[Collection("webview2")]
public class XtermPageWindowsPtyLiveTests
{
    private readonly WebView2Fixture _webView;

    public XtermPageWindowsPtyLiveTests(WebView2Fixture webView)
    {
        _webView = webView;
    }

    [Fact]
    public async Task A_pane_runs_as_conpty_of_this_build_and_a_taller_one_keeps_its_scrollback()
    {
        var view = await _webView.CreateWebViewAsync();
        var page = await _webView.RunAsync(async _ =>
        {
            var p = new XtermPage(new Win32ScriptHost(view.CoreWebView2));
            await p.InitializeAsync();
            return p;
        });
        var terminal = await _webView.RunAsync(_ => page.OpenTerminalAsync("grow"));
        var capabilities = await _webView.RunAsync(async _ => await view.CoreWebView2.ExecuteScriptAsync(
            $"agterm.getRendererCapabilities({XtermPage.PaneLiteral("grow")})"));
        var windowsPty = System.Text.Json.JsonDocument.Parse(capabilities).RootElement.GetProperty("windowsPty");
        Assert.Equal("conpty", windowsPty.GetProperty("backend").GetString());
        // xterm.js reflows only for ConPTY build 21376 and later, so the pane needs this build's number
        Assert.Equal(Environment.OSVersion.Version.Build, windowsPty.GetProperty("buildNumber").GetInt32());

        await SetPanesHeightAsync(view, 0.3);
        var shortRows = await WaitForRowsAsync(terminal, rows => rows > 0 && rows < 20);

        var output = new StringBuilder();
        for (var line = 1; line <= 100; line++) output.Append($"L{line}\r\n");
        await _webView.RunAsync(_ =>
        {
            terminal.FeedOutput(Encoding.ASCII.GetBytes(output.ToString()));
            return Task.FromResult(0);
        });
        var topBefore = await WaitForTopLineAsync(terminal, top => top.StartsWith('L'));

        await SetPanesHeightAsync(view, 0.9);
        await WaitForRowsAsync(terminal, rows => rows > shortRows);

        Assert.Equal(topBefore, await WaitForTopLineAsync(terminal, _ => true));
    }

    private Task SetPanesHeightAsync(Microsoft.Web.WebView2.WinForms.WebView2 view, double share) =>
        _webView.RunAsync(async _ => await view.CoreWebView2.ExecuteScriptAsync(
            $$"""
            (() => {
              const panes = document.getElementById("panes");
              panes.style.height = "";
              const full = panes.getBoundingClientRect().height;
              panes.style.height = (full * {{share.ToString(System.Globalization.CultureInfo.InvariantCulture)}}) + "px";
              window.dispatchEvent(new Event("resize"));
            })(); true
            """));

    private static async Task<int> WaitForRowsAsync(XtermTerminal terminal, Func<int, bool> ready)
    {
        var deadline = Environment.TickCount64 + 10000;
        while (!ready(terminal.Rows) && Environment.TickCount64 < deadline)
            await Task.Delay(50);
        Assert.True(ready(terminal.Rows), $"rows stayed at {terminal.Rows}");
        return terminal.Rows;
    }

    private async Task<string> WaitForTopLineAsync(XtermTerminal terminal, Func<string, bool> ready)
    {
        var deadline = Environment.TickCount64 + 10000;
        string top;
        do
        {
            var screen = await _webView.RunAsync(_ => terminal.ReadTextAsync(all: false, lines: null));
            top = screen.Split('\n')[0];
            if (ready(top)) return top;
            await Task.Delay(50);
        } while (Environment.TickCount64 < deadline);
        Assert.Fail($"top line stayed \"{top}\"");
        return top;
    }
}
