using AgTerm.ControlServer;
using AgTerm.Core.Model;
using AgTerm.Core.Protocol;
using AgTerm.Terminal;
using System.Runtime.ExceptionServices;
using System.Threading;

namespace AgTerm.Xterm;

internal interface ILiveShutdownSurface
{
    void StopOutput();
    Task ShutdownAsync(CancellationToken cancellationToken = default);
}

/// <summary>A surface whose output can be saved at shutdown and shown again after a relaunch.</summary>
internal interface IScrollbackSurface
{
    /// <summary>The normal-screen buffer as VT text; null when the renderer is gone.</summary>
    Task<string?> CaptureScrollbackAsync();
}

/// <summary>Construction options for <see cref="LiveControlHost"/> — the HeadlessHostOptions
/// subset the app configures, plus the live-surface machinery.</summary>
public sealed record LiveControlHostOptions
{
    public string? StateDir { get; init; }

    public HeadlessQuickTerminal? QuickTerminal { get; init; }

    public string? ConfigDir { get; init; }

    public string? PipeName { get; init; }

    /// <summary>The control socket path behind PipeName, advertised to shells as AGTERM_SOCKET only
    /// when it derives to the pipe. With no PipeName the host uses the path it derives the pipe from.</summary>
    public string? SocketPath { get; init; }

    public string WindowName { get; init; } = "main";

    public IReadOnlyList<string> AvailableThemes { get; init; } = Array.Empty<string>();

    public HeadlessThemeSnapshot? InitialTheme { get; init; }

    public string? HomeDirectory { get; init; }

    /// <summary>The configured default shell; null = the ShellResolver policy (pwsh → powershell → cmd).</summary>
    public string? DefaultShell { get; init; }

    /// <summary>
    /// Directory holding the per-shell cwd-reporting integration scripts (ShellIntegration).
    /// Null or missing = shells spawn bare: the terminal works but never learns the cwd, so a
    /// restored session reopens at its InitialCwd. See PLATFORM-NOTES.
    /// </summary>
    public string? ShellIntegrationDirectory { get; init; }

    /// <summary>System clipboard reader handed to every surface (session.paste).</summary>
    public Func<string?>? ReadClipboard { get; init; }

    /// <summary>Default base font size for newly realized surfaces.</summary>
    public double BaseFontSize { get; init; } = 14;

    public AppSettings NotificationSettings { get; init; } = new();

    /// <summary>When true, restored foreground/override commands are sent as startup input.</summary>
    public bool RestoreRunningCommand { get; init; }

    /// <summary>The programs a restore does not run again.</summary>
    public RestoreDenylist RestoreDenylist { get; init; } = RestoreDenylist.Empty;

    /// <summary>config.reload count callback forwarded to the headless control actions.</summary>
    public Func<int>? ConfigReload { get; init; }

    public Action<string>? Log { get; init; }

    public Action<LiveFailureNotice>? FailureReported { get; init; }

    /// <summary>Reports whether the current callback is running on the owning UI thread.</summary>
    public Func<bool> IsUiThread { get; init; } = static () => false;

    public Func<bool> HasTerminalKeyboardFocus { get; init; } = static () => false;

    internal TerminalNotificationLimiter TerminalNotificationLimiter { get; init; } = new();

    /// <summary>The UI half of realization: create a renderer (a WebView2 pane) and open the
    /// surface over it, ON the WebView2 UI thread. The host calls it from the dispatch thread and
    /// blocks (bounded) — the implementation must marshal internally and must NOT touch the host
    /// gate (RunLocked) on the UI thread.</summary>
    public required Func<SurfaceOpenRequest, CancellationToken, Task<IHeadlessSurface>> OpenSurface { get; init; }

    /// <summary>How long a realization may take before the show reports "session not realized".</summary>
    public TimeSpan RealizeBudget { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>How long session.restart waits for the old shell and its programs to end. It is a part of
    /// <see cref="RealizeBudget"/>.</summary>
    internal TimeSpan RestartEndLimit { get; init; } = TimeSpan.FromSeconds(8);

    /// <summary>Optional cancellation signal for constructor-time bootstrap only.</summary>
    public CancellationToken BootstrapCancellationToken { get; init; } = CancellationToken.None;

    internal Func<Action, Task> NotificationScheduler { get; init; } =
        static notification => Task.Run(notification);

    internal Func<Action, Task> UserKeystrokeScheduler { get; init; } =
        static keystroke => Task.Run(keystroke);

    internal Func<TimeSpan>? NotificationClock { get; init; }
}

/// <summary>
/// The app's control host: the headless host's control plane (one window, one AppStore, named-pipe
/// server, event ring, snapshot bootstrap/persistence) with sessions realizing REAL surfaces —
/// ConPTY children rendered by xterm.js — through the store's SurfaceRealizer seam. Also owns the
/// live-surface lifecycle: OSC title/cwd reports flow into the session fields (serialized via
/// RunLocked off the UI thread), and a primary shell's exit closes its pane the upstream way
/// (ClosePrimaryPane; a --wait command session is left open, showing its final screen).
/// </summary>
public sealed class LiveControlHost : IDisposable, IAsyncDisposable
{
    private readonly LiveControlHostOptions _options;
    // All panes are serialized in parallel; this keeps a stuck page from holding up the exit
    // (Dispose waits five seconds for the whole shutdown).
    private static readonly TimeSpan ScrollbackCaptureBudget = TimeSpan.FromSeconds(3);
    private readonly LiveDispatchScopeFactory _scopeFactory;
    private readonly LiveStoreCoordinator _storeCoordinator;
    private readonly LiveSurfaceCoordinator? _coordinator;
    private double _currentBaseFontSize;
    private readonly Lock _shutdownLock = new();
    private readonly Lock _focusRequestLock = new();
    private readonly HashSet<Task> _focusRequestTasks = new();
    private ILiveControlRuntime? _host;
    private Task? _shutdownTask;
    private int _shutdownStarted;
    private int _zoomActive;
    private bool _dashboardTransientActive;
    private readonly Queue<bool> _pendingZoomStates = new();
    private Task? _zoomNotificationTask;
    private readonly Queue<HeadlessThemeSnapshot> _pendingThemeStates = new();
    private Task? _themeNotificationTask;
    private AppSettings _notificationSettings;
    private readonly Func<TimeSpan> _notificationClock;
    private readonly SoundThrottle _soundThrottle = new(TimeSpan.FromMilliseconds(200));
    private readonly SoundCatalog _soundCatalog;
    private readonly Queue<LiveNotificationDelivery> _pendingNotificationDeliveries = new();
    private Task? _notificationDeliveryTask;
    private int _pendingTerminalNotifications;
    private TimeSpan? _lastTerminalNotificationDiagnostic;
    private int _uiAutoFollowSuppressionRequested;
    private bool _uiAutoFollowSuppressionApplied;

    private abstract record LiveNotificationDelivery
    {
        public sealed record Attention : LiveNotificationDelivery;
        public sealed record Banner(LiveBannerNotification Notification) : LiveNotificationDelivery;
        public sealed record Status(string SoundName) : LiveNotificationDelivery;
        public sealed record Terminal(IHeadlessSurface Source, TerminalOscNotification Notification) : LiveNotificationDelivery;
        public sealed record Focused(IHeadlessSurface Source) : LiveNotificationDelivery;
        public sealed record Clear(Guid SessionId) : LiveNotificationDelivery;
    }

    public LiveControlHost(LiveControlHostOptions options)
        : this(options, windowHost: null, applicationPipeName: null, useWindowHost: false)
    {
    }

    internal LiveControlHost(
        LiveControlHostOptions options,
        LiveWindowHost windowHost,
        string applicationPipeName)
        : this(options, windowHost, applicationPipeName, useWindowHost: true)
    {
    }

    private LiveControlHost(
        LiveControlHostOptions options,
        LiveWindowHost? windowHost,
        string? applicationPipeName,
        bool useWindowHost)
    {
        _ = useWindowHost;
        _options = options;
        _soundCatalog = new SoundCatalog(options.StateDir ?? PersistenceStore.DefaultDirectory, log: options.Log);
        _currentBaseFontSize = options.BaseFontSize;
        _notificationSettings = options.NotificationSettings;
        var notificationStopwatch = System.Diagnostics.Stopwatch.StartNew();
        _notificationClock = options.NotificationClock ?? (() => notificationStopwatch.Elapsed);
        _scopeFactory = new LiveDispatchScopeFactory();
        if (windowHost is null)
        {
            Host = new HeadlessControlRuntime(new HeadlessHost(new HeadlessHostOptions
            {
                StateDir = options.StateDir,
                ConfigDir = options.ConfigDir,
                PipeName = options.PipeName,
                WindowName = options.WindowName,
                AvailableThemes = options.AvailableThemes,
                ConfigReload = options.ConfigReload,
                HomeDirectory = options.HomeDirectory,
                RestoreRunningCommand = options.RestoreRunningCommand,
                DashboardBaseFontSize = options.BaseFontSize,
                Log = options.Log,
                SurfaceRealizer = ReserveSurface,
                DispatchScopeFactory = _scopeFactory,
                EagerSurfaceRealization = true,
                DeferBootstrap = true,
                PaneFocusRequested = QueuePaneFocusRequested,
                SessionPanesSwapped = QueueSessionPanesSwapped,
                SearchUpdated = QueueSearchUpdated,
                QuickChanged = QueueQuickChanged,
                ZoomActiveChanged = QueueZoomActiveChanged,
                ZoomChanged = QueueZoomChanged,
                DashboardChanged = QueueDashboardChanged,
                ThemeChanged = QueueThemeChanged,
                NotificationRequested = QueueNotificationRequested,
                StatusNotificationRequested = QueueStatusNotificationRequested,
                ZoomTargetAvailable = IsZoomTargetRealized,
            }));
        }
        else
        {
            var runtime = new WindowControlRuntime(
                windowHost,
                applicationPipeName ?? throw new ArgumentNullException(nameof(applicationPipeName)));
            Host = runtime;
            var configDirectory = options.ConfigDir
                ?? options.StateDir
                ?? PersistenceStore.DefaultDirectory;
            var actions = new HeadlessControlActions(
                runtime.Store,
                runtime.Ring,
                runtime.WindowId,
                runtime.WindowName,
                configDirectory,
                options.AvailableThemes,
                options.ConfigReload,
                options.RestoreRunningCommand,
                dashboardBaseFontSize: options.BaseFontSize,
                homeDirectory: options.HomeDirectory,
                paneFocusRequested: QueuePaneFocusRequested,
                sessionPanesSwapped: QueueSessionPanesSwapped,
                searchUpdated: QueueSearchUpdated,
                quickChanged: QueueQuickChanged,
                zoomActiveChanged: QueueZoomActiveChanged,
                zoomChanged: QueueZoomChanged,
                dashboardChanged: QueueDashboardChanged,
                themeChanged: QueueThemeChanged,
                notificationRequested: QueueNotificationRequested,
                statusNotificationRequested: QueueStatusNotificationRequested,
                zoomTargetAvailable: IsZoomTargetRealized,
                pick: windowHost.Pick,
                picks: windowHost.Picks,
                sounds: _soundCatalog,
                quick: options.QuickTerminal);
            windowHost.AttachLive(actions, ReserveSurface, _scopeFactory);
        }
        // Without a pipe name the HeadlessHost derives the pipe from this same path.
        AdvertisedSocketPath = ControlPipeName.AdvertisedSocketPath(
            Host.PipeName,
            options.PipeName is null
                ? ControlResolve.SocketPath(options.StateDir, PersistenceStore.RealUserDirectory)
                : options.SocketPath);
        if (options.InitialTheme is { } initialTheme)
        {
            if (initialTheme.Sync != (initialTheme.Dark is not null))
                throw new ArgumentException("Initial theme sync state must match the dark slot.", nameof(options));
            Host.Actions.Theme.Light = initialTheme.Light;
            Host.Actions.Theme.Dark = initialTheme.Dark;
        }
        Host.Actions.ThemeUpdateRequested += update => ThemeUpdateRequested?.Invoke(update);
        Host.Actions.FlaggedLayoutChangeRequested += layout => FlaggedLayoutChangeRequested?.Invoke(layout);
        Host.Actions.HtmlZoomChangeRequested += zoom => HtmlZoomChangeRequested?.Invoke(zoom);
        Host.Actions.LinkOpenModeChangeRequested += mode => LinkOpenModeChangeRequested?.Invoke(mode);
        Host.Actions.StatusReset = _notificationSettings.EffectiveStatusReset;
        Host.Actions.HtmlOverlayNavigator = NavigateHtmlOverlay;
        Host.Actions.ShellReplayLine = argv => ShellReplayLine.For(ShellResolver.Resolve(_options.DefaultShell), argv);
        Host.Actions.RestoreDenylist = options.RestoreDenylist;
        Host.Actions.CloseGraceUndoEnabled = _notificationSettings.CloseGraceUndoEnabled ?? true;
        _storeCoordinator = new LiveStoreCoordinator(Host, options.IsUiThread, ReconcileSurfacesLocked);
        HtmlPages = new LiveHtmlPageStore(_storeCoordinator, options.Log);
        _coordinator = new LiveSurfaceCoordinator(
            Host,
            _scopeFactory,
            options.OpenSurface,
            options.RealizeBudget,
            (request, realizedSurface) =>
            {
                if (request.SessionId is { } fontSessionId
                    && request.Kind is LiveSurfaceKind.Main or LiveSurfaceKind.Split
                    && realizedSurface is IFontSizeReportingSurface reporting)
                {
                    BindFontSize(fontSessionId, reporting);
                }
                if (realizedSurface is not XtermPaneSurface paneSurface)
                {
                    return;
                }
                paneSurface.Pane.Terminal.TerminalNotificationReceived += report =>
                    ReportTerminalNotification(paneSurface, report);
                paneSurface.Pane.Terminal.TerminalFocused += () => ReportTerminalFocused(paneSurface);

                if (request.Kind is LiveSurfaceKind.Main or LiveSurfaceKind.Split && request.SessionId is { } paneSessionId)
                {
                    BindPane(paneSessionId, paneSurface);
                }
                else if (request.Kind == LiveSurfaceKind.Scratch && request.SessionId is { } scratchSessionId)
                {
                    BindScratch(scratchSessionId, paneSurface);
                }
                else if (request.Kind == LiveSurfaceKind.Overlay && request.SessionId is { } overlaySessionId)
                {
                    BindOverlay(overlaySessionId, paneSurface);
                }
                else if (request.Kind is LiveSurfaceKind.OverlayLeft or LiveSurfaceKind.OverlayRight
                         && request.SessionId is { } paneOverlaySessionId)
                {
                    BindPaneOverlay(paneOverlaySessionId, paneSurface);
                }
                else if (request.Kind == LiveSurfaceKind.Quick)
                {
                    BindQuick(paneSurface);
                }

                SurfaceRealized?.Invoke(request, paneSurface);
                if (request.Kind == LiveSurfaceKind.Quick)
                {
                    Host.RunLocked(_storeCoordinator.PublishSelectionSnapshotLocked);
                }
            },
            options.Log,
            failureReported: options.FailureReported);
        _scopeFactory.SetBeforeComplete(() => Host.RunLocked(ReconcileSurfacesLocked));
        var bootstrapCancellationToken = options.BootstrapCancellationToken;
        var coordinator = _coordinator;
        using var bootstrapScope = _scopeFactory.Begin();
        using var bootstrapCancellationRegistration = bootstrapCancellationToken.CanBeCanceled
            ? bootstrapCancellationToken.Register(() => coordinator.Dispose())
            : default;
        if (!bootstrapCancellationToken.IsCancellationRequested)
        {
            Host.Bootstrap();
        }
        bootstrapScope.CompleteAsync(CancellationToken.None).GetAwaiter().GetResult();
        Host.RunLocked(() =>
        {
            Store.SetAutoFollowDispatcher(DispatchAutoFollow);
            Store.AutoFollowed += sessionId => AutoFollowed?.Invoke(sessionId);
            Store.HtmlOverlayReleased = id => HtmlOverlayReleased?.Invoke(id);
            // a copy: the store keeps changing its own page under the gate
            Store.HtmlOverlayReloaded = page => HtmlOverlayReloaded?.Invoke(page.Copy());
            ApplyAutoFollowSettings(options.NotificationSettings);
        });
    }

