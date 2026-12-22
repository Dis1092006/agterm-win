using System.Collections.Concurrent;
using AgTerm.ControlServer;
using AgTerm.Core.Model;
using AgTerm.Core.Protocol;
using AgTerm.Terminal;

namespace AgTerm.Xterm.Tests;

// session.overlay.open --pane in the live host (upstream 4b161c90, #343): the host creates the
// overlay's terminal over its pane, with fake surfaces in place of ConPTY + WebView2.
public sealed class LivePaneOverlayHostTests : IDisposable
{
    private readonly string _stateDir = Directory.CreateTempSubdirectory("agterm-live-pane-overlay-").FullName;
    private readonly ConcurrentQueue<(SurfaceOpenRequest Request, FakeSurface Surface)> _opened = new();
    private readonly LiveControlHost _host;
    private readonly ControlPipeClient _client;
    private readonly string _sessionId;

    public LivePaneOverlayHostTests()
    {
        _host = new LiveControlHost(new LiveControlHostOptions
        {
            StateDir = _stateDir,
            ConfigDir = _stateDir,
            PipeName = "agterm-live-pane-overlay-" + Guid.NewGuid().ToString("N"),
            DefaultShell = "test-shell.exe",
            HomeDirectory = _stateDir,
            OpenSurface = (request, _) =>
            {
                var surface = new FakeSurface(request.Kind + "-" + Guid.NewGuid().ToString("N")[..6]);
                _opened.Enqueue((request, surface));
                return Task.FromResult<IHeadlessSurface>(surface);
            },
        });
        _host.Start();
        _client = new ControlPipeClient(_host.PipeName);
        var tree = _client.Send(new ControlRequest { Cmd = Command.Tree });
        _sessionId = tree.Result!.Tree!.Workspaces.SelectMany(w => w.Sessions).Single(s => s.Active).Id;
        Assert.True(Send(Command.SessionSplit, new ControlArgs { Mode = "on" }).Ok);
        WaitFor(() => Opened(LiveSurfaceKind.Split) is not null, "the split pane never opened");
    }

    public void Dispose()
    {
        _host.Dispose();
        try { Directory.Delete(_stateDir, recursive: true); } catch (IOException) { }
    }

    private ControlResponse Send(Command cmd, ControlArgs? args = null) =>
        _client.Send(new ControlRequest { Cmd = cmd, Target = _sessionId, Args = args });

    private (SurfaceOpenRequest Request, FakeSurface Surface)? Opened(LiveSurfaceKind kind) =>
        _opened.Where(item => item.Request.Kind == kind).Select(item => ((SurfaceOpenRequest, FakeSurface)?)item).LastOrDefault();

    private static void WaitFor(Func<bool> condition, string failure)
    {
        var deadline = Environment.TickCount64 + 10000;
        while (!condition())
        {
            if (Environment.TickCount64 > deadline) Assert.Fail(failure);
            Thread.Sleep(20);
        }
    }

    private T ReadLocked<T>(Func<Session, T> read)
    {
        var result = default(T)!;
        _host.Host.RunLocked(() => result = read(_host.Host.Store.SessionWithId(Guid.Parse(_sessionId))!));
        return result;
    }

    private FakeSurface OpenOn(string pane, LiveSurfaceKind kind, ControlArgs? extra = null)
    {
        var args = (extra ?? new ControlArgs()) with { Command = extra?.Command ?? "htop", Pane = pane };
        var response = Send(Command.SessionOverlayOpen, args);
        Assert.True(response.Ok, response.Error);
        WaitFor(() => Opened(kind) is not null, $"no {kind} surface opened");
        return Opened(kind)!.Value.Surface;
    }

