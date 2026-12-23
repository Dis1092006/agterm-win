using AgTerm.ControlServer;
using AgTerm.Core.Model;
using AgTerm.Core.Protocol;
using AgTerm.Xterm;

namespace AgTerm.Xterm.Tests;

// session.overlay.open --persistent and browser.clear on the live application host (upstream 8bf81a57):
// one saved store for every window, emptied by the app's clearer only while no window holds a page on it.
public sealed class LivePersistentBrowserControlTests : IDisposable
{
    private readonly string _stateDir = Directory.CreateTempSubdirectory("agterm-browser-live-").FullName;
    private readonly List<Guid> _cleared = [];
    private LiveApplicationHost? _application;

    public void Dispose()
    {
        _application?.Dispose();
        try { Directory.Delete(_stateDir, recursive: true); }
        catch (IOException) { }
    }

    private LiveApplicationHost Application(bool withClearer = true, bool twoWindows = false)
    {
        _application = new LiveApplicationHost(new LiveApplicationHostOptions
        {
            StateDir = _stateDir,
            PipeName = "agterm-browser-live-" + Guid.NewGuid().ToString("N"),
            HomeDirectory = _stateDir,
            BrowserDataClearer = withClearer ? id => { lock (_cleared) _cleared.Add(id); return Task.CompletedTask; } : null,
            WindowController = twoWindows ? new ImmediateWindowController() : null,
        });
        _application.Start();
        return _application;
    }

    private static ControlResponse Send(LiveApplicationHost application, Command cmd, string? target = null,
                                        ControlArgs? args = null) =>
        new ControlPipeClient(application.PipeName).Send(new ControlRequest { Cmd = cmd, Target = target, Args = args });

    private static string FirstSession(LiveWindowHost window)
    {
        Guid id = default;
        window.RunLocked(() => id = window.Store.Workspaces[0].Sessions[0].Id);
        return id.ToString("D").ToUpperInvariant();
    }

    private static ControlResponse OpenPersistent(LiveApplicationHost application, string session, string? window = null) =>
        Send(application, Command.SessionOverlayOpen, session,
             new ControlArgs { Url = "https://example.com/", Persistent = true, Window = window });

    [Fact]
    public void Without_a_clearer_persistent_storage_is_not_available()
    {
        var application = Application(withClearer: false);
        var session = FirstSession(application.GetOpenWindow(application.LaunchWindowIds.Single()));

        Assert.Equal("session.overlay.open: persistent browser storage is not available",
                     OpenPersistent(application, session).Error);
        Assert.Equal("session.companion.page: persistent browser storage is not available",
                     Send(application, Command.SessionCompanionPage, session,
                          new ControlArgs { Url = "https://example.com/", Persistent = true }).Error);
        Assert.Equal("browser.clear: persistent browser storage is not available",
                     Send(application, Command.BrowserClear).Error);
        Assert.False(File.Exists(Path.Combine(_stateDir, BrowserProfile.FileName)));
    }

    [Fact]
    public void A_persistent_page_names_the_store_the_app_builds_it_on()
    {
        var application = Application();
        var session = FirstSession(application.GetOpenWindow(application.LaunchWindowIds.Single()));

        var response = OpenPersistent(application, session);

        Assert.True(response.Ok, response.Error);
        Assert.Equal(new BrowserProfile(_stateDir).ExistingIdentifier(), application.PersistentBrowser.Identifier);
    }

    [Fact]
    public void The_clear_refuses_a_target_or_window()
    {
        var application = Application();

        Assert.Equal("browser.clear takes no target or --window", Send(application, Command.BrowserClear, target: "x").Error);
        Assert.Equal("browser.clear takes no target or --window",
                     Send(application, Command.BrowserClear, args: new ControlArgs { Window = "x" }).Error);
    }