    public ILiveControlRuntime Host
    {
        get => _host ?? throw new InvalidOperationException(
            "LiveControlHost invariant violated: Host is not initialized.");
        private set => _host = value;
    }

    public string PipeName => Host.PipeName;

    /// <summary>The socket path shells get as AGTERM_SOCKET, or null when none derives to
    /// <see cref="PipeName"/> (the AGTERM_CONTROL_SOCKET override).</summary>
    public string? AdvertisedSocketPath { get; }

    public Guid WindowId => Host.WindowId;

    public AppStore Store => Host.Store;

    public ControlEventRing Ring => Host.Ring;

    public HeadlessControlActions Actions => Host.Actions;

    public bool ZoomActive => Volatile.Read(ref _zoomActive) != 0;

    public ILiveStoreCoordinator StoreCoordinator => _storeCoordinator;

    /// <summary>Where the app's page web views report into the store.</summary>
    public IHtmlPageStore HtmlPages { get; }

    /// <summary>Runs a control API navigate in the app's web view for a page id, on the UI thread;
    /// it answers null or the wire error. Without it every navigate is not realized.</summary>
    public Func<Guid, HtmlNavigation, Task<string?>>? HtmlOverlayNavigator { get; set; }

    /// <summary>How long a navigate waits for the app's web view before it answers not realized.</summary>
    internal TimeSpan HtmlNavigateBudget { get; set; } = TimeSpan.FromSeconds(10);

    // runs under the store gate on a control thread; the UI thread never takes the gate, so waiting
    // here for the web view cannot deadlock
    private string? NavigateHtmlOverlay(Guid id, HtmlNavigation navigation)
    {
        if (HtmlOverlayNavigator is not { } navigator) return OverlayHtmlError.NotRealized;
        try
        {
            return navigator(id, navigation).WaitAsync(HtmlNavigateBudget).GetAwaiter().GetResult();
        }
        catch (TimeoutException)
        {
            return OverlayHtmlError.NotRealized;
        }
        catch (Exception ex)
        {
            _options.Log?.Invoke($"Html overlay navigate failed: {ex}");
            return OverlayHtmlError.NotRealized;
        }
    }

    /// <summary>Gives this window's panes a new terminal page after the old one died. A pane whose
    /// process lives moves to it: <paramref name="attach"/> gets the surface and its workspace theme.
    /// A pane without a process starts a new one, as on an app launch. Pages of the html overlays died
    /// with the old page, so those overlays close.</summary>
    public async Task ReloadSurfacesAsync(
        Func<IReattachableSurface, string?, Task>? attach = null,
        CancellationToken cancellationToken = default)
    {
        var kept = new List<(IReattachableSurface Surface, string? Theme)>();
        await _storeCoordinator.MutateAsync(store =>
        {
            foreach (var session in SelectedFirst(store))
            {
                var theme = PaneThemeAssignment.ForSession(store, session.Id);
                foreach (var surface in ReleaseDeadSurfaces(store, session, canKeep: attach is not null))
                    kept.Add((surface, theme));
            }

            if (_options.QuickTerminal is null)
            {
                var quick = Host.Actions.Quick.Surface;
                Host.Actions.Quick.Surface = null;
                quick?.Teardown();
            }
        }, cancellationToken).ConfigureAwait(false);

        if (attach is not null) await AttachAllAsync(kept, attach, cancellationToken).ConfigureAwait(false);
    }

    private static IEnumerable<Session> SelectedFirst(AppStore store) =>
        store.Workspaces.SelectMany(workspace => workspace.Sessions)
            .OrderByDescending(session => session.Id == store.SelectedSessionId);

    /// <summary>Tears down what cannot move to a new page and returns what can, still in its slot.</summary>
    private static List<IReattachableSurface> ReleaseDeadSurfaces(AppStore store, Session session, bool canKeep)
    {
        var kept = new List<IReattachableSurface>();
        bool Keeps(ITerminalSurface? surface)
        {
            if (!canKeep || surface is not IReattachableSurface { CanReattach: true } living) return false;
            kept.Add(living);
            return true;
        }

        void Drop(ITerminalSurface? surface)
        {
            // a replacement pane carries a new token, so the old mailbox has no reader
            store.DisposeMailbox(surface);
            surface?.Teardown();
            (surface as PendingTerminalSurface)?.ReturnLaunchState();
        }

        if (!Keeps(session.Surface))
        {
            var main = session.Surface;
            session.Surface = null;
            Drop(main);
            session.RearmRestoreCommand(StatusPane.Left);
        }

        if (!Keeps(session.SplitSurface))
        {
            var split = session.SplitSurface;
            session.SplitSurface = null;
            Drop(split);
            if (session.HasSplit) session.RearmRestoreCommand(StatusPane.Right);
        }

        if (!Keeps(session.ScratchSurface))
        {
            var scratch = session.ScratchSurface;
            session.ScratchSurface = null;
            Drop(scratch);
        }

        if (!Keeps(session.OverlaySurface))
        {
            var overlay = session.OverlaySurface;
            if (!store.CloseOverlay(session.Id))
            {
                session.OverlaySurface = null;
                overlay?.Teardown();
            }
        }

        foreach (var pane in session.OpenPaneOverlays.ToArray())
        {
            if (!Keeps(session.PaneOverlaySurface(pane))) store.ClosePaneOverlay(session.Id, pane);
        }

        return kept;
    }

    /// <summary>One pane that fails must not leave the others without a page; its process stays, and
    /// another reload can move it.</summary>
    private static async Task AttachAllAsync(
        List<(IReattachableSurface Surface, string? Theme)> kept,
        Func<IReattachableSurface, string?, Task> attach,
        CancellationToken cancellationToken)
    {
        ExceptionDispatchInfo? failure = null;
        foreach (var (surface, theme) in kept)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await attach(surface, theme).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                failure ??= ExceptionDispatchInfo.Capture(ex);
            }
        }

