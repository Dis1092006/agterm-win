using AgTerm.Core.Model;

namespace AgTerm.Xterm.Tests;

// The page engine on a real WebView2: what the scripted view in HtmlOverlayPageTests cannot show,
// the browser's own handling of script settings, the virtual host and the document script.
[Collection("webview2")]
public sealed class HtmlOverlayPageLiveTests : IAsyncLifetime
{
    private readonly WebView2Fixture _webView;
    private readonly string _dir = Directory.CreateTempSubdirectory("agterm-html-live-").FullName;
    private readonly string _pages;
    private readonly AppStore _store;
    private readonly Session _session;
    private readonly FakeHtmlBrowser _browser = new();
    private readonly HtmlOverlayRegistry _registry;
    private int _completions;

    public HtmlOverlayPageLiveTests(WebView2Fixture webView)
    {
        _webView = webView;
        _pages = Path.Combine(_dir, "pages");
        Directory.CreateDirectory(_pages);
        Write("a.html", "<title>A</title><p>a</p><a id=\"b\" href=\"b.html\">b</a>");
        Write("b.html", "<title>B</title><p>b</p>");
        Write("plain.html", "<p>no title</p>");
        Write("script.html", "<title>A</title><script>document.title = 'ran'</script>");
        Write("grant.html", "<title>G</title><script src=\"s.js\"></script><script src=\"../outside.js\"></script>");
        Write("s.js", "window.inside = 1;");
        File.WriteAllText(Path.Combine(_dir, "outside.js"), "window.outside = 1;");
        _store = new AppStore(persistence: new PersistenceStore(Path.Combine(_dir, "state")),
                              stateDirectory: Path.Combine(_dir, "state"));
        _session = _store.AddSession(_store.AddWorkspace("work").Id, _dir)!;
        _registry = new HtmlOverlayRegistry(new DirectHtmlPageStore(_store), _browser,
                                            _ => new HtmlOverlayTheme("#102030", "#e0e0e0", dark: true));
        _store.HtmlOverlayReleased = _registry.Release;
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await _webView.RunAsync(_ => Task.FromResult(_store.CloseOverlay(_session.Id)));
        Directory.Delete(_dir, recursive: true);
    }

    private void Write(string name, string html) => File.WriteAllText(Path.Combine(_pages, name), html);

    private async Task<(HtmlOverlay Overlay, Win32HtmlPageView View)> OpenAsync(
        string file, bool grant = true, bool javascript = false)
    {
        var overlay = new HtmlOverlay(new HtmlSource.File(Path.Combine(_pages, file), grant ? _pages : null))
        {
            Javascript = javascript,
        };
        return await RealizeAsync(overlay);
    }

    private async Task<(HtmlOverlay Overlay, Win32HtmlPageView View)> RealizeAsync(HtmlOverlay overlay)
    {
        var control = await _webView.CreateWebViewAsync();
        var view = await _webView.RunAsync(async _ =>
        {
            Assert.Null(_store.OpenHtmlOverlay(_session.Id, overlay, sizePercent: null));
            var adapter = new Win32HtmlPageView(control);
            adapter.NavigationCompleted += _ => _completions += 1;
            await _registry.RealizeAsync(overlay, () => Task.FromResult<IHtmlPageView>(adapter));
            return adapter;
        });
        await WaitAsync(() => _completions >= 1, "first load");
        return (overlay, view);
    }

    private Task<T> OnUi<T>(Func<T> read) => _webView.RunAsync(_ => Task.FromResult(read()));

