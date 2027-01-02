using System.Text.Json.Serialization;
using AgTerm.Core.Keymap;
using AgTerm.Core.Install;
using AgTerm.ControlServer;
using AgTerm.Core.Model;
using AgTerm.Core.Protocol;
using AgTerm.Terminal;

namespace AgTerm.Xterm;

public sealed record LiveApplicationHostOptions
{
    public string? StateDir { get; init; }

    public string? PipeName { get; init; }

    /// <summary>The control socket path behind PipeName (see LiveControlHostOptions.SocketPath).</summary>
    public string? SocketPath { get; init; }

    public string? HomeDirectory { get; init; }

    public ILiveWindowController? WindowController { get; init; }

    /// <summary>The executable whose identity version reports as installed; null means the running
    /// process's own executable.</summary>
    public string? InstalledExecutablePath { get; init; }

    internal TimeProvider TreeEventTimeProvider { get; init; } = TimeProvider.System;

    /// <summary>Reads CLAUDE_CONFIG_DIR, COPILOT_HOME and CODEX_HOME for the agent resume hooks.</summary>
    internal Func<string, string?> AgentEnvironment { get; init; } = Environment.GetEnvironmentVariable;

    /// <summary>Starts the hook children. Null runs no hooks: hooks.reload and hooks.list then answer
    /// "hooks are not available".</summary>
    public AgTerm.Core.Hooks.IHookLauncher? HookLauncher { get; init; }

    /// <summary>Empties the saved browser store named by a profile id and completes when the browser
    /// is done. Null leaves the app without one: --persistent pages and browser.clear then answer that
    /// persistent browser storage is not available.</summary>
    public Func<Guid, Task>? BrowserDataClearer { get; init; }
}

public sealed record LiveWindowEntry(
    [property: JsonPropertyName("id")]
    [property: JsonConverter(typeof(UppercaseGuidConverter))]
    Guid Id,
    [property: JsonPropertyName("name")]
    string Name,
    [property: JsonPropertyName("isOpen")]
    bool IsOpen);

public sealed partial class LiveApplicationHost : IDisposable
{
    private readonly Lock _gate = new();
    private readonly TerminalNotificationLimiter _terminalNotificationLimiter = new();
    private readonly Lock _sidebarGate = new();
    private bool _autoHideInactiveSidebars;
    private readonly Lock _treeEventGate = new();
    private readonly Dictionary<Guid, ITimer> _treeEventTimers = new();
    private readonly TimeProvider _treeEventTimeProvider;
    private readonly string _stateDirectory;
    private readonly SoundCatalog _soundCatalog;
    private readonly RestoreDenylist _restoreDenylist;
    private readonly string _homeDirectory;
    private readonly ILiveWindowController? _windowController;
    private readonly string? _installedExecutablePath;
    private readonly RecentClosedStore _recentClosedStore;
    private readonly SemaphoreSlim _recentClosedGate = new(1, 1);
    private readonly Dictionary<Guid, LiveWindowHost> _openWindows = new();
    private readonly Dictionary<Guid, LiveWindowHost> _closingWindows = new();
    private readonly List<LiveWindowEntry> _windows = new();
    private readonly ControlPipeServer _server;
    private readonly Dictionary<Guid, LiveControlHost> _attachments = new();
    private readonly HashSet<Guid> _attachingWindows = new();
    private readonly PickRegistry _picks = new();
    private Guid? _frontmostWindowId;
    private bool _disposed;
    private volatile bool _quitting;
    // Windows-only: upstream has no path that opens a window while it terminates
    private const string QuittingError = "app is quitting";
    private readonly SemaphoreSlim _quickSurfaceGate = new(1, 1);
    private readonly CancellationTokenSource _quickLifetime = new();
    private LiveControlHostOptions? _quickOptions;
    private int _welcomeDue;

    public LiveApplicationHost(LiveApplicationHostOptions? options = null)
    {
        options ??= new LiveApplicationHostOptions();
        _treeEventTimeProvider = options.TreeEventTimeProvider;
        _stateDirectory = options.StateDir ?? PersistenceStore.DefaultDirectory;
        // before anything below writes to the state directory
        var hasPriorState = FirstRunWelcome.HasPriorState(_stateDirectory);
        _soundCatalog = new SoundCatalog(_stateDirectory);
        Settings = new SettingsCoordinator(new SettingsStore(_stateDirectory), ApplyApplicationSettingsAsync);
        _welcomeDue = FirstRunWelcome.IsDue(Settings.State.Snapshot.Settings.WelcomeShown, hasPriorState) ? 1 : 0;
        _restoreDenylist = RestoreDenylist.Load(HooksConfigDirectory(Settings.State.Snapshot.Settings));
        _homeDirectory = options.HomeDirectory
            ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        _windowController = options.WindowController;
        _installedExecutablePath = options.InstalledExecutablePath ?? Environment.ProcessPath;
        _agentEnvironment = options.AgentEnvironment;
        _recentClosedStore = new RecentClosedStore(_stateDirectory);
        CustomCommandUsage = new CustomCommandUsageStore(_stateDirectory);
        Ring = new ControlEventRing();
        PersistentBrowser = new PersistentBrowserStore(
            options.BrowserDataClearer is null ? null : new BrowserProfile(_stateDirectory),
            options.BrowserDataClearer ?? (_ => Task.CompletedTask))
        {
            OpenPages = CountPersistentPages,
        };
        if (options.HookLauncher is { } hookLauncher)
        {
            Hooks = new AgTerm.Core.Hooks.HooksController(
                new AgTerm.Core.Hooks.HooksStore(HooksConfigDirectory(Settings.State.Snapshot.Settings)),
                hookLauncher);
            Ring.Appended += Hooks.Post;
        }

        var index = LoadIndex();
        if (index is not null)
        {
            _windows.AddRange(index.Windows);
            foreach (var entry in index.Windows.Where(window => window.IsOpen))
            {
                _openWindows.Add(entry.Id, CreateWindowHost(
                    entry, _homeDirectory, seedIfEmpty: false, launchRestore: true));
            }
            FrontmostWindowId = index.Frontmost;
            if (_openWindows.Count == 0)
            {
                var fallback = index.Frontmost is { } frontmost
                    ? _windows.FirstOrDefault(window => window.Id == frontmost)
                    : null;
                fallback ??= _windows[0];
                SetOpen(fallback.Id, isOpen: true);
                _openWindows.Add(
                    fallback.Id,
                    CreateWindowHost(
                        fallback, _homeDirectory, seedIfEmpty: false, launchRestore: true));
            }
        }
        else
        {
            if (!RecoverOrphanedWindows(_homeDirectory)
                && !MigrateLegacy(_homeDirectory))
            {
                SeedFreshWindow(_homeDirectory);
            }
        }
        SaveIndex();

        // _stateDirectory is options.StateDir ?? PersistenceStore.DefaultDirectory, the same fallback
        // the pipe name has always been derived with.
        var socketPath = options.PipeName is null
            ? ControlResolve.SocketPath(options.StateDir, _stateDirectory)
            : options.SocketPath;
        PipeName = options.PipeName ?? ControlPipeName.Derive(socketPath!);
        SocketPath = ControlPipeName.AdvertisedSocketPath(PipeName, socketPath);
        _server = new ControlPipeServer(PipeName, DispatchAsync);
        Quick.CanShow = CanShowQuick;
        _autoHideInactiveSidebars = Settings.State.Snapshot.Settings.AutoHideSidebarInactiveWindows == true;
        lock (_sidebarGate)
            ReconcileInactiveSidebarsLocked();
        HookTempCleanupStartup = Task.Run(() => HookTempCleanup.Run(Path.GetTempPath(), DateTime.UtcNow));
        // Startup reinstalls the hooks when the setting is on, so an updated app points them at its own agtermctl.
        if (Settings.State.Snapshot.Settings.EffectiveResumeAgentSessions)
        {
            AgentResumeStartup = Task.Run(() =>
            {
                if (ApplyAgentResume(enabled: true) is { HasFailure: true } report)
                    System.Diagnostics.Trace.TraceWarning($"Agent resume hooks: {report.Describe()}");
            });
        }
        else
        {
            _appliedAgentResume = false;
        }
    }

    /// <summary>Whether to show the first-launch welcome now: true once, on a state directory no earlier launch
    /// used. The flag is saved before the welcome is shown, so Later or a failed install does not bring it back.</summary>
    public async Task<bool> ClaimWelcomeAsync()
    {
        if (Interlocked.Exchange(ref _welcomeDue, 0) == 0)
            return false;
        try
        {
            await Settings.UpdateCurrentAsync(
                settings => settings with { WelcomeShown = true }, SettingsApplyKind.Command).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceWarning($"The welcome flag was not saved: {ex.GetBaseException().Message}");
        }
        return true;
    }

    /// <summary>Completes when the temp directories that killed hooks left are removed.</summary>
    public Task HookTempCleanupStartup { get; }

    /// <summary>Completes when the startup refresh of the agent resume hooks is done.</summary>
    public Task AgentResumeStartup { get; } = Task.CompletedTask;

    /// <summary>The outcome of the last install or removal of the agent resume hooks; null before the first one.</summary>
    public AgentResumeReport? LastAgentResumeReport { get; private set; }

    // The state the hooks were last applied with; null after a failure, so the next apply retries.
    private bool? _appliedAgentResume;
    private readonly Lock _agentResumeGate = new();
    private readonly Func<string, string?> _agentEnvironment;

    private AgentResumeReport? ApplyAgentResume(bool enabled)
    {
        lock (_agentResumeGate)
        {
            if (_appliedAgentResume == enabled) return null;
            AgentResumeReport report;
            try
            {
                var toolPath = Path.Join(Path.GetDirectoryName(_installedExecutablePath), CliInstall.ToolFileName);
                report = AgentResumeInstaller.Apply(
                    AgentResumePaths.FromEnvironment(_homeDirectory, _agentEnvironment), enabled, toolPath,
                    AgentStatusBundle.Read(AgentResumeInstaller.WrapperName));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                report = new AgentResumeReport([], ex.Message);
            }
            LastAgentResumeReport = report;
            _appliedAgentResume = report.HasFailure ? null : enabled;
            return report;
        }
    }

    private Task ApplyApplicationSettingsAsync(SettingsSnapshot snapshot, SettingsApplyKind kind) => Task.Run(() =>
    {
        var resume = ApplyAgentResume(snapshot.Settings.EffectiveResumeAgentSessions);
        Hooks?.UseConfigDirectory(HooksConfigDirectory(snapshot.Settings));
        lock (_sidebarGate)
        {
            var enabled = snapshot.Settings.AutoHideSidebarInactiveWindows == true;
            var reconcile = enabled && (!_autoHideInactiveSidebars || kind == SettingsApplyKind.Reload);
            _autoHideInactiveSidebars = enabled;
            if (reconcile) ReconcileInactiveSidebarsLocked();
        }
        if (resume is { HasFailure: true }) throw new InvalidOperationException(resume.Describe());
    });

    public HeadlessQuickTerminal Quick { get; } = new();

    /// <summary>The saved browser store of --persistent URL pages, shared by every window. The page
    /// view builds a persistent page on the browser profile its Identifier names.</summary>
    public PersistentBrowserStore PersistentBrowser { get; }

    // a closing window still holds its pages until its store is gone
    private int CountPersistentPages()
    {
        LiveWindowHost[] windows;
        lock (_gate) windows = [.. _openWindows.Values, .. _closingWindows.Values];
        var count = 0;
        foreach (var window in windows)
            window.RunLocked(() => count += window.Store.PersistentHtmlOverlayCount());
        return count;
    }

    private async Task<ControlResponse> ClearBrowserAsync(ControlRequest request)
    {
        if (ControlDispatcher.RecentRefusal(request) is { } refusal) return refusal;
        return await PersistentBrowser.ClearAsync().ConfigureAwait(false) is { } failure
            ? new ControlResponse { Ok = false, Error = "browser.clear: " + failure }
            : new ControlResponse { Ok = true };
    }

    /// <summary>The app-wide hooks owner, shared by every window; null when no launcher was given.</summary>
    public AgTerm.Core.Hooks.HooksController? Hooks { get; }

    private string HooksConfigDirectory(AppSettings settings) => settings.ConfigDirectory ?? _stateDirectory;
    public event Action<Keymap>? KeymapReloaded;

