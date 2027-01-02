using AgTerm.Core.Model;
using AgTerm.Core.Protocol;

namespace AgTerm.ControlServer;

/// <summary>Construction options for <see cref="HeadlessHost"/>. Everything defaults to a working
/// zero-config host; tests pass an isolated StateDir and a unique PipeName.</summary>
public sealed record HeadlessHostOptions
{
    /// <summary>Where the store persists workspaces.json (and where the default pipe name derives
    /// from, via the shared socket-path rendezvous). Null = the platform app-support default.</summary>
    public string? StateDir { get; init; }

    /// <summary>Where keymap.conf lives for keymap.reload. Null = StateDir, then app support.</summary>
    public string? ConfigDir { get; init; }

    /// <summary>Starts hook children. Null = the host runs no hooks and hooks.reload / hooks.list answer
    /// "hooks are not available". The live app supplies a cmd.exe runner; tests supply a fake.</summary>
    public AgTerm.Core.Hooks.IHookLauncher? HookLauncher { get; init; }

    /// <summary>Explicit pipe name; null derives it from the state dir like ControlPipeName.Resolve
    /// (but WITHOUT reading the environment — the host is env-free by construction).</summary>
    public string? PipeName { get; init; }

    /// <summary>The single window's initial name (upstream's first window is "main").</summary>
    public string WindowName { get; init; } = "main";

    /// <summary>The bundled theme names theme.set validates against and theme.list reports.</summary>
    public IReadOnlyList<string> AvailableThemes { get; init; } = Array.Empty<string>();

    /// <summary>config.reload's diagnostic count source. Engine-less adaptation: upstream re-feeds
    /// libghostty; the headless host has no engine, so the count is injectable (default 0).</summary>
    public Func<int>? ConfigReload { get; init; }

    /// <summary>The upstream "Restore running commands on restart" setting, which gates the advisory
    /// note session.restore set returns. Default false = unset, matching upstream's != true check.</summary>
    public bool RestoreRunningCommand { get; init; }

    /// <summary>Whether a batch session.close takes the grace-undo soft-close path (the upstream
    /// setting defaults ON). The headless default is OFF: the grace timer would finalize the close
    /// on a thread-pool thread OUTSIDE the host's dispatch lock (documented in PLATFORM-NOTES).</summary>
    public bool CloseGraceUndoEnabled { get; init; }

    /// <summary>The dashboard auto-size base font (upstream: settings fontSize, default ghostty's
    /// built-in 13 pt).</summary>
    public double DashboardBaseFontSize { get; init; } = 13;

    /// <summary>session.new's default cwd. Null = the user profile directory (upstream: $HOME).</summary>
    public string? HomeDirectory { get; init; }

    /// <summary>Diagnostics sink for the pipe server; null writes nowhere.</summary>
    public Action<string>? Log { get; init; }

    /// <summary>When true, construction skips restore/seed until <see cref="HeadlessHost.Bootstrap"/>
    /// is called. Default false preserves eager bootstrap at construction.</summary>
    public bool DeferBootstrap { get; init; }

    /// <summary>The store's surface factory (AppStore.SurfaceRealizer): a session being SHOWN —
    /// selected, or created selected — realizes its main pane through this. Installed before the
    /// bootstrap so the default first session realizes too. Null = headless default (surfaces
    /// attach externally). Invoked under the host gate; implementations must not RunLocked back.</summary>
    public Func<Session, ITerminalSurface?>? SurfaceRealizer { get; init; }

    /// <summary>The live app's eager deck (phase 4): realize EVERY session at creation and every
    /// restored session at bootstrap, so session.type reaches background sessions without a
    /// select. Default false = headless parity — background sessions stay unrealized and the
    /// pinned "session not realized" error survives (PLATFORM-NOTES).</summary>
    public bool EagerSurfaceRealization { get; init; }

    /// <summary>Optional per-request completion scope. Null preserves the legacy dispatch timing.</summary>
    public IControlDispatchScopeFactory? DispatchScopeFactory { get; init; }

    /// <summary>Live-only exact pane-token focus callback. Invoked under the host gate and must
    /// return without blocking; null keeps the headless focus adaptation unchanged.</summary>
    public Action<string>? PaneFocusRequested { get; init; }

