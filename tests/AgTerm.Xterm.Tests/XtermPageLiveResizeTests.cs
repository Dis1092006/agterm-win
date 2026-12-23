using AgTerm.Core.Model;
using Xunit;

namespace AgTerm.Xterm.Tests;

/// <summary>ConPTY repaints the whole screen after every height change. When the page has already shrunk
/// further, that repaint scrolls, and the top lines go to the scrollback once more.</summary>
[Collection("webview2")]
public sealed class XtermPageLiveResizeTests(WebView2Fixture webView)
{
    private const string Prompt = "RESIZE-PROMPT";

    [Fact]
    public async Task Dragging_the_horizontal_divider_down_does_not_repeat_the_prompt()
    {
        var view = await webView.CreateWebViewAsync();
        var page = await OpenPageAsync(view);
        using var top = await OpenShellAsync(page, "drag-top");
        using var bottom = await OpenShellAsync(page, "drag-bottom");
        Assert.True(await webView.RunAsync(_ => page.ApplyLayoutAsync(
            new TerminalLayout.Split(1, "drag-top", "drag-bottom", 0.2, "drag-bottom", axis: SplitAxis.TopBottom))));
        await WaitForPromptAsync(bottom);
        await Task.Delay(500);
        var rowsBefore = bottom.Terminal.Rows;

        await RunScriptAsync(view,
            """
            const divider = document.querySelector('.split-divider');
            const bounds = document.getElementById('panes').getBoundingClientRect();
            const fire = (target, type, ratio) => target.dispatchEvent(new PointerEvent(type, {
              bubbles: true, pointerId: 5, clientX: bounds.left + 5,
              clientY: bounds.top + bounds.height * ratio, buttons: type === 'pointerup' ? 0 : 1
            }));
            fire(divider, 'pointerdown', 0.2);
            for (let pass = 0; pass < 4; pass++) {
              for (let step = 1; step <= 20; step++) {
                fire(window, 'pointermove', 0.2 + 0.6 * step / 20);
                await new Promise(resolve => requestAnimationFrame(resolve));
              }
              if (pass < 3) fire(window, 'pointermove', 0.2);
              await new Promise(resolve => requestAnimationFrame(resolve));
            }
            fire(window, 'pointerup', 0.8);
            """);
        await Task.Delay(1000);

        Assert.True(bottom.Terminal.Rows < rowsBefore, $"{rowsBefore} -> {bottom.Terminal.Rows}");
        Assert.Equal(1, await PromptCountAsync(bottom));
    }

    [Fact]
    public async Task Shrinking_the_window_does_not_repeat_the_prompt()
    {
        var view = await webView.CreateWebViewAsync();
        var page = await OpenPageAsync(view);
        using var pane = await OpenShellAsync(page, "window-pane");
        await WaitForPromptAsync(pane);
        await Task.Delay(500);
        var rowsBefore = pane.Terminal.Rows;

        await RunScriptAsync(view,
            """
            const panes = document.getElementById('panes');
            const height = panes.getBoundingClientRect().height;
            const resizeTo = async share => {
              panes.style.height = `${height * share}px`;
              window.dispatchEvent(new Event('resize'));
              await new Promise(resolve => requestAnimationFrame(resolve));
            };
            for (let pass = 0; pass < 4; pass++) {
              await resizeTo(1);
              for (let step = 1; step <= 20; step++) await resizeTo(1 - 0.7 * step / 20);
            }
            """);
        await Task.Delay(1000);

        Assert.True(pane.Terminal.Rows < rowsBefore, $"{rowsBefore} -> {pane.Terminal.Rows}");
        Assert.Equal(1, await PromptCountAsync(pane));
    }

    private Task<XtermPage> OpenPageAsync(Microsoft.Web.WebView2.WinForms.WebView2 view) =>
        webView.RunAsync(async _ =>
        {
            var page = new XtermPage(new Win32ScriptHost(view.CoreWebView2));
            await page.InitializeAsync();
            return page;
        });

    private Task<TerminalPane> OpenShellAsync(XtermPage page, string paneId) =>
        webView.RunAsync(_ => TerminalPane.OpenAsync(page, paneId, new TerminalPaneOptions
        {
            Argv = [Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/q", "/k", $"prompt {Prompt}$G"],
        }));

    /// <summary>Runs the body as an async function and waits for its end.</summary>
    private async Task RunScriptAsync(Microsoft.Web.WebView2.WinForms.WebView2 view, string body)
    {
        await webView.RunAsync(async _ => await view.CoreWebView2.ExecuteScriptAsync(
            $"window.resizeDone = false; (async () => {{ {body} window.resizeDone = true; }})(); true"));
        for (var attempt = 0; attempt < 100; attempt++)
        {
            await Task.Delay(100);
            if (await webView.RunAsync(async _ =>
                    await view.CoreWebView2.ExecuteScriptAsync("window.resizeDone")) == "true")
                return;
        }
        Assert.Fail("the resize script did not finish");
    }

    private async Task WaitForPromptAsync(TerminalPane pane)
    {
        for (var attempt = 0; attempt < 100; attempt++)
        {
            if (await PromptCountAsync(pane) > 0) return;
            await Task.Delay(100);
        }
        Assert.Fail("the shell printed no prompt");
    }

    private async Task<int> PromptCountAsync(TerminalPane pane)
    {
        var text = await webView.RunAsync(_ => pane.Terminal.ReadTextAsync(all: true, lines: null));
        return text.Split(Prompt).Length - 1;
    }
}