    /// <summary>The attention list or what a pick from it may do can have changed: a status, a name, a
    /// cover, or the set of open windows. It can come under a window's lock on any thread, so a handler
    /// only queues work.</summary>
    public event Action? AttentionChanged;

    private bool CanShowQuick()
    {
        lock (_gate)
            return !_disposed && ActiveWindowIdLocked() is { } id
                && _openWindows[id].Pick.PendingModalError is null;
    }

    public void ConfigureQuickTerminal(LiveControlHostOptions options) =>
        _quickOptions = options;

    public Task NoteQuickUserActivityAsync() => Task.Run(() =>
    {
        LiveWindowHost? window;
        lock (_gate) window = !_disposed && ActiveWindowIdLocked() is { } id ? _openWindows[id] : null;
        window?.RunLocked(window.Store.NoteUserActivity);
    });

    public async Task ToggleQuickAsync(bool fromGlobalHotkey = false, CancellationToken cancellationToken = default)
    {
        Quick.Toggle(fromGlobalHotkey);
        if (Quick.Visible) await EnsureQuickSurfaceAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task EnsureQuickSurfaceAsync(CancellationToken cancellationToken = default)
    {
        var options = _quickOptions;
        if (options is null || !Quick.Visible) return;
        await _quickSurfaceGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _quickLifetime.Token);
        try
        {
            if (_disposed || !Quick.Visible || Quick.Surface is not null) return;
            LiveWindowHost? window;
            lock (_gate) window = ActiveWindowIdLocked() is { } id ? _openWindows[id] : null;
            var cwd = _homeDirectory;
            await Task.Run(() => window?.RunLocked(() =>
                cwd = window.Store.ActiveSession?.EffectiveCwd ?? _homeDirectory), lifetime.Token).ConfigureAwait(false);
            var request = new SurfaceOpenRequest(null, LiveSurfaceKind.Quick, new XtermSurfaceOptions
            {
                Argv = ShellIntegration.Inject([AgTerm.Terminal.ShellResolver.Resolve(options.DefaultShell)],
                    options.ShellIntegrationDirectory).ToArray(),
                Cwd = Directory.Exists(cwd) ? cwd : _homeDirectory,
                BaseFontSize = Settings.State.Snapshot.Settings.FontSize ?? options.BaseFontSize,
                ReadClipboard = options.ReadClipboard,
                LayoutConversionPair = () => Settings.State.Snapshot.Settings.EffectiveLayoutConversionPair(),
                LockedLayout = () => Settings.State.Snapshot.Settings.TerminalInputSource,
                ChildEnvironment = _ => SurfaceEnvironment.QuickTerminal(Guid.Empty, SocketPath),
            });
            var pending = options.OpenSurface(request, lifetime.Token);
            IHeadlessSurface surface;
            try { surface = await pending.WaitAsync(options.RealizeBudget, lifetime.Token).ConfigureAwait(false); }
            catch (Exception ex) when (ex is TimeoutException or OperationCanceledException)
            {
                lifetime.Cancel();
                _ = DiscardQuickSurfaceAsync(pending, options);
                throw;
            }
            bool accepted;
            lock (_gate)
            {
                accepted = !_disposed;
                if (accepted) Quick.Surface = surface;
            }
            if (!accepted)
            {
                surface.Teardown();
                return;
            }
            if (surface is XtermPaneSurface live)
            {
                live.Pane.Terminal.TerminalNotificationReceived += ObserveUnownedTerminalNotification;
                _ = ObserveQuickExitAsync(live, options);
            }
        }
        catch (Exception ex)
        {
            Quick.Hide();
            if (ex is not OperationCanceledException || !_disposed)
            {
                options.Log?.Invoke($"Quick terminal creation failed: {ex}");
                options.FailureReported?.Invoke(new("Quick terminal failed", ex.GetBaseException().Message));
            }
        }
        finally { _quickSurfaceGate.Release(); }
    }