    private async Task WaitAsync(Func<bool> condition, string what)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!await OnUi(condition))
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException(what);
            await Task.Delay(20);
        }
    }

    private Task<string> EvalAsync(Win32HtmlPageView view, string script) =>
        _webView.RunAsync(_ => view.Core.ExecuteScriptAsync(script));

    [Fact]
    public async Task AGrantedPageLoadsFromItsHostAndReportsItself()
    {
        var (overlay, _) = await OpenAsync("a.html");

        Assert.Equal(HtmlLoadState.Loaded, overlay.LoadState);
        Assert.Equal(new HtmlPageInfo(Path.Combine(_pages, "a.html"), "A", false, false), overlay.Current);
    }

    // upstream #704: WebView2 raises WindowCloseRequested for a top-level window.close(), and the page
    // closes its overlay with that
    [Fact]
    public async Task AScriptPageThatClosesItsWindowClosesItsOverlay()
    {
        var (overlay, view) = await OpenAsync("a.html", javascript: true);

        await EvalAsync(view, "window.close()");
        await WaitAsync(() => !_session.OverlayActive, "the overlay to close");

        Assert.Equal(HtmlPageOutcomeState.Dismissed, HtmlPageOutcomes.Shared.Outcome(overlay.Id)!.Outcome);
    }

    [Fact]
    public async Task APageWithoutAGrantLoadsAsText()
    {
        var (overlay, view) = await OpenAsync("a.html", grant: false);

        Assert.Equal(HtmlLoadState.Loaded, overlay.LoadState);
        Assert.Equal(new HtmlPageInfo(Path.Combine(_pages, "a.html"), "A", false, false), overlay.Current);
        Assert.Equal("\"a\"", await EvalAsync(view, "document.querySelector('p').textContent"));
    }

    [Fact]
    public async Task ALinkOnAPageWithoutAGrantGoesNowhere()
    {
        var (overlay, view) = await OpenAsync("a.html", grant: false);

        await EvalAsync(view, "document.getElementById('b').click()");
        await Task.Delay(500);

        Assert.Equal("\"a\"", await EvalAsync(view, "document.querySelector('p')?.textContent ?? location.href"));
        Assert.Equal(new HtmlPageInfo(Path.Combine(_pages, "a.html"), "A", false, false), overlay.Current);
    }

    [Fact]
    public async Task APictureIsDrawnFromItsOwnHost()
    {
        var path = Path.Combine(_dir, "dot.png");
        File.WriteAllBytes(path, Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg=="));
        var overlay = new HtmlOverlay(new HtmlSource.Image(path));
        var control = await _webView.CreateWebViewAsync();
        var view = await _webView.RunAsync(async _ =>
        {
            Assert.Null(_store.OpenHtmlOverlay(_session.Id, overlay, sizePercent: ImagePage.BasePercent));
            var adapter = new Win32HtmlPageView(control);
            adapter.NavigationCompleted += _ => _completions += 1;
            await _registry.RealizeAsync(overlay, () => Task.FromResult<IHtmlPageView>(adapter));
            return adapter;
        });
        await WaitAsync(() => _completions >= 1, "first load");

        Assert.Equal(HtmlLoadState.Loaded, overlay.LoadState);
        Assert.Equal(new HtmlPageInfo(path, null, false, false), overlay.Current);
        Assert.Equal("1", await EvalAsync(view, "document.querySelector('img').naturalWidth"));
    }

    [Fact]
    public async Task AMarkdownFileIsRenderedWithItsPicturesCodeAndThemeWithScriptOff()
    {
        File.WriteAllBytes(Path.Combine(_dir, "dot.png"), Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg=="));
        var path = Path.Combine(_dir, "notes.md");
        File.WriteAllText(path, "# Title\n\n![dot](dot.png)\n\n```js\nconst x = 1;\n```\n");
        var overlay = new HtmlOverlay(new HtmlSource.Markdown(path));
        var control = await _webView.CreateWebViewAsync();
        var view = await _webView.RunAsync(async _ =>
        {
            Assert.Null(_store.OpenHtmlOverlay(_session.Id, overlay, sizePercent: null));
            var adapter = new Win32HtmlPageView(control);
            await _registry.RealizeAsync(overlay, () => Task.FromResult<IHtmlPageView>(adapter));
            return adapter;
        });
        await WaitAsync(() => overlay.LoadState != HtmlLoadState.Loading, "render");

        Assert.Equal(HtmlLoadState.Loaded, overlay.LoadState);
        Assert.Equal(new HtmlPageInfo(path, null, false, false), overlay.Current);
        Assert.Equal("\"Title\"", await EvalAsync(view, "document.querySelector('h1')?.textContent"));
        Assert.Equal("true", await EvalAsync(view, "!!document.querySelector('pre code .hljs-keyword')"));
        for (var i = 0; i < 50 && await EvalAsync(view, "document.querySelector('img')?.naturalWidth") != "1"; i++)
            await Task.Delay(100);
        Assert.Equal("1", await EvalAsync(view, "document.querySelector('img')?.naturalWidth"));
        Assert.Equal("\"#102030\"", await EvalAsync(view,
            "getComputedStyle(document.documentElement).getPropertyValue('--agterm-background').trim()"));
        Assert.Equal("\"dark\"", await EvalAsync(view, "getComputedStyle(document.documentElement).colorScheme"));
    }

    [Fact]
    public async Task APageWithoutATitleReportsNone()
    {
        var (overlay, _) = await OpenAsync("plain.html");

        Assert.Equal(HtmlLoadState.Loaded, overlay.LoadState);
        Assert.Null(overlay.Current?.Title);
    }

    [Fact]
    public async Task PageScriptStaysOffUnlessAskedAndAcrossAReload()
    {
        var (off, offView) = await OpenAsync("script.html");
        Assert.Equal("A", off.Current?.Title);

        await OnUi(() => _registry.Reload(_store, _session.Id, HtmlReloadTarget.Current));
        await WaitAsync(() => _completions >= 2, "reload");
        Assert.Equal(HtmlLoadState.Loaded, off.LoadState);
        Assert.Equal("\"A\"", await EvalAsync(offView, "document.title"));

        await OnUi(() => _store.CloseOverlay(_session.Id));
        _completions = 0;
        var (on, _) = await OpenAsync("script.html", javascript: true);
        await WaitAsync(() => on.Current?.Title == "ran", "page script");
    }

    [Fact]
    public async Task ThePageGetsTheThemeWithItsScriptOff()
    {
        var (_, view) = await OpenAsync("a.html");

        Assert.Equal("\"#102030\"", await EvalAsync(view,
            "getComputedStyle(document.documentElement).getPropertyValue('--agterm-background').trim()"));
        Assert.Equal("\"dark\"", await EvalAsync(view,
            "getComputedStyle(document.documentElement).colorScheme"));
    }

    private const string RootZoom = "getComputedStyle(document.documentElement).zoom";

    [Fact]
    public async Task APageOpensAtThePageZoomWithItsScriptOff()
    {
        await _webView.RunAsync(_ => _registry.SetZoomAsync(1.25));
        var (_, view) = await OpenAsync("a.html");

        Assert.Equal("\"1.25\"", await EvalAsync(view, RootZoom));
    }

    [Fact]
    public async Task AZoomChangeReachesTheShownPageAndKeepsItsState()
    {
        var (_, view) = await OpenAsync("a.html", javascript: true);
        Assert.Equal("\"1\"", await EvalAsync(view, RootZoom));
        await EvalAsync(view, "window.mark = 7");

        await _webView.RunAsync(_ => _registry.SetZoomAsync(1.5));
        Assert.Equal("\"1.5\"", await EvalAsync(view, RootZoom));
        Assert.Equal("7", await EvalAsync(view, "window.mark"));
        Assert.Equal(1, _completions);

        await _webView.RunAsync(_ => _registry.SetZoomAsync(1));
        Assert.Equal("\"1\"", await EvalAsync(view, RootZoom));
    }

    [Fact]
    public async Task TheZoomGivesThePageNoUserActivation()
    {
        var (_, view) = await OpenAsync("a.html", javascript: true);

        await _webView.RunAsync(_ => _registry.SetZoomAsync(2));

        // ExecuteScriptAsync itself activates the page, so the flag is read through the protocol first
        Assert.Equal("false", await _webView.RunAsync(async _ =>
        {
            var reply = await view.Core.CallDevToolsProtocolMethodAsync("Runtime.evaluate",
                "{\"expression\":\"navigator.userActivation.hasBeenActive\",\"returnByValue\":true}");
            return System.Text.Json.JsonDocument.Parse(reply).RootElement
                         .GetProperty("result").GetProperty("value").GetRawText();
        }));
        Assert.Equal("\"2\"", await EvalAsync(view, RootZoom));
    }

    [Fact]
    public async Task AFrameInsideThePageIsNotZoomedTwice()
    {
        Write("framed.html", "<title>F</title><iframe id=\"f\" src=\"b.html\"></iframe>");
        await _webView.RunAsync(_ => _registry.SetZoomAsync(1.25));
        var (_, view) = await OpenAsync("framed.html");

        var frame = "document.getElementById('f').contentDocument";
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (await EvalAsync(view, $"{frame}?.querySelector('p')?.textContent ?? null") != "\"b\"")
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("frame load");
            await Task.Delay(20);
        }

        Assert.Equal("\"1.25\"", await EvalAsync(view, RootZoom));
        Assert.Equal("\"1\"", await EvalAsync(view, $"getComputedStyle({frame}.documentElement).zoom"));
    }

    [Fact]
    public async Task TheGrantServesItsFolderAndNothingAbove()
    {
        var (overlay, view) = await OpenAsync("grant.html", javascript: true);

        Assert.Equal(HtmlLoadState.Loaded, overlay.LoadState);
        Assert.Equal("1", await EvalAsync(view, "window.inside"));
        Assert.Equal("null", await EvalAsync(view, "window.outside ?? null"));
    }

    [Fact]
    public async Task ALinkInTheGrantOpensTheNextPageWithHistory()
    {
        var (overlay, view) = await OpenAsync("a.html");

        await EvalAsync(view, "document.getElementById('b').click()");
        await WaitAsync(() => overlay.Current?.Title == "B" && overlay.Current.CanGoBack
                              && overlay.LoadState == HtmlLoadState.Loaded, "page b");
        Assert.Equal(new HtmlPageInfo(Path.Combine(_pages, "b.html"), "B", true, false), overlay.Current);
        Assert.Equal(HtmlLoadState.Loaded, overlay.LoadState);

        Assert.Null(await OnUi(() => _registry.Navigate(overlay.Id, HtmlNavigation.Back)));
        await WaitAsync(() => overlay.Current?.Title == "A" && overlay.Current.CanGoForward, "back to a");
    }

    [Fact]
    public async Task AMissingPageInTheGrantFails()
    {
        var (overlay, view) = await OpenAsync("a.html");

        await EvalAsync(view, "location.href = 'missing.html'");
        await WaitAsync(() => overlay.LoadState == HtmlLoadState.Failed, "failure");
        Assert.Contains("missing.html", overlay.LoadError, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AWebLinkIsOfferedToTheBrowserAndThePageStays()
    {
        var (overlay, view) = await OpenAsync("a.html");

        await EvalAsync(view, "location.href = 'https://example.com/'");
        await WaitAsync(() => _browser.Prompts.Count == 1, "prompt");
        Assert.Equal(new Uri("https://example.com/"), _browser.Prompts[0]);
        Assert.Equal(HtmlLoadState.Loaded, overlay.LoadState);
        Assert.Equal("A", overlay.Current?.Title);
        Assert.Equal("\"a\"", await EvalAsync(view, "document.querySelector('p').textContent"));
    }

    // upstream counts only a clicked link as the user's (WebKit's linkActivated); WebView2 counts the
    // app's own load as user initiated, and its redirect keeps the flag
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheRedirectOfTheAppsOwnLoadIsNotTheUsers(bool browse)
    {
        using var server = new RedirectServer();
        var there = $"http://127.0.0.1:{server.Port}/there";
        var overlay = new HtmlOverlay(new HtmlSource.Url(new Uri($"http://localhost:{server.Port}/go"))) { Browse = browse };
        await RealizeAsync(overlay);

        if (browse)
        {
            await WaitAsync(() => overlay.LoadState == HtmlLoadState.Loaded && overlay.Current?.Page == there, "redirect");
            Assert.Equal("There", overlay.Current?.Title);
        }
        else
        {
            await WaitAsync(() => overlay.LoadState == HtmlLoadState.Failed, "failure");
            Assert.Equal("navigation blocked: " + there, overlay.LoadError);
        }
        Assert.Empty(_browser.Prompts);
    }

    // answers /go with a redirect to the same port on 127.0.0.1, another origin than localhost
    private sealed class RedirectServer : IDisposable
    {
        private readonly System.Net.Sockets.TcpListener _listener = new(System.Net.IPAddress.Loopback, 0);

        public RedirectServer()
        {
            _listener.Start();
            _ = Task.Run(ServeAsync);
        }

        public int Port => ((System.Net.IPEndPoint)_listener.LocalEndpoint).Port;

        private async Task ServeAsync()
        {
            try
            {
                while (true)
                {
                    var client = await _listener.AcceptTcpClientAsync();
                    _ = Task.Run(() => AnswerAsync(client));
                }
            }
            catch (System.Net.Sockets.SocketException) { }
            catch (ObjectDisposedException) { }
        }

        private async Task AnswerAsync(System.Net.Sockets.TcpClient client)
        {
            using var _ = client;
            var stream = client.GetStream();
            var reader = new StreamReader(stream);
            var line = await reader.ReadLineAsync() ?? "";
            while (!string.IsNullOrEmpty(await reader.ReadLineAsync())) { }
            var path = line.Split(' ') is [_, var p, ..] ? p : "/";
            const string body = "<title>There</title><p>there</p>";
            var reply = path == "/go"
                ? $"HTTP/1.1 302 Found\r\nLocation: http://127.0.0.1:{Port}/there\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"
                : $"HTTP/1.1 200 OK\r\nContent-Type: text/html\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n{body}";
            var bytes = System.Text.Encoding.ASCII.GetBytes(reply);
            await stream.WriteAsync(bytes);
        }

        public void Dispose() => _listener.Stop();
    }
}