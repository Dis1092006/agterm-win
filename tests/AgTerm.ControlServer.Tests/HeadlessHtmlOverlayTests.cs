using AgTerm.ControlServer;
using AgTerm.Core.Model;
using AgTerm.Core.Protocol;
using Xunit;

namespace AgTerm.ControlServer.Tests;

// session.overlay.open --html and session.overlay.reload|navigate in the headless host (upstream
// 11fe64eb, ControlServerHtmlOverlayTests.swift). The headless host keeps the page in the store but
// has no web view, so navigate answers "html overlay not realized" until an app gives it one.
public sealed class HeadlessHtmlOverlayTests : IDisposable
{
    private readonly string _stateDir;
    private readonly HeadlessHost _host;
    private readonly ControlPipeClient _client;

    public HeadlessHtmlOverlayTests()
    {
        _stateDir = Path.Combine(Path.GetTempPath(), "agterm-headless-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_stateDir);
        _host = new HeadlessHost(new HeadlessHostOptions
        {
            StateDir = _stateDir,
            ConfigDir = _stateDir,
            PipeName = "agterm-test-" + Guid.NewGuid().ToString("N"),
        });
        _host.Start();
        _client = new ControlPipeClient(_host.PipeName);
    }

    public void Dispose()
    {
        _host.Dispose();
        try
        {
            Directory.Delete(_stateDir, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private Task<ControlResponse> Send(Command cmd, string? target, ControlArgs? args = null) =>
        Task.Factory.StartNew(() => _client.Send(new ControlRequest { Cmd = cmd, Target = target, Args = args }),
            CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private async Task<string> SelectedSession() =>
        (await Send(Command.Tree, null)).Result!.Tree!
            .Workspaces.SelectMany(w => w.Sessions).Single(s => s.Active).Id;

    private async Task<string> NewSession() => (await Send(Command.SessionNew, null)).Result!.Id!;

    private Session StoreSession(string id) => _host.Store.SessionWithId(Guid.Parse(id))!;

    private string PageFile => Path.Combine(_stateDir, "r.html");

    private Task<ControlResponse> OpenPage(string target, ControlArgs? extra = null) =>
        Send(Command.SessionOverlayOpen, target, (extra ?? new ControlArgs()) with { Html = PageFile, Cwd = _stateDir });

    [Fact]
    public async Task OpenAnswersTheSessionAndThePageId()
    {
        var id = await SelectedSession();

        var response = await OpenPage(id, new ControlArgs { Navigation = true, Javascript = true, SizePercent = 70 });

        Assert.True(response.Ok, response.Error);
        var session = StoreSession(id);
        var page = session.HtmlOverlay!;
        Assert.Equal(id, response.Result!.Id);
        Assert.Equal(page.Id.ToString("D").ToUpperInvariant(), response.Result.PageId);
        Assert.Equal(new HtmlSource.File(PageFile, _stateDir), page.Source);
        Assert.True(page.Navigation);
        Assert.True(page.Javascript);
        Assert.Equal(70, session.OverlaySizePercent);
        Assert.Null(session.OverlaySurface);
    }

    [Fact]
    public async Task ThePageShowsInTheTree()
    {
        var id = await SelectedSession();
        await OpenPage(id);

        var node = (await Send(Command.Tree, null)).Result!.Tree!
            .Workspaces.SelectMany(w => w.Sessions).Single(s => s.Id == id);

        var page = Assert.Single(node.HtmlOverlays!);
        Assert.Equal(PageFile, page.File);
        Assert.Equal("loading", page.State);
    }

    // upstream #678, #750: the page keeps the flag and the tree reports it
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AChromelessPageShowsInTheTree(bool url)
    {
        var id = await SelectedSession();
        var response = url
            ? await Send(Command.SessionOverlayOpen, id, new ControlArgs { Url = "http://127.0.0.1:8792/", Chromeless = true })
            : await OpenPage(id, new ControlArgs { Chromeless = true });
        Assert.True(response.Ok, response.Error);

        var node = (await Send(Command.Tree, null)).Result!.Tree!
            .Workspaces.SelectMany(w => w.Sessions).Single(s => s.Id == id);

        Assert.True(StoreSession(id).HtmlOverlay!.Chromeless);
        Assert.True(Assert.Single(node.HtmlOverlays!).Chromeless);
    }

    [Fact]
    public async Task AUrlPageShowsInTheTreeAsGiven()
    {
        var id = await SelectedSession();
        var response = await Send(Command.SessionOverlayOpen, id, new ControlArgs { Url = "http://LocalHost:5173" });
        Assert.True(response.Ok, response.Error);

        var node = (await Send(Command.Tree, null)).Result!.Tree!
            .Workspaces.SelectMany(w => w.Sessions).Single(s => s.Id == id);

        var page = Assert.Single(node.HtmlOverlays!);
        Assert.Equal("http://LocalHost:5173", page.Url);
        Assert.Null(page.File);
        Assert.Null(page.Cwd);
    }

    // upstream #708: a browsing URL page reads back as htmlOverlays[].browse
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AUrlPageKeepsBrowse(bool browse)
    {
        var id = await SelectedSession();
        var response = await Send(Command.SessionOverlayOpen, id,
                                  new ControlArgs { Url = "https://example.com/", Browse = browse ? true : null });
        Assert.True(response.Ok, response.Error);

        Assert.Equal(browse, StoreSession(id).HtmlOverlay!.Browse);
        var node = (await Send(Command.Tree, null)).Result!.Tree!
            .Workspaces.SelectMany(w => w.Sessions).Single(s => s.Id == id);
        Assert.Equal(browse, Assert.Single(node.HtmlOverlays!).Browse);
    }

    [Fact]
    public async Task AnOccupiedSlotRefusesAPage()
    {
        var id = await SelectedSession();
        await Send(Command.SessionOverlayOpen, id, new ControlArgs { Command = "cat" });

        var response = await OpenPage(id);

        Assert.Equal("overlay already open", response.Error);
    }

    [Fact]
    public async Task APageRefusesAProgram()
    {
        var id = await SelectedSession();
        await OpenPage(id);

        var response = await Send(Command.SessionOverlayOpen, id, new ControlArgs { Command = "cat" });

        Assert.Equal("overlay already open", response.Error);
    }

    [Fact]
    public async Task AHiddenSlotRefusesAPage()
    {
        var id = await SelectedSession();
        await Send(Command.SessionOverlayOpen, id, new ControlArgs { Command = "cat" });
        await Send(Command.SessionOverlayHide, id);

        var response = await OpenPage(id);

        Assert.Equal(OverlayVisibilityError.Hidden, response.Error);
    }

    [Fact]
    public async Task FollowSelectsTheSession()
    {
        var other = await NewSession();
        var first = (await Send(Command.Tree, null)).Result!.Tree!.Workspaces
            .SelectMany(w => w.Sessions).First(s => s.Id != other).Id;
        await Send(Command.SessionSelect, first);

        await OpenPage(other, new ControlArgs { Follow = true });

        Assert.Equal(other, await SelectedSession());
    }

    [Fact]
    public async Task ResultOfAPageIsNoResult()
    {
        var id = await SelectedSession();
        await OpenPage(id);

        var response = await Send(Command.SessionOverlayResult, id);

        Assert.Equal(OverlayHtmlError.NoResult, response.Error);
    }

    [Fact]
    public async Task CloseReleasesThePage()
    {
        var id = await SelectedSession();
        await OpenPage(id);

        var response = await Send(Command.SessionOverlayClose, id);

        Assert.True(response.Ok, response.Error);
        Assert.Null(StoreSession(id).HtmlOverlay);
        Assert.False(StoreSession(id).OverlayActive);
    }

    [Fact]
    public async Task SubmitAnswersThePageAndTheResultReadsItAfterTheSessionIsGone()
    {
        var id = await NewSession();
        var pageId = (await OpenPage(id)).Result!.PageId!;
        Assert.Equal(HtmlPageOutcomeState.Pending, (await Send(Command.SessionOverlayResult, null, new ControlArgs { Page = pageId })).Result!.PageOutcome!.Outcome);

        var submit = await Send(Command.SessionOverlaySubmit, id, new ControlArgs { Value = "main" });

        Assert.True(submit.Ok, submit.Error);
        Assert.Equal(id, submit.Result!.Id);
        Assert.False(StoreSession(id).OverlayActive);
        Assert.True((await Send(Command.SessionClose, id)).Ok);
        var result = await Send(Command.SessionOverlayResult, null, new ControlArgs { Page = pageId });
        Assert.Equal(new ControlHtmlPageOutcome(pageId, HtmlPageOutcomeState.Submitted, "main"), result.Result!.PageOutcome);
    }

    [Fact]
    public async Task AClosedPageReadsDismissed()
    {
        var id = await SelectedSession();
        var pageId = (await OpenPage(id)).Result!.PageId!;

        await Send(Command.SessionOverlayClose, id);

        var result = await Send(Command.SessionOverlayResult, null, new ControlArgs { Page = pageId });
        Assert.Equal(new ControlHtmlPageOutcome(pageId, HtmlPageOutcomeState.Dismissed), result.Result!.PageOutcome);
    }

    [Fact]
    public async Task SubmitNeedsAPage()
    {
        var id = await SelectedSession();
        var value = new ControlArgs { Value = "x" };

        Assert.Equal(OverlayHtmlError.NoOverlay, (await Send(Command.SessionOverlaySubmit, id, value)).Error);
        await Send(Command.SessionOverlayOpen, id, new ControlArgs { Command = "cat" });
        Assert.Equal(OverlayHtmlError.NotHtml, (await Send(Command.SessionOverlaySubmit, id, value)).Error);
        Assert.True(StoreSession(id).OverlayActive);
    }

    [Fact]
    public async Task ReloadAsksForTheOriginalOrTheCurrentPage()
    {
        var id = await SelectedSession();
        await OpenPage(id);

        var original = await Send(Command.SessionOverlayReload, id);
        var current = await Send(Command.SessionOverlayReload, id, new ControlArgs { Current = true });

        Assert.True(original.Ok, original.Error);
        Assert.Equal(id, original.Result!.Id);
        Assert.True(current.Ok, current.Error);
        var page = StoreSession(id).HtmlOverlay!;
        Assert.Equal(2, page.ReloadRevision);
        Assert.Equal(HtmlReloadTarget.Current, page.ReloadTarget);
    }

    [Fact]
    public async Task ReloadNeedsAPage()
    {
        var id = await SelectedSession();

        Assert.Equal(OverlayHtmlError.NoOverlay, (await Send(Command.SessionOverlayReload, id)).Error);
        await Send(Command.SessionOverlayOpen, id, new ControlArgs { Command = "cat" });
        Assert.Equal(OverlayHtmlError.NotHtml, (await Send(Command.SessionOverlayReload, id)).Error);
    }

    [Fact]
    public async Task APaneHoldsNoPage()
    {
        var id = await SelectedSession();
        await OpenPage(id);

        var response = await Send(Command.SessionOverlayReload, id, new ControlArgs { Pane = "left" });

        Assert.Equal(OverlayHtmlError.NoOverlay, response.Error);
    }

    [Fact]
    public async Task NavigateNeedsAWebView()
    {
        var id = await SelectedSession();

        Assert.Equal(OverlayHtmlError.NoOverlay,
                     (await Send(Command.SessionOverlayNavigate, id, new ControlArgs { To = "back" })).Error);
        await OpenPage(id);
        Assert.Equal(OverlayHtmlError.NotRealized,
                     (await Send(Command.SessionOverlayNavigate, id, new ControlArgs { To = "back" })).Error);
    }

    [Fact]
    public async Task NavigateAsksTheAppsWebViewByThePageId()
    {
        var id = await SelectedSession();
        await OpenPage(id);
        var asked = new List<(Guid Page, HtmlNavigation Navigation)>();
        string? answer = null;
        _host.Actions.HtmlOverlayNavigator = (page, navigation) =>
        {
            asked.Add((page, navigation));
            return answer;
        };

        var done = await Send(Command.SessionOverlayNavigate, id, new ControlArgs { To = "forward" });
        answer = OverlayHtmlError.NoHistory(HtmlNavigation.Back);
        var refused = await Send(Command.SessionOverlayNavigate, id, new ControlArgs { To = "back" });

        Assert.True(done.Ok, done.Error);
        Assert.Equal(id, done.Result!.Id);
        Assert.Equal(answer, refused.Error);
        var page = StoreSession(id).HtmlOverlay!.Id;
        Assert.Equal([(page, HtmlNavigation.Forward), (page, HtmlNavigation.Back)], asked);
    }

    [Fact]
    public async Task NavigateWithoutAPageNeverAsksTheApp()
    {
        var asked = 0;
        _host.Actions.HtmlOverlayNavigator = (_, _) =>
        {
            asked += 1;
            return null;
        };
        var id = await SelectedSession();

        var response = await Send(Command.SessionOverlayNavigate, id, new ControlArgs { To = "back" });

        Assert.Equal(OverlayHtmlError.NoOverlay, response.Error);
        Assert.Equal(0, asked);
    }

    private async Task<double?> TreeZoom(string id) =>
        Assert.Single((await Send(Command.Tree, null)).Result!.Tree!
            .Workspaces.SelectMany(w => w.Sessions).Single(s => s.Id == id).HtmlOverlays!).Zoom;

    // upstream #670: a pane under a page zooms the page, one zoom for every page, kept in the settings
    [Fact]
    public async Task FontOverAPageStepsThePageZoomAndAsksTheHostToSaveIt()
    {
        var requested = new List<double>();
        _host.Actions.HtmlZoomChangeRequested += requested.Add;
        var id = await SelectedSession();
        await OpenPage(id);
        Assert.Equal(1, await TreeZoom(id));

        var bigger = await Send(Command.FontInc, id);
        await Send(Command.FontInc, id, new ControlArgs { Pane = "left" });

        Assert.True(bigger.Ok, bigger.Error);
        Assert.Equal(id, bigger.Result!.Id);
        Assert.Equal(1.25, await TreeZoom(id));
        await Send(Command.FontDec, id);
        await Send(Command.FontReset, id);
        await Send(Command.FontReset, id);
        Assert.Equal([1.15, 1.25, 1.15, 1], requested);
        Assert.Equal(1, await TreeZoom(id));
    }

    [Fact]
    public async Task FontUnderAPageKeepsThePaneErrors()
    {
        var id = await SelectedSession();
        await OpenPage(id);

        Assert.Equal("session has no split pane", (await Send(Command.FontInc, id, new ControlArgs { Pane = "right" })).Error);
        Assert.Equal("session has no scratch terminal", (await Send(Command.FontInc, id, new ControlArgs { Pane = "scratch" })).Error);
        Assert.Equal(1, await TreeZoom(id));
    }

    [Fact]
    public async Task AHiddenPageLeavesFontToTheTerminal()
    {
        var requested = new List<double>();
        _host.Actions.HtmlZoomChangeRequested += requested.Add;
        var id = await SelectedSession();
        await OpenPage(id);
        await Send(Command.SessionOverlayHide, id);

        await Send(Command.FontInc, id);

        Assert.Empty(requested);
        Assert.Equal(1, await TreeZoom(id));
    }

    [Fact]
    public async Task TheSettingsSetThePageZoom()
    {
        var store = new SettingsStore(_stateDir);
        store.Save(new AppSettings { HtmlOverlayZoom = 1.5 });
        _host.RunLocked(() => _host.Actions.ApplySettings(store.ReadStrict(), _stateDir));
        var id = await SelectedSession();
        await OpenPage(id);

        Assert.Equal(1.5, await TreeZoom(id));
        await Send(Command.FontInc, id);
        Assert.Equal(1.75, await TreeZoom(id));
    }
}