    /// <summary>Live-only callback after session.swap exchanged a session's panes, so the host can drop
    /// the notifications it already delivered for them. Invoked under the host gate and must return
    /// without blocking.</summary>
    public Action<Guid>? SessionPanesSwapped { get; init; }

    /// <summary>Live-only immutable search update callback. Invoked under the host gate and must
    /// return without blocking; a live host registers the renderer operation in its dispatch scope.</summary>
    public Action<HeadlessSearchUpdate>? SearchUpdated { get; init; }

    /// <summary>Live-only Quick visibility callback. Invoked under the host gate.</summary>
    public Action? QuickChanged { get; init; }

    /// <summary>Live-only zoom active-state callback. Invoked under the host gate.</summary>
    public Action<bool>? ZoomActiveChanged { get; init; }

    /// <summary>Live-only zoom target callback. Invoked under the host gate after any target change.</summary>
    public Action? ZoomChanged { get; init; }

    /// <summary>Live-only dashboard state callback. Invoked under the host gate after open or close.</summary>
    public Action? DashboardChanged { get; init; }

    /// <summary>Live-only immutable theme callback. Invoked under the host gate after validation.</summary>
    public Action<HeadlessThemeSnapshot>? ThemeChanged { get; init; }

    /// <summary>Live-only immutable notification callback. Invoked under the host gate after recording.</summary>
    public Func<LiveNotificationRequest, bool>? NotificationRequested { get; init; }

    /// <summary>Live-only immutable status notification callback. Invoked after the status mutation.</summary>
    public Action<LiveStatusNotificationRequest>? StatusNotificationRequested { get; init; }

    /// <summary>Optional live-only availability check for a realized zoom target pane.</summary>
    public Func<TerminalZoomTarget, bool>? ZoomTargetAvailable { get; init; }
}

/// <summary>
/// The headless control host — the Windows port's answer to the upstream app-side ControlServer
/// running WITHOUT any UI or terminal engine, backing the Phase-2 E2E suite
/// (agtermctl → named pipe → dispatcher → AppStore). It owns:
///  - one AppStore (one virtual window) whose control-event sink stamps the window id on every
///    draft and appends it to the app-run event ring;
///  - one ControlEventRing (events.read);
///  - the window identity (WindowId / WindowName, default "main");
///  - the HeadlessControlActions seam behind a ControlDispatcher behind a ControlPipeServer.
///
/// Threading: AppStore and ControlEventRing are not thread-safe (upstream is @MainActor). The pipe
/// server's dispatch delegate serializes every request through <c>_gate</c>; all headless action
/// arms complete synchronously (there are no engine realize-polls), so draining the dispatcher's
/// Task inside the lock cannot block on I/O or deadlock.
/// </summary>
public sealed class HeadlessHost : IDisposable
{
    private readonly Lock _gate = new();
    private readonly PersistenceStore _persistence;
    private readonly HeadlessHostOptions _options;
    private readonly ControlDispatcher _dispatcher;
    private readonly ControlPipeServer _server;
    private bool _bootstrapInProgress;
    private bool _bootstrapped;

