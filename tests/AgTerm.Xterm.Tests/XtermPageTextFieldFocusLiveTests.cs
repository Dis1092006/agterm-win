using AgTerm.Core.Model;

namespace AgTerm.Xterm.Tests;

/// <summary>The search box and a question's text field are inside the terminal page, so only the page can tell that
/// the keyboard went from the terminal to one of them.</summary>
[Collection("webview2")]
public sealed class XtermPageTextFieldFocusLiveTests(WebView2Fixture webView)
{
    private const string Question = """
        {"askId":"ASK","paneId":"pane","coveredPaneIds":["pane"],"title":"Name","message":null,
         "buttons":[{"runs":[{"text":"OK","underline":false}],"destructive":false}],
         "highlighted":0,"align":"right","width":null,"input":{"mode":"line","value":"","placeholder":null}}
        """;

    private async Task<(XtermPage Page, Func<string, Task<string>> Run)> BootPageAsync()
    {
        var view = await webView.CreateWebViewAsync();
        var page = await webView.RunAsync(async _ =>
        {
            var created = new XtermPage(new Win32ScriptHost(view.CoreWebView2));
            await created.InitializeAsync();
            await created.OpenTerminalAsync("pane");
            await created.ApplyLayoutAsync(new TerminalLayout.Single(1, "pane", "Shell"));
            return created;
        });
        return (page, script => webView.RunAsync(_ => view.CoreWebView2.ExecuteScriptAsync(script)));
    }

    private static async Task WaitForAsync(XtermPage page, bool focused, string what)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (page.TextFieldHasFocus != focused)
        {
            Assert.True(DateTime.UtcNow < deadline, $"{what}: the page still reports {page.TextFieldHasFocus}");
            await Task.Delay(20);
        }
    }

    [Theory]
    [InlineData("agterm.closeSearch('pane', true)")]
    [InlineData("agterm.closeSearch('pane', false)")]
    [InlineData("agterm.focus('pane')")]
    public async Task The_search_box_is_a_text_field_until_the_keyboard_leaves_it(string leave)
    {
        var (page, run) = await BootPageAsync();
        await run("agterm.focus('pane')");
        Assert.False(page.TextFieldHasFocus);

        await run("agterm.openSearch('pane', '', '', true)");
        await WaitForAsync(page, true, "search opened");
        await run(leave);
        await WaitForAsync(page, false, leave);
    }

    [Fact]
    public async Task The_field_of_a_question_is_a_text_field_until_the_question_goes()
    {
        var (page, run) = await BootPageAsync();

        await run($"agterm.applyAsk({Question})");
        await WaitForAsync(page, true, "question shown");
        await run("agterm.applyAsk(null)");
        await WaitForAsync(page, false, "question gone");
    }
}