    [Fact]
    public async Task A_page_on_a_pane_is_published_with_the_token_of_the_pane_it_covers()
    {
        var published = WaitForSnapshot(snapshot => snapshot.PanePages is { Count: 1 });

        var response = Send(Command.SessionOverlayOpen,
            new ControlArgs { Url = "https://example.com", Pane = "right", Color = "#102030" });

        Assert.True(response.Ok, response.Error);
        var page = Assert.Single((await published).PanePages!);
        Assert.Equal(OverlayPane.Right, page.Pane);
        Assert.Equal(Opened(LiveSurfaceKind.Split)!.Value.Surface.PaneToken, page.PaneId);
        Assert.Equal(new Uri("https://example.com"), Assert.IsType<HtmlSource.Url>(page.Page.Source).Address);
        Assert.Equal("#102030", page.BackgroundColor);
        Assert.Null(Opened(LiveSurfaceKind.OverlayRight));
    }

    [Fact]
    public async Task A_hidden_page_on_a_pane_is_not_published()
    {
        Assert.True(Send(Command.SessionOverlayOpen, new ControlArgs { Url = "https://example.com", Pane = "left" }).Ok);
        var hidden = WaitForSnapshot(snapshot => snapshot.PanePages is { Count: 0 });

        Assert.True(Send(Command.SessionOverlayHide, new ControlArgs { Pane = "left" }).Ok);

        Assert.Empty((await hidden).PanePages!);
    }

    [Fact]
    public void A_page_in_a_pane_slot_starts_no_terminal()
    {
        _host.Host.RunLocked(() => Assert.Null(_host.Host.Store.OpenHtmlOverlay(Guid.Parse(_sessionId),
            new HtmlOverlay(new HtmlSource.Url(new Uri("https://example.com"))), null, default, null, OverlayPane.Left)));

        OpenOn("right", LiveSurfaceKind.OverlayRight);

        Assert.Null(Opened(LiveSurfaceKind.OverlayLeft));
        Assert.Null(ReadLocked(s => s.PaneOverlaySurface(OverlayPane.Left)));
    }

    [Fact]
    public void Open_on_a_pane_runs_its_command_through_cmd_in_the_overlay_cwd()
    {
        var cwd = Directory.CreateDirectory(Path.Combine(_stateDir, "overlay cwd")).FullName;

        var surface = OpenOn("right", LiveSurfaceKind.OverlayRight, new ControlArgs { Command = "echo hi & pause", Cwd = cwd });

        var request = Opened(LiveSurfaceKind.OverlayRight)!.Value.Request;
        var comspec = Environment.GetEnvironmentVariable("COMSPEC") ?? "cmd.exe";
        Assert.Equal(Guid.Parse(_sessionId), request.SessionId);
        Assert.Equal(WindowsCommandLine.CmdShellArgv(comspec, "echo hi & pause"), request.Options.Argv);
        Assert.Equal(WindowsCommandLine.ForCmdShell(comspec, "echo hi & pause"), request.Options.CommandLine);
        Assert.Equal(cwd, request.Options.Cwd);
        WaitFor(() => ReadLocked(s => ReferenceEquals(s.PaneOverlaySurface(OverlayPane.Right), surface)),
            "the realized terminal never took the right pane overlay slot");
        Assert.Null(ReadLocked(s => s.PaneOverlaySurface(OverlayPane.Left)));
    }

    [Fact]
    public void A_pane_overlay_terminal_gets_no_pane_environment()
    {
        OpenOn("left", LiveSurfaceKind.OverlayLeft);

        var environment = Opened(LiveSurfaceKind.OverlayLeft)!.Value.Request.Options.ChildEnvironment!("token");

        Assert.Equal(_sessionId, environment["AGTERM_SESSION_ID"]);
        Assert.False(environment.ContainsKey("AGTERM_PANE"));
        Assert.False(environment.ContainsKey("AGTERM_PANE_ID"));
    }

    [Fact]
    public void Close_tears_the_pane_overlay_terminal_down()
    {
        var surface = OpenOn("left", LiveSurfaceKind.OverlayLeft);
        WaitFor(() => ReadLocked(s => ReferenceEquals(s.PaneOverlaySurface(OverlayPane.Left), surface)), "never realized");

        Assert.True(Send(Command.SessionOverlayClose, new ControlArgs { Pane = "left" }).Ok);

        Assert.Equal(1, surface.TeardownCount);
        Assert.Null(ReadLocked(s => s.PaneOverlaySurface(OverlayPane.Left)));
    }

