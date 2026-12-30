using AgTerm.Core.Model;
using Microsoft.Web.WebView2.WinForms;

namespace AgTerm.Xterm.Tests;

// The profiles HtmlPageProfile picks, on a real WebView2: a --persistent page keeps its cookies in
// the saved profile, an ordinary page keeps none, and clearing the profile drops them (upstream #689).
[Collection("webview2")]
public sealed class PersistentBrowserProfileLiveTests(WebView2Fixture webView) : IDisposable
{
    private readonly CookieServer _server = new();
    private readonly Guid _store = Guid.NewGuid();

    public void Dispose() => _server.Dispose();

    private static HtmlOverlay Page(bool persistent) =>
        new(new HtmlSource.Url(new Uri("https://example.com/"))) { Persistent = persistent };

    // The page's title is the cookie its request carried, and the response sets one. The view closes
    // before the next visit: while a profile has a view open, even an InPrivate one keeps its cookies.
    private async Task<string> VisitAsync(HtmlPageProfile profile)
    {
        var control = await webView.CreateWebViewAsync(profile);
        return await webView.RunAsync(async _ =>
        {
            var loaded = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            control.CoreWebView2.NavigationCompleted += (_, _) => loaded.TrySetResult(control.CoreWebView2.DocumentTitle);
            control.CoreWebView2.Navigate($"http://127.0.0.1:{_server.Port}/");
            var title = await loaded.Task;
            control.Dispose();
            return title;
        });
    }

    [Fact]
    public async Task A_persistent_page_finds_the_cookie_an_earlier_persistent_page_set()
    {
        var persistent = HtmlPageProfile.For(Page(persistent: true), _store);

        Assert.Equal("none", await VisitAsync(persistent));
        Assert.Equal("login=1", await VisitAsync(persistent));
    }

    [Fact]
    public async Task An_ordinary_page_does_not_see_the_persistent_cookie()
    {
        await VisitAsync(HtmlPageProfile.For(Page(persistent: true), _store));

        Assert.Equal("none", await VisitAsync(HtmlPageProfile.For(Page(persistent: false), _store)));
    }

    [Fact]
    public async Task Clearing_the_profile_drops_the_cookie()
    {
        var persistent = HtmlPageProfile.For(Page(persistent: true), _store);
        await VisitAsync(persistent);
        var control = await webView.CreateWebViewAsync(persistent);

        // the counts are for the failure message: this test fails now and then in CI, cause unknown
        var (before, after) = await webView.RunAsync(async _ =>
        {
            var cookies = control.CoreWebView2.CookieManager;
            var had = (await cookies.GetCookiesAsync(null)).Count;
            await control.CoreWebView2.Profile.ClearBrowsingDataAsync();
            var has = (await cookies.GetCookiesAsync(null)).Count;
            control.Dispose();
            return (had, has);
        });

        var seen = await VisitAsync(persistent);
        Assert.True(seen == "none", $"the page still saw \"{seen}\"; cookies before the clearing: {before}, after it: {after}");
    }

    private sealed class CookieServer : IDisposable
    {
        // In the header, not from script: WebView2 stores a script-set cookie later, and the view
        // can close first and lose it. The title is the cookie the request brought, because the
        // page's own document.cookie already has the one this response sets.
        private const string SetCookie = "Set-Cookie: login=1; Max-Age=3600; Path=/\r\n";
        private readonly System.Net.Sockets.TcpListener _listener = new(System.Net.IPAddress.Loopback, 0);

        public CookieServer()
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

        private static async Task AnswerAsync(System.Net.Sockets.TcpClient client)
        {
            using var _ = client;
            var stream = client.GetStream();
            var body = $"<title>{await ReadRequestCookieAsync(new StreamReader(stream)) ?? "none"}</title>";
            var reply = "HTTP/1.1 200 OK\r\nContent-Type: text/html\r\nCache-Control: no-store\r\n" + SetCookie +
                        $"Content-Length: {body.Length}\r\nConnection: close\r\n\r\n{body}";
            await stream.WriteAsync(System.Text.Encoding.ASCII.GetBytes(reply));
        }

        private static async Task<string?> ReadRequestCookieAsync(StreamReader request)
        {
            const string header = "Cookie: ";
            string? cookie = null;
            for (var line = await request.ReadLineAsync(); !string.IsNullOrEmpty(line); line = await request.ReadLineAsync())
            {
                if (line.StartsWith(header, StringComparison.OrdinalIgnoreCase))
                    cookie = line[header.Length..];
            }
            return cookie;
        }

        public void Dispose() => _listener.Stop();
    }
}