        failure?.Throw();
    }

    public async Task ApplySearchTotalAsync(
        string paneId,
        string needle,
        int count,
        CancellationToken cancellationToken = default)
    {
        HeadlessSearchUpdate? update = null;
        await StoreCoordinator.MutateAsync(store =>
        {
            var owner = store.Workspaces
                .SelectMany(workspace => workspace.Sessions)
                .FirstOrDefault(session => session.SearchSurface?.PaneToken == paneId);
            if (owner is null)
                return;

            var previousTotal = owner.SearchTotal;
            if (!store.UpdateSearchTotal(owner.Id, paneId, needle, count) ||
                owner.SearchTotal == previousTotal ||
                owner.SearchSurface is not IHeadlessSurface surface)
                return;

            update = new HeadlessSearchUpdate(
                owner.Id,
                surface,
                Active: true,
                Needle: owner.SearchNeedle,
                DisplayText: owner.SearchDisplayText,
                Selected: owner.SearchSelected,
                FocusInput: false,
                RestorePaneId: null);
        }, cancellationToken).ConfigureAwait(false);

        if (update is not null)
            await ApplySearchUpdateAsync(update, cancellationToken).ConfigureAwait(false);
    }

    public void Start() => Host.Start();

    /// <summary>A font chord. upstream focusedSurface(): the terminal with keyboard focus, which is
    /// the pane the page says received the key, else the selected session's active pane. On the
    /// dashboard the chord keeps resizing the selected session's tile.</summary>
    public Task PerformFontActionAsync(string action, string? sourcePaneId = null,
        CancellationToken cancellationToken = default) =>
        StoreCoordinator.MutateAsync(
            store =>
            {
                if (Host.Actions.Dashboard.IsOpen)
                {
                    // upstream Session.activeSurface: on the dashboard the chord resizes the focused
                    // split's tile when the selected session has one.
                    var pane = store.SelectedSessionId is { } selectedId
                        && store.SessionWithId(selectedId) is { SplitFocused: true, SplitSurface: not null }
                            ? "right"
                            : null;
                    Host.Actions.Font(null, null, pane, action, overPage: false);
                    return;
                }
                var surface = SurfaceWithPaneToken(store, sourcePaneId) ?? store.ActiveSession?.ActiveSurface;
                if (PageOverChord(store, sourcePaneId))
                {
                    Host.Actions.StepHtmlZoom(action);
                    return;
                }
                (surface as IHeadlessSurface)?.PerformBindingAction(action);
            },
            cancellationToken);

    // upstream htmlPageOwnsKeys: a chord from the page, or with no terminal focused, goes to the
    // selected session's shown page. The port's page takes keys only once clicked, so a chord from a
    // terminal the page hides goes to the page too.
    private static bool PageOverChord(AppStore store, string? paneToken)
    {
        foreach (var session in store.Workspaces.SelectMany(workspace => workspace.Sessions))
        {
            if (paneToken is null) break;
            if (session.Surface?.PaneToken == paneToken) return session.HtmlHidesTerminal(null);
            if (session.SplitSurface?.PaneToken == paneToken) return session.HtmlHidesTerminal(StatusPane.Right);
            if (session.ScratchSurface?.PaneToken == paneToken) return session.HtmlHidesTerminal(StatusPane.Scratch);
            if (session.OverlaySurface?.PaneToken == paneToken) return false;
            if (session.PaneOverlaySurface(OverlayPane.Left)?.PaneToken == paneToken) return false;
            if (session.PaneOverlaySurface(OverlayPane.Right)?.PaneToken == paneToken) return false;
        }
        return store.ActiveSession?.TopmostHtmlOverlay is not null;
    }

    private static ITerminalSurface? SurfaceWithPaneToken(AppStore store, string? paneToken)
    {
        if (paneToken is null)
            return null;
        foreach (var session in store.Workspaces.SelectMany(workspace => workspace.Sessions))
        {
            foreach (var surface in new[]
                     {
                         session.Surface, session.SplitSurface, session.ScratchSurface, session.OverlaySurface,
                         session.PaneOverlaySurface(OverlayPane.Left), session.PaneOverlaySurface(OverlayPane.Right),
                     })
            {
                if (surface?.PaneToken == paneToken)
                    return surface;
            }
        }
        return null;
    }

    public Task ToggleQuickTerminalAsync(CancellationToken cancellationToken = default) =>
        StoreCoordinator.MutateAsync(
            _ =>
            {
                if (Host.Actions.Pick.PendingModalError is null)
                {
                    Host.Actions.Quick.Toggle();
                    QueueQuickChanged();
                }
            },
            cancellationToken);

    public Task ToggleTerminalZoomAsync(CancellationToken cancellationToken = default) =>
        StoreCoordinator.MutateAsync(
            _ =>
            {
                if (Host.Actions.Quick.HoldsKey) Host.Actions.Quick.SetZoom(ControlToggleMode.Toggle);
                else Host.Actions.SetSurfaceZoom(null, null, ControlToggleMode.Toggle);
            },
            cancellationToken);

    // the title-bar exit button: upstream terminalZoom.clear(); Off is a no-op without a zoom
    public Task ExitTerminalZoomAsync(CancellationToken cancellationToken = default) =>
        StoreCoordinator.MutateAsync(
            _ => Host.Actions.SetSurfaceZoom("active", null, ControlToggleMode.Off),
            cancellationToken);

    public Task ToggleDashboardAsync(CancellationToken cancellationToken = default) =>
        StoreCoordinator.MutateAsync(
            _ =>
            {
                if (Host.Actions.Zoom.Target is not null)
                    return;
                Host.Actions.SetDashboard(
                    Array.Empty<string>(),
                    window: null,
                    close: Host.Actions.Dashboard.IsOpen,
                    new DashboardFontMode.Auto(),
                    mru: !Host.Actions.Dashboard.IsOpen);
            },
            cancellationToken);

    public Task CloseDashboardAsync(CancellationToken cancellationToken = default) =>
        StoreCoordinator.MutateAsync(
            _ => Host.Actions.SetDashboard(
                Array.Empty<string>(),
                window: null,
                close: true,
                new DashboardFontMode.Untouched(),
                mru: false),
            cancellationToken);

    /// <summary>Shows a picture path clicked in pane over the pane's session, sized to the picture, and
    /// says whether it did; the caller reveals the file otherwise (upstream openImageLink, #844). The
    /// file is read between two turns of the gate, so a slow disk never holds it.</summary>
    public async Task<bool> ShowImageLinkAsync(string paneId, string path, CancellationToken cancellationToken = default)
    {
        var session = await LinkOverlaySessionAsync(paneId, cancellationToken).ConfigureAwait(false);
        if (session is not { } id)
            return false;

        var (probe, _) = await HtmlOverlayPage.ReadImage(path).ConfigureAwait(false);
        if (probe is null)
            return false;

        var shown = false;
        await StoreCoordinator.MutateAsync(
            _ => shown = Host.Actions.OpenImageLink(id, path, probe), cancellationToken).ConfigureAwait(false);
        return shown;
    }

    /// <summary>Renders a markdown path clicked in pane over the pane's session and says whether it did;
    /// the caller reveals the file otherwise (upstream openMarkdownLink, #866). The file is checked between
    /// two turns of the gate, so a slow disk never holds it.</summary>
    public async Task<bool> ShowMarkdownLinkAsync(string paneId, string path, CancellationToken cancellationToken = default)
    {
        var session = await LinkOverlaySessionAsync(paneId, cancellationToken).ConfigureAwait(false);
        if (session is not { } id)
            return false;

        if (!await Task.Run(() => MarkdownProbe.Check(path, out _), cancellationToken).ConfigureAwait(false))
            return false;

        var shown = false;
        await StoreCoordinator.MutateAsync(
            _ => shown = Host.Actions.OpenMarkdownLink(id, path), cancellationToken).ConfigureAwait(false);
        return shown;
    }

    /// <summary>Shows an http or https link clicked in pane as a browsing page over the pane's session
    /// when the link mode is an overlay, and says whether it did; the caller opens the link in the
    /// browser otherwise (upstream openLinkOverlay, #708).</summary>
    public async Task<bool> ShowWebLinkAsync(string paneId, string url, CancellationToken cancellationToken = default)
    {
        if (Host.Actions.LinkOpenMode == LinkOpenMode.Browser || HtmlSource.WebUrl(url) is not { } web)
            return false;

        var session = await LinkOverlaySessionAsync(paneId, cancellationToken).ConfigureAwait(false);
        if (session is not { } id)
            return false;

        var shown = false;
        await StoreCoordinator.MutateAsync(
            _ => shown = Host.Actions.OpenWebLink(id, web), cancellationToken).ConfigureAwait(false);
        return shown;
    }

    /// <summary>The directory a relative link clicked in pane is joined to: its session's directory for
    /// that pane, see <see cref="Session.LinkCwd"/>; null for a pane no session owns, as an overlay or the
    /// quick terminal (upstream linkClickCwd, #874). paneCwd is the pane's own directory.</summary>
    public async Task<string?> LinkCwdAsync(string paneId, string? paneCwd, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(paneId))
            return null;

        return await StoreCoordinator.ReadAsync(store => store.Workspaces
            .SelectMany(workspace => workspace.Sessions)
            .Select(session => session.PaneRole(paneId) is { } role ? session.LinkCwd(role, paneCwd) : null)
            .FirstOrDefault(cwd => cwd is not null), cancellationToken).ConfigureAwait(false);
    }

    private async Task<Guid?> LinkOverlaySessionAsync(string paneId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(paneId))
            return null;

        Guid? session = null;
        await StoreCoordinator.MutateAsync(store =>
        {
            var owner = store.Workspaces
                .SelectMany(workspace => workspace.Sessions)
                .FirstOrDefault(candidate => candidate.PaneRole(paneId) is not null);
            if (owner is not null && Host.Actions.CanShowLinkOverlay(owner.Id))
                session = owner.Id;
        }, cancellationToken).ConfigureAwait(false);
        return session;
    }

    public async Task<bool> HighlightDashboardMemberAsync(
        string controlRef,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(controlRef))
            return false;

        var highlighted = false;
        await StoreCoordinator.MutateAsync(_ =>
        {
            var member = Host.Actions.Dashboard.Members
                .FirstOrDefault(candidate => candidate.ControlRef == controlRef);
            if (member.ControlRef != controlRef || !Host.Actions.Dashboard.Highlight(member))
                return;
            highlighted = true;
            _storeCoordinator.PublishSelectionSnapshotLocked();
        }, cancellationToken).ConfigureAwait(false);
        return highlighted;
    }

    public async Task<bool> ActivateDashboardMemberAsync(
        string controlRef,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(controlRef))
            return false;

        var activated = false;
        await StoreCoordinator.MutateAsync(store =>
        {
            var member = Host.Actions.Dashboard.Members
                .FirstOrDefault(candidate => candidate.ControlRef == controlRef);
            if (member.ControlRef != controlRef || store.SessionWithId(member.Session) is not { } session)
                return;
            var paneId = member.Surface switch
            {
                TerminalZoomSurface.Primary => session.Surface?.PaneToken,
                TerminalZoomSurface.Split => session.SplitSurface?.PaneToken,
                _ => null,
            };
            if (string.IsNullOrWhiteSpace(paneId))
                return;

            store.SelectSession(member.Session);
            session.SplitFocused = member.Surface == TerminalZoomSurface.Split;
            store.NotifySidebar();
            Host.Actions.Dashboard.Close();
            SyncDashboardTransientStateLocked();
            _storeCoordinator.PublishSelectionSnapshotLocked();
            activated = true;
        }, cancellationToken).ConfigureAwait(false);
        return activated;
    }

    public Task ApplyBaseFontSizeAsync(double fontSize, CancellationToken cancellationToken = default)
    {
        if (!double.IsFinite(fontSize) || fontSize <= 0)
            throw new ArgumentOutOfRangeException(nameof(fontSize));

        return StoreCoordinator.MutateAsync(store =>
        {
            _currentBaseFontSize = fontSize;
            Host.Actions.SetDashboardBaseFontSize(fontSize);
            store.ResetSessionFontSizes();

            foreach (var session in store.Workspaces.SelectMany(workspace => workspace.Sessions))
            {
                if (session.Surface is XtermPaneSurface paneSurface)
                {
                    paneSurface.ApplyBaseFontSize(fontSize);
                }
            }

            if (Host.Actions.Dashboard.IsOpen)
                _storeCoordinator.PublishSelectionSnapshotLocked();
        }, cancellationToken);
    }

    public async Task<bool> ApplySplitRatioAsync(
        string leftPaneId,
        string rightPaneId,
        double ratio,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(leftPaneId) || string.IsNullOrEmpty(rightPaneId))
        {
            return false;
        }

        var applied = false;
        await StoreCoordinator.MutateAsync(store =>
        {
            var session = store.Workspaces
                .SelectMany(workspace => workspace.Sessions)
                .FirstOrDefault(candidate =>
                    candidate.Surface?.PaneToken == leftPaneId &&
                    candidate.SplitSurface?.PaneToken == rightPaneId);
            if (session is not null)
            {
                applied = store.ApplySplitRatio(ratio, session.Id) is not null;
            }
        }, cancellationToken).ConfigureAwait(false);
        return applied;
    }

    public async Task<bool> ApplyPaneFocusAsync(
        string paneId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(paneId))
        {
            return false;
        }

        var changed = false;
        await StoreCoordinator.MutateAsync(store =>
        {
            var matches = 0;
            Session? targetSession = null;
            var targetSplitFocused = false;

            foreach (var session in store.Workspaces.SelectMany(workspace => workspace.Sessions))
            {
                if (session.Surface?.PaneToken == paneId)
                {
                    matches++;
                    targetSession = session;
                    targetSplitFocused = false;
                }

                if (session.SplitSurface?.PaneToken == paneId)
                {
                    matches++;
                    targetSession = session;
                    targetSplitFocused = true;
                }

                // a click on a pane overlay focuses the pane it covers (upstream makeOverlaySurface onFocus)
                foreach (var pane in session.OpenPaneOverlays)
                {
                    if (session.PaneOverlaySurface(pane)?.PaneToken != paneId) continue;
                    matches++;
                    targetSession = session;
                    targetSplitFocused = pane == OverlayPane.Right;
                }
            }

            if (matches != 1 || targetSession is null)
            {
                return;
            }

            if (targetSession.SplitFocused == targetSplitFocused)
            {
                return;
            }

            targetSession.SplitFocused = targetSplitFocused;
            store.NotifySidebar();
            changed = true;
        }, cancellationToken).ConfigureAwait(false);

        return changed;
    }

    public async Task<bool> ApplyHudMetricsAsync(
        string paneId,
        HudSessionMetrics metrics,
        HudRect? singlePane,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(metrics);
        if (string.IsNullOrEmpty(paneId))
        {
            return false;
        }

        var changed = false;
        await StoreCoordinator.MutateAsync(
            store => changed = HudMetricsTarget.Apply(store, paneId, metrics, singlePane),
            cancellationToken).ConfigureAwait(false);
        return changed;
    }

    /// <summary>A surface realized after this host's own bootstrap (i.e. any control- or UI-driven
    /// show). The app uses it to mount the pane's view; fired on the realizing (dispatch) thread.</summary>
    public event Action<SurfaceOpenRequest, XtermPaneSurface>? SurfaceRealized;

    /// <summary>An explicit control request to move keyboard focus to an exact live pane token.</summary>
    public event Action<string>? PaneFocusRequested;

    public event Action<bool>? ZoomActiveChanged;

    public event Action<HeadlessThemeSnapshot>? ThemeChanged;

    /// <summary>Runs under the host gate; subscribers may enqueue work but must not wait on it.</summary>
    public event Action<HeadlessThemeUpdate>? ThemeUpdateRequested;

    /// <summary>Runs under the host gate; subscribers may enqueue the settings save but must not wait on it.</summary>
    public event Action<FlaggedViewLayout>? FlaggedLayoutChangeRequested;

    public event Action<LiveBannerNotification>? NotificationRequested;

    public event Action<Guid>? SessionNotificationsCleared;

    public event Action? AttentionRequested;

    /// <summary>Raised under the host gate; subscribers may enqueue UI work without waiting.</summary>
    public event Action<Guid>? AutoFollowed;

    public event Action<string>? StatusNotificationRequested;

    /// <summary>A page left its slot for good; raised under the store gate.</summary>
    public event Action<Guid>? HtmlOverlayReleased;

    /// <summary>A page took a reload, with a copy of its new value; raised under the store gate.</summary>
    public event Action<HtmlOverlay>? HtmlOverlayReloaded;

    /// <summary>A font action stepped the page zoom (upstream #670), for the owner to save; raised
    /// under the store gate.</summary>
    public event Action<double>? HtmlZoomChangeRequested;

    /// <summary>browser.links set a new link mode (upstream #708), for the owner to save; raised under
    /// the store gate.</summary>
    public event Action<LinkOpenMode>? LinkOpenModeChangeRequested;

    public void SetNotificationSettings(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Volatile.Write(ref _notificationSettings, settings);
        Host.Actions.StatusReset = settings.EffectiveStatusReset;
    }

    public Task ApplySettingsAsync(SettingsSnapshot snapshot, CancellationToken cancellationToken = default) =>
        StoreCoordinator.MutateAsync(_ =>
        {
            Host.Actions.ApplySettings(snapshot, _options.StateDir ?? PersistenceStore.DefaultDirectory);
            SetNotificationSettings(snapshot.Settings);
            Host.Actions.CloseGraceUndoEnabled = snapshot.Settings.CloseGraceUndoEnabled ?? true;
            ApplyAutoFollowSettings(snapshot.Settings);
        }, cancellationToken);

    private void ApplyAutoFollowSettings(AppSettings settings)
    {
        Store.SetAutoFollow(settings.AutoFollowTimeout(), settings.AutoFollowStayOnActive == true);
        Store.AttentionIncludesActive = settings.EffectiveAttentionIncludesActive;
        Store.AttentionNavigationAcrossWindows = settings.EffectiveAttentionNavigationAcrossWindows;
        Store.FlaggedLayout = settings.EffectiveFlaggedViewLayout;
    }

    public Task NoteUserActivityAsync(CancellationToken cancellationToken = default) =>
        StoreCoordinator.MutateAsync(store => store.NoteUserActivity(), cancellationToken);

    public Task SetUiAutoFollowSuppressedAsync(bool suppressed, CancellationToken cancellationToken = default)
    {
        Volatile.Write(ref _uiAutoFollowSuppressionRequested, suppressed ? 1 : 0);
        return StoreCoordinator.MutateAsync(store =>
        {
            var requested = Volatile.Read(ref _uiAutoFollowSuppressionRequested) != 0;
            if (requested == _uiAutoFollowSuppressionApplied) return;
            _uiAutoFollowSuppressionApplied = requested;
            if (requested) store.SuppressAutoFollow();
            else store.ResumeAutoFollow();
        }, cancellationToken);
    }

    public async Task<string?> RevealAutoFollowedAsync(
        Guid sessionId, Func<bool> isKeyWindow, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(isKeyWindow);
        string? paneId = null;
        await StoreCoordinator.MutateAsync(store =>
        {
            if (!isKeyWindow() || store.IsAutoFollowSuppressed
                || Volatile.Read(ref _uiAutoFollowSuppressionRequested) != 0
                || Host.Actions.Zoom.Target is not null || Host.Actions.Quick.HoldsKey
                || store.SelectedSessionId != sessionId || store.SessionWithId(sessionId) is not { } session
                || session.AgentIndicator.Status != AgentStatus.Blocked)
                return;
            RevealBlockedPane(store, session, session.AgentIndicator);
            ReconcileSurfacesLocked();
            paneId = session.TopmostSurface?.PaneToken;
        }, cancellationToken).ConfigureAwait(false);
        return paneId;
    }

    /// <summary>Shows the pane that set a status needing attention: the scratch, the split, or the
    /// main pane (upstream revealActiveBlockedPane). A right tag reveals the split only while the split
    /// surface exists; otherwise, like a left or untagged status, it moves focus to the main pane. Needs
    /// a surface reconcile by the caller when it runs on an attached window.</summary>
    internal static void RevealBlockedPane(AppStore store, Session session, AgentIndicator captured)
    {
        if (!captured.Status.NeedsAttention()) return;
        var pane = captured.StatusPane;
        if (pane != StatusPane.Scratch && session.ScratchActive) store.ToggleScratch(session.Id);
        if (pane == StatusPane.Scratch)
        {
            if (!session.ScratchActive) store.ToggleScratch(session.Id);
            return;
        }
        var split = pane == StatusPane.Right && session.SplitSurface is not null;
        if (session.SplitFocused == split) return;
        session.SplitFocused = split;
        store.Save();
        store.NotifySidebar();
    }

    /// <summary>An attention step that found no other stop still reveals the current session's pane
    /// (upstream stepAttention).</summary>
    internal static void RevealActiveAttention(AppStore store)
    {
        if (store.ActiveSession is { } session) RevealBlockedPane(store, session, session.AgentIndicator);
    }

    internal Task RevealActiveAttentionAsync(CancellationToken cancellationToken) =>
        StoreCoordinator.MutateAsync(store =>
        {
            RevealActiveAttention(store);
            ReconcileSurfacesLocked();
        }, cancellationToken);

    /// <summary>Selects the session an attention step landed on and reveals the blocked pane
    /// (upstream selectNextAttentionSession). The indicator is read before the selection, which can
    /// clear a viewed status.</summary>
    internal static bool SelectAttentionSession(AppStore store, Guid sessionId)
    {
        if (store.SessionWithId(sessionId) is not { } session) return false;
        var captured = session.AgentIndicator;
        store.NoteUserActivity();
        store.SelectSession(sessionId);
        RevealBlockedPane(store, session, captured);
        return true;
    }

    internal async Task<bool> SelectAttentionSessionAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        var selected = false;
        await StoreCoordinator.MutateAsync(store =>
        {
            selected = SelectAttentionSession(store, sessionId);
            if (selected) ReconcileSurfacesLocked();
        }, cancellationToken).ConfigureAwait(false);
        return selected;
    }

    internal async Task<bool> RevealNotificationAsync(
        LiveNotificationTarget target, CancellationToken cancellationToken)
    {
        var revealed = false;
        await StoreCoordinator.MutateAsync(store =>
        {
            revealed = SelectNotificationSession(store, Actions, target);
            if (revealed)
            {
                QueueZoomActiveChanged(false);
                QueueZoomChanged();
                QueueDashboardChanged();
            }
        }, cancellationToken).ConfigureAwait(false);
        return revealed;
    }

    internal static bool SelectNotificationSession(
        AppStore store, HeadlessControlActions actions, LiveNotificationTarget target)
    {
        if (store.SessionWithId(target.SessionId) is not { } session) return false;
        actions.Zoom.Clear();
        actions.Dashboard.Close();
        actions.Quick.Hide();
        store.NoteUserActivity();
        session.SplitFocused = target.Pane == NotificationPane.Split && session.HasSplit;
        store.SelectSession(session.Id);
        return true;
    }

    private void DispatchAutoFollow(Action work)
    {
        try
        {
            Host.RunLocked(() =>
            {
                if (Volatile.Read(ref _shutdownStarted) != 0
                    || Volatile.Read(ref _uiAutoFollowSuppressionRequested) != 0) return;
                work();
                ReconcileSurfacesLocked();
            });
        }
        catch (Exception ex)
        {
            _options.Log?.Invoke($"Auto-follow failed: {ex}");
            _options.FailureReported?.Invoke(new LiveFailureNotice("Auto-follow failed", ex.Message));
        }
    }

    private void QueueZoomActiveChanged(bool active)
    {
        Volatile.Write(ref _zoomActive, active ? 1 : 0);
        lock (_focusRequestLock)
        {
            _pendingZoomStates.Enqueue(active);
            if (Volatile.Read(ref _shutdownStarted) != 0)
                return;
            if (_zoomNotificationTask is not null)
                return;

            var delivery = ScheduleZoomNotificationWorker();
            _zoomNotificationTask = delivery;
            _focusRequestTasks.Add(delivery);
        }
    }

    private Task ScheduleZoomNotificationWorker()
    {
        var schedulerReturned = 0;
        var invokedBeforeReturn = 0;
        Task? delivery = null;
        try
        {
            delivery = _options.NotificationScheduler(() =>
            {
                if (Volatile.Read(ref schedulerReturned) == 0)
                {
                    Interlocked.Exchange(ref invokedBeforeReturn, 1);
                    return;
                }

                DeliverZoomActiveChanges(delivery!);
            });
        }
        catch (Exception ex)
        {
            _options.Log?.Invoke($"Zoom notification scheduler failed: {ex}");
        }
        finally
        {
            Volatile.Write(ref schedulerReturned, 1);
        }

        if (delivery is not null &&
            !delivery.IsCompleted &&
            Volatile.Read(ref invokedBeforeReturn) == 0)
        {
            return delivery;
        }

        Task? deferred = null;
        deferred = Task.Run(() => DeliverZoomActiveChanges(deferred!));
        return deferred;
    }

    private void DeliverZoomActiveChanges(Task delivery)
    {
        while (true)
        {
            bool active;
            lock (_focusRequestLock)
            {
                if (Volatile.Read(ref _shutdownStarted) != 0)
                {
                    _pendingZoomStates.Clear();
                    _zoomNotificationTask = null;
                    _focusRequestTasks.Remove(delivery);
                    return;
                }

                if (_pendingZoomStates.Count == 0)
                {
                    _zoomNotificationTask = null;
                    _focusRequestTasks.Remove(delivery);
                    return;
                }

                active = _pendingZoomStates.Dequeue();
            }

            try
            {
                ZoomActiveChanged?.Invoke(active);
            }
            catch (Exception ex)
            {
                _options.Log?.Invoke($"Zoom active-state subscriber failed: {ex}");
            }
        }
    }

    private void QueueThemeChanged(HeadlessThemeSnapshot state)
    {
        lock (_focusRequestLock)
        {
            _pendingThemeStates.Enqueue(state);
            if (Volatile.Read(ref _shutdownStarted) != 0)
                return;
            if (_themeNotificationTask is not null)
                return;

            var delivery = ScheduleThemeNotificationWorker();
            _themeNotificationTask = delivery;
            _focusRequestTasks.Add(delivery);
        }
    }

    private Task ScheduleThemeNotificationWorker()
    {
        var schedulerReturned = 0;
        var invokedBeforeReturn = 0;
        Task? delivery = null;
        try
        {
            delivery = _options.NotificationScheduler(() =>
            {
                if (Volatile.Read(ref schedulerReturned) == 0)
                {
                    Interlocked.Exchange(ref invokedBeforeReturn, 1);
                    return;
                }

                DeliverThemeChanges(delivery!);
            });
        }
        catch (Exception ex)
        {
            _options.Log?.Invoke($"Theme notification scheduler failed: {ex}");
        }
        finally
        {
            Volatile.Write(ref schedulerReturned, 1);
        }

        if (delivery is not null &&
            !delivery.IsCompleted &&
            Volatile.Read(ref invokedBeforeReturn) == 0)
        {
            return delivery;
        }

        Task? deferred = null;
        deferred = Task.Run(() => DeliverThemeChanges(deferred!));
        return deferred;
    }

    private void DeliverThemeChanges(Task delivery)
    {
        while (true)
        {
            HeadlessThemeSnapshot state;
            lock (_focusRequestLock)
            {
                if (Volatile.Read(ref _shutdownStarted) != 0)
                {
                    _pendingThemeStates.Clear();
                    _themeNotificationTask = null;
                    _focusRequestTasks.Remove(delivery);
                    return;
                }

                if (_pendingThemeStates.Count == 0)
                {
                    _themeNotificationTask = null;
                    _focusRequestTasks.Remove(delivery);
                    return;
                }

                state = _pendingThemeStates.Dequeue();
            }

            try
            {
                ThemeChanged?.Invoke(state);
            }
            catch (Exception ex)
            {
                _options.Log?.Invoke($"Theme subscriber failed: {ex}");
            }
        }
    }

    internal bool ReportTerminalNotification(IHeadlessSurface source, TerminalOscReport report)
    {
        if (Volatile.Read(ref _shutdownStarted) != 0)
            return false;
        if (report.Oversized)
        {
            LogTerminalNotificationRejection("terminal notification payload exceeds 2047 UTF-8 bytes");
            return false;
        }
        var notification = TerminalOscNotification.Parse(report.Identifier, report.Data, out var error);
        if (notification is null)
        {
            if (error is not null) LogTerminalNotificationRejection(error);
            return false;
        }
        if (!_options.TerminalNotificationLimiter.Allow(notification))
            return false;
        if (report.Focused && _options.HasTerminalKeyboardFocus())
            return false;
        lock (_focusRequestLock)
        {
            if (_pendingTerminalNotifications >= 64)
            {
                LogTerminalNotificationRejection("Terminal notification queue is full; notification discarded.");
                return false;
            }
            if (Volatile.Read(ref _shutdownStarted) != 0)
                return false;
            _pendingTerminalNotifications++;
            QueueNotificationDelivery(new LiveNotificationDelivery.Terminal(source, notification));
        }
        return true;
    }

    internal bool ReportTerminalFocused(IHeadlessSurface source)
    {
        if (Volatile.Read(ref _shutdownStarted) != 0 || !_options.HasTerminalKeyboardFocus())
            return false;
        QueueNotificationDelivery(new LiveNotificationDelivery.Focused(source));
        return true;
    }

    private void LogTerminalNotificationRejection(string message)
    {
        lock (_focusRequestLock)
        {
            var now = _notificationClock();
            if (_lastTerminalNotificationDiagnostic is { } last && now - last < TimeSpan.FromSeconds(1))
                return;
            _lastTerminalNotificationDiagnostic = now;
        }
        _options.Log?.Invoke(message);
    }

    private void AcceptTerminalNotification(LiveNotificationDelivery.Terminal delivery)
    {
        Host.RunLocked(() =>
        {
            if (Volatile.Read(ref _shutdownStarted) != 0) return;
            var session = TerminalNotificationOwner(delivery.Source);
            if (session is null) return;
            var title = delivery.Notification.EffectiveTitle(session.DisplayName);
            Store.RecordNotificationEvent(session.Id, title, delivery.Notification.Body, useSessionNameFallback: false);
            session.UnseenCount++;
            Store.NotifySidebar();
            QueueNotificationRequested(new(session.Id, title, delivery.Notification.Body),
                new(WindowId, session.Id, ReferenceEquals(session.SplitSurface, delivery.Source)
                    ? NotificationPane.Split : NotificationPane.Main));
        });
    }

    private Session? TerminalNotificationOwner(IHeadlessSurface source)
    {
        var owners = Store.Workspaces.SelectMany(workspace => workspace.Sessions)
            .Where(session => ReferenceEquals(session.Surface, source) || ReferenceEquals(session.SplitSurface, source))
            .Take(2).ToArray();
        return owners.Length == 1 ? owners[0] : null;
    }

    private bool QueueNotificationRequested(LiveNotificationRequest request) =>
        QueueNotificationRequested(request, new(WindowId, request.SessionId, NotificationPane.Main, Control: true));

    private bool QueueNotificationRequested(LiveNotificationRequest request, LiveNotificationTarget? target)
    {
        if (Volatile.Read(ref _shutdownStarted) != 0)
        {
            return false;
        }

        var settings = Volatile.Read(ref _notificationSettings);
        if (settings.TaskbarFlashEnabled())
            QueueNotificationDelivery(new LiveNotificationDelivery.Attention());
        var notification = LiveNotificationPolicy.ForNotify(request, settings);
        if (notification is null)
            return false;

        QueueNotificationDelivery(new LiveNotificationDelivery.Banner(notification with { Target = target }));
        return true;
    }

    private void QueueStatusNotificationRequested(LiveStatusNotificationRequest request)
    {
        var soundName = LiveNotificationPolicy.StatusSound(
            request,
            Volatile.Read(ref _notificationSettings));
        var identity = _soundCatalog.Resolve(soundName)?.Name ?? soundName;
        if (soundName is not null && identity is not null && _soundThrottle.Allow(identity, _notificationClock()))
            QueueNotificationDelivery(new LiveNotificationDelivery.Status(soundName));
    }

    private void QueueNotificationDelivery(LiveNotificationDelivery notification)
    {
        lock (_focusRequestLock)
        {
            if (Volatile.Read(ref _shutdownStarted) != 0)
                return;

            _pendingNotificationDeliveries.Enqueue(notification);
            if (_notificationDeliveryTask is not null)
                return;

            var delivery = ScheduleNotificationDeliveryWorker();
            _notificationDeliveryTask = delivery;
            _focusRequestTasks.Add(delivery);
        }
    }

    private Task ScheduleNotificationDeliveryWorker()
    {
        var schedulerReturned = 0;
        var invokedBeforeReturn = 0;
        Task? delivery = null;
        try
        {
            delivery = _options.NotificationScheduler(() =>
            {
                if (Volatile.Read(ref schedulerReturned) == 0)
                {
                    Interlocked.Exchange(ref invokedBeforeReturn, 1);
                    return;
                }

                DeliverNotifications(delivery!);
            });
        }
        catch (Exception ex)
        {
            _options.Log?.Invoke($"Notification scheduler failed: {ex}");
        }
        finally
        {
            Volatile.Write(ref schedulerReturned, 1);
        }

        if (delivery is not null &&
            !delivery.IsCompleted &&
            Volatile.Read(ref invokedBeforeReturn) == 0)
        {
            return delivery;
        }

        Task? deferred = null;
        deferred = Task.Run(() => DeliverNotifications(deferred!));
        return deferred;
    }

    private void DeliverNotifications(Task delivery)
    {
        while (true)
        {
            LiveNotificationDelivery notification;
            lock (_focusRequestLock)
            {
                if (Volatile.Read(ref _shutdownStarted) != 0)
                {
                    _pendingNotificationDeliveries.Clear();
                    _notificationDeliveryTask = null;
                    _focusRequestTasks.Remove(delivery);
                    return;
                }

                if (_pendingNotificationDeliveries.Count == 0)
                {
                    _notificationDeliveryTask = null;
                    _focusRequestTasks.Remove(delivery);
                    return;
                }

                notification = _pendingNotificationDeliveries.Dequeue();
                if (notification is LiveNotificationDelivery.Terminal)
                    _pendingTerminalNotifications--;
            }

            try
            {
                switch (notification)
                {
                    case LiveNotificationDelivery.Attention:
                        AttentionRequested?.Invoke();
                        break;
                    case LiveNotificationDelivery.Banner banner:
                        NotificationRequested?.Invoke(banner.Notification);
                        break;
                    case LiveNotificationDelivery.Status status:
                        StatusNotificationRequested?.Invoke(status.SoundName);
                        break;
                    case LiveNotificationDelivery.Terminal terminal:
                        AcceptTerminalNotification(terminal);
                        break;
                    case LiveNotificationDelivery.Focused focused:
                        Host.RunLocked(() =>
                        {
                            if (TerminalNotificationOwner(focused.Source) is { } owner)
                            {
                                Store.ClearUnseen(owner.Id);
                                QueueNotificationDelivery(new LiveNotificationDelivery.Clear(owner.Id));
                            }
                        });
                        break;
                    case LiveNotificationDelivery.Clear clear:
                        SessionNotificationsCleared?.Invoke(clear.SessionId);
                        break;
                }
            }
            catch (Exception ex)
            {
                _options.Log?.Invoke($"Notification subscriber failed: {ex}");
            }
        }
    }

    private void QueueQuickChanged() =>
        _storeCoordinator?.PublishSelectionSnapshotLocked();

    /// <summary>A swap changes which pane a delivered banner or toast belonged to, so it is dropped.</summary>
    private void QueueSessionPanesSwapped(Guid sessionId) =>
        QueueNotificationDelivery(new LiveNotificationDelivery.Clear(sessionId));

    private void QueueZoomChanged()
    {
        if (Host.Actions.Zoom.Target is not null && Host.Actions.Dashboard.IsOpen)
            Host.Actions.Dashboard.Close();

        SyncDashboardTransientStateLocked();
        _storeCoordinator?.PublishSelectionSnapshotLocked();
    }

    private void QueueDashboardChanged()
    {
        ReconcileDashboardLocked();
        SyncDashboardTransientStateLocked();
        _storeCoordinator?.PublishSelectionSnapshotLocked();
    }

    private void SyncDashboardTransientStateLocked()
    {
        var isOpen = Host.Actions.Dashboard.IsOpen;
        if (isOpen == _dashboardTransientActive)
            return;

        _dashboardTransientActive = isOpen;
        if (isOpen)
        {
            Host.Store.SuppressAutoFollow();
        }
        else
        {
            Host.Store.ResumeAutoFollow();
        }
    }

    private bool IsZoomTargetRealized(TerminalZoomTarget target)
    {
        var paneToken = target switch
        {
            TerminalZoomTarget.Quick => Host.Actions.Quick.Surface?.PaneToken,
            TerminalZoomTarget.Session sessionTarget => sessionTarget.Surface switch
            {
                TerminalZoomSurface.Primary => Host.Store.SessionWithId(sessionTarget.SessionId)?.Surface?.PaneToken,
                TerminalZoomSurface.Split => Host.Store.SessionWithId(sessionTarget.SessionId)?.SplitSurface?.PaneToken,
                TerminalZoomSurface.Scratch => Host.Store.SessionWithId(sessionTarget.SessionId)?.ScratchSurface?.PaneToken,
                TerminalZoomSurface.Overlay => Host.Store.SessionWithId(sessionTarget.SessionId)?.OverlaySurface?.PaneToken,
                TerminalZoomSurface.OverlayLeft =>
                    Host.Store.SessionWithId(sessionTarget.SessionId)?.PaneOverlaySurface(OverlayPane.Left)?.PaneToken,
                TerminalZoomSurface.OverlayRight =>
                    Host.Store.SessionWithId(sessionTarget.SessionId)?.PaneOverlaySurface(OverlayPane.Right)?.PaneToken,
                _ => throw new ArgumentOutOfRangeException(nameof(target)),
            },
            _ => throw new ArgumentOutOfRangeException(nameof(target)),
        };
        return !string.IsNullOrWhiteSpace(paneToken);
    }

    private void QueuePaneFocusRequested(string paneId)
    {
        lock (_focusRequestLock)
        {
            if (Volatile.Read(ref _shutdownStarted) != 0)
            {
                return;
            }

            Task? delivery = null;
            delivery = Task.Run(() =>
            {
                try
                {
                    if (Volatile.Read(ref _shutdownStarted) == 0)
                    {
                        PaneFocusRequested?.Invoke(paneId);
                    }
                }
                catch (Exception ex)
                {
                    _options.Log?.Invoke($"Pane focus request subscriber failed: {ex}");
                }
                finally
                {
                    lock (_focusRequestLock)
                    {
                        _focusRequestTasks.Remove(delivery!);
                    }
                }
            });
            _focusRequestTasks.Add(delivery);
        }
    }

    private void QueueSearchUpdated(HeadlessSearchUpdate update)
    {
        _scopeFactory.TryRegister(cancellationToken => ApplySearchUpdateAsync(update, cancellationToken));
    }

    private static async Task ApplySearchUpdateAsync(
        HeadlessSearchUpdate update,
        CancellationToken cancellationToken)
    {
        if (update.Surface is not XtermPaneSurface surface ||
            string.IsNullOrWhiteSpace(surface.PaneToken))
        {
            return;
        }

        cancellationToken.ThrowIfCancellationRequested();
        // XtermPage is affine to the WebView2 UI thread; this update runs on a background scope.
        await surface.Pane.RunOnUiAsync<object?>(async () =>
        {
            if (update.Active)
            {
                await surface.Pane.Page.ApplySearchAsync(
                    surface.PaneToken,
                    update.Needle,
                    update.DisplayText,
                    update.Selected,
                    update.FocusInput);
            }
            else
            {
                await surface.Pane.Page.HideSearchAsync(
                    surface.PaneToken,
                    update.RestorePaneId);
            }

            return null;
        }).ConfigureAwait(false);
    }

    /// <summary>Reserve a pending surface under the host gate. The coordinator opens and commits
    /// the real surface asynchronously after bootstrap dispatch completes.</summary>
    private ITerminalSurface? ReserveSurface(Session session)
    {
        if (_host is null)
            throw new InvalidOperationException(
                "LiveControlHost invariant violated: Host is not initialized.");

        var request = CaptureRequest(session, LiveSurfaceKind.Main);
        if (request is null)
        {
            return null;
        }

        var coordinator = _coordinator ?? throw new InvalidOperationException(
            "LiveControlHost invariant violated: coordinator is not initialized.");
        return coordinator.Reserve(request);
    }

    private void ReconcileSurfacesLocked()
    {
        Host.Actions.ReconcileAskAnchor();
        var coordinator = _coordinator;
        if (coordinator is null)
        {
            return;
        }

        foreach (var session in Host.Store.Workspaces.SelectMany(workspace => workspace.Sessions))
        {
            ReserveIfMissing(coordinator, session, LiveSurfaceKind.Main, session.Surface);
            if (session.HasSplit)
            {
                ReserveIfMissing(coordinator, session, LiveSurfaceKind.Split, session.SplitSurface);
            }
            else if (session.SplitSurface is { } splitSurface)
            {
                session.SplitSurface = null;
                splitSurface.Teardown();
            }

            if (session.ScratchActive)
            {
                ReserveIfMissing(coordinator, session, LiveSurfaceKind.Scratch, session.ScratchSurface);
            }

            if (session.OverlayActive)
            {
                ReserveIfMissing(coordinator, session, LiveSurfaceKind.Overlay, session.OverlaySurface);
            }
            else if (session.OverlaySurface is { } overlaySurface)
            {
                session.OverlaySurface = null;
                overlaySurface.Teardown();
            }

            foreach (var pane in Enum.GetValues<OverlayPane>())
            {
                var paneKind = pane == OverlayPane.Left ? LiveSurfaceKind.OverlayLeft : LiveSurfaceKind.OverlayRight;
                // a page slot runs no program, so it gets no terminal
                if (session.PaneOverlay(pane) is { Html: null })
                {
                    // a pane no host lays out starts its overlay when it comes back on screen
                    if (session.PaneOverlayHosted(pane, Host.Store.ZoomClaim))
                        ReserveIfMissing(coordinator, session, paneKind, session.PaneOverlaySurface(pane));
                }
                else if (session.PaneOverlaySurface(pane) is { } paneOverlaySurface)
                {
                    session.SetPaneOverlaySurface(null, pane);
                    paneOverlaySurface.Teardown();
                }
            }
        }

        if (_options.QuickTerminal is null && Host.Actions.Quick.Visible && Host.Actions.Quick.Surface is null)
        {
            var pending = coordinator.Reserve(CaptureQuickRequest(Host.Store.ActiveSession));
            _ = PublishQuickSettlementAsync(pending);
        }

        if (ReconcileDashboardLocked())
            _storeCoordinator.PublishSelectionSnapshotLocked();
    }

    private bool ReconcileDashboardLocked()
    {
        if (!Host.Actions.Dashboard.IsOpen)
            return false;

        var existing = new HashSet<DashboardMember>();
        foreach (var session in Host.Store.Workspaces.SelectMany(workspace => workspace.Sessions))
        {
            if (!string.IsNullOrWhiteSpace(session.Surface?.PaneToken))
                existing.Add(new DashboardMember(session.Id, TerminalZoomSurface.Primary));
            if (!string.IsNullOrWhiteSpace(session.SplitSurface?.PaneToken))
                existing.Add(new DashboardMember(session.Id, TerminalZoomSurface.Split));
        }

        if (!Host.Actions.Dashboard.Reconcile(existing))
            return false;

        Host.Actions.RecomputeDashboardFontSize();
        SyncDashboardTransientStateLocked();
        return true;
    }

    private void ReserveIfMissing(
        LiveSurfaceCoordinator coordinator,
        Session session,
        LiveSurfaceKind kind,
        ITerminalSurface? slot)
    {
        if (slot is not null)
        {
            return;
        }

        var restart = RestartOf(session, kind);
        // the restart failed and its answer has not closed the pane yet: no plain shell in between
        if (restart is { Started: true }) return;
        var request = restart is null ? CaptureRequest(session, kind) : CaptureRestart(session, kind, restart);
        if (request is not null)
        {
            var pending = coordinator.Reserve(request);
            if (restart is not null) restart.Opening = pending.Ready;
        }
    }

    /// <summary>The input that runs a captured program in the new shell; null when the program is on
    /// the denylist or this shell would change an argument.</summary>
    private string? ReplayInput(string[] captured) =>
        CommandRestore.IsReplayable(captured)
        && _options.RestoreDenylist.EntryFor(captured[0]) is null
        && ShellReplayLine.For(ShellResolver.Resolve(_options.DefaultShell), captured) is { } line
            ? line + "\n" : null;

    private static PaneRestart? RestartOf(Session session, LiveSurfaceKind kind) => kind switch
    {
        LiveSurfaceKind.Main => session.RestartOf(session.PaneIdentity),
        LiveSurfaceKind.Split when session.SplitPaneIdentity is { } identity => session.RestartOf(identity),
        _ => null,
    };

    /// <summary>The opening of a restarted pane: a plain request with the restart's line, directory and
    /// token, started when the old shell and its programs are gone.</summary>
    private SurfaceOpenRequest? CaptureRestart(Session session, LiveSurfaceKind kind, PaneRestart restart)
    {
        restart.Started = true;
        if (CaptureRequest(session, kind) is not { } request) return null;
        return request with
        {
            After = cancellationToken => WaitForOldShellAsync(restart, cancellationToken),
            Options = request.Options with
            {
                PaneToken = restart.PaneToken,
                InitialInput = restart.Line + "\n",
                Cwd = restart.WorkingDirectory ?? request.Options.Cwd,
                RestoredOutput = null,
            },
        };
    }

    private async Task WaitForOldShellAsync(PaneRestart restart, CancellationToken cancellationToken)
    {
        try
        {
            await EndedAsync().WaitAsync(_options.RestartEndLimit, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            restart.StillRunning = true;
            throw new OperationCanceledException("the old shell's program is still running");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _options.Log?.Invoke($"session.restart: the old pane did not close: {exception}");
            throw new OperationCanceledException("the old pane did not close", exception);
        }

        async Task EndedAsync()
        {
            if (restart.OldSurface is ILiveShutdownSurface old)
                await old.ShutdownAsync(cancellationToken).ConfigureAwait(false);
            if (restart.OldSurface is XtermPaneSurface surface)
                await surface.Pane.Pty.DescendantSweep.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private SurfaceOpenRequest? CaptureRequest(Session session, LiveSurfaceKind kind)
    {
        if (session.Content == SessionContent.Page) return null;

        IReadOnlyList<string> argv;
        string? cwd;
        string? commandLine = null;
        string? initialInput = null;
        string? paneToken = null;
        Guid? sessionId;
        var baseFontSize = session.FontSize ?? _currentBaseFontSize;
        // The integration is attached HERE, to the shell argv only, and never to the argv branches
        // below that carries a user's own program (the InitialCommand branch): Inject is shape-aware and
        // returns those untouched. A captured foreground command or restore override never sits in
        // argv: it is typed into the shell, and only when CommandRestore accepts it.
        var shellArgv = ShellIntegration.Inject(
            [ShellResolver.Resolve(_options.DefaultShell)],
            _options.ShellIntegrationDirectory);
        var restoreRunningCommand = _options.RestoreRunningCommand;
        string? restoredOutput = null;
        Action? unopened = null;

        switch (kind)
        {
            case LiveSurfaceKind.Main:
            {
                var pendingOverride = session.TakePendingRestoreOverride(StatusPane.Left);
                var capturedForeground = session.TakePendingForegroundCommand(StatusPane.Left);

                if (pendingOverride is not null)
                {
                    argv = shellArgv;
                    initialInput = restoreRunningCommand && pendingOverride.Length > 0 &&
                                   !CommandRestore.HasControlCharacter(pendingOverride)
                        ? pendingOverride + "\n"
                        : null;
                }
                else if (capturedForeground is { Length: > 0 })
                {
                    argv = shellArgv;
                    initialInput = restoreRunningCommand ? ReplayInput(capturedForeground) : null;
                }
                else if (session.InitialCommand is { } initialCommand &&
                         (!session.WasRestored || restoreRunningCommand))
                {
                    argv = CommandTokenizer.Tokenize(initialCommand);
                }
                else
                {
                    argv = shellArgv;
                }

                cwd = session.EffectiveCwd;
                sessionId = session.Id;
                paneToken = session.TakeInitialPaneToken(StatusPane.Left);
                restoredOutput = TakeRestoredOutput(session.Id, StatusPane.Left);
                unopened = () => ReturnLaunchState(
                    session, StatusPane.Left, pendingOverride, capturedForeground, restoredOutput);
                break;
            }

            case LiveSurfaceKind.Split:
            {
                var pendingOverride = session.TakePendingRestoreOverride(StatusPane.Right);
                var capturedForeground = session.TakePendingForegroundCommand(StatusPane.Right);

                argv = shellArgv;
                if (pendingOverride is not null)
                {
                    initialInput = restoreRunningCommand && pendingOverride.Length > 0 &&
                                   !CommandRestore.HasControlCharacter(pendingOverride)
                        ? pendingOverride + "\n"
                        : null;
                }
                else if (capturedForeground is { Length: > 0 })
                {
                    initialInput = restoreRunningCommand ? ReplayInput(capturedForeground) : null;
                }
                else if (session.SplitInitialCommand is { } splitCommand &&
                         (!session.WasRestored || restoreRunningCommand))
                {
                    argv = CommandTokenizer.Tokenize(splitCommand);
                }

                cwd = session.InitialSplitCwd ?? session.EffectiveCwd;
                sessionId = session.Id;
                paneToken = session.TakeInitialPaneToken(StatusPane.Right);
                restoredOutput = TakeRestoredOutput(session.Id, StatusPane.Right);
                unopened = () => ReturnLaunchState(
                    session, StatusPane.Right, pendingOverride, capturedForeground, restoredOutput);
                break;
            }

            case LiveSurfaceKind.Scratch:
                var scratchCommand = session.ScratchCommand;
                session.ScratchCommand = null;
                argv = scratchCommand is { } command
                    ? CommandTokenizer.Tokenize(command)
                    : shellArgv;
                cwd = session.EffectiveCwd;
                sessionId = session.Id;
                break;

            case LiveSurfaceKind.Overlay:
                if (session.OverlayCommand is not { } overlayCommand)
                {
                    return null;
                }

                // cmd.exe does not read argv-style \" escapes, so the command goes to it as raw
                // text after /s /c, the way upstream hands its string to sh -c.
                var comspec = Environment.GetEnvironmentVariable("COMSPEC") ?? "cmd.exe";
                argv = WindowsCommandLine.CmdShellArgv(comspec, overlayCommand);
                commandLine = WindowsCommandLine.ForCmdShell(comspec, overlayCommand);
                cwd = session.OverlayCwd ?? session.EffectiveCwd;
                sessionId = session.Id;
                break;

            case LiveSurfaceKind.OverlayLeft or LiveSurfaceKind.OverlayRight:
                if (session.PaneOverlay(kind == LiveSurfaceKind.OverlayLeft ? OverlayPane.Left : OverlayPane.Right)
                    is not { } paneOverlay)
                {
                    return null;
                }

                var paneComspec = Environment.GetEnvironmentVariable("COMSPEC") ?? "cmd.exe";
                argv = WindowsCommandLine.CmdShellArgv(paneComspec, paneOverlay.Command);
                commandLine = WindowsCommandLine.ForCmdShell(paneComspec, paneOverlay.Command);
                cwd = paneOverlay.Cwd ?? session.EffectiveCwd;
                sessionId = session.Id;
                break;

            default:
                throw new NotSupportedException($"Unsupported surface kind: {kind}");
        }

        if (argv.Count == 0)
        {
            return null;
        }

        return new SurfaceOpenRequest(
            sessionId,
            kind,
            new XtermSurfaceOptions
            {
                Argv = argv.ToArray(),
                CommandLine = commandLine,
                Cwd = ExistingDirectoryOrNull(cwd),
                PaneToken = paneToken,
                InitialInput = initialInput,
                BaseFontSize = baseFontSize,
                ReadClipboard = _options.ReadClipboard,
                ThemeName = sessionId is { } owner ? PaneThemeAssignment.ForSession(Store, owner) : null,
                RestoredOutput = restoredOutput,
                LayoutConversionPair = CurrentLayoutConversionPair,
                LockedLayout = CurrentLockedLayout,
                ChildEnvironment = SessionEnvironment(session.Id, kind),
            })
        {
            Unopened = unopened,
        };
    }

    /// <summary>The pane did not open (the terminal page started too slowly, or the app closed first): its
    /// next opening, in this launch or in the next one, still gets its command and its saved output.</summary>
    private void ReturnLaunchState(
        Session session, StatusPane pane, string? restoreOverride, string[]? foregroundCommand, string? restoredOutput)
    {
        session.ReturnPendingCommands(pane, restoreOverride, foregroundCommand);
        if (restoredOutput is not null)
            ScrollbackStorage.Write(session.Id, pane, restoredOutput, Host.Store.StateDirectory);
    }

    // Read under the store lock at capture time; the closure only adds the spawn token.
    private Func<string, IReadOnlyDictionary<string, string>> SessionEnvironment(Guid sessionId, LiveSurfaceKind kind)
    {
        var windowId = Host.WindowId;
        var workspaceId = Host.Store.WorkspaceForSession(sessionId)?.Id;
        var socketPath = AdvertisedSocketPath;
        // An overlay, session or pane, is a session surface but not a pane: no AGTERM_PANE, no AGTERM_PANE_ID.
        StatusPane? pane = kind switch
        {
            LiveSurfaceKind.Main => StatusPane.Left,
            LiveSurfaceKind.Split => StatusPane.Right,
            LiveSurfaceKind.Scratch => StatusPane.Scratch,
            _ => null,
        };
        return token => SurfaceEnvironment.Session(
            sessionId, windowId, workspaceId, socketPath, pane, pane is null ? null : token);
    }

    // The saved file is consumed even when the setting is off, so stale output never shows up
    // later after the user turns the setting back on.
    private string? TakeRestoredOutput(Guid sessionId, StatusPane pane)
    {
        string? restored;
        try
        {
            restored = ScrollbackStorage.Take(sessionId, pane, Host.Store.StateDirectory);
        }
        catch (InvalidOperationException)
        {
            // No state directory resolves (a test run without AGTERM_STATE_DIR): nothing is saved.
            return null;
        }

        return Volatile.Read(ref _notificationSettings).EffectiveRestoreScrollback ? restored : null;
    }

    private SurfaceOpenRequest CaptureQuickRequest(Session? activeSession) =>
        new(
            null,
            LiveSurfaceKind.Quick,
            new XtermSurfaceOptions
            {
                // The quick terminal is always a plain shell, so it always takes the integration.
                Argv = ShellIntegration.Inject(
                    [ShellResolver.Resolve(_options.DefaultShell)],
                    _options.ShellIntegrationDirectory).ToArray(),
                Cwd = ExistingDirectoryOrNull(activeSession?.EffectiveCwd) ??
                    ExistingDirectoryOrNull(_options.HomeDirectory),
                BaseFontSize = _currentBaseFontSize,
                ReadClipboard = _options.ReadClipboard,
                LayoutConversionPair = CurrentLayoutConversionPair,
                LockedLayout = CurrentLockedLayout,
                ChildEnvironment = QuickEnvironment(),
            });

    private IReadOnlyList<string>? CurrentLayoutConversionPair() =>
        Volatile.Read(ref _notificationSettings).EffectiveLayoutConversionPair();

    private string? CurrentLockedLayout() => Volatile.Read(ref _notificationSettings).TerminalInputSource;

    private Func<string, IReadOnlyDictionary<string, string>> QuickEnvironment()
    {
        var windowId = Host.WindowId;
        var socketPath = AdvertisedSocketPath;
        return _ => SurfaceEnvironment.QuickTerminal(windowId, socketPath);
    }

    private async Task PublishQuickSettlementAsync(PendingTerminalSurface pending)
    {
        if (await pending.Ready.ConfigureAwait(false) is not null)
        {
            return;
        }

        if (Volatile.Read(ref _shutdownStarted) != 0)
        {
            return;
        }

        Host.RunLocked(() =>
        {
            if (Volatile.Read(ref _shutdownStarted) == 0)
            {
                _storeCoordinator.PublishSelectionSnapshotLocked();
            }
        });
    }

    /// <summary>Live reports → session fields. Every mutation hops to the thread pool and takes
    /// the host gate; the UI thread never enters RunLocked. A pane reports into the slot it occupies
    /// now, not the one it was opened in: session.swap moves a live pane between the two slots.</summary>
    private void BindPane(Guid sessionId, XtermPaneSurface surface)
    {
        BindStatusClear(sessionId, surface);
        surface.Pane.TitleChanged += title => Task.Run(() => Host.RunLocked(() =>
        {
            var live = Host.Store.SessionWithId(sessionId);
            if (OwnsMainPane(live, surface))
            {
                live!.OscTitle = title;
                Host.Store.NotifySidebar();
            }
            else if (OwnsSplitPane(live, surface))
            {
                live!.SplitTitle = title;
                Host.Store.NotifySidebar();
            }
        }));
        surface.Pane.CwdChanged += cwd => Task.Run(() => Host.RunLocked(() =>
        {
            var live = Host.Store.SessionWithId(sessionId);
            if (OwnsMainPane(live, surface))
            {
                live!.CurrentCwd = cwd;
                Host.Store.NotifySidebar();
            }
            else if (OwnsSplitPane(live, surface))
            {
                live!.SplitCwd = cwd;
                Host.Store.NotifySidebar();
            }
        }));
        surface.Pane.AgentChanged += _ => Task.Run(() => Host.RunLocked(() => SyncPaneAgentLocked(sessionId, surface)));
        if (surface.Pane.CurrentAgent is not null)
        {
            Task.Run(() => Host.RunLocked(() => SyncPaneAgentLocked(sessionId, surface)));
        }
        _ = ClosePaneOnExitAsync(sessionId, surface);
    }

    private void SyncPaneAgentLocked(Guid sessionId, XtermPaneSurface surface)
    {
        var live = Host.Store.SessionWithId(sessionId);
        var agent = surface.Pane.CurrentAgent;
        if (OwnsMainPane(live, surface))
        {
            if (live!.Agent == agent) return;
            live.Agent = agent;
            Host.Store.NotifySidebar();
        }
        else if (OwnsSplitPane(live, surface))
        {
            if (live!.SplitAgent == agent) return;
            live.SplitAgent = agent;
            Host.Store.NotifySidebar();
        }
    }

    /// <summary>upstream onFontSizeChange → store.setFontSize: only the pane in the main slot saves
    /// its size. A split pane saves nothing until it is promoted into the main slot. The pane
    /// reports from its own font actions, which already run under the host gate.</summary>
    private void BindFontSize(Guid sessionId, IFontSizeReportingSurface surface) =>
        surface.FontSizeChanged += size => Host.RunLocked(() =>
        {
            if (ReferenceEquals(Host.Store.SessionWithId(sessionId)?.Surface, surface))
                Host.Store.SetFontSize(sessionId, size);
        });

    private void BindScratch(Guid sessionId, XtermPaneSurface surface)
    {
        BindStatusClear(sessionId, surface);
        _ = CloseScratchOnExitAsync(sessionId, surface);
    }

    private void BindStatusClear(Guid sessionId, XtermPaneSurface surface)
    {
        surface.Pane.Terminal.LayoutStepRequested += (_, _) => _ = _options.UserKeystrokeScheduler(() => Host.RunLocked(() =>
        {
            if (Volatile.Read(ref _shutdownStarted) != 0) return;
            var session = Store.SessionWithId(sessionId);
            if (OwnsMainPane(session, surface) || OwnsSplitPane(session, surface) || OwnsScratchPane(session, surface))
                Store.NoteUserActivity();
        }));
        surface.Pane.Terminal.UserKeystroke += keystroke => _ = _options.UserKeystrokeScheduler(() => Host.RunLocked(() =>
        {
            if (Volatile.Read(ref _shutdownStarted) != 0) return;
            var session = Store.SessionWithId(sessionId);
            StatusPane? pane = OwnsMainPane(session, surface) ? StatusPane.Left
                : OwnsSplitPane(session, surface) ? StatusPane.Right
                : OwnsScratchPane(session, surface) ? StatusPane.Scratch
                : null;
            if (pane is not null) Store.NoteUserActivity();
            var reset = Volatile.Read(ref _notificationSettings).EffectiveStatusReset;
            if (pane is { } owner && session!.AgentIndicator.ClearedBy(owner, keystroke, reset))
                Store.SetAgentIndicator(new AgentIndicator(), sessionId);
        }));
    }

    private void BindOverlay(Guid sessionId, XtermPaneSurface surface)
    {
        surface.Pane.Terminal.        UserKeystroke += keystroke => _ = _options.UserKeystrokeScheduler(() => Host.RunLocked(() =>
        {
            if (Volatile.Read(ref _shutdownStarted) == 0
                && ReferenceEquals(Store.SessionWithId(sessionId)?.OverlaySurface, surface))
                Store.NoteUserActivity();
        }));
        surface.Pane.Terminal.LayoutStepRequested += (_, _) => _ = _options.UserKeystrokeScheduler(() => Host.RunLocked(() =>
        {
            if (Volatile.Read(ref _shutdownStarted) == 0
                && ReferenceEquals(Store.SessionWithId(sessionId)?.OverlaySurface, surface))
                Store.NoteUserActivity();
        }));
        _ = CloseOverlayOnExitAsync(sessionId, surface);
    }

    private void BindQuick(XtermPaneSurface surface) =>
        _ = CloseQuickOnExitAsync(surface);

    /// <summary>The realized surface still is the session's current main pane.</summary>
    private static bool OwnsMainPane(Session? live, XtermPaneSurface surface) =>
        live is not null &&
        ReferenceEquals(live.Surface, surface);

    /// <summary>The realized surface still is the session's current split pane.</summary>
    private static bool OwnsSplitPane(Session? live, XtermPaneSurface surface) =>
        live is not null &&
        ReferenceEquals(live.SplitSurface, surface);

    private static bool OwnsScratchPane(Session? live, XtermPaneSurface surface) =>
        live is not null &&
        ReferenceEquals(live.ScratchSurface, surface);

    private static bool OwnsOverlayPane(Session? live, XtermPaneSurface surface) =>
        live is not null &&
        ReferenceEquals(live.OverlaySurface, surface);

    private bool OwnsQuickPane(XtermPaneSurface surface) =>
        ReferenceEquals(Host.Actions.Quick.Surface, surface);

    /// <summary>Whether a shell pane stays open after its shell exited with this code. A --command
    /// pane is not a shell pane: it closes or holds by --wait, as upstream.</summary>
    private bool HoldsAfterShellExit(Guid sessionId, XtermPaneSurface surface, int exitCode)
    {
        var holds = false;
        Host.RunLocked(() =>
        {
            var live = Host.Store.SessionWithId(sessionId);
            var shellPane = OwnsSplitPane(live, surface)
                ? live!.SplitInitialCommand is null
                : OwnsMainPane(live, surface) && live!.InitialCommand is null;
            holds = shellPane && !Volatile.Read(ref _notificationSettings).ClosesPaneOnShellExit(exitCode);
        });
        return holds;
    }

    /// <summary>Completes when the pane's shell has exited and, for a held pane, the user pressed a
    /// key in it. False when the pane was torn down or the host shuts down: nothing to close then.</summary>
    private async Task<bool> ShellExitedAndReleasedAsync(Guid sessionId, XtermPaneSurface surface)
    {
        int exitCode;
        try
        {
            exitCode = await surface.Pane.Exited.ConfigureAwait(false);
        }
        catch (Exception)
        {
            return false; // a torn-down pane may fault the exit task
        }

        if (Volatile.Read(ref _shutdownStarted) != 0) return false;
        if (HoldsAfterShellExit(sessionId, surface, exitCode))
        {
            await surface.Pane.ShowExitAndWaitForKeystrokeAsync(exitCode).ConfigureAwait(false);
        }

        return Volatile.Read(ref _shutdownStarted) == 0;
    }

    private async Task ClosePaneOnExitAsync(Guid sessionId, XtermPaneSurface surface)
    {
        if (!await ShellExitedAndReleasedAsync(sessionId, surface).ConfigureAwait(false))
        {
            return;
        }

        Host.RunLocked(() =>
        {
            if (Volatile.Read(ref _shutdownStarted) != 0)
            {
                return;
            }

            // the slot the pane sits in now decides what closes: a swap can have moved it
            var live = Host.Store.SessionWithId(sessionId);
            if (OwnsMainPane(live, surface))
            {
                // session.new --command --wait: hold the pane open after the command exits
                if (live!.InitialCommand is not null && live.CommandWait) return;
                var exit = Host.Store.ClosePrimaryPane(live.Id);
                // the split moved into the primary slot: a dashboard cell on it must follow
                // before reconcile prunes the now-empty :right member
                var promoted = exit == PrimaryPaneExit.Promoted
                    && Host.Actions.Dashboard.PromoteSplitMember(live.Id);
                ReconcileSurfacesLocked();
                if (promoted)
                {
                    Host.Actions.RecomputeDashboardFontSize();
                    QueueDashboardChanged();
                }
            }
            else if (OwnsSplitPane(live, surface))
            {
                if (live!.SplitInitialCommand is not null && live.SplitCommandWait) return;
                Host.Store.CloseSplitPane(live.Id);
                ReconcileSurfacesLocked();
            }
        });
    }

    private async Task CloseScratchOnExitAsync(Guid sessionId, XtermPaneSurface surface)
    {
        try
        {
            await surface.Pane.Exited.ConfigureAwait(false);
        }
        catch (Exception)
        {
            return;
        }

        if (Volatile.Read(ref _shutdownStarted) != 0)
        {
            return;
        }

        Host.RunLocked(() =>
        {
            if (Volatile.Read(ref _shutdownStarted) != 0)
            {
                return;
            }

            var live = Host.Store.SessionWithId(sessionId);
            if (!OwnsScratchPane(live, surface)) return;
            Host.Store.CloseScratch(live!.Id);
            ReconcileSurfacesLocked();
        });
    }

    private async Task CloseOverlayOnExitAsync(Guid sessionId, XtermPaneSurface surface)
    {
        int exitCode;
        try
        {
            exitCode = await surface.Pane.Exited.ConfigureAwait(false);
        }
        catch (Exception)
        {
            return;
        }

        if (Volatile.Read(ref _shutdownStarted) != 0)
        {
            return;
        }

        var holds = false;
        Host.RunLocked(() =>
        {
            if (Volatile.Read(ref _shutdownStarted) != 0)
            {
                return;
            }

            var live = Host.Store.SessionWithId(sessionId);
            if (!OwnsOverlayPane(live, surface)) return;
            Host.Store.RecordOverlayExit(live!.Id, exitCode);
            holds = live.OverlayWait;
            if (!holds)
            {
                Host.Store.CloseOverlay(live.Id);
            }
            ReconcileSurfacesLocked();
        });

        if (holds && await OverlayReleasedByKeystrokeAsync(surface, exitCode).ConfigureAwait(false))
        {
            CloseOverlayIfStillOwned(sessionId, surface);
        }
    }

    private async Task<bool> OverlayReleasedByKeystrokeAsync(XtermPaneSurface surface, int exitCode)
    {
        try
        {
            await surface.Pane.ShowExitAndWaitForKeystrokeAsync(exitCode).ConfigureAwait(false);
        }
        catch (Exception)
        {
            return false; // an explicit close can tear the pane down under the prompt
        }

        return Volatile.Read(ref _shutdownStarted) == 0;
    }

    private void CloseOverlayIfStillOwned(Guid sessionId, XtermPaneSurface surface) =>
        Host.RunLocked(() =>
        {
            if (Volatile.Read(ref _shutdownStarted) != 0) return;
            var live = Host.Store.SessionWithId(sessionId);
            if (!OwnsOverlayPane(live, surface)) return;
            Host.Store.CloseOverlay(live!.Id);
            ReconcileSurfacesLocked();
        });

    private void BindPaneOverlay(Guid sessionId, XtermPaneSurface surface)
    {
        void NoteActivity() => _ = _options.UserKeystrokeScheduler(() => Host.RunLocked(() =>
        {
            if (Volatile.Read(ref _shutdownStarted) == 0
                && Store.SessionWithId(sessionId)?.PaneOverlayRole(surface) is not null)
                Store.NoteUserActivity();
        }));
        surface.Pane.Terminal.UserKeystroke += _ => NoteActivity();
        surface.Pane.Terminal.LayoutStepRequested += (_, _) => NoteActivity();
        _ = ClosePaneOverlayOnExitAsync(sessionId, surface);
    }

    /// <summary>Records a pane overlay's exit status and closes it, or holds it on the exit prompt
    /// with --wait. Each step reads the pane from the slot the surface sits in now: a promote moves
    /// a right pane overlay into the left slot (upstream makeOverlaySurface livePane).</summary>
    private async Task ClosePaneOverlayOnExitAsync(Guid sessionId, XtermPaneSurface surface)
    {
        int exitCode;
        try
        {
            exitCode = await surface.Pane.Exited.ConfigureAwait(false);
        }
        catch (Exception)
        {
            return;
        }

        if (Volatile.Read(ref _shutdownStarted) != 0) return;

        var holds = false;
        Host.RunLocked(() =>
        {
            if (Volatile.Read(ref _shutdownStarted) != 0) return;
            var live = Host.Store.SessionWithId(sessionId);
            if (live?.PaneOverlayRole(surface) is not { } pane) return;
            Host.Store.RecordPaneOverlayExit(live.Id, pane, exitCode);
            holds = live.PaneOverlay(pane)!.Wait;
            if (!holds) Host.Store.ClosePaneOverlay(live.Id, pane);
            ReconcileSurfacesLocked();
        });

        if (holds && await OverlayReleasedByKeystrokeAsync(surface, exitCode).ConfigureAwait(false))
        {
            Host.RunLocked(() =>
            {
                if (Volatile.Read(ref _shutdownStarted) != 0) return;
                var live = Host.Store.SessionWithId(sessionId);
                if (live?.PaneOverlayRole(surface) is not { } pane) return;
                Host.Store.ClosePaneOverlay(live.Id, pane);
                ReconcileSurfacesLocked();
            });
        }
    }

    private async Task CloseQuickOnExitAsync(XtermPaneSurface surface)
    {
        try
        {
            await surface.Pane.Exited.ConfigureAwait(false);
        }
        catch (Exception)
        {
            return;
        }

        if (Volatile.Read(ref _shutdownStarted) != 0)
        {
            return;
        }

        Host.RunLocked(() =>
        {
            if (Volatile.Read(ref _shutdownStarted) != 0 || !OwnsQuickPane(surface))
            {
                return;
            }

            Host.Actions.Quick.ShellExited();
            surface.Teardown();
            _storeCoordinator.PublishSelectionSnapshotLocked();
            ReconcileSurfacesLocked();
        });
    }

    /// <summary>A session restored with a stale cwd must still spawn (upstream falls back to home).</summary>
    private string? ExistingDirectoryOrNull(string? cwd) =>
        cwd is not null && Directory.Exists(cwd) ? cwd : null;

    /// <summary>Stop serving, flush the snapshot, and tear down every live pane (killing the
    /// children) — the app-exit path (§3: save on exit).</summary>
    public Task ShutdownAsync(CancellationToken cancellationToken = default)
    {
        Task shutdownTask = GetOrStartShutdownTask();

        return cancellationToken.CanBeCanceled
            ? shutdownTask.WaitAsync(cancellationToken)
            : shutdownTask;
    }

    public void Dispose()
    {
        Task shutdownTask = GetOrStartShutdownTask();

        Task completedTask;
        try
        {
            completedTask = Task.WhenAny(shutdownTask, Task.Delay(TimeSpan.FromSeconds(5))).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            _options.Log?.Invoke($"LiveControlHost.Dispose failed to wait for shutdown: {ex}");
            return;
        }

        if (!ReferenceEquals(completedTask, shutdownTask))
        {
            _options.Log?.Invoke("LiveControlHost.Dispose timed out waiting for shutdown after 5 seconds.");
            return;
        }

        if (!shutdownTask.IsCompletedSuccessfully)
        {
            var exception = shutdownTask.Exception?.GetBaseException();
            _options.Log?.Invoke($"LiveControlHost.Dispose observed shutdown failure: {exception}");
        }
    }

    private Task GetOrStartShutdownTask()
    {
        lock (_shutdownLock)
        {
            _shutdownTask ??= Task.Run(ShutdownCoreAsync, CancellationToken.None);
            return _shutdownTask;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await ShutdownAsync(CancellationToken.None).ConfigureAwait(false);
    }

    private async Task ShutdownCoreAsync()
    {
        Interlocked.Exchange(ref _shutdownStarted, 1);
        Host.RunLocked(() => Store.SetAutoFollow(null, false));

        Host.Stop();

        Task[] focusRequests;
        lock (_focusRequestLock)
        {
            focusRequests = _focusRequestTasks.ToArray();
        }
        await Task.WhenAll(focusRequests).ConfigureAwait(false);

        if (_coordinator is not null)
        {
            await _coordinator.ShutdownAsync(CancellationToken.None).ConfigureAwait(false);
        }

        _storeCoordinator.Dispose();

        ITerminalSurface[] surfacesToShutdown = Array.Empty<ITerminalSurface>();
        var scrollbackTargets = new List<(Guid SessionId, StatusPane Pane, IScrollbackSurface Surface)>();
        var unsplitSessions = new List<Guid>();
        Host.RunLocked(() =>
        {
            var distinctSurfaces = new HashSet<ITerminalSurface>(ReferenceEqualityComparer.Instance);
            var orderedSurfaces = new List<ITerminalSurface>();

            foreach (var surface in Host.Store.PreparePendingClosesForShutdown())
                AddSurface(surface);

            // while the shells still run; the save below writes it
            if (Host.Actions.RestoresRunningCommands()) Host.Store.CaptureForegroundCommands(keepPending: true);
            else Host.Store.ClearForegroundCommands();

            foreach (var session in Host.Store.Workspaces.SelectMany(w => w.Sessions))
            {
                AddSurface(session.Surface);
                AddSurface(session.SplitSurface);
                AddSurface(session.ScratchSurface);
                AddSurface(session.OverlaySurface);
                AddSurface(session.PaneOverlaySurface(OverlayPane.Left));
                AddSurface(session.PaneOverlaySurface(OverlayPane.Right));

                if (session.Surface is IScrollbackSurface main)
                    scrollbackTargets.Add((session.Id, StatusPane.Left, main));
                if (!session.HasSplit)
                    unsplitSessions.Add(session.Id);
                else if (session.SplitSurface is IScrollbackSurface split)
                    scrollbackTargets.Add((session.Id, StatusPane.Right, split));
            }

            if (_options.QuickTerminal is null) AddSurface(Host.Actions.Quick.Surface);

            surfacesToShutdown = orderedSurfaces.ToArray();

            void AddSurface(ITerminalSurface? surface)
            {
                if (surface is null)
                {
                    return;
                }

                if (distinctSurfaces.Add(surface))
                {
                    orderedSurfaces.Add(surface);
                }
            }
        });

        await SaveScrollbackAsync(scrollbackTargets, unsplitSessions).ConfigureAwait(false);

        foreach (var surface in surfacesToShutdown)
        {
            if (surface is not ILiveShutdownSurface liveShutdownSurface)
            {
                continue;
            }

            try
            {
                liveShutdownSurface.StopOutput();
            }
            catch (Exception ex)
            {
                _options.Log?.Invoke($"LiveControlHost shutdown stop-output failure: {ex}");
            }
        }

        Host.RunLocked(() =>
        {
            Host.Store.CancelPendingSave();
            Host.Store.Save();
        });

        // A shell's child program (an agent CLI) can take half a second to exit after its console
        // closes; waiting for each pane in turn adds those waits up.
        await Task.WhenAll(surfacesToShutdown.Select(ShutdownSurfaceAsync)).ConfigureAwait(false);

        Host.DetachLive();
    }

    private async Task ShutdownSurfaceAsync(ITerminalSurface surface)
    {
        try
        {
            if (surface is ILiveShutdownSurface liveShutdownSurface)
            {
                await liveShutdownSurface.ShutdownAsync(CancellationToken.None).ConfigureAwait(false);
            }
            else
            {
                surface.Teardown();
            }
        }
        catch (Exception ex)
        {
            _options.Log?.Invoke($"LiveControlHost shutdown teardown failure: {ex}");
        }
    }

    /// <summary>Write each realized main/split pane's output for the next launch (Windows-only, see
    /// docs/PLATFORM-NOTES.md). Runs before StopOutput, while the panes still answer. Best effort:
    /// a pane that does not answer within the budget is skipped.</summary>
    private async Task SaveScrollbackAsync(
        IReadOnlyList<(Guid SessionId, StatusPane Pane, IScrollbackSurface Surface)> targets,
        IReadOnlyList<Guid> unsplitSessions)
    {
        var stateDir = Host.Store.StateDirectory;
        try
        {
            foreach (var sessionId in unsplitSessions)
                ScrollbackStorage.Write(sessionId, StatusPane.Right, string.Empty, stateDir);

            if (!Volatile.Read(ref _notificationSettings).EffectiveRestoreScrollback || targets.Count == 0)
                return;

            var captures = targets.Select(target => target.Surface.CaptureScrollbackAsync()).ToArray();
            try
            {
                await Task.WhenAll(captures).WaitAsync(ScrollbackCaptureBudget).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _options.Log?.Invoke($"LiveControlHost scrollback capture incomplete: {ex.Message}");
            }

            for (var i = 0; i < targets.Count; i++)
            {
                if (captures[i].IsCompletedSuccessfully && captures[i].Result is { } text)
                    ScrollbackStorage.Write(targets[i].SessionId, targets[i].Pane, text, stateDir);
            }
        }
        catch (InvalidOperationException)
        {
            // No state directory resolves (a test run without AGTERM_STATE_DIR): nothing is saved.
        }
    }
}