    [Fact]
    public async Task The_published_layout_shows_the_pane_overlay_in_place_of_its_pane_until_hidden()
    {
        var surface = OpenOn("right", LiveSurfaceKind.OverlayRight);
        var shown = WaitForLayout(layout => layout is TerminalLayout.Split { RightPaneId: var right } && right == surface.PaneToken);
        _host.Host.RunLocked(((LiveStoreCoordinator)_host.StoreCoordinator).PublishSelectionSnapshotLocked);
        await shown;

        var splitToken = Opened(LiveSurfaceKind.Split)!.Value.Surface.PaneToken;
        var restored = WaitForLayout(layout => layout is TerminalLayout.Split { RightPaneId: var right } && right == splitToken);
        Assert.True(Send(Command.SessionOverlayHide, new ControlArgs { Pane = "right" }).Ok);
        await restored;
        Assert.Equal(0, surface.TeardownCount);
    }

    [Fact]
    public async Task Focus_on_a_pane_overlay_focuses_its_pane()
    {
        var surface = OpenOn("right", LiveSurfaceKind.OverlayRight);
        WaitFor(() => ReadLocked(s => ReferenceEquals(s.PaneOverlaySurface(OverlayPane.Right), surface)), "never realized");
        _host.Host.RunLocked(() => _host.Host.Store.SessionWithId(Guid.Parse(_sessionId))!.SplitFocused = false);

        Assert.True(await _host.ApplyPaneFocusAsync(surface.PaneToken!));

        Assert.True(ReadLocked(s => s.SplitFocused));
    }

    [Fact]
    public void A_pane_overlay_starts_its_terminal_only_once()
    {
        var surface = OpenOn("left", LiveSurfaceKind.OverlayLeft);
        WaitFor(() => ReadLocked(s => ReferenceEquals(s.PaneOverlaySurface(OverlayPane.Left), surface)), "never realized");

        Assert.True(Send(Command.SessionOverlayHide, new ControlArgs { Pane = "left" }).Ok);
        Assert.True(Send(Command.SessionOverlayHide, new ControlArgs { Pane = "left" }).Ok);

        Assert.Single(_opened, item => item.Request.Kind == LiveSurfaceKind.OverlayLeft);
        Assert.Same(surface, ReadLocked(s => s.PaneOverlaySurface(OverlayPane.Left)));
    }

    private Task<LiveSelectionSnapshot> WaitForSnapshot(Func<LiveSelectionSnapshot, bool> predicate)
    {
        var published = new TaskCompletionSource<LiveSelectionSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        _host.StoreCoordinator.SelectionSnapshotChanged += snapshot =>
        {
            if (predicate(snapshot)) published.TrySetResult(snapshot);
        };
        return published.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    private Task<TerminalLayout> WaitForLayout(Func<TerminalLayout, bool> predicate)
    {
        var published = new TaskCompletionSource<TerminalLayout>(TaskCreationOptions.RunContinuationsAsynchronously);
        _host.StoreCoordinator.SelectionSnapshotChanged += snapshot =>
        {
            var layout = snapshot.ToTerminalLayout(1);
            if (predicate(layout)) published.TrySetResult(layout);
        };
        return published.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    private sealed class FakeSurface(string paneToken) : IHeadlessSurface
    {
        private int _teardownCount;
        public int TeardownCount => Volatile.Read(ref _teardownCount);
        public string? PaneToken => paneToken;
        public bool Inject(string text) => true;
        public string? ReadScreenText(bool all, int? lines) => string.Empty;
        public string? SelectedText => null;
        public void SelectAll() { }
        public bool Paste() => true;
        public bool PerformBindingAction(string action) => true;
        public void PromoteToPrimaryPane() { }
        public void Teardown() => Interlocked.Increment(ref _teardownCount);
    }
}