    [Fact]
    public void The_link_mode_refuses_a_target_or_window_and_reads_back_what_it_set()
    {
        var application = Application();

        Assert.Equal("browser.links takes no target or --window", Send(application, Command.BrowserLinks, target: "x").Error);
        Assert.Equal("browser.links takes no target or --window",
                     Send(application, Command.BrowserLinks, args: new ControlArgs { Window = "x" }).Error);
        Assert.Equal("overlay50", Send(application, Command.BrowserLinks, args: new ControlArgs { Mode = "overlay50" }).Result!.Text);
        Assert.Equal("overlay50", Send(application, Command.BrowserLinks).Result!.Text);
        Assert.Equal("overlay50", Send(application, Command.Tree).Result!.Tree!.LinkOpenMode);
    }

    [Fact]
    public void A_page_in_any_window_refuses_the_clear_until_it_closes()
    {
        var application = Application(twoWindows: true);
        var created = Send(application, Command.WindowNew);
        Assert.True(created.Ok, created.Error);
        var second = application.GetOpenWindow(Guid.Parse(created.Result!.Id!));
        var session = FirstSession(second);
        Assert.True(OpenPersistent(application, session, window: created.Result.Id).Ok);

        Assert.Equal("browser.clear: 1 persistent page still open", Send(application, Command.BrowserClear).Error);
        Assert.Empty(_cleared);

        Assert.True(Send(application, Command.SessionOverlayClose, session,
                         new ControlArgs { Window = created.Result.Id }).Ok);
        var cleared = Send(application, Command.BrowserClear);
        Assert.True(cleared.Ok, cleared.Error);
        Assert.Equal([new BrowserProfile(_stateDir).ExistingIdentifier()!.Value], _cleared);
    }

    [Fact]
    public void A_persistent_page_companion_refuses_the_clear_until_its_session_closes()
    {
        var application = Application();
        var session = FirstSession(application.GetOpenWindow(application.LaunchWindowIds.Single()));
        var opened = Send(application, Command.SessionCompanionPage, session,
            new ControlArgs { Url = "https://example.com/", Persistent = true });
        Assert.True(opened.Ok, opened.Error);

        Assert.Equal("browser.clear: 1 persistent page still open", Send(application, Command.BrowserClear).Error);

        Assert.True(Send(application, Command.SessionClose, opened.Result!.Id).Ok);
        var cleared = Send(application, Command.BrowserClear);
        Assert.True(cleared.Ok, cleared.Error);
    }

    [Fact]
    public void A_profile_never_created_is_not_cleared()
    {
        var application = Application();

        Assert.True(Send(application, Command.BrowserClear).Ok);

        Assert.Empty(_cleared);
        Assert.False(File.Exists(Path.Combine(_stateDir, BrowserProfile.FileName)));
    }

    private sealed class ImmediateWindowController : ILiveWindowController
    {
        public Task OpenWindowAsync(Guid windowId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task ActivateWindowAsync(Guid windowId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task CloseWindowAsync(Guid windowId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<LiveWindowPresentation?> CaptureWindowAsync(
            Guid windowId, CancellationToken cancellationToken) => Task.FromResult<LiveWindowPresentation?>(null);
        public Task<int> GetDisplayCountAsync(CancellationToken cancellationToken) => Task.FromResult(1);
        public Task<LiveWindowSize?> ResizeWindowAsync(
            Guid windowId, int width, int height, CancellationToken cancellationToken) => Task.FromResult<LiveWindowSize?>(null);
        public Task<LiveWindowMoveResult> MoveWindowAsync(
            Guid windowId, int x, int y, int? display, CancellationToken cancellationToken) =>
            Task.FromResult(new LiveWindowMoveResult(true, 1));
        public Task ToggleZoomAsync(Guid windowId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task ToggleFullscreenAsync(Guid windowId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<LiveWindowMinimizeResult> MinimizeWindowAsync(Guid windowId, ControlToggleMode mode, CancellationToken cancellationToken) =>
            Task.FromResult(new LiveWindowMinimizeResult(LiveWindowMinimizeStatus.Applied, mode == ControlToggleMode.On));
    }
}
