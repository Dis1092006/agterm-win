using AgTerm.Xterm;

namespace AgTerm.Xterm.Tests;

// the page reports where it draws each pane, so the window can lay a pane's page over it
public sealed class XtermPagePaneRectsTests
{
    private readonly FakeScriptHost _host = new();

    private async Task<List<IReadOnlyList<PaneRect>>> RaisedAsync(string json)
    {
        var page = new XtermPage(_host);
        var init = page.InitializeAsync();
        _host.RaiseMessage("{\"type\":\"ready\"}");
        await init;
        var seen = new List<IReadOnlyList<PaneRect>>();
        page.PaneRectsReceived += seen.Add;
        _host.RaiseMessage(json);
        return seen;
    }

    [Fact]
    public async Task The_rects_of_the_shown_panes_reach_the_host()
    {
        var seen = await RaisedAsync("""
            {"type":"paneRects","panes":[{"paneId":"left-token","x":0,"y":0,"width":600,"height":800},
             {"paneId":"right-token","x":604,"y":0,"width":596,"height":800}]}
            """);

        Assert.Equal(new[] { new PaneRect("left-token", 0, 0, 600, 800), new PaneRect("right-token", 604, 0, 596, 800) },
            Assert.Single(seen));
    }

    [Fact]
    public async Task No_shown_panes_reach_the_host_as_an_empty_list()
    {
        var seen = await RaisedAsync("""{"type":"paneRects","panes":[]}""");

        Assert.Empty(Assert.Single(seen));
    }

    [Theory]
    [InlineData("""{"type":"paneRects"}""")]
    [InlineData("""{"type":"paneRects","panes":[{"x":0,"y":0,"width":1,"height":1}]}""")]
    [InlineData("""{"type":"paneRects","panes":[{"paneId":"a","x":0,"y":0,"width":-1,"height":1}]}""")]
    [InlineData("""{"type":"paneRects","panes":[{"paneId":"a","x":0,"width":1,"height":1}]}""")]
    public async Task A_malformed_report_is_dropped(string json)
    {
        Assert.Empty(await RaisedAsync(json));
    }
}