    private static async Task DiscardQuickSurfaceAsync(Task<IHeadlessSurface> pending, LiveControlHostOptions options)
    {
        try { (await pending.ConfigureAwait(false)).Teardown(); }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            options.Log?.Invoke($"Discarding quick terminal failed: {ex}");
            options.FailureReported?.Invoke(new("Quick terminal cleanup failed", ex.GetBaseException().Message));
        }
    }

    private async Task ObserveQuickExitAsync(XtermPaneSurface surface, LiveControlHostOptions options)
    {
        try { await surface.Pane.Exited.ConfigureAwait(false); }
        catch (Exception ex)
        {
            options.Log?.Invoke($"Quick terminal exit failed: {ex}");
            options.FailureReported?.Invoke(new("Quick terminal failed", ex.GetBaseException().Message));
        }
        if (!ReferenceEquals(Quick.Surface, surface)) return;
        Quick.ShellExited();
        surface.Teardown();
    }

    public IReadOnlyList<LiveWindowEntry> Windows
    {
        get
        {
            lock (_gate) return _windows.ToArray();
        }
    }

    public Guid? FrontmostWindowId
    {
        get
        {
            lock (_gate) return _frontmostWindowId;
        }
        private set
        {
            lock (_gate) _frontmostWindowId = value;
        }
    }

    public Guid? ActiveWindowId
    {
        get
        {
            lock (_gate) return ActiveWindowIdLocked();
        }
    }

    public IReadOnlyList<Guid> LaunchWindowIds
    {
        get
        {
            lock (_gate)
            {
                var active = ActiveWindowIdLocked();
                return _windows
                    .Where(window => window.IsOpen)
                    .Select(window => window.Id)
                    .OrderBy(windowId => windowId == active ? 1 : 0)
                    .ToArray();
            }
        }
    }

    public ControlEventRing Ring { get; }
    public SettingsCoordinator Settings { get; }

    /// <summary>The run counts behind the title bar custom commands menu: one store for every window, so its
    /// lock covers each window's runner (upstream keeps one CustomCommandRunner per app).</summary>
    public CustomCommandUsageStore CustomCommandUsage { get; }

    /// <summary>The selection buffer every window and the quick terminal share; memory only.</summary>
    public SelectionBuffer SelectionBuffer { get; } = new();

    public IReadOnlyList<RecentClosedItem> RecentClosedItems => _recentClosedStore.Load();

    public string PipeName { get; }

    /// <summary>The socket path shells get as AGTERM_SOCKET, or null when none derives to
    /// <see cref="PipeName"/> (the AGTERM_CONTROL_SOCKET override).</summary>
    public string? SocketPath { get; }

    public bool IsListening => _server.IsListening;

    public async Task<bool> ReopenLatestRecentClosedAsync(
        Guid targetWindowId,
        CancellationToken cancellationToken = default)
    {
        await _recentClosedGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                lock (_gate)
                {
                    ObjectDisposedException.ThrowIf(_disposed, this);
                    if (!_openWindows.ContainsKey(targetWindowId)) return false;
                }

                var item = _recentClosedStore.Load().FirstOrDefault();
                return item is not null && ReopenRecentClosed(item, targetWindowId).Restored;
            }, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _recentClosedGate.Release();
        }
    }

    private readonly record struct RecentReopen(bool Restored, Guid Window, bool Complete);

    /// <summary>The open window where the session is a live row; a pending close does not count.</summary>
    private Guid? WindowShowingSession(Guid sessionId)
    {
        LiveWindowHost[] open;
        lock (_gate) open = _openWindows.Values.ToArray();
        return open.FirstOrDefault(host => host.CaptureSessionIds().Contains(sessionId))?.WindowId;
    }

    /// <summary>The entry that brings a companion's parent back, or null when the parent is open or
    /// the entry is no companion. <paramref name="orphaned"/> is set when there is no such entry
    /// either, so the companion has no row to go under.</summary>
    private RecentClosedItem? ClosedParentEntry(RecentClosedItem item, out bool orphaned)
    {
        orphaned = false;
        if (item.ParentSessionId is not { } parentId || WindowShowingSession(parentId) is not null) return null;
        var entry = _recentClosedStore.Load().FirstOrDefault(i => i.HoldsTopLevelSession(parentId));
        orphaned = entry is null;
        return entry;
    }

    /// <summary>Restore an entry into the window that should own it: the one already holding its
    /// session (live or kept by a pending close), else the one showing its parent, else the one
    /// holding its workspace, else <paramref name="requestedWindowId"/>. A companion's closed parent
    /// comes back first. A window never rebuilds a session another open window holds. The entry is
    /// consumed only when the restore placed every session. Call under
    /// <see cref="_recentClosedGate"/>.</summary>
    private RecentReopen ReopenRecentClosed(RecentClosedItem item, Guid requestedWindowId)
    {
        if (ClosedParentEntry(item, out var orphaned) is { } parentEntry)
            ReopenRecentClosed(parentEntry, requestedWindowId);
        if (orphaned) return new RecentReopen(false, requestedWindowId, false);

        Dictionary<Guid, LiveWindowHost> open;
        lock (_gate) open = new Dictionary<Guid, LiveWindowHost>(_openWindows);
        var held = new Dictionary<Guid, HashSet<Guid>>();
        var workspaces = new Dictionary<Guid, Guid[]>();
        foreach (var (id, host) in open)
        {
            HashSet<Guid> ids = [];
            host.RunLocked(() => ids = host.Store.HeldSessionIds());
            held[id] = ids;
            workspaces[id] = host.CaptureWorkspaceIds();
        }

        var entrySessionIds = item.Kind == RecentClosedKind.Session
            ? item.Session is { } session
                ? [session.Snapshot.Id, .. (session.Companions ?? []).Select(s => s.Id)]
                : Array.Empty<Guid>()
            : item.Workspace?.Snapshot.Sessions.Select(s => s.Id).ToArray() ?? Array.Empty<Guid>();
        Guid? entryWorkspaceId = item.Kind == RecentClosedKind.Session
            ? item.Session?.WorkspaceId
            : item.Workspace?.Snapshot.Id;

        // open windows in a stable order, so two holders resolve the same way each time
        var ordered = open.Keys.OrderBy(id => id == requestedWindowId ? 0 : 1).ThenBy(id => id).ToArray();
        var destination = ordered.Where(id => entrySessionIds.Any(held[id].Contains))
                .Select(id => (Guid?)id).FirstOrDefault()
            ?? (item.ParentSessionId is { } parentId ? WindowShowingSession(parentId) : null)
            ?? ordered.Where(id => entryWorkspaceId is { } w && workspaces[id].Contains(w))
                .Select(id => (Guid?)id).FirstOrDefault()
            ?? requestedWindowId;
        if (!open.TryGetValue(destination, out var window))
            return new RecentReopen(false, destination, false);

        var occupiedElsewhere = held.Where(pair => pair.Key != destination)
            .SelectMany(pair => pair.Value).ToHashSet();
        var outcome = RecentClosedRestore.Failed;
        window.RunLocked(() => outcome = window.Store.RestoreRecentClosed(item, occupiedElsewhere));
        if (!outcome.Restored) return new RecentReopen(false, destination, false);
        if (outcome.Complete) _recentClosedStore.Remove(item.Id);
        var stillListed = _recentClosedStore.Load().Any(i => i.Id == item.Id);
        return new RecentReopen(true, destination, !stillListed);
    }

    private async Task<ControlResponse> DispatchRecentAsync(
        ControlRequest request,
        CancellationToken cancellationToken)
    {
        if (request.Cmd != Command.RecentOpen && ControlDispatcher.RecentRefusal(request) is { } refusal)
            return refusal;
        await _recentClosedGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await Task.Run(() => request.Cmd switch
            {
                Command.RecentList => new ControlResponse
                {
                    Ok = true,
                    Result = new ControlResult
                    {
                        Recent = _recentClosedStore.Load().Select(ControlRecentItem.From).ToArray(),
                    },
                },
                Command.RecentClear => ClearRecentClosed(),
                _ => OpenRecentClosedCommand(request),
            }, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _recentClosedGate.Release();
        }
    }

    private ControlResponse ClearRecentClosed() =>
        _recentClosedStore.Clear()
            ? new ControlResponse { Ok = true }
            : new ControlResponse { Ok = false, Error = "could not clear recent items" };

    private ControlResponse OpenRecentClosedCommand(ControlRequest request)
    {
        var windowTarget = request.Args?.Window?.Trim();
        Guid requested;
        if (string.IsNullOrEmpty(windowTarget))
        {
            Guid? active;
            lock (_gate) active = ActiveWindowIdLocked();
            if (active is not { } activeId)
                return new ControlResponse { Ok = false, Error = "no open window" };
            requested = activeId;
        }
        else
        {
            var (windowId, error) = ResolveOpenWindow(windowTarget);
            if (error is not null) return error;
            requested = windowId!.Value;
        }

        var items = _recentClosedStore.Load();
        var target = request.Target?.Trim();
        var resolved = RecentClosedTarget.Resolve(string.IsNullOrEmpty(target) ? null : target, items);
        if (resolved.Error is { } resolveError)
            return new ControlResponse { Ok = false, Error = resolveError };
        var item = items.First(i => i.Id == resolved.Id);

        ClosedParentEntry(item, out var orphaned);
        if (orphaned)
            return new ControlResponse { Ok = false, Error = "parent session is not open or in Recent Closed" };
        var reopened = ReopenRecentClosed(item, requested);
        if (!reopened.Restored)
            return new ControlResponse { Ok = false, Error = $"could not reopen {item.Id.ToString("D").ToUpperInvariant()}" };
        return new ControlResponse
        {
            Ok = true,
            Result = new ControlResult
            {
                RecentOpen = new ControlRecentOpen
                {
                    Item = ControlRecentItem.From(item),
                    Window = reopened.Window.ToString("D").ToUpperInvariant(),
                    Complete = reopened.Complete,
                },
            },
        };
    }

    public void Start()
    {
        lock (_gate) ObjectDisposedException.ThrowIf(_disposed, this);
        _server.Start();
        bool first, announce;
        lock (_gate)
        {
            first = !_appLaunchSettled;
            _appLaunchSettled = true;
            announce = first && _server.IsBound;
        }
        // Loaded before app.launched, so a hook on that kind is already there when it fires. The
        // first start loads them even when the pipe did not bind; app.launched waits for a bind
        // and is settled by that first start either way (upstream emitAppLaunched(ready:)).
        if (first) Hooks?.Reload();
        if (announce) Ring.Append(new ControlEventDraft { Kind = ControlEventKind.AppLaunched });
    }

    private bool _appLaunchSettled;

    public async Task<ControlResponse> SetThemeAsync(
        ControlArgs args,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(args);
        return await DispatchAppGlobalAsync(
            new ControlRequest { Cmd = Command.ThemeSet, Args = args },
            cancellationToken).ConfigureAwait(false)
            ?? new ControlResponse { Ok = false, Error = "no such window: active" };
    }

    /// <summary>Sends keymap.reload to every window, the way the palette's Reload Keymap row
    /// does, so it gets the same answer agtermctl would.</summary>
    public async Task<ControlResponse> ReloadKeymapAsync(CancellationToken cancellationToken = default) =>
        await DispatchAppGlobalAsync(new ControlRequest { Cmd = Command.KeymapReload }, cancellationToken)
            .ConfigureAwait(false)
        ?? new ControlResponse { Ok = false, Error = "no such window: active" };

    /// <summary>Sends hooks.reload once, to the active window: the hooks are app-wide, so the
    /// per-window loop of the keymap reload would reload them once per window.</summary>
    public async Task<ControlResponse> ReloadHooksAsync(CancellationToken cancellationToken = default) =>
        await DispatchActiveWindowAdapterAsync(new ControlRequest { Cmd = Command.HooksReload }, cancellationToken)
            .ConfigureAwait(false)
        ?? new ControlResponse { Ok = false, Error = "no such window: active" };

    /// <summary>Sends config.reload to every window, the way the palette's Reload Config row
    /// does, so it gets the same answer agtermctl would.</summary>
    public async Task<ControlResponse> ReloadConfigAsync(CancellationToken cancellationToken = default) =>
        await DispatchAppGlobalAsync(new ControlRequest { Cmd = Command.ConfigReload }, cancellationToken)
            .ConfigureAwait(false)
        ?? new ControlResponse { Ok = false, Error = "no such window: active" };

    /// <summary>Sends workspace.theme to one window, the way its sidebar's theme palette saves, so
    /// the palette gets the same answer and errors agtermctl would.</summary>
    public async Task<ControlResponse> SetWorkspaceThemeAsync(
        Guid windowId,
        Guid workspaceId,
        string? themeName,
        CancellationToken cancellationToken = default) =>
        await DispatchAsync(
            new ControlRequest
            {
                Cmd = Command.WorkspaceTheme,
                Target = workspaceId.ToString("D"),
                Args = new ControlArgs { Name = themeName, Window = windowId.ToString("D") },
            },
            cancellationToken).ConfigureAwait(false)
        ?? new ControlResponse { Ok = false, Error = "no such window: active" };

    /// <summary>Sends workspace.icon to one window, the way its sidebar's icon palette saves, so the
    /// palette gets the same answer and errors agtermctl would.</summary>
    public async Task<ControlResponse> SetWorkspaceIconAsync(
        Guid windowId,
        Guid workspaceId,
        string? iconName,
        CancellationToken cancellationToken = default) =>
        await DispatchAsync(
            new ControlRequest
            {
                Cmd = Command.WorkspaceIcon,
                Target = workspaceId.ToString("D"),
                Args = new ControlArgs { Name = iconName, Window = windowId.ToString("D") },
            },
            cancellationToken).ConfigureAwait(false)
        ?? new ControlResponse { Ok = false, Error = "no such window: active" };

    public Task<ControlResponse> CreateWindowAsync(
        string? name = null,
        CancellationToken cancellationToken = default) =>
        _windowController is null
            ? Task.FromResult(new ControlResponse
            {
                Ok = false,
                Error = HeadlessControlActions.WindowManagementUnavailable,
            })
            : NewWindowAsync(name, minimized: false, cancellationToken);

    public ControlResponse RenameWindow(Guid windowId, string name) =>
        RenameWindow(windowId.ToString("D"), name);

    public Task<ControlResponse> DeleteWindowAsync(
        Guid windowId,
        CancellationToken cancellationToken = default) =>
        _windowController is null
            ? Task.FromResult(new ControlResponse
            {
                Ok = false,
                Error = HeadlessControlActions.WindowManagementUnavailable,
            })
            : DeleteWindowAsync(windowId.ToString("D"), cancellationToken);

    public Task<ControlResponse> SelectWindowAsync(
        Guid windowId,
        CancellationToken cancellationToken = default) =>
        _windowController is null
            ? Task.FromResult(new ControlResponse
            {
                Ok = false,
                Error = HeadlessControlActions.WindowManagementUnavailable,
            })
            : SelectWindowAsync(windowId.ToString("D"), cancellationToken);

    /// <summary>The sessions a delete of this window ends, whether it is open or closed.</summary>
    public int SessionCount(Guid windowId)
    {
        LiveWindowHost? window;
        lock (_gate) _openWindows.TryGetValue(windowId, out window);
        return (window?.CaptureSessionIds() ?? LoadWindowSessionIds(windowId)).Length;
    }

    public LiveWindowHost GetOpenWindow(Guid windowId)
    {
        lock (_gate)
        {
            return _openWindows.TryGetValue(windowId, out var window)
                ? window
                : throw new KeyNotFoundException($"window is not open: {windowId:D}");
        }
    }

    public LiveControlHost AttachWindow(Guid windowId, LiveControlHostOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        LiveWindowHost window;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_attachments.ContainsKey(windowId) || !_attachingWindows.Add(windowId))
                throw new InvalidOperationException($"window is already attached: {windowId:D}");
            if (!_openWindows.TryGetValue(windowId, out window!))
            {
                _attachingWindows.Remove(windowId);
                throw new KeyNotFoundException($"window is not open: {windowId:D}");
            }
        }

        LiveControlHost? attached = null;
        try
        {
            attached = new LiveControlHost(
                options with
                {
                    StateDir = options.StateDir ?? _stateDirectory,
                    PipeName = PipeName,
                    SocketPath = SocketPath,
                    WindowName = window.WindowName,
                    QuickTerminal = Quick,
                    TerminalNotificationLimiter = _terminalNotificationLimiter,
                    RestoreDenylist = _restoreDenylist,
                },
                window,
                PipeName);
            attached.Actions.RestoresRunningCommands = RestoresRunningCommands;
            lock (_gate)
            {
                if (_disposed || !_openWindows.ContainsKey(windowId))
                    throw new InvalidOperationException($"window closed while attaching: {windowId:D}");
                _attachments.Add(windowId, attached);
                _attachingWindows.Remove(windowId);
            }
            return attached;
        }
        catch
        {
            lock (_gate) _attachingWindows.Remove(windowId);
            attached?.Dispose();
            throw;
        }
    }

    private bool RestoresRunningCommands() => Settings.State.Snapshot.Settings.RestoreRunningCommand == true;

    public void ReportAcceptedPane(Guid windowId, string? paneId)
    {
        lock (_gate)
        {
            if (!_disposed && _openWindows.TryGetValue(windowId, out var window))
                window.AcceptedPaneId = paneId;
        }
    }

    internal void ObserveUnownedTerminalNotification(TerminalOscReport report)
    {
        if (!report.Oversized &&
            TerminalOscNotification.Parse(report.Identifier, report.Data, out _) is { } notification)
            _terminalNotificationLimiter.Allow(notification);
    }

    /// <summary>One attention step for the GUI chords (upstream stepAttention). With
    /// attentionNavigationAcrossWindows on it scans every open window, skipping those under terminal zoom,
    /// the dashboard, a pick or a question; otherwise only the source window. The target window is raised
    /// first, and its blocked pane is revealed. Returns the landing, or null when nothing stops.</summary>
    public async Task<(Guid WindowId, Guid SessionId)?> StepAttentionAsync(
        Guid sourceWindowId, bool forward, CancellationToken cancellationToken = default)
    {
        var target = await Task.Run(() =>
        {
            LiveWindowHost[] windows;
            lock (_gate)
            {
                if (_disposed || !_openWindows.TryGetValue(sourceWindowId, out var sourceHost)) return null;
                windows = _windows.Where(entry => entry.IsOpen)
                    .Select(entry => _openWindows.GetValueOrDefault(entry.Id))
                    .Where(host => host is not null).Select(host => host!).ToArray();
                if (!windows.Contains(sourceHost)) windows = windows.Append(sourceHost).ToArray();
            }
            var source = windows.First(host => host.WindowId == sourceWindowId);
            var across = false;
            Guid? selected = null;
            source.RunLocked(() =>
            {
                source.Store.NoteUserActivity();
                across = source.Store.AttentionNavigationAcrossWindows;
                selected = source.Store.SelectedSessionId;
            });
            var snapshot = new List<AttentionWindow>();
            foreach (var host in windows)
            {
                if (!across && host != source) continue;
                host.RunLocked(() => snapshot.Add(new AttentionWindow(
                    host.WindowId,
                    Eligible: host.AttentionSelectable,
                    host.Store.NavigableSessions
                        .Select(session => new AttentionCandidate(session.Id, host.Store.StopsAttentionNavigation(session)))
                        .ToList())));
            }
            return AttentionNavigator.Step(snapshot, sourceWindowId, selected, forward);
        }, cancellationToken).ConfigureAwait(false);
        if (target is not { } landing)
        {
            await RevealActiveAttentionAsync(sourceWindowId, cancellationToken).ConfigureAwait(false);
            return null;
        }

        // the snapshot is a beat old: the target window may have closed or gone under a cover since
        if (landing.WindowId != sourceWindowId && !await CanSelectAttentionAsync(landing, cancellationToken).ConfigureAwait(false))
            return null;
        return await LandOnAttentionAsync(sourceWindowId, landing, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The non-idle sessions of every open window (upstream attentionAcrossWindows).</summary>
    public Task<AttentionSnapshot> ReadAttentionAsync(CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        LiveWindowHost[] windows;
        lock (_gate)
        {
            if (_disposed) return AttentionSnapshot.Empty;
            windows = _windows.Where(entry => entry.IsOpen)
                .Select(entry => _openWindows.GetValueOrDefault(entry.Id))
                .Where(host => host is not null).Select(host => host!).ToArray();
        }
        var rows = new List<AttentionWindowRows>();
        var indicators = new Dictionary<Guid, AgentIndicator>();
        var selectable = new HashSet<Guid>();
        foreach (var host in windows)
        {
            host.RunLocked(() =>
            {
                rows.Add(new AttentionWindowRows(host.WindowId, host.WindowName, host.Store.AttentionRows()));
                var open = host.AttentionSelectable;
                foreach (var session in host.Store.Workspaces.SelectMany(workspace => workspace.Sessions))
                {
                    indicators[session.Id] = session.AgentIndicator;
                    if (open) selectable.Add(session.Id);
                }
            });
        }
        return new AttentionSnapshot(AttentionList.Across(rows), indicators, selectable);
    }, cancellationToken);

    /// <summary>A pick from the attention list (upstream selectAttention): raises the owning window when
    /// it is not the source, selects the session there and reveals the pane that needs attention. Returns
    /// null and changes nothing when the window closed or is under a cover, or the session is gone.</summary>
    public async Task<(Guid WindowId, Guid SessionId)?> SelectAttentionAsync(
        Guid sourceWindowId, Guid windowId, Guid sessionId, CancellationToken cancellationToken = default)
    {
        var landing = (windowId, sessionId);
        return await CanSelectAttentionAsync(landing, cancellationToken).ConfigureAwait(false)
            ? await LandOnAttentionAsync(sourceWindowId, landing, cancellationToken).ConfigureAwait(false)
            : null;
    }

    private async Task<(Guid WindowId, Guid SessionId)?> LandOnAttentionAsync(
        Guid sourceWindowId, (Guid WindowId, Guid SessionId) landing, CancellationToken cancellationToken)
    {
        if (landing.WindowId != sourceWindowId)
        {
            if (_windowController is null) return null;
            var response = await SelectWindowAsync(landing.WindowId.ToString("D"), cancellationToken).ConfigureAwait(false);
            if (response.Error == QuittingError) return null;
            if (!response.Ok) throw new InvalidOperationException(response.Error);
        }
        LiveWindowHost window;
        LiveControlHost? attachment;
        lock (_gate)
        {
            if (_disposed || !_openWindows.TryGetValue(landing.WindowId, out window!)) return null;
            _attachments.TryGetValue(landing.WindowId, out attachment);
        }
        var selectedTarget = false;
        if (attachment is not null)
            selectedTarget = await attachment.SelectAttentionSessionAsync(landing.SessionId, cancellationToken).ConfigureAwait(false);
        else
            await Task.Run(() => window.RunLocked(() =>
                selectedTarget = LiveControlHost.SelectAttentionSession(window.Store, landing.SessionId)),
                cancellationToken).ConfigureAwait(false);
        return selectedTarget ? landing : null;
    }

    private Task<bool> CanSelectAttentionAsync((Guid WindowId, Guid SessionId) landing, CancellationToken cancellationToken)
    {
        LiveWindowHost? window;
        lock (_gate)
            if (_disposed || !_openWindows.TryGetValue(landing.WindowId, out window)) return Task.FromResult(false);
        return Task.Run(() =>
        {
            var eligible = false;
            window.RunLocked(() => eligible = window.AttentionSelectable && window.Store.SessionWithId(landing.SessionId) is not null);
            return eligible;
        }, cancellationToken);
    }

    private async Task RevealActiveAttentionAsync(Guid windowId, CancellationToken cancellationToken)
    {
        LiveWindowHost? window;
        LiveControlHost? attachment;
        lock (_gate)
        {
            if (_disposed || !_openWindows.TryGetValue(windowId, out window)) return;
            _attachments.TryGetValue(windowId, out attachment);
        }
        if (attachment is not null)
            await attachment.RevealActiveAttentionAsync(cancellationToken).ConfigureAwait(false);
        else
            await Task.Run(() => window.RunLocked(() => LiveControlHost.RevealActiveAttention(window.Store)),
                cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> RevealNotificationAsync(
        LiveNotificationTarget target, CancellationToken cancellationToken = default)
    {
        var destination = await Task.Run(() =>
        {
            LiveWindowHost[] windows;
            lock (_gate)
            {
                if (_disposed) return (Guid?)null;
                windows = _openWindows.Values.ToArray();
            }
            foreach (var candidate in windows)
            {
                var ownsSession = false;
                candidate.RunLocked(() => ownsSession = candidate.Store.SessionWithId(target.SessionId) is not null);
                if (ownsSession) return candidate.WindowId;
            }
            lock (_gate)
                return !_disposed && _windows.Any(entry => entry.Id == target.WindowId)
                    ? target.WindowId : (Guid?)null;
        }, cancellationToken).ConfigureAwait(false);
        if (destination is not { } windowId || _windowController is null)
            return false;
        var response = await SelectWindowAsync(windowId.ToString("D"), cancellationToken).ConfigureAwait(false);
        if (response.Error == QuittingError)
            return false;
        if (!response.Ok)
            throw new InvalidOperationException(response.Error);
        LiveWindowHost window;
        LiveControlHost? attachment;
        lock (_gate)
        {
            if (_disposed || !_openWindows.TryGetValue(windowId, out window!)) return false;
            _attachments.TryGetValue(windowId, out attachment);
        }
        if (attachment is not null)
            return await attachment.RevealNotificationAsync(target, cancellationToken).ConfigureAwait(false);
        var revealed = false;
        await Task.Run(() => window.RunLocked(() =>
            revealed = LiveControlHost.SelectNotificationSession(window.Store, window.Actions, target)),
            cancellationToken).ConfigureAwait(false);
        return revealed;
    }

    public Task ReportActivatedAsync(Guid windowId)
    {
        LiveWindowHost window;
        string? acceptedPaneId;
        lock (_gate)
        {
            if (_disposed || !_openWindows.TryGetValue(windowId, out window!))
                return Task.CompletedTask;

            if (_frontmostWindowId != windowId)
            {
                _frontmostWindowId = windowId;
                SaveIndexLocked();
            }
            acceptedPaneId = window.AcceptedPaneId;
        }
        return Task.Run(() =>
        {
            lock (_sidebarGate)
                ReconcileInactiveSidebarsLocked();
            window.RunLocked(() =>
            {
                // The accepted layout may change while this callback waits for the store gate.
                if (acceptedPaneId is null || window.AcceptedPaneId != acceptedPaneId)
                    return;
                var session = window.Store.Workspaces.SelectMany(workspace => workspace.Sessions)
                    .FirstOrDefault(candidate => candidate.Surface?.PaneToken == acceptedPaneId
                        || candidate.SplitSurface?.PaneToken == acceptedPaneId);
                if (session is { UnseenCount: > 0 })
                    window.Store.ClearUnseen(session.Id);
            });
        });
    }

    private void ReconcileInactiveSidebarsLocked()
    {
        LiveWindowHost[] windows;
        Guid active;
        lock (_gate)
        {
            if (_disposed || !_autoHideInactiveSidebars || ActiveWindowIdLocked() is not { } id) return;
            active = id;
            windows = _openWindows.Values.ToArray();
        }
        foreach (var window in windows)
            window.RunLocked(() => window.Store.SetSidebarVisible(window.WindowId == active));
    }

    /// <summary>Windows-only quit. The windows then close as usual, but windows.json stays as it is now,
    /// so the next launch opens all of them again: neither the closes nor the activations Windows raises
    /// between them may reach it.</summary>
    /// <summary>The open windows and their sessions: what a quit ends (upstream openCounts).</summary>
    public (int Windows, int Sessions) OpenCounts()
    {
        LiveWindowHost[] windows;
        lock (_gate) windows = _openWindows.Values.ToArray();
        var sessions = 0;
        foreach (var window in windows)
            window.RunLocked(() => sessions += window.Store.Workspaces.Sum(workspace => workspace.Sessions.Count));
        return (windows.Length, sessions);
    }

    public bool IsQuitting
    {
        get { lock (_gate) return _quitting; }
    }

    private static ControlResponse QuittingRefusal() => new() { Ok = false, Error = QuittingError };

    public void BeginQuit()
    {
        FlushTreeEvents();
        lock (_gate)
        {
            if (_disposed || _quitting) return;
            SaveIndexLocked();
            _quitting = true;
        }
    }

    public async Task CloseWindowAsync(
        Guid windowId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        LiveWindowHost window;
        LiveControlHost? attachment;
        lock (_gate)
        {
            if (_disposed || !_openWindows.Remove(windowId, out window!))
                return;

            _picks.Unregister(windowId);
            window.StopDispatching();
            _closingWindows.Add(windowId, window);
            _attachments.Remove(windowId, out attachment);
            SetOpen(windowId, isOpen: false);
            // upstream 8fe39334: the last window closed stays frontmost, the next launch opens it
            if (_frontmostWindowId == windowId && ActiveWindowIdLocked() is { } next)
                _frontmostWindowId = next;
            SaveIndexLocked();
        }

        AttentionChanged?.Invoke();
        if (ActiveWindowId is null) Quick.Hide();
        try
        {
            await window.WaitForDispatchQuiescenceAsync().ConfigureAwait(false);
            window.RunLocked(window.Store.CancelAllAsks);
            window.RunLocked(window.Store.CloseAllHuds);
            window.RunLocked(window.Store.ClearAllInfos);
            // a closed window's panes end; their mail must not reach the panes a reopen starts
            window.RunLocked(window.Store.DisposeAllMailboxes);
            // upstream's quit closes no session: they all come back at the next launch
            if (!_quitting)
                EmitWindowLifecycleEvents(
                    windowId,
                    window.CaptureLifecycleSessions(),
                    ControlEventKind.SessionClosed);
            if (attachment is not null)
                await attachment.ShutdownAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            window.Save();
            FlushTreeEvents(windowId);
            lock (_gate) _closingWindows.Remove(windowId);
        }
    }

    public void Dispose()
    {
        LiveControlHost[] attachments;
        LiveWindowHost[] windows;
        Guid[] windowIds;
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            attachments = _attachments.Values.ToArray();
            windows = _openWindows.Values.ToArray();
            windowIds = _openWindows.Keys.ToArray();
            foreach (var window in windows) window.StopDispatching();
            _attachments.Clear();
            _attachingWindows.Clear();
        }

        // Unregister closes each controller as well as cancelling it, so a pick.open already in flight fails.
        foreach (var windowId in windowIds) _picks.Unregister(windowId);
        foreach (var window in windows)
        {
            window.RunLocked(window.Store.CancelAllAsks);
            // a closed window's store is never shown again; a live auto-hide or info expiry must not fire into it
            window.RunLocked(window.Store.CloseAllHuds);
            window.RunLocked(window.Store.ClearAllInfos);
        }
        _server.Stop();
        _quickLifetime.Cancel();
        Quick.Hide();
        Quick.Surface?.Teardown();
        Quick.Surface = null;
        foreach (var attachment in attachments) attachment.Dispose();
        foreach (var window in windows) window.Save();
        SaveIndex();
        FlushTreeEvents();
        Hooks?.Dispose();
    }

    /// <summary>
    /// Runs an HTML page's request through the pipe's dispatch (upstream HtmlOverlayRegistry.dispatch).
    /// It runs off the caller's thread, as a pipe request does, so a command that waits on the UI thread
    /// does not wait on itself, and the seam the pipe declines is declined here with the same words.
    /// </summary>
    public async Task<ControlResponse> DispatchPageRequestAsync(ControlRequest request) =>
        await Task.Run(() => DispatchAsync(request, CancellationToken.None)).ConfigureAwait(false)
        ?? new ControlResponse { Ok = false, Error = ControlPipeServer.DeclinedSeamError };

    private async Task<ControlResponse?> DispatchAsync(
        ControlRequest request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // a pane may restart itself: the caller dies with the old shell, and the new one must still open
        if (request.Cmd == Command.SessionRestart)
            cancellationToken = CancellationToken.None;
        if (request.Cmd == Command.Version)
            return AppVersion();
        if (request.Cmd is Command.Quick or Command.QuickType or Command.QuickText
            || request.Cmd is Command.SurfaceZoom or Command.SurfaceCursor && request.Target?.Trim() == "quick")
        {
            LiveWindowHost? active;
            lock (_gate) active = ActiveWindowIdLocked() is { } id ? _openWindows[id] : null;
            if (active is null)
                return new ControlResponse { Ok = false, Error = request.Cmd is Command.SurfaceZoom or Command.SurfaceCursor
                    ? "surface not available: quick" : "no open window" };
            if (request.Cmd is Command.QuickType or Command.QuickText or Command.SurfaceCursor && Quick.Visible)
                await EnsureQuickSurfaceAsync(cancellationToken).ConfigureAwait(false);
            var result = await active.DispatchAsync(request with
            {
                Args = request.Args is { } args ? args with { Window = null } : null,
            }, cancellationToken).ConfigureAwait(false);
            if (result?.Ok == true && request.Cmd == Command.Quick && Quick.Visible)
                await EnsureQuickSurfaceAsync(cancellationToken).ConfigureAwait(false);
            return result;
        }
        if (request.Cmd == Command.SessionStatus)
        {
            var (_, rejection) = ControlDispatcher.ParseSessionStatus(request);
            if (rejection is not null) return rejection;
            if (request.Args?.Sound is { Length: > 0 } sound && _soundCatalog.Resolve(sound) is null)
                return new ControlResponse { Ok = false, Error = _soundCatalog.UnknownSoundError(sound) };
        }
        // refused before a window is picked, so a missing or partial --window is not answered as a routing
        // error; the canonical id is what a "no such window" answer then echoes
        if (request.Cmd == Command.SessionCloseChecked)
        {
            var (checkedClose, rejection) = ControlDispatcher.ParseCheckedClose(request);
            if (checkedClose is null) return rejection;
            request = request with
            {
                Args = request.Args! with { Window = checkedClose.Window.ToString("D").ToUpperInvariant() },
            };
        }
        // app-global, and run outside every window lock: the clearer waits on the UI thread
        if (request.Cmd == Command.BrowserClear)
            return await ClearBrowserAsync(request).ConfigureAwait(false);
        if (request.Cmd is Command.HooksReload or Command.HooksList)
            return await DispatchActiveWindowAdapterAsync(request, cancellationToken).ConfigureAwait(false);
        // the mode is a setting: the active window takes it and its owner saves it, and the settings
        // reload hands it to every other window
        if (request.Cmd == Command.BrowserLinks)
            return ControlDispatcher.RecentRefusal(request)
                ?? await DispatchActiveWindowAdapterAsync(request, cancellationToken).ConfigureAwait(false);
        if (request.Cmd is Command.RecentList or Command.RecentOpen or Command.RecentClear)
            return await DispatchRecentAsync(request, cancellationToken).ConfigureAwait(false);
        if (request.Cmd is Command.MsgSend or Command.MsgRead or Command.MsgAck)
            return Messages.Dispatch(request);
        if (request.Cmd == Command.WindowList)
            return await ListWindowsAsync(cancellationToken).ConfigureAwait(false);
        if (request.Cmd == Command.WindowNew && _windowController is not null)
            return await NewWindowAsync(
                request.Args?.Name,
                request.Args?.Minimized ?? false,
                cancellationToken).ConfigureAwait(false);
        if (request.Cmd == Command.WindowSelect && _windowController is not null)
            return await SelectWindowAsync(request.Target, cancellationToken).ConfigureAwait(false);
        if (request.Cmd == Command.WindowGo && _windowController is not null)
            return await GoWindowAsync(request.Args?.To, cancellationToken).ConfigureAwait(false);
        if (request.Cmd == Command.WindowClose && _windowController is not null)
            return await CloseWindowCommandAsync(request.Target, cancellationToken).ConfigureAwait(false);
        if (request.Cmd == Command.WindowRename && _windowController is not null)
            return RenameWindow(request.Target, request.Args?.Name);
        if (request.Cmd == Command.WindowDelete && _windowController is not null)
            return await DeleteWindowAsync(request.Target, cancellationToken).ConfigureAwait(false);
        if (request.Cmd == Command.WindowResize && _windowController is not null)
            return await ResizeWindowAsync(request, cancellationToken).ConfigureAwait(false);
        if (request.Cmd == Command.WindowMove && _windowController is not null)
            return await MoveWindowAsync(request, cancellationToken).ConfigureAwait(false);
        if (request.Cmd == Command.WindowZoom && _windowController is not null)
            return await ToggleWindowZoomAsync(request.Target, cancellationToken).ConfigureAwait(false);
        if (request.Cmd == Command.WindowFullscreen && _windowController is not null)
            return await ToggleWindowFullscreenAsync(request.Target, cancellationToken).ConfigureAwait(false);
        if (request.Cmd == Command.WindowMinimize && _windowController is not null)
            return await MinimizeWindowAsync(request, cancellationToken).ConfigureAwait(false);
        if (IsWindowCommand(request.Cmd))
            return await DispatchActiveWindowAdapterAsync(request, cancellationToken).ConfigureAwait(false);
        if (IsAppGlobalMutation(request.Cmd))
            return await DispatchAppGlobalAsync(request, cancellationToken).ConfigureAwait(false);

        // pick.result/pick.cancel follow the pick id across every window and past a window's close, so a
        // frontmost change while a CLI polls cannot orphan its pick
        if (request.Cmd is Command.PickResult or Command.PickCancel && request.Target is { } pickId)
            return RoutePickLookup(request.Cmd, pickId, request.Args?.Window);
        // ask ids are global: a lookup follows the id to its owner window, open or closed, so a
        // frontmost change while a CLI polls cannot orphan the question
        if (request.Cmd == Command.AskResult && request.Target is { } askId)
            return RouteAskResult(askId, request.Args?.Window);
        if (request.Cmd == Command.AskCancel && request.Target is { } cancelId)
            return await RouteAskCancelAsync(request, cancelId, cancellationToken).ConfigureAwait(false);
        // page outcomes are kept by page id for the whole process, so a CLI blocked on a page reads the
        // answer after the page's window is gone
        if (request.Cmd == Command.SessionOverlayResult && request.Args?.Page is { } pageId)
            return HtmlPageOutcomes.Shared.Response(pageId);

        var target = request.Args?.Window?.Trim();
        LiveWindowEntry[] entries;
        Dictionary<Guid, LiveWindowHost> openWindows;
        Guid? activeWindowId;
        lock (_gate)
        {
            entries = _windows.ToArray();
            openWindows = new Dictionary<Guid, LiveWindowHost>(_openWindows);
            activeWindowId = ActiveWindowIdLocked();
        }
        Guid windowId;
        if (string.IsNullOrEmpty(target))
        {
            if (activeWindowId is not { } active)
                return new ControlResponse
                {
                    Ok = false,
                    Error = request.Cmd is Command.PickOpen or Command.AskOpen ? "no open window" : "no such window: active",
                };
            windowId = active;
        }
        else
        {
            var resolution = ControlResolve.Resolve(
                target,
                entries.Select(window => window.Id).ToArray(),
                activeWindowId);
            if (resolution.Kind != TargetResolution.Outcome.Resolved)
                return new ControlResponse
                {
                    Ok = false,
                    Error = ControlResolve.ErrorMessage("window", target, resolution),
                };
            windowId = resolution.Id;
        }

        if (string.IsNullOrEmpty(target)
            && TakesSurfaceTarget(request)
            && request.Target?.Trim() is { Length: > 0 } surfaceTarget
            && surfaceTarget != "active")
        {
            // A surface id routes by its session, as upstream resolveSurfaceOwner does; a malformed
            // one falls through to the active window's "invalid surface" answer.
            if (TerminalSurfaceId.FromRawValue(surfaceTarget) is { } surfaceId)
            {
                var owner = entries
                    .Where(entry => entry.IsOpen)
                    .Select(entry => openWindows[entry.Id])
                    .FirstOrDefault(host => host.CaptureSessionIds().Contains(surfaceId.SessionId));
                if (owner is null)
                    return new ControlResponse { Ok = false, Error = $"no such surface: {surfaceId.RawValue}" };
                windowId = owner.WindowId;
            }
        }
        else if (string.IsNullOrEmpty(target)
            && UsesSingleSessionTarget(request.Cmd)
            && request.Target is { } sessionTarget
            && sessionTarget != "active")
        {
            var owners = entries
                .Where(entry => entry.IsOpen)
                .Select(entry => (Entry: entry, Host: openWindows[entry.Id]))
                .SelectMany(pair => pair.Host.CaptureSessionIds()
                    .Select(sessionId => (pair.Host, SessionId: sessionId)))
                .ToArray();
            var resolution = ControlResolve.Resolve(
                sessionTarget,
                owners.Select(owner => owner.SessionId).ToArray(),
                active: null);
            if (resolution.Kind != TargetResolution.Outcome.Resolved)
                return new ControlResponse
                {
                    Ok = false,
                    Error = ControlResolve.ErrorMessage("session", sessionTarget, resolution),
                };
            windowId = owners.First(owner => owner.SessionId == resolution.Id).Host.WindowId;
        }
        else if (string.IsNullOrEmpty(target)
            && request.Cmd is Command.SessionClose or Command.SessionMove
            && request.Args?.Targets is [var firstTarget, ..]
            && firstTarget != "active")
        {
            var owners = entries
                .Where(entry => entry.IsOpen)
                .Select(entry => (Entry: entry, Host: openWindows[entry.Id]))
                .SelectMany(pair => pair.Host.CaptureSessionIds()
                    .Select(sessionId => (pair.Host, SessionId: sessionId)))
                .ToArray();
            var resolution = ControlResolve.Resolve(
                firstTarget,
                owners.Select(owner => owner.SessionId).ToArray(),
                active: null);
            if (resolution.Kind != TargetResolution.Outcome.Resolved)
                return new ControlResponse
                {
                    Ok = false,
                    Error = ControlResolve.ErrorMessage("session", firstTarget, resolution),
                };
            windowId = owners.First(owner => owner.SessionId == resolution.Id).Host.WindowId;
        }
        else if (string.IsNullOrEmpty(target)
            && request.Cmd == Command.Dashboard
            && request.Args?.Close != true
            && request.Args?.Mru != true
            && request.Args?.Targets is [var rawDashboardTarget, ..]
            && DashboardTarget.Parse(rawDashboardTarget) is { Head: var dashboardTarget }
            && dashboardTarget != "active")
        {
            // A pane ref routes by its session; a malformed one falls through to the dispatcher's
            // grammar error in the active window.
            var owners = entries
                .Where(entry => entry.IsOpen)
                .Select(entry => (Entry: entry, Host: openWindows[entry.Id]))
                .SelectMany(pair => pair.Host.CaptureSessionIds()
                    .Select(sessionId => (pair.Host, SessionId: sessionId)))
                .ToArray();
            var resolution = ControlResolve.Resolve(
                dashboardTarget,
                owners.Select(owner => owner.SessionId).ToArray(),
                active: null);
            if (resolution.Kind != TargetResolution.Outcome.Resolved)
                return new ControlResponse
                {
                    Ok = false,
                    Error = ControlResolve.ErrorMessage("session", dashboardTarget, resolution),
                };
            windowId = owners.First(owner => owner.SessionId == resolution.Id).Host.WindowId;
        }
        else if (string.IsNullOrEmpty(target)
            && UsesWorkspaceTarget(request.Cmd)
            && request.Target is { } workspaceTarget
            && workspaceTarget != "active"
            && workspaceTarget != ControlWorkspaceNode.RootTarget)
        {
            var owners = entries
                .Where(entry => entry.IsOpen)
                .Select(entry => (Entry: entry, Host: openWindows[entry.Id]))
                .SelectMany(pair => pair.Host.CaptureWorkspaceIds()
                    .Select(workspaceId => (pair.Host, WorkspaceId: workspaceId)))
                .ToArray();
            var resolution = ControlResolve.Resolve(
                workspaceTarget,
                owners.Select(owner => owner.WorkspaceId).ToArray(),
                active: null);
            if (resolution.Kind != TargetResolution.Outcome.Resolved)
                return new ControlResponse
                {
                    Ok = false,
                    Error = ControlResolve.ErrorMessage("workspace", workspaceTarget, resolution),
                };
            windowId = owners.First(owner => owner.WorkspaceId == resolution.Id).Host.WindowId;
        }

        if (!openWindows.TryGetValue(windowId, out var window))
            return new ControlResponse
            {
                Ok = false,
                Error = "window not open — window.select it first",
            };
        var response = await window.DispatchAsync(request, cancellationToken).ConfigureAwait(false);
        if (request.Cmd is Command.PickOpen or Command.AskOpen && window.Pick.ModalPending)
            Quick.Hide();
        if (request.Cmd is Command.PickOpen or Command.AskOpen && request.Args?.Follow == true && response?.Ok == true
            && _windowController is not null)
        {
            try
            {
                await _windowController.ActivateWindowAsync(windowId, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The modal is open and the client needs its id, like window.select with a refused activation.
            }
            await ReportActivatedAsync(windowId).ConfigureAwait(false);
        }
        return response;
    }

    /// <summary>A pick or ask lookup's --window: any known window, open or closed, so a retained
    /// result of a closed window stays readable.</summary>
    private ControlResponse? ResolveLookupWindow(string? window, out Guid? windowId)
    {
        windowId = null;
        var selector = window?.Trim();
        if (string.IsNullOrEmpty(selector)) return null;
        LiveWindowEntry[] entries;
        Guid? active;
        lock (_gate)
        {
            entries = _windows.ToArray();
            active = ActiveWindowIdLocked();
        }
        var resolution = ControlResolve.Resolve(selector, entries.Select(entry => entry.Id).ToArray(), active);
        if (resolution.Kind != TargetResolution.Outcome.Resolved)
            return new ControlResponse { Ok = false, Error = ControlResolve.ErrorMessage("window", selector, resolution) };
        windowId = resolution.Id;
        return null;
    }

    private ControlResponse RoutePickLookup(Command command, string pickId, string? window)
    {
        if (ResolveLookupWindow(window, out var windowId) is { } error) return error;
        return command == Command.PickResult ? _picks.Result(pickId, windowId) : _picks.Cancel(pickId, windowId);
    }

    private ControlResponse RouteAskResult(string askId, string? window) =>
        ResolveLookupWindow(window, out var windowId) ?? _picks.Asks.Result(askId, windowId);

    /// <summary>A pending question lives under its owner window's model lock, so the cancel runs
    /// in that window, not in the frontmost one.</summary>
    private async Task<ControlResponse?> RouteAskCancelAsync(ControlRequest request, string askId, CancellationToken cancellationToken)
    {
        if (ResolveLookupWindow(request.Args?.Window, out var windowId) is { } error) return error;
        if (_picks.Asks.Find(askId) is not { } found || (windowId is { } wanted && found.WindowId != wanted))
            return AskRegistry.Unknown(askId);
        if (found.LiveOwner is null) return new ControlResponse { Ok = true };
        LiveWindowHost? owner;
        lock (_gate) _openWindows.TryGetValue(found.WindowId, out owner);
        // a window mid-close has left the open set or stopped dispatching, but its close cancels the
        // question: the caller asked for exactly that outcome
        if (owner is null) return new ControlResponse { Ok = true };
        var routed = request with { Args = (request.Args ?? new ControlArgs()) with { Window = null } };
        var response = await owner.DispatchAsync(routed, cancellationToken).ConfigureAwait(false);
        return response is { Ok: false, Error: LiveWindowHost.WindowNotOpenError }
            ? new ControlResponse { Ok = true }
            : response;
    }

    private async Task<ControlResponse> NewWindowAsync(
        string? requestedName,
        bool minimized,
        CancellationToken cancellationToken)
    {
        Guid windowId;
        LiveWindowHost window;
        Guid? previousFrontmost;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_quitting) return QuittingRefusal();
            previousFrontmost = _frontmostWindowId;
            windowId = Guid.NewGuid();
            var cleaned = requestedName is null
                ? null
                : Session.TrimmedOrNull(TerminalText.Sanitized(requestedName));
            var name = cleaned ?? $"window {_windows.Count + 1}";
            var entry = new LiveWindowEntry(windowId, name, IsOpen: true);
            _windows.Add(entry);
            window = CreateWindowHost(
                entry, _homeDirectory, seedIfEmpty: true, launchRestore: false);
            _openWindows.Add(windowId, window);
            _frontmostWindowId = windowId;
            SaveIndexLocked();
        }

        AttentionChanged?.Invoke();
        try
        {
            await _windowController!.OpenWindowAsync(windowId, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await RollbackFailedOpenAsync(
                windowId,
                window,
                removeEntry: true,
                previousFrontmost).ConfigureAwait(false);
            throw;
        }
        EmitWindowLifecycleEvents(
            windowId,
            window.CaptureLifecycleSessions(),
            ControlEventKind.SessionCreated);
        if (minimized)
            await ParkAsync(windowId, cancellationToken).ConfigureAwait(false);
        return new ControlResponse
        {
            Ok = true,
            Result = new ControlResult
            {
                Id = windowId.ToString("D").ToUpperInvariant(),
            },
        };
    }

    // a window that did not minimize is still on screen and keeps frontmost
    private async Task ParkAsync(Guid windowId, CancellationToken cancellationToken)
    {
        var result = await _windowController!.MinimizeWindowAsync(
            windowId,
            ControlToggleMode.On,
            cancellationToken).ConfigureAwait(false);
        if (result.Status == LiveWindowMinimizeStatus.Applied)
            await HandOffFrontmostAsync(windowId, cancellationToken).ConfigureAwait(false);
    }

    private async Task<ControlResponse> SelectWindowAsync(
        string? target,
        CancellationToken cancellationToken)
    {
        Guid windowId;
        bool wasOpen;
        Guid? previousFrontmost;
        LiveWindowHost? reopenedWindow = null;
        lock (_gate)
        {
            var resolution = ResolveWindowLocked(target);
            if (resolution.Error is not null)
                return resolution.Error;

            var entry = resolution.Entry!;
            windowId = entry.Id;
            previousFrontmost = _frontmostWindowId;
            wasOpen = _openWindows.ContainsKey(windowId);
            if (!wasOpen)
            {
                if (_quitting) return QuittingRefusal();
                SetOpen(windowId, isOpen: true);
                reopenedWindow = CreateWindowHost(
                    entry,
                    _homeDirectory,
                    seedIfEmpty: false,
                    launchRestore: false);
                _openWindows.Add(
                    windowId,
                    reopenedWindow);
                SaveIndexLocked();
            }
        }

        if (wasOpen)
            await _windowController!.ActivateWindowAsync(windowId, cancellationToken).ConfigureAwait(false);
        else
        {
            AttentionChanged?.Invoke();
            try
            {
                await _windowController!.OpenWindowAsync(windowId, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                await RollbackFailedOpenAsync(
                    windowId,
                    reopenedWindow!,
                    removeEntry: false,
                    previousFrontmost).ConfigureAwait(false);
                throw;
            }
            EmitWindowLifecycleEvents(
                windowId,
                reopenedWindow!.CaptureLifecycleSessions(),
                ControlEventKind.SessionCreated);
        }
        // The OS may refuse to activate a window for a background caller, and then no Activated event
        // arrives. The control reply promises the window is frontmost, so take it here.
        await ReportActivatedAsync(windowId).ConfigureAwait(false);
        return OkWindowId(windowId);
    }

    private ControlResponse AppVersion() => new()
    {
        Ok = true,
        Result = AppIdentity.Result(
            AppIdentity.Running(typeof(LiveApplicationHost).Assembly),
            AppIdentity.Installed(_installedExecutablePath)),
    };

    private async Task<ControlResponse> GoWindowAsync(string? to, CancellationToken cancellationToken)
    {
        if (WorkspaceNavigations.FromWire(to) is not { } direction)
            return new ControlResponse { Ok = false, Error = "window.go requires --to next|prev" };

        Guid? source;
        lock (_gate)
            source = ActiveWindowIdLocked();
        return source is { } sourceId &&
               await StepWindowAsync(sourceId, direction, cancellationToken).ConfigureAwait(false) is { } windowId
            ? OkWindowId(windowId)
            : new ControlResponse { Ok = false, Error = "no other open window to navigate to" };
    }

    /// <summary>Activates the next or previous open window in library order, counted from the source window,
    /// and returns its id. Null when no other window is open.</summary>
    public async Task<Guid?> StepWindowAsync(
        Guid sourceWindowId,
        WorkspaceNavigation direction,
        CancellationToken cancellationToken = default)
    {
        Guid windowId;
        lock (_gate)
        {
            var open = _windows.Where(entry => entry.IsOpen).Select(entry => entry.Id).ToList();
            var current = open.IndexOf(sourceWindowId);
            if (open.Count < 2 || current < 0)
                return null;
            var step = direction == WorkspaceNavigation.Next ? 1 : -1;
            windowId = open[(current + step + open.Count) % open.Count];
        }

        await _windowController!.ActivateWindowAsync(windowId, cancellationToken).ConfigureAwait(false);
        await ReportActivatedAsync(windowId).ConfigureAwait(false);
        return windowId;
    }

    private async Task<ControlResponse> CloseWindowCommandAsync(
        string? target,
        CancellationToken cancellationToken)
    {
        Guid windowId;
        bool isOpen;
        lock (_gate)
        {
            var resolution = ResolveWindowLocked(target);
            if (resolution.Error is not null)
                return resolution.Error;
            windowId = resolution.Entry!.Id;
            isOpen = _openWindows.ContainsKey(windowId);
        }

        if (isOpen)
            await _windowController!.CloseWindowAsync(windowId, cancellationToken).ConfigureAwait(false);
        return OkWindowId(windowId);
    }

    private ControlResponse RenameWindow(string? target, string? requestedName)
    {
        var name = string.IsNullOrWhiteSpace(requestedName) ? null : requestedName.Trim();
        if (name is null)
        {
            return new ControlResponse
            {
                Ok = false,
                Error = "window.rename requires a name",
            };
        }

        var cleaned = Session.TrimmedOrNull(TerminalText.Sanitized(name));
        Guid windowId;
        LiveWindowHost? openWindow;
        lock (_gate)
        {
            var resolution = ResolveWindowLocked(target);
            if (resolution.Error is not null)
                return resolution.Error;
            if (_quitting) return QuittingRefusal();

            windowId = resolution.Entry!.Id;
            if (cleaned is null)
                return OkWindowId(windowId);
            name = cleaned;
            var index = _windows.FindIndex(window => window.Id == windowId);
            if (_windows[index].Name == name)
                return OkWindowId(windowId);
            _windows[index] = _windows[index] with { Name = name };
            _openWindows.TryGetValue(windowId, out openWindow);
            SaveIndexLocked();
        }
        openWindow?.Rename(name);
        AttentionChanged?.Invoke();
        EmitTreeChanged(windowId);
        return OkWindowId(windowId);
    }

    private async Task RollbackFailedOpenAsync(
        Guid windowId,
        LiveWindowHost window,
        bool removeEntry,
        Guid? previousFrontmost)
    {
        LiveControlHost? attachment;
        _picks.Unregister(windowId);
        window.StopDispatching();
        lock (_gate)
        {
            _openWindows.Remove(windowId);
            _attachments.Remove(windowId, out attachment);
            _attachingWindows.Remove(windowId);
            if (removeEntry)
                _windows.RemoveAll(entry => entry.Id == windowId);
            else
                SetOpen(windowId, isOpen: false);
            _frontmostWindowId = previousFrontmost is { } previous
                && _openWindows.ContainsKey(previous)
                    ? previous
                    : ActiveWindowIdLocked();
            SaveIndexLocked();
        }

        AttentionChanged?.Invoke();
        await window.WaitForDispatchQuiescenceAsync().ConfigureAwait(false);
        window.RunLocked(window.Store.CancelAllAsks);
        window.RunLocked(window.Store.CloseAllHuds);
        window.RunLocked(window.Store.ClearAllInfos);
        if (attachment is not null)
            await attachment.ShutdownAsync(CancellationToken.None).ConfigureAwait(false);
        window.CancelPendingSave();
        if (removeEntry)
            File.Delete(WindowSnapshotPath(windowId));
    }

    private async Task<ControlResponse> DeleteWindowAsync(
        string? target,
        CancellationToken cancellationToken)
    {
        Guid windowId;
        bool isOpen;
        LiveWindowHost? loadedWindow;
        lock (_gate)
        {
            var resolution = ResolveWindowLocked(target);
            if (resolution.Error is not null)
                return resolution.Error;
            if (_quitting) return QuittingRefusal();
            if (_windows.Count == 1)
            {
                return new ControlResponse
                {
                    Ok = false,
                    Error = "cannot delete last window",
                };
            }
            windowId = resolution.Entry!.Id;
            isOpen = _openWindows.TryGetValue(windowId, out loadedWindow);
        }
        var sessionIds = loadedWindow?.CaptureSessionIds()
            ?? LoadWindowSessionIds(windowId);

        if (isOpen)
        {
            await _windowController!.CloseWindowAsync(windowId, cancellationToken).ConfigureAwait(false);
            await CloseWindowAsync(windowId, cancellationToken).ConfigureAwait(false);
        }
        loadedWindow?.CancelPendingSave();

        lock (_gate)
        {
            // a quit that started while the window closed froze an index that still lists it
            if (_quitting) return QuittingRefusal();
            var index = _windows.FindIndex(window => window.Id == windowId);
            if (index >= 0)
                _windows.RemoveAt(index);
            if (_frontmostWindowId == windowId)
                _frontmostWindowId = ActiveWindowIdLocked();
            SaveIndexLocked();
        }

        File.Delete(WindowSnapshotPath(windowId));
        foreach (var sessionId in sessionIds)
        {
            WatermarkStorage.RemoveRenderedText(sessionId, _stateDirectory);
            ScrollbackStorage.Remove(sessionId, _stateDirectory);
        }
        if (!isOpen)
            EmitTreeChanged(windowId);
        FlushTreeEvents(windowId);
        return OkWindowId(windowId);
    }

    private Guid[] LoadWindowSessionIds(Guid windowId) =>
        new PersistenceStore(
            Path.Combine(_stateDirectory, "windows"),
            $"{windowId:D}.json")
            .Load()
            .Workspaces
            .SelectMany(workspace => workspace.Sessions)
            .Select(session => session.Id)
            .ToArray();

    private string WindowSnapshotPath(Guid windowId) =>
        Path.Combine(_stateDirectory, "windows", $"{windowId:D}.json");

    private void EmitWindowLifecycleEvents(
        Guid windowId,
        IReadOnlyList<LiveWindowSessionEvent> sessions,
        ControlEventKind kind)
    {
        var window = windowId.ToString("D").ToUpperInvariant();
        foreach (var session in sessions)
        {
            Ring.Append(new ControlEventDraft
            {
                Kind = kind,
                Window = window,
                Workspace = session.WorkspaceId.ToString("D").ToUpperInvariant(),
                Session = session.SessionId.ToString("D").ToUpperInvariant(),
                Payload = new ControlEventPayload { Name = session.Name },
            });
        }
        EmitTreeChanged(windowId);
    }

    private void EmitTreeChanged(Guid windowId)
    {
        if (_quitting) return;
        lock (_treeEventGate)
        {
            if (_treeEventTimers.Remove(windowId, out var previous)) previous.Dispose();
            ITimer? timer = null;
            timer = _treeEventTimeProvider.CreateTimer(_ =>
            {
                lock (_treeEventGate)
                {
                    // A disposed timer may already have queued its callback before a reschedule.
                    if (_treeEventTimers.TryGetValue(windowId, out var pending) && pending == timer)
                        FlushTreeEvents(windowId);
                }
            }, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            _treeEventTimers.Add(windowId, timer);
            timer.Change(TimeSpan.FromMilliseconds(100), Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>Synchronously publishes pending invalidations, including deleted windows.</summary>
    public void FlushTreeEvents()
    {
        lock (_treeEventGate)
        {
            foreach (var windowId in _treeEventTimers.Keys.ToArray())
                FlushTreeEvents(windowId);
        }
    }

    private void FlushTreeEvents(Guid windowId)
    {
        lock (_treeEventGate)
        {
            if (!_treeEventTimers.Remove(windowId, out var timer)) return;
            timer.Dispose();
            Ring.Append(new ControlEventDraft
            {
                Kind = ControlEventKind.TreeChanged,
                Window = windowId.ToString("D").ToUpperInvariant(),
            });
        }
    }

    private async Task<ControlResponse> ResizeWindowAsync(
        ControlRequest request,
        CancellationToken cancellationToken)
    {
        if (request.Args?.Width is not { } width || request.Args?.Height is not { } height
            || width <= 0 || height <= 0)
        {
            return new ControlResponse
            {
                Ok = false,
                Error = "window.resize requires positive width and height",
            };
        }

        var resolution = ResolveOpenWindow(request.Target);
        if (resolution.Error is not null)
            return resolution.Error;
        var windowId = resolution.WindowId!.Value;
        var size = await _windowController!.ResizeWindowAsync(
            windowId,
            width,
            height,
            cancellationToken).ConfigureAwait(false);
        if (size is null)
        {
            return new ControlResponse
            {
                Ok = false,
                Error = "window not open — window.select it first",
            };
        }
        return new ControlResponse
        {
            Ok = true,
            Result = new ControlResult
            {
                Id = windowId.ToString("D").ToUpperInvariant(),
                Width = size.Width,
                Height = size.Height,
            },
        };
    }

    private async Task<ControlResponse> MoveWindowAsync(
        ControlRequest request,
        CancellationToken cancellationToken)
    {
        if (request.Args?.X is not { } x || request.Args?.Y is not { } y)
        {
            return new ControlResponse
            {
                Ok = false,
                Error = "window.move requires x and y",
            };
        }

        if (request.Args.Display is { } display)
        {
            var displayCount = await _windowController!.GetDisplayCountAsync(cancellationToken)
                .ConfigureAwait(false);
            if (display < 0 || display >= displayCount)
            {
                return new ControlResponse
                {
                    Ok = false,
                    Error = $"display {display} out of range (have {displayCount})",
                };
            }
        }

        var resolution = ResolveOpenWindow(request.Target);
        if (resolution.Error is not null)
            return resolution.Error;
        var windowId = resolution.WindowId!.Value;
        var moved = await _windowController!.MoveWindowAsync(
            windowId,
            x,
            y,
            request.Args.Display,
            cancellationToken).ConfigureAwait(false);
        if (!moved.Applied)
        {
            return new ControlResponse
            {
                Ok = false,
                Error = $"display {request.Args.Display} out of range (have {moved.DisplayCount})",
            };
        }
        return OkWindowId(windowId);
    }

    private async Task<ControlResponse> ToggleWindowZoomAsync(
        string? target,
        CancellationToken cancellationToken)
    {
        var resolution = ResolveOpenWindow(target);
        if (resolution.Error is not null)
            return resolution.Error;
        var windowId = resolution.WindowId!.Value;
        await _windowController!.ToggleZoomAsync(windowId, cancellationToken).ConfigureAwait(false);
        return OkWindowId(windowId);
    }

    private async Task<ControlResponse> ToggleWindowFullscreenAsync(
        string? target,
        CancellationToken cancellationToken)
    {
        var resolution = ResolveOpenWindow(target);
        if (resolution.Error is not null)
            return resolution.Error;
        var windowId = resolution.WindowId!.Value;
        await _windowController!.ToggleFullscreenAsync(windowId, cancellationToken).ConfigureAwait(false);
        return OkWindowId(windowId);
    }

    private async Task<ControlResponse> MinimizeWindowAsync(
        ControlRequest request,
        CancellationToken cancellationToken)
    {
        if (ControlToggleModes.Parse(request.Args?.Mode) is not { } mode)
        {
            return new ControlResponse
            {
                Ok = false,
                Error = $"invalid window minimize mode: {request.Args?.Mode ?? "toggle"}",
            };
        }
        var resolution = ResolveOpenWindow(request.Target);
        if (resolution.Error is not null)
            return resolution.Error;
        var windowId = resolution.WindowId!.Value;
        var result = await _windowController!.MinimizeWindowAsync(windowId, mode, cancellationToken)
            .ConfigureAwait(false);
        switch (result.Status)
        {
            case LiveWindowMinimizeStatus.NotOpen:
                return new ControlResponse { Ok = false, Error = LiveWindowHost.WindowNotOpenError };
            case LiveWindowMinimizeStatus.FullScreen:
                return new ControlResponse
                {
                    Ok = false,
                    Error = "cannot minimize a full-screen window — window.fullscreen it first",
                };
        }
        if (result.Minimized)
            await HandOffFrontmostAsync(windowId, cancellationToken).ConfigureAwait(false);
        return OkWindowId(windowId);
    }

    // A minimized window keeps its store, so untargeted commands would keep routing into the taskbar.
    // Windows activates another window on a minimize, and its Activated event already moved frontmost;
    // a script running in the background gets no such event. With nothing visible, frontmost stays put.
    private async Task HandOffFrontmostAsync(Guid windowId, CancellationToken cancellationToken)
    {
        Guid[] candidates;
        lock (_gate)
        {
            if (_disposed || ActiveWindowIdLocked() != windowId)
                return;
            candidates = _windows
                .Where(entry => entry.Id != windowId && _openWindows.ContainsKey(entry.Id))
                .Select(entry => entry.Id)
                .ToArray();
        }
        foreach (var candidate in candidates)
        {
            var presentation = await _windowController!.CaptureWindowAsync(candidate, cancellationToken)
                .ConfigureAwait(false);
            if (presentation is { Minimized: true })
                continue;
            await TakeFrontmostAsync(candidate).ConfigureAwait(false);
            return;
        }
    }

    // the control half of an activation: no unseen clearing, since the window was not raised
    private Task TakeFrontmostAsync(Guid windowId)
    {
        lock (_gate)
        {
            if (_disposed || !_openWindows.ContainsKey(windowId) || _frontmostWindowId == windowId)
                return Task.CompletedTask;
            _frontmostWindowId = windowId;
            SaveIndexLocked();
        }
        return Task.Run(() =>
        {
            lock (_sidebarGate)
                ReconcileInactiveSidebarsLocked();
        });
    }

    private async Task<ControlResponse> ListWindowsAsync(CancellationToken cancellationToken)
    {
        LiveWindowEntry[] entries;
        Dictionary<Guid, LiveWindowHost> openWindows;
        Guid? activeWindowId;
        lock (_gate)
        {
            entries = _windows.ToArray();
            openWindows = new Dictionary<Guid, LiveWindowHost>(_openWindows);
            activeWindowId = ActiveWindowIdLocked();
        }

        var windows = new List<ControlWindowNode>(entries.Length);
        foreach (var entry in entries)
        {
            var isOpen = openWindows.TryGetValue(entry.Id, out var window);
            var state = isOpen ? window!.CaptureWindowListState() : default;
            var presentation = isOpen && _windowController is not null
                ? await _windowController.CaptureWindowAsync(entry.Id, cancellationToken)
                    .ConfigureAwait(false)
                : null;
            windows.Add(new ControlWindowNode
            {
                Id = entry.Id.ToString("D").ToUpperInvariant(),
                Name = entry.Name,
                Open = isOpen,
                Active = isOpen && entry.Id == activeWindowId,
                AutoFollowMs = isOpen ? state.AutoFollowMs : null,
                SidebarVisible = isOpen ? state.SidebarVisible : null,
                Geometry = presentation?.Geometry,
                Fullscreen = presentation?.Fullscreen,
                Zoomed = presentation?.Zoomed,
                Minimized = presentation?.Minimized,
            });
        }
        return new ControlResponse
        {
            Ok = true,
            Result = new ControlResult { Windows = windows.ToArray() },
        };
    }

    private async Task<ControlResponse?> DispatchActiveWindowAdapterAsync(
        ControlRequest request,
        CancellationToken cancellationToken)
    {
        LiveWindowHost? window;
        lock (_gate)
        {
            window = ActiveWindowIdLocked() is { } active
                && _openWindows.TryGetValue(active, out var activeWindow)
                    ? activeWindow
                    : null;
        }
        if (window is null)
        {
            return new ControlResponse
            {
                Ok = false,
                Error = "no such window: active",
            };
        }
        return await window.DispatchAsync(request, cancellationToken).ConfigureAwait(false);
    }

    private (LiveWindowEntry? Entry, ControlResponse? Error) ResolveWindowLocked(string? target)
    {
        var normalized = target is null ? "active" : target.Trim();
        var resolution = ControlResolve.Resolve(
            normalized,
            _windows.Select(window => window.Id).ToArray(),
            ActiveWindowIdLocked());
        if (resolution.Kind != TargetResolution.Outcome.Resolved)
        {
            return (null, new ControlResponse
            {
                Ok = false,
                Error = ControlResolve.ErrorMessage("window", normalized, resolution),
            });
        }
        return (_windows.First(window => window.Id == resolution.Id), null);
    }

    private (Guid? WindowId, ControlResponse? Error) ResolveOpenWindow(string? target)
    {
        lock (_gate)
        {
            var resolution = ResolveWindowLocked(target);
            if (resolution.Error is not null)
                return (null, resolution.Error);
            var windowId = resolution.Entry!.Id;
            if (!_openWindows.ContainsKey(windowId))
            {
                return (null, new ControlResponse
                {
                    Ok = false,
                    Error = "window not open — window.select it first",
                });
            }
            return (windowId, null);
        }
    }

    private static ControlResponse OkWindowId(Guid windowId) => new()
    {
        Ok = true,
        Result = new ControlResult
        {
            Id = windowId.ToString("D").ToUpperInvariant(),
        },
    };

    private async Task<ControlResponse?> DispatchAppGlobalAsync(
        ControlRequest request,
        CancellationToken cancellationToken)
    {
        LiveWindowHost[] windows;
        lock (_gate)
        {
            var activeWindowId = ActiveWindowIdLocked();
            windows = _windows
                .Where(entry => entry.IsOpen)
                .Select(entry => _openWindows[entry.Id])
                .OrderBy(window => window.WindowId == activeWindowId ? 0 : 1)
                .ToArray();
        }
        if (request.Cmd == Command.ConfigReload && Settings.HasSubscribers && windows.Length > 0)
        {
            _ = ReloadSettingsAsync();
            ResetSessionFontSizes(cancellationToken);
            return new ControlResponse { Ok = true, Result = new ControlResult { Count = 0 } };
        }
        if (request.Cmd is Command.RestoreCapture or Command.RestoreClear)
            return await DispatchRestoreCommandsAsync(windows, request, cancellationToken).ConfigureAwait(false);
        ControlResponse? firstResponse = null;
        foreach (var window in windows)
        {
            var response = await window.DispatchAsync(request, cancellationToken).ConfigureAwait(false);
            firstResponse ??= response;
            if (response is { Ok: false })
                return response;
        }
        if (request.Cmd == Command.ConfigReload)
            ResetSessionFontSizes(cancellationToken);
        if (request.Cmd == Command.KeymapReload && windows.Length > 0)
            KeymapReloaded?.Invoke(windows[0].Actions.LoadKeymap());
        return firstResponse ?? new ControlResponse
        {
            Ok = false,
            Error = "no such window: active",
        };
    }

    /// <summary>restore.capture and restore.clear reach every window even when one of them cannot save,
    /// and answer once for all of them.</summary>
    private async Task<ControlResponse> DispatchRestoreCommandsAsync(
        LiveWindowHost[] windows, ControlRequest request, CancellationToken cancellationToken)
    {
        var captured = 0;
        var saved = true;
        ControlResponse? refusal = null;
        var answered = false;
        foreach (var window in windows)
        {
            window.Actions.RestoresRunningCommands = RestoresRunningCommands;
            var response = await window.DispatchAsync(request, cancellationToken).ConfigureAwait(false);
            // a window that is closing captures its panes by itself
            if (response is null or { Error: LiveWindowHost.WindowNotOpenError })
            {
                refusal ??= response;
                continue;
            }
            if (request.Cmd == Command.RestoreCapture && response.Result?.Count is null) return response;
            answered = true;
            captured += response.Result?.Count ?? 0;
            saved &= response.Ok;
        }
        if (!answered)
            return refusal ?? new ControlResponse { Ok = false, Error = "no such window: active" };
        if (request.Cmd == Command.RestoreClear) return HeadlessControlActions.ClearAnswer(saved);
        var answer = HeadlessControlActions.CaptureAnswer(captured, saved);
        return answer.Ok ? answer : answer with { Result = null };
    }

    private async Task ReloadSettingsAsync()
    {
        try { await Settings.ReloadAsync().ConfigureAwait(false); }
        catch (Exception ex)
        {
            // The coordinator also publishes the failure to each window and the Settings UI.
            System.Diagnostics.Trace.TraceError($"Settings reload failed: {ex}");
        }
    }

    internal static bool IsAppGlobalMutation(Command command) => command is
        Command.KeymapReload
        or Command.ConfigReload
        or Command.ThemeSet
        or Command.RestoreClear
        or Command.RestoreCapture;

    internal static bool IsWindowCommand(Command command) => command is
        Command.WindowNew
        or Command.WindowList
        or Command.WindowSelect
        or Command.WindowClose
        or Command.WindowRename
        or Command.WindowDelete
        or Command.WindowResize
        or Command.WindowMove
        or Command.WindowZoom
        or Command.WindowFullscreen
        or Command.WindowMinimize
        or Command.WindowGo;

    private static bool TakesSurfaceTarget(ControlRequest request) =>
        request.Cmd == Command.SurfaceZoom
        || request.Cmd == Command.SurfaceCursor && request.Args?.PaneId is not { Length: > 0 };

    internal static bool UsesSingleSessionTarget(Command command) => command is
        Command.SessionDuplicate
        or Command.SessionCompanionNew
        or Command.SessionCompanionPage
        or Command.SessionCompanionDuplicate
        or Command.SessionCollapse
        or Command.SessionExpand
        or Command.KeymapRun
        or Command.AskOpen
        or Command.SessionHudOpen
        or Command.SessionHudUpdate
        or Command.SessionHudClose
        or Command.SessionSelect
        or Command.SessionClose
        or Command.SessionRename
        or Command.SessionReveal
        or Command.SessionMove
        or Command.SessionFlag
        or Command.SessionContext
        or Command.SessionInfo
        or Command.SessionSeen
        or Command.SessionStatus
        or Command.SessionTint
        or Command.SessionRestore
        or Command.SessionRestart
        or Command.SessionSplit
        or Command.SessionSplitClose
        or Command.SessionSwap
        or Command.SessionScratch
        or Command.SessionFocus
        or Command.SessionResize
        or Command.SurfaceZoom
        or Command.SurfaceCursor
        or Command.SessionType
        or Command.SessionCopy
        or Command.SessionPaste
        or Command.SessionSelectAll
        or Command.SessionSearch
        or Command.SessionOverlayOpen
        or Command.SessionOverlayClose
        or Command.SessionOverlayResize
        or Command.SessionOverlayResult
        or Command.SessionOverlaySubmit
        or Command.SessionOverlayCopy
        or Command.SessionOverlayText
        or Command.SessionOverlayHide
        or Command.SessionOverlayShow
        or Command.SessionOverlayToggle
        or Command.SessionOverlayReload
        or Command.SessionOverlayNavigate
        or Command.SessionBackground
        or Command.SessionText
        or Command.FontInc
        or Command.FontDec
        or Command.FontReset
        or Command.Notify;

    internal static bool UsesWorkspaceTarget(Command command) => command is
        Command.WorkspaceSelect
        or Command.WorkspaceRename
        or Command.WorkspaceDelete
        or Command.WorkspaceMove
        or Command.WorkspaceFocus
        or Command.WorkspaceCollapse
        or Command.WorkspaceExpand
        or Command.WorkspaceTint
        or Command.WorkspaceTheme
        or Command.WorkspaceIcon
        or Command.WorkspaceFlag;

    private void ResetSessionFontSizes(CancellationToken cancellationToken)
    {
        LiveWindowHost[] loadedWindows;
        Guid[] unloadedWindowIds;
        lock (_gate)
        {
            loadedWindows = _openWindows.Values
                .Concat(_closingWindows.Values)
                .Distinct()
                .ToArray();
            unloadedWindowIds = _windows
                .Where(entry => !entry.IsOpen && !_closingWindows.ContainsKey(entry.Id))
                .Select(entry => entry.Id)
                .ToArray();
        }

        foreach (var window in loadedWindows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            window.ResetSessionFontSizes();
        }
        foreach (var windowId in unloadedWindowIds)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ResetPersistedSessionFontSizes(windowId);
        }
    }

    private void ResetPersistedSessionFontSizes(Guid windowId)
    {
        var persistence = new PersistenceStore(
            Path.Combine(_stateDirectory, "windows"),
            $"{windowId:D}.json");
        var snapshot = persistence.Load();
        var changed = false;
        var workspaces = snapshot.Workspaces.Select(workspace => workspace with
        {
            Sessions = workspace.Sessions.Select(session =>
            {
                if (session.FontSize is null)
                    return session;
                changed = true;
                return session with { FontSize = null };
            }).ToArray(),
        }).ToArray();
        if (changed)
            persistence.Save(snapshot with { Workspaces = workspaces });
    }

    private LiveWindowHost CreateWindowHost(
        LiveWindowEntry entry,
        string homeDirectory,
        bool seedIfEmpty,
        bool launchRestore) =>
        new(
            entry.Id,
            entry.Name,
            _stateDirectory,
            homeDirectory,
            Ring,
            _recentClosedStore,
            seedIfEmpty,
            launchRestore,
            _picks,
            EmitTreeChanged,
            Quick,
            Hooks,
            Settings.State.Snapshot.Settings.EffectiveFlaggedViewLayout,
            PersistentBrowser,
            () => AttentionChanged?.Invoke());

    private void SetOpen(Guid windowId, bool isOpen)
    {
        var index = _windows.FindIndex(window => window.Id == windowId);
        if (index >= 0) _windows[index] = _windows[index] with { IsOpen = isOpen };
    }

    private Guid? ActiveWindowIdLocked() =>
        _frontmostWindowId is { } frontmost && _openWindows.ContainsKey(frontmost)
            ? frontmost
            : _windows.FirstOrDefault(window => window.IsOpen)?.Id;

    private bool RecoverOrphanedWindows(string homeDirectory)
    {
        var windowsDirectory = Path.Combine(_stateDirectory, "windows");
        if (!Directory.Exists(windowsDirectory))
            return false;

        var windowIds = Directory.EnumerateFiles(windowsDirectory, "*.json")
            .OrderBy(Path.GetFileName, StringComparer.Ordinal)
            .Select(path => Guid.TryParse(Path.GetFileNameWithoutExtension(path), out var id)
                ? id
                : (Guid?)null)
            .Where(id => id.HasValue)
            .Select(id => id!.Value)
            .Distinct()
            .ToArray();
        if (windowIds.Length == 0)
            return false;

        for (var index = 0; index < windowIds.Length; index++)
        {
            var entry = new LiveWindowEntry(
                windowIds[index],
                $"window {index + 1}",
                IsOpen: true);
            _windows.Add(entry);
            _openWindows.Add(
                entry.Id,
                CreateWindowHost(
                    entry, homeDirectory, seedIfEmpty: false, launchRestore: true));
        }
        FrontmostWindowId = _windows[0].Id;
        return true;
    }

    private bool MigrateLegacy(string homeDirectory)
    {
        var snapshot = new PersistenceStore(_stateDirectory).Load();
        if (snapshot.Workspaces.Length == 0)
            return false;

        var windowId = Guid.NewGuid();
        new PersistenceStore(
            Path.Combine(_stateDirectory, "windows"),
            $"{windowId:D}.json").Save(snapshot);
        var entry = new LiveWindowEntry(windowId, "window 1", IsOpen: true);
        _windows.Add(entry);
        _openWindows.Add(
            windowId,
            CreateWindowHost(
                entry, homeDirectory, seedIfEmpty: false, launchRestore: true));
        FrontmostWindowId = windowId;
        return true;
    }

    private void SeedFreshWindow(string homeDirectory)
    {
        var windowId = Guid.NewGuid();
        var entry = new LiveWindowEntry(windowId, "window 1", IsOpen: true);
        _windows.Add(entry);
        _openWindows.Add(
            windowId,
            CreateWindowHost(
                entry, homeDirectory, seedIfEmpty: true, launchRestore: false));
        FrontmostWindowId = windowId;
    }

    private WindowsIndex? LoadIndex()
    {
        try
        {
            var path = Path.Combine(_stateDirectory, "windows.json");
            var index = ControlJson.Deserialize<WindowsIndex>(File.ReadAllText(path));
            return index is { Version: 1 } && index.Windows.Length > 0 ? index : null;
        }
        catch (Exception exception) when (
            exception is IOException
                or UnauthorizedAccessException
                or System.Text.Json.JsonException
                or NotSupportedException)
        {
            return null;
        }
    }

    private void SaveIndex()
    {
        lock (_gate) SaveIndexLocked();
    }

    private void SaveIndexLocked()
    {
        if (_quitting) return;
        Directory.CreateDirectory(_stateDirectory);
        var path = Path.Combine(_stateDirectory, "windows.json");
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllText(temp, ControlJson.Serialize(new WindowsIndex
        {
            Frontmost = _frontmostWindowId,
            Windows = _windows.ToArray(),
        }));
        AgTerm.Core.Model.AtomicFile.Replace(temp, path);
    }

    private sealed record WindowsIndex
    {
        [JsonPropertyName("version")]
        public int Version { get; init; } = 1;

        [JsonPropertyName("frontmost")]
        [JsonConverter(typeof(UppercaseGuidConverter))]
        public Guid? Frontmost { get; init; }

        [JsonPropertyName("windows")]
        public required LiveWindowEntry[] Windows { get; init; }
    }
}