using AgTerm.Core.Model;
using AgTerm.Core.Protocol;

namespace AgTerm.Xterm.Tests;

// The page side of the HTML bridge (upstream HtmlOverlayPage.handleBridgeRequest and HtmlOverlayBridge.reply,
// 8cfd0a54 and c63e5158), driven through a scripted web view.
public sealed class HtmlOverlayBridgeTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("agterm-html-bridge-").FullName;
    private readonly AppStore _store;
    private readonly Session _session;
    private readonly Guid _workspace;
    private readonly HtmlOverlayRegistry _registry;
    private readonly List<ControlRequest> _dispatched = [];
    private ControlResponse _response = new() { Ok = true };
    private int _realized;

    public HtmlOverlayBridgeTests()
    {
        File.WriteAllText(Path.Combine(_dir, "a.html"), "<title>A</title>");
        _store = new AppStore(persistence: new PersistenceStore(Path.Combine(_dir, "state")),
                              stateDirectory: Path.Combine(_dir, "state"));
        _workspace = _store.AddWorkspace("work").Id;
        _session = _store.AddSession(_workspace, _dir)!;
        _registry = new HtmlOverlayRegistry(new DirectHtmlPageStore(_store), new FakeHtmlBrowser(),
                                            _ => new HtmlOverlayTheme("#101010", "#e0e0e0", dark: true));
        _store.HtmlOverlayReleased = _registry.Release;
        _registry.Bridge.Window = "WINDOW-1";
        _registry.Bridge.Dispatch = request =>
        {
            _dispatched.Add(request);
            return Task.FromResult(_response);
        };
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private async Task<(HtmlOverlayPage Page, FakeHtmlPageView View)> Realize(HtmlSource source, bool javascript = false)
    {
        var overlay = new HtmlOverlay(source) { Javascript = javascript };
        // one page per slot: a test that shows a second page shows it in a session of its own
        var session = _realized++ == 0 ? _session : _store.AddSession(_workspace, _dir)!;
        Assert.Null(_store.OpenHtmlOverlay(session.Id, overlay, sizePercent: null));
        var view = new FakeHtmlPageView();
        var page = await _registry.RealizeAsync(overlay, () => Task.FromResult<IHtmlPageView>(view));
        return (page, view);
    }

    private Task<(HtmlOverlayPage Page, FakeHtmlPageView View)> RealizeFile(bool javascript = false) =>
        Realize(new HtmlSource.File(Path.Combine(_dir, "a.html"), null), javascript);

    private string SessionTarget => _session.Id.ToString("D").ToUpperInvariant();

    [Fact]
    public async Task AFilePageGetsTheAdapterAndOnlyAJavascriptPageGetsTheHelper()
    {
        var (_, plain) = await RealizeFile();
        Assert.Equal([(HtmlPageBridgeScripts.Adapter, null)], plain.Bridges);

        var (_, scripted) = await RealizeFile(javascript: true);
        Assert.Equal([(HtmlPageBridgeScripts.Adapter, HtmlPageBridgeScripts.Helper)], scripted.Bridges);
    }

    // only a page its author wrote drives the control API; a markdown file comes from untrusted output
    [Fact]
    public async Task WebPicturesAndMarkdownAreNotBridged()
    {
        var (_, web) = await Realize(new HtmlSource.Url(HtmlSource.WebUrl("https://example.com/app")!), javascript: true);
        var (_, picture) = await Realize(new HtmlSource.Image(Path.Combine(_dir, "a.png")));
        var (_, markdown) = await Realize(new HtmlSource.Markdown(Path.Combine(_dir, "a.md")));

        Assert.Empty(web.Bridges);
        Assert.Empty(picture.Bridges);
        Assert.Empty(markdown.Bridges);
        Assert.False(web.BridgeSubscribed);
    }

    [Fact]
    public async Task ARequestRunsFromWhereThePageSitsAndRepliesWithTheResult()
    {
        var (_, view) = await RealizeFile();
        _response = new ControlResponse { Ok = true, Result = new ControlResult { Id = "X", Count = 2 } };

        var reply = await view.Request("""{"cmd":"session.rename","args":{"title":"t"}}""");

        var request = Assert.Single(_dispatched);
        Assert.Equal(Command.SessionRename, request.Cmd);
        Assert.Equal(SessionTarget, request.Target);
        Assert.Equal("t", request.Args!.Title);
        Assert.Equal(("""{"id":"X","count":2}""", null), reply);
    }

    [Fact]
    public async Task AWindowCommandStaysInThePagesWindow()
    {
        var (_, view) = await RealizeFile();

        await view.Request("""{"cmd":"session.new"}""");

        Assert.Equal("WINDOW-1", Assert.Single(_dispatched).Args!.Window);
    }

    // upstream HtmlBridgePage.pane: a page on a pane closes, submits and reloads its own pane slot
    [Fact]
    public async Task APageOnAPaneAddressesItsOwnPaneSlot()
    {
        _session.Surface = new PaneSurface("left");
        _store.ToggleSplit(_session.Id);
        _session.SplitSurface = new PaneSurface("right");
        var overlay = new HtmlOverlay(new HtmlSource.File(Path.Combine(_dir, "a.html"), null));
        Assert.Null(_store.OpenHtmlOverlay(_session.Id, overlay, sizePercent: null, pane: OverlayPane.Right));
        var view = new FakeHtmlPageView();
        await _registry.RealizeAsync(overlay, () => Task.FromResult<IHtmlPageView>(view));

        await view.Request("""{"cmd":"session.overlay.close"}""");

        var request = Assert.Single(_dispatched);
        Assert.Equal(SessionTarget, request.Target);
        Assert.Equal("right", request.Args!.Pane);
    }

    [Fact]
    public async Task AnOkWithoutResultRepliesWithAnEmptyObject()
    {
        var (_, view) = await RealizeFile();

        Assert.Equal(("{}", null), await view.Request("""{"cmd":"session.rename","args":{"title":"t"}}"""));
    }

    [Fact]
    public async Task ARefusedRequestRepliesWithItsErrorOrAGenericOne()
    {
        var (_, view) = await RealizeFile();
        _response = new ControlResponse { Ok = false, Error = "no such session" };
        Assert.Equal((null, "no such session"), await view.Request("""{"cmd":"session.select"}"""));

        _response = new ControlResponse { Ok = false };
        Assert.Equal((null, "request failed"), await view.Request("""{"cmd":"session.select"}"""));
    }

    [Fact]
    public async Task ARequestFromAFrameIsRefusedBeforeAnythingRuns()
    {
        var (_, view) = await RealizeFile();

        Assert.Equal((null, "requests from frames are refused"),
                     await view.Request("""{"cmd":"session.select"}""", mainFrame: false));
        Assert.Empty(_dispatched);
    }

    [Fact]
    public async Task ABodyThatIsNotAnObjectIsAnInvalidRequest()
    {
        var (_, view) = await RealizeFile();

        Assert.Equal((null, "invalid request"), await view.Request("[1]"));
        Assert.Equal((null, "invalid request"), await view.Request("null"));
        Assert.Empty(_dispatched);
    }

    [Fact]
    public async Task ARequestTheBridgeCannotReadRepliesWithItsReason()
    {
        var (_, view) = await RealizeFile();

        Assert.Equal((null, "invalid request: unknown command: no.such"), await view.Request("""{"cmd":"no.such"}"""));
        Assert.Empty(_dispatched);
    }

    [Fact]
    public async Task APageOutOfItsSlotIsClosedToRequests()
    {
        var (page, view) = await RealizeFile();
        Assert.True(_store.SoftCloseSession(_session.Id, grace: 60));
        Assert.False(page.IsClosed);

        Assert.Equal((null, "page closed"), await view.Request("""{"cmd":"session.select"}"""));
        Assert.Empty(_dispatched);
    }

    [Fact]
    public async Task WithoutADispatchTheControlIsUnavailable()
    {
        var (_, view) = await RealizeFile();
        _registry.Bridge.Dispatch = null;

        Assert.Equal((null, "control is unavailable"), await view.Request("""{"cmd":"session.select"}"""));
    }

    [Fact]
    public async Task AClosedPageStopsListening()
    {
        var (page, view) = await RealizeFile();

        page.Close();

        Assert.False(view.BridgeSubscribed);
    }

    private sealed class PaneSurface(string paneToken) : AgTerm.ControlServer.IHeadlessSurface
    {
        public string? PaneToken => paneToken;
        public bool Inject(string text) => true;
        public string? ReadScreenText(bool all, int? lines) => string.Empty;
        public string? SelectedText => null;
        public void SelectAll() { }
        public bool Paste() => true;
        public bool PerformBindingAction(string action) => true;
        public void PromoteToPrimaryPane() { }
        public void Teardown() { }
    }
}