    public HeadlessHost(HeadlessHostOptions? options = null)
    {
        options ??= new HeadlessHostOptions();
        _options = options;
        WindowId = Guid.NewGuid();
        Ring = new ControlEventRing();
        var windowTag = WindowId.ToString("D").ToUpperInvariant();
        // the store's control-event sink is the upstream WindowLibrary seam collapsed to one
        // window: stamp the window id (uppercase uuid string) and append to the app-run ring.
        _persistence = new PersistenceStore(options.StateDir);
        // a throwaway or absent state dir keeps Open Recent off, so a test host never touches the
        // user's real recent-closed.json
        var recentClosed = options.StateDir is { } recentDir ? new RecentClosedStore(recentDir) : null;
        Store = new AppStore(
            persistence: _persistence,
            controlEventSink: draft => Ring.Append(draft with { Window = windowTag }),
            recentClosedStore: recentClosed,
            stateDirectory: options.StateDir)
        {
            // installed before the bootstrap: the default first session is created SELECTED and
            // must realize like any control-driven show
            SurfaceRealizer = options.SurfaceRealizer,
            EagerSurfaceRealization = options.EagerSurfaceRealization,
            PendingCloseFinalizationScheduler = action => RunLocked(action),
        };
        var configDir = options.ConfigDir ?? options.StateDir ?? PersistenceStore.DefaultDirectory;
        Actions = new HeadlessControlActions(Store, Ring, WindowId,
            windowName: options.WindowName,
            configDirectory: configDir,
            availableThemes: options.AvailableThemes,
            configReload: options.ConfigReload,
            restoreRunningCommand: options.RestoreRunningCommand,
            closeGraceUndoEnabled: options.CloseGraceUndoEnabled,
            dashboardBaseFontSize: options.DashboardBaseFontSize,
            homeDirectory: options.HomeDirectory,
            paneFocusRequested: options.PaneFocusRequested,
            sessionPanesSwapped: options.SessionPanesSwapped,
            searchUpdated: options.SearchUpdated,
            quickChanged: options.QuickChanged,
            zoomActiveChanged: options.ZoomActiveChanged,
            zoomChanged: options.ZoomChanged,
            dashboardChanged: options.DashboardChanged,
            themeChanged: options.ThemeChanged,
            notificationRequested: options.NotificationRequested,
            statusNotificationRequested: options.StatusNotificationRequested,
            zoomTargetAvailable: options.ZoomTargetAvailable,
            sounds: new SoundCatalog(options.StateDir ?? PersistenceStore.DefaultDirectory, log: options.Log),
            recentClosed: recentClosed);
        // no web view holds data here, so a clear only runs its checks
        var browserProfile = new BrowserProfile(options.StateDir ?? PersistenceStore.DefaultDirectory);
        Actions.PersistentBrowser = new PersistentBrowserStore(browserProfile, _ => Task.CompletedTask)
        {
            OpenPages = () => { lock (_gate) return Store.PersistentHtmlOverlayCount(); },
        };
        _dispatcher = new ControlDispatcher(Actions);
        if (options.HookLauncher is { } hookLauncher)
        {
            _hooks = new AgTerm.Core.Hooks.HooksController(
                new AgTerm.Core.Hooks.HooksStore(configDir), hookLauncher);
            Actions.Hooks = _hooks;
            Ring.Appended += _hooks.Post;
        }
        // same rendezvous derivation as ControlPipeName.Resolve, without reading the environment:
        // the host's state dir IS the socket-path input, so app and CLI meet on the same name.
        PipeName = options.PipeName
            ?? ControlPipeName.Derive(ControlResolve.SocketPath(options.StateDir,
                PersistenceStore.RealUserDirectory));
        _server = options.DispatchScopeFactory is not { } dispatchScopeFactory
            ? new ControlPipeServer(PipeName, DispatchLocked, options.Log)
            : new ControlPipeServer(PipeName,
                (request, cancellationToken) =>
                    DispatchWithScopeAsync(request, dispatchScopeFactory, cancellationToken),
                options.Log);

        // Preserve legacy behavior by default, but only after all host members are initialized.
        if (!options.DeferBootstrap) Bootstrap();
    }

    /// <summary>The single window's stable identity (events carry it uppercase).</summary>
    public Guid WindowId { get; }

    /// <summary>The single window's live name (window.rename mutates it).</summary>
    public string WindowName => Actions.WindowName;

    public AppStore Store { get; }

    public ControlEventRing Ring { get; }

    public HeadlessControlActions Actions { get; }

    public string PipeName { get; }

    public bool IsListening => _server.IsListening;

    /// <summary>Bind the pipe and start serving. Idempotent. The first start of the run loads the
    /// hooks and settles app.launched: it is recorded only when that start bound the pipe, and a
    /// later start never records it, bound or not (upstream emitAppLaunched(ready:)).</summary>
    public void Start()
    {
        _server.Start();
        bool first, announce;
        lock (_gate)
        {
            first = !_appLaunchSettled;
            _appLaunchSettled = true;
            announce = first && _server.IsBound;
        }
        // hooks load before app.launched so a hook can react to it
        if (first) _hooks?.Reload();
        if (announce) Ring.Append(new ControlEventDraft { Kind = ControlEventKind.AppLaunched });
    }

