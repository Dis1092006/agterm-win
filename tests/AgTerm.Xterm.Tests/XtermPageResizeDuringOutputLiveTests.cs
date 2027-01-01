using System.Text.Json;
using AgTerm.Xterm;

namespace AgTerm.Xterm.Tests;

/// <summary>
/// A resize of a pane that is behind on its output, against the REAL page. xterm.js parses in time slices
/// and keeps the parsed chunks at the front of its queue, and a resize flushes that queue.
/// </summary>
[Collection("webview2")]
public class XtermPageResizeDuringOutputLiveTests(WebView2Fixture webView)
{
    [Fact]
    public async Task A_resize_between_two_slices_of_output_parses_nothing_twice()
    {
        var page = await webView.CreatePageAsync();
        var terminal = await webView.RunAsync(_ => page.OpenTerminalAsync("slow"));
        var replies = new EventRecorder<string>();
        terminal.DataReceived += replies.Add;
        var rows = terminal.Rows;

        // every look at the clock is past the slice, so xterm.js parses one chunk and yields
        await webView.RunAsync(_ => page.ExecuteScriptAsync("""
            (() => {
              const now = performance.now.bind(performance);
              let elapsed = 0;
              performance.now = () => (elapsed += 13);
              const send = (text) => window.chrome.webview.dispatchEvent(
                new MessageEvent("message", { data: { type: "output", paneId: "slow", data: btoa(text) } }));
              ["A\x1b[c\r\n", "B\r\n", "C\r\n", "D\r\n"].forEach(send);
              setTimeout(() => {
                window.parsedAtResize = agterm.text("slow", true, null);
                agterm.setFontSize("slow", 28);
                performance.now = now;
              }, 0);
              return true;
            })()
            """));

        var deadline = Environment.TickCount64 + 20_000;
        while (terminal.Rows == rows || !(await TextAsync()).Contains('D'))
        {
            Assert.True(Environment.TickCount64 < deadline, "timed out waiting for the resize and the output");
            await Task.Delay(50);
        }

        var atResize = await webView.RunAsync(_ => page.ExecuteScriptAsync("window.parsedAtResize"));
        Assert.Equal("A", JsonSerializer.Deserialize<string>(atResize));
        Assert.Equal("A\nB\nC\nD", await TextAsync());
        Assert.Single(replies);

        Task<string> TextAsync() => webView.RunAsync(_ => terminal.ReadTextAsync(all: true, lines: null));
    }
}
