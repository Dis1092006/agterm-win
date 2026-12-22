using AgTerm.ControlServer;
using AgTerm.Core.Model;
using AgTerm.Core.Protocol;
using Xunit;

namespace AgTerm.ControlServer.Tests;

// session.overlay.open|close|result|copy|text|hide --pane (upstream 4b161c90, #343;
// ControlServer+SessionActions.swift and +SurfaceIO.swift at c63e5158). The headless host never
// creates surfaces, so a pane overlay is a slot only until a test attaches a FakeSurface.
public sealed class HeadlessPaneOverlayTests : IDisposable
{
    private readonly string _stateDir;
    private readonly HeadlessHost _host;
    private readonly ControlPipeClient _client;

    public HeadlessPaneOverlayTests()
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

    private async Task<string> SplitSession()
    {
        var tree = await Task.Factory.StartNew(() => _client.Send(new ControlRequest { Cmd = Command.Tree }),
            CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        var id = tree.Result!.Tree!.Workspaces.SelectMany(w => w.Sessions).Single(s => s.Active).Id;
        Assert.True((await Send(Command.SessionSplit, id, new ControlArgs { Mode = "on" })).Ok);
        return id;
    }

    private Session StoreSession(string id) => _host.Store.SessionWithId(Guid.Parse(id))!;

    private Task<ControlResponse> Open(string id, string pane, string command = "htop") =>
        Send(Command.SessionOverlayOpen, id, new ControlArgs { Command = command, Pane = pane });

    private async Task<string[]?> TreePaneOverlays(string id)
    {
        var tree = await Task.Factory.StartNew(() => _client.Send(new ControlRequest { Cmd = Command.Tree }),
            CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        return tree.Result!.Tree!.Workspaces.SelectMany(w => w.Sessions).Single(s => s.Id == id).PaneOverlays;
    }

    [Fact]
    public async Task OpenOnAPaneFillsOnlyThatPanesSlot()
    {
        var id = await SplitSession();

        var response = await Open(id, "right");

        Assert.Equal($$$"""{"ok":true,"result":{"id":"{{{id}}}"}}""", ControlJson.Serialize(response));
        Assert.Equal("htop", StoreSession(id).PaneOverlay(OverlayPane.Right)?.Command);
        Assert.False(StoreSession(id).OverlayActive);
        Assert.Equal(["right"], await TreePaneOverlays(id));
    }

    [Fact]
    public async Task ASecondOpenOnTheSamePaneIsRefused()
    {
        var id = await SplitSession();
        Assert.True((await Open(id, "left")).Ok);

        var response = await Open(id, "left", "top");

        Assert.Equal("""{"ok":false,"error":"pane overlay already open"}""", ControlJson.Serialize(response));
        Assert.Equal("htop", StoreSession(id).PaneOverlay(OverlayPane.Left)?.Command);
    }

    [Fact]
    public async Task APaneThatIsNotLaidOutIsRefused()
    {
        var id = await SplitSession();
        Assert.True((await Send(Command.SessionSplit, id, new ControlArgs { Mode = "off" })).Ok);

        var response = await Open(id, "right");

        Assert.Equal("pane not visible", response.Error);
        Assert.Null(StoreSession(id).PaneOverlay(OverlayPane.Right));
    }

    [Fact]
    public async Task ThePaneAndTheSessionSlotsAreIndependent()
    {
        var id = await SplitSession();
        Assert.True((await Open(id, "left")).Ok);
        Assert.True((await Send(Command.SessionOverlayOpen, id, new ControlArgs { Command = "cat" })).Ok);

        Assert.True((await Send(Command.SessionOverlayClose, id)).Ok);
        Assert.NotNull(StoreSession(id).PaneOverlay(OverlayPane.Left));

        Assert.True((await Send(Command.SessionOverlayClose, id, new ControlArgs { Pane = "left" })).Ok);
        Assert.Null(StoreSession(id).PaneOverlay(OverlayPane.Left));
        Assert.Equal("no overlay", (await Send(Command.SessionOverlayClose, id, new ControlArgs { Pane = "left" })).Error);
    }

    [Fact]
    public async Task ClosingAPaneLeavesTheSessionOverlay()
    {
        var id = await SplitSession();
        Assert.True((await Send(Command.SessionOverlayOpen, id, new ControlArgs { Command = "cat" })).Ok);

        Assert.Equal("no overlay", (await Send(Command.SessionOverlayClose, id, new ControlArgs { Pane = "right" })).Error);
        Assert.True(StoreSession(id).OverlayActive);
    }

    [Fact]
    public async Task ResultOnAPaneReportsRunningThenTheExitCode()
    {
        var id = await SplitSession();
        var pane = new ControlArgs { Pane = "right" };
        Assert.Equal(OverlayResultError.NoResult, (await Send(Command.SessionOverlayResult, id, pane)).Error);

        Assert.True((await Open(id, "right")).Ok);
        Assert.Equal(OverlayResultError.StillRunning, (await Send(Command.SessionOverlayResult, id, pane)).Error);
        _host.Store.RecordPaneOverlayExit(Guid.Parse(id), OverlayPane.Right, 3);
        Assert.Equal(OverlayResultError.StillRunning, (await Send(Command.SessionOverlayResult, id, pane)).Error);
        Assert.True((await Send(Command.SessionOverlayClose, id, pane)).Ok);

        var result = await Send(Command.SessionOverlayResult, id, pane);
        Assert.Equal($$$"""{"ok":true,"result":{"id":"{{{id}}}","exitCode":3}}""", ControlJson.Serialize(result));
        Assert.Equal(OverlayResultError.NoResult, (await Send(Command.SessionOverlayResult, id)).Error);
    }

    [Fact]
    public async Task CopyAndTextReadThePaneOverlaySurface()
    {
        var id = await SplitSession();
        Assert.True((await Open(id, "left")).Ok);
        var left = new ControlArgs { Pane = "left" };

        Assert.Equal("overlay not realized", (await Send(Command.SessionOverlayText, id, left)).Error);
        Assert.Equal("no overlay", (await Send(Command.SessionOverlayText, id, new ControlArgs { Pane = "right" })).Error);

        StoreSession(id).SetPaneOverlaySurface(new FakeSurface { ScreenText = "load 0.1", Selection = "0.1" }, OverlayPane.Left);

        Assert.Equal("load 0.1", (await Send(Command.SessionOverlayText, id, left)).Result?.Text);
        Assert.Equal("0.1", (await Send(Command.SessionOverlayCopy, id, left)).Result?.Text);
        Assert.Equal("no overlay", (await Send(Command.SessionOverlayText, id)).Error);
    }

    [Fact]
    public async Task APaneScopeHidesOnlyThatPanesOverlay()
    {
        var id = await SplitSession();
        Assert.True((await Open(id, "left")).Ok);
        Assert.True((await Send(Command.SessionOverlayOpen, id, new ControlArgs { Command = "cat" })).Ok);

        var hidden = await Send(Command.SessionOverlayHide, id, new ControlArgs { Pane = "left" });

        Assert.Equal("hidden", hidden.Result?.Text);
        Assert.True(StoreSession(id).PaneOverlay(OverlayPane.Left)!.Hidden);
        Assert.False(StoreSession(id).OverlayHidden);
    }

    [Fact]
    public async Task OpeningIntoAHiddenPaneSlotIsRefusedByName()
    {
        var id = await SplitSession();
        Assert.True((await Open(id, "left")).Ok);
        Assert.True((await Send(Command.SessionOverlayHide, id, new ControlArgs { Pane = "left" })).Ok);

        Assert.Equal("overlay hidden", (await Open(id, "left", "top")).Error);
        Assert.True((await Open(id, "right", "top")).Ok);
    }

    private Task<ControlResponse> OpenPage(string id, string pane, string url = "https://example.com") =>
        Send(Command.SessionOverlayOpen, id, new ControlArgs { Url = url, Pane = pane });

    [Fact]
    public async Task APageOpensOnAPaneAndNamesItsPage()
    {
        var id = await SplitSession();

        var response = await OpenPage(id, "left");

        Assert.True(response.Ok, response.Error);
        Assert.Equal(id, response.Result!.Id);
        var page = StoreSession(id).PaneOverlay(OverlayPane.Left)!.Html!;
        Assert.Equal(page.Id.ToString("D").ToUpperInvariant(), response.Result.PageId);
        Assert.False(StoreSession(id).OverlayActive);
        var tree = await Task.Factory.StartNew(() => _client.Send(new ControlRequest { Cmd = Command.Tree }),
            CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        var node = Assert.Single(tree.Result!.Tree!.Workspaces.SelectMany(w => w.Sessions).Single(s => s.Id == id).HtmlOverlays!);
        Assert.Equal("left", node.Pane);
        Assert.Equal("https://example.com", node.Url);
    }

    [Fact]
    public async Task APageOnAPaneIsRefusedInThePanesWords()
    {
        var id = await SplitSession();
        Assert.True((await Open(id, "left")).Ok);

        Assert.Equal(PaneOverlayError.AlreadyOpen, (await OpenPage(id, "left")).Error);
        Assert.True((await Send(Command.SessionSplit, id, new ControlArgs { Mode = "off" })).Ok);
        Assert.Equal(PaneOverlayError.PaneNotVisible, (await OpenPage(id, "right")).Error);
        Assert.Equal("htop", StoreSession(id).PaneOverlay(OverlayPane.Left)?.Command);
    }

    [Fact]
    public async Task AnAppThatCannotDrawAPanePageRefusesIt()
    {
        var id = await SplitSession();
        _host.Actions.PanePagesUndrawable = true;

        var response = await OpenPage(id, "left");

        Assert.Equal(PaneOverlayError.PageUnsupported, response.Error);
        Assert.Null(StoreSession(id).PaneOverlay(OverlayPane.Left));
        Assert.True((await Open(id, "left")).Ok);
    }

    [Fact]
    public async Task SubmitWithAPaneAnswersThatPanesPageOnly()
    {
        var id = await SplitSession();
        var pageId = (await OpenPage(id, "right")).Result!.PageId!;
        Assert.True((await Send(Command.SessionOverlayOpen, id, new ControlArgs { Command = "cat" })).Ok);

        var submit = await Send(Command.SessionOverlaySubmit, id, new ControlArgs { Pane = "right", Value = "yes" });

        Assert.True(submit.Ok, submit.Error);
        Assert.Null(StoreSession(id).PaneOverlay(OverlayPane.Right));
        Assert.True(StoreSession(id).OverlayActive);
        var result = await Send(Command.SessionOverlayResult, null, new ControlArgs { Page = pageId });
        Assert.Equal(new ControlHtmlPageOutcome(pageId, HtmlPageOutcomeState.Submitted, "yes"), result.Result!.PageOutcome);
        Assert.Equal(OverlayResultError.NoResult,
                     (await Send(Command.SessionOverlayResult, id, new ControlArgs { Pane = "right" })).Error);
    }

    [Fact]
    public async Task APanePageHasNoExitCode()
    {
        var id = await SplitSession();
        var pane = new ControlArgs { Pane = "left" };
        Assert.True((await Open(id, "left")).Ok);
        _host.Store.RecordPaneOverlayExit(Guid.Parse(id), OverlayPane.Left, 3);
        Assert.True((await Send(Command.SessionOverlayClose, id, pane)).Ok);

        Assert.True((await OpenPage(id, "left")).Ok);

        Assert.Equal(OverlayHtmlError.NoResult, (await Send(Command.SessionOverlayResult, id, pane)).Error);
        Assert.Equal(OverlayHtmlError.NoRead, (await Send(Command.SessionOverlayText, id, pane)).Error);
    }

    [Fact]
    public async Task ReloadAndNavigateReachThePanesPage()
    {
        var id = await SplitSession();
        Assert.True((await Open(id, "left")).Ok);
        Assert.True((await OpenPage(id, "right")).Ok);
        var asked = new List<Guid>();
        _host.Actions.HtmlOverlayNavigator = (page, _) =>
        {
            asked.Add(page);
            return null;
        };

        Assert.Equal(OverlayHtmlError.NotHtml,
                     (await Send(Command.SessionOverlayReload, id, new ControlArgs { Pane = "left" })).Error);
        Assert.True((await Send(Command.SessionOverlayReload, id, new ControlArgs { Pane = "right" })).Ok);
        Assert.True((await Send(Command.SessionOverlayNavigate, id, new ControlArgs { Pane = "right", To = "back" })).Ok);

        var page = StoreSession(id).PaneOverlay(OverlayPane.Right)!.Html!;
        Assert.Equal(1, page.ReloadRevision);
        Assert.Equal([page.Id], asked);
    }

    [Fact]
    public async Task AnImageOnAPaneIgnoresAHiddenSessionOverlay()
    {
        var id = await SplitSession();
        var image = Path.Combine(_stateDir, "dot.png");
        File.WriteAllBytes(image, Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNkYAAAAAYAAjCB0C8AAAAASUVORK5CYII="));
        Assert.True((await Send(Command.SessionOverlayOpen, id, new ControlArgs { Command = "cat" })).Ok);
        Assert.True((await Send(Command.SessionOverlayHide, id)).Ok);

        var response = await Send(Command.SessionOverlayOpen, id, new ControlArgs { Image = image, Pane = "left" });

        Assert.True(response.Ok, response.Error);
        Assert.IsType<HtmlSource.Image>(StoreSession(id).PaneOverlay(OverlayPane.Left)!.Html!.Source);
    }

    // the headless host never creates the split surface, so a hidden split shows the left pane
    [Fact]
    public async Task HidingTheSplitRetiresAnUnrealizedOverlayOnTheHiddenPane()
    {
        var id = await SplitSession();
        Assert.True((await Open(id, "right")).Ok);

        Assert.True((await Send(Command.SessionSplit, id, new ControlArgs { Mode = "off" })).Ok);

        Assert.Null(StoreSession(id).PaneOverlay(OverlayPane.Right));
        Assert.Null(await TreePaneOverlays(id));
    }

    [Fact]
    public async Task HidingTheSplitKeepsAnOverlayTerminalZoomIsShowing()
    {
        var id = await SplitSession();
        Assert.True((await Open(id, "right")).Ok);
        var zoom = Zoom($"surface:{id}:overlay-right", "show");
        Assert.True(zoom.Ok, zoom.Error);

        Assert.True((await Send(Command.SessionSplit, id, new ControlArgs { Mode = "off" })).Ok);

        Assert.Equal("htop", StoreSession(id).PaneOverlay(OverlayPane.Right)?.Command);
    }

    // the live deck drops on these two moments; the headless host stands in for it
    [Fact]
    public async Task EndingTheZoomRetiresTheUnrealizedOverlayItWasSparing()
    {
        var id = await SplitSession();
        Assert.True((await Open(id, "right")).Ok);
        Assert.True(Zoom($"surface:{id}:overlay-right", "show").Ok);
        Assert.True((await Send(Command.SessionSplit, id, new ControlArgs { Mode = "off" })).Ok);

        Assert.True(Zoom(null, "hide").Ok);

        Assert.Null(StoreSession(id).PaneOverlay(OverlayPane.Right));
    }

    [Fact]
    public async Task FocusingTheOtherPaneOfAHiddenSplitRetiresTheUnrealizedOverlayItHides()
    {
        var id = await SplitSession();
        StoreSession(id).SplitSurface = new FakeSurface();
        Assert.True((await Open(id, "right")).Ok);
        Assert.True((await Send(Command.SessionSplit, id, new ControlArgs { Mode = "off" })).Ok);
        Assert.Equal("htop", StoreSession(id).PaneOverlay(OverlayPane.Right)?.Command);

        Assert.True((await Send(Command.SessionFocus, id, new ControlArgs { Pane = "left" })).Ok);

        Assert.Null(StoreSession(id).PaneOverlay(OverlayPane.Right));
    }

    private ControlResponse Zoom(string? target, string mode) =>
        _client.Send(new ControlRequest { Cmd = Command.SurfaceZoom, Target = target, Args = new ControlArgs { Mode = mode } });
}
