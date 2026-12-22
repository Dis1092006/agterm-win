using AgTerm.ControlServer;
using AgTerm.Core.Model;
using AgTerm.Core.Protocol;
using AgTerm.Xterm;

namespace AgTerm.Xterm.Tests;

// surface.zoom and surface.cursor on the live application host: a surface id routes to the window
// that owns its session, as upstream ControlServer.resolveSurfaceOwner does.
public sealed class LiveSurfaceRoutingTests : IDisposable
{
    private readonly string _stateDir = Directory.CreateTempSubdirectory("agterm-surface-route-").FullName;
    private LiveApplicationHost? _application;

    public void Dispose()
    {
        _application?.Dispose();
        try
        {
            Directory.Delete(_stateDir, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private async Task<(LiveApplicationHost Application, LiveWindowHost First, LiveWindowHost Second)> TwoWindowsAsync()
    {
        var application = _application = new LiveApplicationHost(new LiveApplicationHostOptions
        {
            StateDir = _stateDir,
            PipeName = "agterm-surface-route-" + Guid.NewGuid().ToString("N"),
            HomeDirectory = _stateDir,
            WindowController = new ImmediateWindowController(),
        });
        var firstId = application.LaunchWindowIds.Single();
        var created = await application.CreateWindowAsync();
        Assert.True(created.Ok, created.Error);
        var first = application.GetOpenWindow(firstId);
        var second = application.GetOpenWindow(Guid.Parse(created.Result!.Id!));
        application.Start();
        return (application, first, second);
    }

    private static ControlResponse Send(LiveApplicationHost application, Command cmd, string target,
                                        ControlArgs? args = null) =>
        new ControlPipeClient(application.PipeName).Send(new ControlRequest { Cmd = cmd, Target = target, Args = args });

    private Session LiveSession(LiveWindowHost window)
    {
        Session session = null!;
        window.RunLocked(() =>
        {
            session = window.Store.AddSession(window.Store.Workspaces[0].Id, _stateDir)!;
            session.Surface = new FakeSurface(Guid.NewGuid().ToString("N"));
        });
        return session;
    }

    private static string SurfaceId(Guid sessionId, string kind) =>
        $"surface:{sessionId.ToString("D").ToUpperInvariant()}:{kind}";

    [Fact]
    public async Task Zoom_of_a_surface_id_reaches_the_window_owning_its_session()
    {
        var (application, first, second) = await TwoWindowsAsync();
        foreach (var window in new[] { first, second })
        {
            var id = SurfaceId(LiveSession(window).Id, "left");

            var zoomed = Send(application, Command.SurfaceZoom, id, new ControlArgs { Mode = "show" });

            Assert.True(zoomed.Ok, zoomed.Error);
            Assert.Equal(id, zoomed.Result!.Id);
            Assert.True(Send(application, Command.SurfaceZoom, id, new ControlArgs { Mode = "hide" }).Ok);
        }
    }

    [Fact]
    public async Task A_pane_overlay_surface_id_reaches_its_window_and_answers_not_available()
    {
        var (application, _, second) = await TwoWindowsAsync();
        var id = SurfaceId(LiveSession(second).Id, "overlay-left");

        var zoomed = Send(application, Command.SurfaceZoom, id, new ControlArgs { Mode = "show" });

        Assert.Equal($"surface not available: {id}", zoomed.Error);
    }

    [Theory]
    [InlineData(Command.SurfaceZoom)]
    [InlineData(Command.SurfaceCursor)]
    public async Task A_surface_id_of_no_open_session_answers_no_such_surface(Command command)
    {
        var (application, _, _) = await TwoWindowsAsync();
        var id = SurfaceId(Guid.NewGuid(), "left");

        var response = Send(application, command, id, new ControlArgs { Mode = "show" });

        Assert.Equal($"no such surface: {id}", response.Error);
    }

    [Fact]
    public async Task Cursor_of_a_surface_id_reaches_the_window_owning_its_session()
    {
        var (application, first, second) = await TwoWindowsAsync();
        foreach (var window in new[] { first, second })
        {
            var id = SurfaceId(LiveSession(window).Id, "left");

            var response = Send(application, Command.SurfaceCursor, id);

            Assert.DoesNotContain("no such", response.Error ?? string.Empty);
        }
    }

    [Fact]
    public async Task A_malformed_surface_id_answers_invalid_surface()
    {
        var (application, _, _) = await TwoWindowsAsync();

        var response = Send(application, Command.SurfaceZoom, "surface:nope", new ControlArgs { Mode = "show" });

        Assert.Equal("invalid surface: surface:nope", response.Error);
    }

    private sealed class FakeSurface(string paneToken) : IHeadlessSurface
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
