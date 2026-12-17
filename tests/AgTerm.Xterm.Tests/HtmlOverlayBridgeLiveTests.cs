using System.Text.Json;
using AgTerm.Core.Model;
using AgTerm.Core.Protocol;

namespace AgTerm.Xterm.Tests;

// The HTML bridge on a real WebView2 (upstream HtmlOverlayBridge, 8cfd0a54 and c63e5158): the adapter in its
// own world, the helper in the page's, and the replies the app runs back in each.
[Collection("webview2")]
public sealed class HtmlOverlayBridgeLiveTests : IAsyncLifetime
{
    private readonly WebView2Fixture _webView;
    private readonly string _dir = Directory.CreateTempSubdirectory("agterm-html-bridge-live-").FullName;
    private readonly AppStore _store;
    private readonly Session _session;
    private readonly HtmlOverlayRegistry _registry;
    private readonly List<ControlRequest> _dispatched = [];
    private Func<ControlRequest, ControlResponse> _respond = _ => new ControlResponse { Ok = true };
    private int _completions;

    public HtmlOverlayBridgeLiveTests(WebView2Fixture webView)
    {
        _webView = webView;
        _store = new AppStore(persistence: new PersistenceStore(Path.Combine(_dir, "state")),
                              stateDirectory: Path.Combine(_dir, "state"));
        _session = _store.AddSession(_store.AddWorkspace("work").Id, _dir)!;
        _registry = new HtmlOverlayRegistry(new DirectHtmlPageStore(_store), new FakeHtmlBrowser(),
                                            _ => new HtmlOverlayTheme("#102030", "#e0e0e0", dark: true));
        _store.HtmlOverlayReleased = _registry.Release;
        _registry.Bridge.Window = "WINDOW-1";
        _registry.Bridge.Dispatch = request =>
        {
            _dispatched.Add(request);
            return Task.FromResult(_respond(request));
        };
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await _webView.RunAsync(_ => Task.FromResult(_store.CloseOverlay(_session.Id)));
        Directory.Delete(_dir, recursive: true);
    }

    private string SessionTarget => _session.Id.ToString("D").ToUpperInvariant();

    private async Task<Win32HtmlPageView> OpenAsync(string html, bool javascript = false)
    {
        File.WriteAllText(Path.Combine(_dir, "page.html"), html);
        var overlay = new HtmlOverlay(new HtmlSource.File(Path.Combine(_dir, "page.html"), _dir))
        {
            Javascript = javascript,
        };
        var control = await _webView.CreateWebViewAsync();
        var view = await _webView.RunAsync(async _ =>
        {
            Assert.Null(_store.OpenHtmlOverlay(_session.Id, overlay, sizePercent: null));
            var adapter = new Win32HtmlPageView(control);
            adapter.NavigationCompleted += _ => _completions += 1;
            await _registry.RealizeAsync(overlay, () => Task.FromResult<IHtmlPageView>(adapter));
            return adapter;
        });
        await WaitAsync(() => Task.FromResult(_completions >= 1), "first load");
        return view;
    }