    private readonly AgTerm.Core.Hooks.HooksController? _hooks;

    private bool _appLaunchSettled;

    /// <summary>Stop the listener; a connection currently being served finishes best-effort.</summary>
    public void Stop() => _server.Stop();

    /// <summary>Restore persisted state or seed the default session exactly once. Idempotent and
    /// serialized by the host gate; concurrent/reentrant repeated calls are no-ops.</summary>
    public void Bootstrap()
    {
        lock (_gate)
        {
            if (_bootstrapped || _bootstrapInProgress) return;
            _bootstrapInProgress = true;
            try
            {
                // Phase 1 (model): restore persisted snapshot or seed one default selected session.
                // No realization in this phase; bootstrap must stay retryable if model setup throws.
                var snapshot = _persistence.LoadForUpdate();
                if (snapshot.Workspaces.Length > 0)
                {
                    Store.Restore(snapshot, launchRestore: true);
                    Store.EnsureRoot();
                    Store.SaveArmedLaunch();
                }
                else
                {
                    var home = _options.HomeDirectory
                        ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

                    // Fresh seed must persist a complete model exactly once before any external
                    // realization callback can run.
                    var previousRealizer = Store.SurfaceRealizer;
                    Store.SurfaceRealizer = null;
                    try
                    {
                        // the seed saves itself, so the root has to be there first
                        Store.EnsureRoot();
                        var workspace = Store.AddWorkspace(Store.DefaultWorkspaceName);
                        Store.AddSession(workspace.Id, home);
                    }
                    finally
                    {
                        Store.SurfaceRealizer = previousRealizer;
                    }
                }

                // Mark idempotence after model establishment succeeds, before realization.
                _bootstrapped = true;

                // Phase 2 (realization): same policy for restored and seeded models.
                // Restore() bypasses SelectSession, and seeded model has one selected session.
                if (_options.EagerSurfaceRealization) Store.RealizeAllSessions();
                else Store.RealizeActiveSession();
            }
            finally
            {
                _bootstrapInProgress = false;
            }
        }
    }

    /// <summary>Serialize an out-of-band store/session mutation (surface-thread title/cwd/exit
    /// reports) with the dispatch gate. NEVER call from a thread a realizer marshals work onto
    /// (the WebView2 UI thread) — realization runs under this same gate and would deadlock;
    /// surface callbacks hop to a worker first.</summary>
    public void RunLocked(Action action)
    {
        lock (_gate) action();
    }

    public void Dispose()
    {
        Stop();
        _hooks?.Dispose();
    }

    /// <summary>The pipe server's dispatch delegate: every request runs under the host gate because
    /// the AppStore/ring are confined, not thread-safe (the upstream server is @MainActor). With no
    /// dispatch scope configured, this preserves the legacy fully synchronous path.</summary>
    private Task<ControlResponse?> DispatchLocked(ControlRequest request)
    {
        lock (_gate)
        {
            var response = Actions.PageCompanionRefusal(request) ?? _dispatcher.Dispatch(request).GetAwaiter().GetResult();
            Actions.ReconcileAskAnchor();
            if (request.Cmd == Command.SessionRestart && response is not null) response = Actions.FinishRestart(response);
            return Task.FromResult(response);
        }
    }

    private async Task<ControlResponse?> DispatchWithScopeAsync(
        ControlRequest request,
        IControlDispatchScopeFactory dispatchScopeFactory,
        CancellationToken cancellationToken)
    {
        using var scope = dispatchScopeFactory.Begin();
        ControlResponse? response;
        lock (_gate)
        {
            response = Actions.PageCompanionRefusal(request) ?? _dispatcher.Dispatch(request).GetAwaiter().GetResult();
            Actions.ReconcileAskAnchor();
        }

        await scope.CompleteAsync(cancellationToken).ConfigureAwait(false);
        return request.Cmd == Command.SessionRestart && response is not null
            ? await Actions.CompleteRestartAsync(response, RunLocked, dispatchScopeFactory).ConfigureAwait(false)
            : response;
    }
}
