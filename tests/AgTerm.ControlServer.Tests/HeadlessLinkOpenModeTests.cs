using AgTerm.ControlServer;
using AgTerm.Core.Model;
using AgTerm.Core.Protocol;
using Xunit;

namespace AgTerm.ControlServer.Tests;

// browser.links and a clicked web link in the headless host (upstream e597b63e #708, f60c20db #812,
// ControlServer+SessionActions.openLinkOverlay). The host keeps the mode and opens the page; the app
// saves the mode and routes the click.
public sealed class HeadlessLinkOpenModeTests : IDisposable
{
    private readonly string _stateDir;
    private readonly HeadlessHost _host;
    private readonly ControlPipeClient _client;

    public HeadlessLinkOpenModeTests()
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

    private static readonly Uri Docs = new("https://example.com/docs");

    private Task<ControlResponse> Send(Command cmd, string? target, ControlArgs? args = null) =>
        Task.Factory.StartNew(() => _client.Send(new ControlRequest { Cmd = cmd, Target = target, Args = args }),
            CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private Task<ControlResponse> Links(string? mode = null) =>
        Send(Command.BrowserLinks, null, mode is null ? null : new ControlArgs { Mode = mode });

    private async Task<ControlTree> Tree() => (await Send(Command.Tree, null)).Result!.Tree!;

    private async Task<string> SelectedSession() =>
        (await Tree()).Workspaces.SelectMany(w => w.Sessions).Single(s => s.Active).Id;

    private Session StoreSession(string id) => _host.Store.SessionWithId(Guid.Parse(id))!;

    private bool Locked(Func<bool> action)
    {
        var result = false;
        _host.RunLocked(() => result = action());
        return result;
    }

    private bool OpenWebLink(string id) => Locked(() => _host.Actions.OpenWebLink(Guid.Parse(id), Docs));

    [Fact]
    public async Task TheModeReadsSetsAndShowsInTheTree()
    {
        var requested = new List<LinkOpenMode>();
        _host.Actions.LinkOpenModeChangeRequested += requested.Add;

        Assert.Equal("browser", (await Links()).Result!.Text);
        Assert.Equal("browser", (await Tree()).LinkOpenMode);

        Assert.Equal("overlay75", (await Links("overlay75")).Result!.Text);
        Assert.Equal("overlay75", (await Links("overlay75")).Result!.Text);
        Assert.Equal("overlay75", (await Links()).Result!.Text);
        Assert.Equal("overlay75", (await Tree()).LinkOpenMode);
        Assert.Equal([LinkOpenMode.Overlay75], requested);

        Assert.Equal("invalid link mode: tab", (await Links("tab")).Error);
        Assert.Equal("overlay75", (await Links()).Result!.Text);
    }

    [Fact]
    public async Task TheSettingsSetTheModeWithoutAskingToSaveIt()
    {
        var requested = new List<LinkOpenMode>();
        _host.Actions.LinkOpenModeChangeRequested += requested.Add;
        var store = new SettingsStore(_stateDir);
        store.Save(new AppSettings { LinkOpenMode = "overlay50" });

        _host.RunLocked(() => _host.Actions.ApplySettings(store.ReadStrict(), _stateDir));

        Assert.Equal("overlay50", (await Links()).Result!.Text);
        Assert.Equal("overlay50", (await Tree()).LinkOpenMode);
        Assert.Empty(requested);
    }

    [Theory]
    [InlineData("overlay", null)]
    [InlineData("overlay95", 95)]
    [InlineData("overlay75", 75)]
    [InlineData("overlay50", 50)]
    public async Task AClickedWebLinkOpensABrowsingPageAtTheModeSizeWithoutSelectingItsSession(string mode, int? size)
    {
        var id = await SelectedSession();
        var other = (await Send(Command.SessionNew, null)).Result!.Id!;
        await Links(mode);

        Assert.True(OpenWebLink(id));

        var session = StoreSession(id);
        var page = session.HtmlOverlay!;
        Assert.Equal(new HtmlSource.Url(Docs), page.Source);
        Assert.True(page.Browse);
        Assert.True(page.Persistent);
        Assert.True(page.Navigation);
        Assert.True(page.Javascript);
        Assert.Equal(size, session.OverlaySizePercent);
        Assert.Equal(other, await SelectedSession());
    }

    [Fact]
    public async Task AClickedWebLinkIsRefusedOverAHudAZoomedTerminalAnOccupiedSlotOrAnUnknownSession()
    {
        var id = await SelectedSession();
        await Links("overlay");

        Assert.False(Locked(() => _host.Actions.OpenWebLink(Guid.NewGuid(), Docs)));

        Assert.True((await Send(Command.SessionHudOpen, id, new ControlArgs { Message = "building" })).Ok);
        Assert.False(OpenWebLink(id));
        Assert.True(StoreSession(id).HudActive);
        await Send(Command.SessionHudClose, id);

        Assert.True((await Send(Command.SurfaceZoom, null, new ControlArgs { Mode = "show" })).Ok);
        Assert.False(OpenWebLink(id));
        Assert.NotNull((await Tree()).ZoomedSurface);
        await Send(Command.SurfaceZoom, null, new ControlArgs { Mode = "hide" });

        await Send(Command.SessionOverlayOpen, id, new ControlArgs { Command = "cat" });
        Assert.False(OpenWebLink(id));
        await Send(Command.SessionOverlayHide, id);
        Assert.False(OpenWebLink(id));
        Assert.Null(StoreSession(id).HtmlOverlay);
    }

    [Fact]
    public async Task AClickedWebLinkIsRefusedWithoutASavedBrowserStore()
    {
        var id = await SelectedSession();
        await Links("overlay");
        _host.Actions.PersistentBrowser = new PersistentBrowserStore(null, _ => Task.CompletedTask);

        Assert.False(OpenWebLink(id));
        Assert.Null(StoreSession(id).HtmlOverlay);
    }

    [Theory]
    [InlineData("browser", 95)]
    [InlineData("overlay", null)]
    [InlineData("overlay50", 50)]
    public async Task AClickedMarkdownFileOpensAtTheModeSize(string mode, int? size)
    {
        var id = await SelectedSession();
        var doc = Path.Combine(_stateDir, "doc.md");
        File.WriteAllText(doc, "# Doc\n");
        await Links(mode);

        Assert.True(Locked(() => _host.Actions.OpenMarkdownLink(Guid.Parse(id), doc)));

        Assert.Equal(size, StoreSession(id).OverlaySizePercent);
    }
}