    private async Task WaitAsync(Func<Task<bool>> condition, string what)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!await _webView.RunAsync(_ => condition()))
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException(what);
            await Task.Delay(20);
        }
    }

    private Task<string> EvalAsync(Win32HtmlPageView view, string script) =>
        _webView.RunAsync(_ => view.Core.ExecuteScriptAsync(script));

    private async Task<string?> TextAsync(Win32HtmlPageView view, string selector) =>
        JsonSerializer.Deserialize<string?>(await EvalAsync(view,
            $"document.querySelector({JsonSerializer.Serialize(selector)}).textContent"));

    private async Task WaitForTextAsync(Win32HtmlPageView view, string selector, string text)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        string? shown;
        while ((shown = await TextAsync(view, selector)) != text)
        {
            if (DateTime.UtcNow > deadline) Assert.Equal(text, shown);
            await Task.Delay(20);
        }
    }

    // a real click: the input the user gives, not a script's. It waits for the page to lay the element out at
    // the point, since a click before that lands on nothing.
    private async Task ClickAsync(Win32HtmlPageView view, double x, double y)
    {
        await WaitAsync(async () => await view.Core.ExecuteScriptAsync(
            $"document.elementFromPoint({x}, {y}) instanceof HTMLButtonElement") == "true", "the button to lay out");
        foreach (var type in new[] { "mouseMoved", "mousePressed", "mouseReleased" })
            await _webView.RunAsync(_ => view.Core.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",
                JsonSerializer.Serialize(new { type, x, y, button = "left", clickCount = 1 })));
    }

    private static string Wire(ControlRequest request) => ControlJson.Serialize(request);

    private const string At = "position:absolute;left:10px;top:10px;width:120px;height:40px";

    [Fact]
    public async Task ATaggedButtonOnAPageWithoutScriptsRunsItsCommandAndShowsTheText()
    {
        _respond = _ => new ControlResponse { Ok = true, Result = new ControlResult { Text = "hello" } };
        var view = await OpenAsync(
            $"<button type=button style='{At}' data-agterm=session.text data-agterm-args='{{\"lines\":3}}' "
            + "data-agterm-into=#out>read</button><p id=out>none</p>");

        await ClickAsync(view, 50, 30);
        await WaitAsync(() => Task.FromResult(_dispatched.Count > 0), "the click's request");
        await WaitForTextAsync(view, "#out", "hello");

        var request = Assert.Single(_dispatched);
        Assert.Equal(Wire(new ControlRequest
        {
            Cmd = Command.SessionText,
            Target = SessionTarget,
            Args = new ControlArgs { Lines = 3 },
        }), Wire(request));
    }

    [Fact]
    public async Task AResultWithoutTextShowsAsJsonAndAnErrorShowsItsMessage()
    {
        _respond = request => request.Cmd == Command.SessionNew
            ? new ControlResponse { Ok = true, Result = new ControlResult { Id = "NEW" } }
            : new ControlResponse { Ok = false, Error = "no such session" };
        var view = await OpenAsync(
            $"<button id=a type=button data-agterm=session.new data-agterm-into=#out>new</button>"
            + "<button id=b type=button data-agterm=session.close data-agterm-into=#err>close</button>"
            + "<p id=out>none</p><p id=err>none</p>");

        await EvalAsync(view, "document.getElementById('a').click()");
        await WaitForTextAsync(view, "#out", "{\"id\":\"NEW\"}");
        await EvalAsync(view, "document.getElementById('b').click()");
        await WaitForTextAsync(view, "#err", "no such session");
    }

    [Fact]
    public async Task ATaggedFormSendsItsFieldsAndStaysOnThePage()
    {
        var view = await OpenAsync(
            "<form data-agterm=session.rename data-agterm-into=#out action=other.html>"
            + "<input name=name value=build>"
            + $"<button style='{At}'>rename</button></form><p id=out>none</p>");

        await ClickAsync(view, 50, 30);
        await WaitForTextAsync(view, "#out", "{}");

        Assert.Equal(Wire(new ControlRequest
        {
            Cmd = Command.SessionRename,
            Target = SessionTarget,
            Args = new ControlArgs { Name = "build" },
        }), Wire(Assert.Single(_dispatched)));
        Assert.Equal(1, _completions);
    }

    [Theory]
    [InlineData("<input name=name value=a><input name=name value=b>", "more than one value for name")]
    [InlineData("<input type=file name=upload>", "file inputs are not supported: upload")]
    public async Task AFormTheAdapterCannotReadShowsWhyAndSendsNothing(string fields, string error)
    {
        var view = await OpenAsync(
            $"<form id=f data-agterm=session.rename data-agterm-into=#out>{fields}</form><p id=out>none</p>");

        await EvalAsync(view, "document.getElementById('f').requestSubmit()");
        await WaitForTextAsync(view, "#out", error);

        Assert.Empty(_dispatched);
    }

    [Fact]
    public async Task AScriptPageRequestsThroughAgtermAndCannotReachTheAdapter()
    {
        _respond = request => request.Cmd == Command.SessionText
            ? new ControlResponse { Ok = true, Result = new ControlResult { Text = "screen" } }
            : new ControlResponse { Ok = false, Error = "nope" };
        var view = await OpenAsync("<p id=out>none</p><p id=err>none</p><script>"
            + "agterm.request('session.text').then(r => out.textContent = r.text);"
            + "agterm.request('session.close').catch(e => err.textContent = e.message);"
            + "</script>", javascript: true);

        await WaitForTextAsync(view, "#out", "screen");
        await WaitForTextAsync(view, "#err", "nope");
        Assert.Equal("\"undefined\"", await EvalAsync(view, "typeof agtermPost"));
    }

    [Fact]
    public async Task APageWithoutScriptsHasNoAgterm()
    {
        var view = await OpenAsync("<p>plain</p>");

        Assert.Equal("\"undefined\"", await EvalAsync(view, "typeof agterm"));
    }

    // a frame posts through the global binding it can see, and the page refuses it
    [Fact]
    public async Task ARequestFromAFrameIsRefused()
    {
        var view = await OpenAsync("<p id=out>none</p><iframe srcdoc=\"<script>"
            + "agtermPage(JSON.stringify({id: 1, body: {cmd: 'session.close'}}))</script>\"></iframe><script>"
            + "setTimeout(() => agterm.request('session.text').then(() => out.textContent = 'done'), 500);"
            + "</script>", javascript: true);

        await WaitForTextAsync(view, "#out", "done");

        Assert.Equal(Command.SessionText, Assert.Single(_dispatched).Cmd);
    }

    [Fact]
    public async Task ThePageTheUserFollowsIsBridgedToo()
    {
        File.WriteAllText(Path.Combine(_dir, "next.html"),
            "<button id=b type=button data-agterm=notify data-agterm-into=#out>n</button><p id=out>none</p>");
        var view = await OpenAsync("<a id=next href=next.html>next</a>");

        await EvalAsync(view, "document.getElementById('next').click()");
        await WaitAsync(() => Task.FromResult(_completions >= 2), "the second page");
        await EvalAsync(view, "document.getElementById('b').click()");
        await WaitForTextAsync(view, "#out", "{}");

        Assert.Equal(Command.Notify, Assert.Single(_dispatched).Cmd);
    }
}
