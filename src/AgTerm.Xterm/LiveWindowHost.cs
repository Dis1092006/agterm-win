using AgTerm.Core.Model;
using AgTerm.Core.Protocol;
using AgTerm.ControlServer;

namespace AgTerm.Xterm;

internal sealed record LiveWindowSessionEvent(Guid WorkspaceId, Guid SessionId, string Name);

public sealed class LiveWindowHost
{
    private readonly Lock _gate = new();
    private readonly Lock _dispatchLifecycleGate = new();
    private readonly SemaphoreSlim _dispatchGate = new(1, 1);
    private readonly PersistenceStore _persistence;
    private ControlDispatcher _dispatcher;
    private IControlDispatchScopeFactory? _dispatchScopeFactory;
    private bool _acceptingDispatch = true;
    private int _acceptedDispatches;
    private TaskCompletionSource<object?>? _dispatchIdle;
    private bool _liveAttached;
    private readonly string _stateDirectory;
    private readonly string _homeDirectory;
    private string _windowName;
    private string? _acceptedPaneId;
    private readonly HeadlessQuickTerminal _quick;
    private readonly AgTerm.Core.Hooks.HooksController? _hooks;
    private readonly PersistentBrowserStore? _persistentBrowser;
    private readonly Action? _attentionChanged;

    internal LiveWindowHost(
        Guid windowId,
        string windowName,
        string stateDirectory,
        string homeDirectory,
        ControlEventRing ring,
        RecentClosedStore recentClosedStore,
        bool seedIfEmpty,
        bool launchRestore,
        PickRegistry? picks = null,
        Action<Guid>? scheduleTreeChanged = null,
        HeadlessQuickTerminal? quick = null,
        AgTerm.Core.Hooks.HooksController? hooks = null,
        FlaggedViewLayout flaggedLayout = FlaggedViewLayout.Flat,
        PersistentBrowserStore? persistentBrowser = null,
        Action? attentionChanged = null)
    {
        _attentionChanged = attentionChanged;
        _hooks = hooks;
        _persistentBrowser = persistentBrowser;
        _quick = quick ?? new HeadlessQuickTerminal();
        WindowId = windowId;
        Picks = picks ?? new PickRegistry();
        Pick = new PickController(Picks.Asks);
        _windowName = windowName;
        Ring = ring;
        _stateDirectory = stateDirectory;
        _homeDirectory = homeDirectory;
        _persistence = new PersistenceStore(
            Path.Combine(stateDirectory, "windows"),
            $"{windowId:D}.json");
        var windowTag = windowId.ToString("D").ToUpperInvariant();
        var bootstrapping = true;
        Store = new AppStore(
            persistence: _persistence,
            recentClosedStore: recentClosedStore,
            controlEventSink: draft =>
            {
                if (bootstrapping) return;
                if (draft.Kind == ControlEventKind.TreeChanged && scheduleTreeChanged is not null)
                    scheduleTreeChanged(windowId);
                else
                    ring.Append(draft with { Window = windowTag });
            },
            stateDirectory: stateDirectory)
        {
            PendingCloseFinalizationScheduler = action => RunLocked(action),
            Asks = Picks.Asks,
            // set before the restore, so a reselection during it walks the flagged view the app shows
            FlaggedLayout = flaggedLayout,
        };

        var snapshot = _persistence.Load(out var writable);
        // a seed saves, so it would replace a file that failed to load; the window opens empty instead
        if (snapshot.Workspaces.Length == 0 && seedIfEmpty && writable)
        {
            var workspace = Store.AddWorkspace(Store.DefaultWorkspaceName);
            Store.AddSession(workspace.Id, homeDirectory);
        }
        else
        {
            Store.Restore(snapshot, launchRestore);
        }
        if (writable) Store.SaveArmedLaunch();
        bootstrapping = false;

        Actions = CreateActions();
        WatchCovers(Actions);
        _dispatcher = new ControlDispatcher(Actions);
        Store.SidebarChanged += RaiseAttentionChanged;
        Pick.Changed += RaiseAttentionChanged;
        // Last, so pick.open cannot reach a window whose store and actions are still being built.
        Picks.Register(WindowId, Pick);
    }

    internal const string WindowNotOpenError = "window not open — window.select it first";

    public Guid WindowId { get; }

    public PickController Pick { get; }

    public PickRegistry Picks { get; }

    public string WindowName
    {
        get
        {
            lock (_gate) return _windowName;
        }
    }

    public ControlEventRing Ring { get; }

    public AppStore Store { get; }

    public HeadlessControlActions Actions { get; private set; }

    internal string? AcceptedPaneId
    {
        get => Volatile.Read(ref _acceptedPaneId);
        set => Volatile.Write(ref _acceptedPaneId, value);
    }

    internal async Task<ControlResponse?> DispatchAsync(
        ControlRequest request,
        CancellationToken cancellationToken = default)
    {
        var response = await DispatchOnceAsync(request, cancellationToken).ConfigureAwait(false);
        if (request.Cmd != Command.SessionSwap)
            return response;
        // a pane realizes on a task of its own; wait for it outside the host gate, as upstream does
        for (var attempt = 1; attempt < SwapRealizeAttempts && response is { Ok: false, Error: SwapNotRealizedError }; attempt++)
        {
            await Task.Delay(SwapRealizeInterval, cancellationToken).ConfigureAwait(false);
            response = await DispatchOnceAsync(request, cancellationToken).ConfigureAwait(false);
        }
        return response;
    }

    private const string SwapNotRealizedError = "session not realized";
    private const int SwapRealizeAttempts = 13;
    private static readonly TimeSpan SwapRealizeInterval = TimeSpan.FromMilliseconds(30);

    private async Task<ControlResponse?> DispatchOnceAsync(
        ControlRequest request,
        CancellationToken cancellationToken)
    {
        IControlDispatchScope? scope = null;
        ControlResponse? response;
        await _dispatchGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        var accepted = false;
        try
        {
            lock (_dispatchLifecycleGate)
            {
                if (!_acceptingDispatch)
                {
                    return new ControlResponse
                    {
                        Ok = false,
                        Error = WindowNotOpenError,
                    };
                }
                _acceptedDispatches++;
                accepted = true;
            }

            lock (_gate)
            {
                cancellationToken.ThrowIfCancellationRequested();
                scope = _dispatchScopeFactory?.Begin();
                try
                {
                    response = Actions.PageCompanionRefusal(request)
                        ?? _dispatcher.Dispatch(request).GetAwaiter().GetResult();
                    Actions.ReconcileAskAnchor();
                }
                catch
                {
                    scope?.Dispose();
                    throw;
                }
            }
        }
        catch
        {
            if (accepted)
            {
                CompleteAcceptedDispatch();
                accepted = false;
            }
            throw;
        }
        finally
        {
            _dispatchGate.Release();
        }
        try
        {
            if (scope is null)
                return response;

            using (scope)
            {
                await scope.CompleteAsync(cancellationToken).ConfigureAwait(false);
            }
            if (request.Cmd == Command.SessionRestart && response is not null)
            {
                response = await Actions.CompleteRestartAsync(response, action => { lock (_gate) action(); },
                    _dispatchScopeFactory).ConfigureAwait(false);
            }
            return response;
        }
        finally
        {
            if (accepted)
                CompleteAcceptedDispatch();
        }
    }

    internal void StopDispatching()
    {
        lock (_dispatchLifecycleGate) _acceptingDispatch = false;
    }

    internal Task WaitForDispatchQuiescenceAsync()
    {
        lock (_dispatchLifecycleGate)
        {
            return _acceptedDispatches == 0
                ? Task.CompletedTask
                : (_dispatchIdle ??= new TaskCompletionSource<object?>(
                    TaskCreationOptions.RunContinuationsAsynchronously)).Task;
        }
    }

    private void CompleteAcceptedDispatch()
    {
        TaskCompletionSource<object?>? idle = null;
        lock (_dispatchLifecycleGate)
        {
            _acceptedDispatches--;
            if (_acceptedDispatches == 0)
            {
                idle = _dispatchIdle;
                _dispatchIdle = null;
            }
        }
        idle?.TrySetResult(null);
    }

    internal void RunLocked(Action action)
    {
        lock (_gate) action();
    }

    internal Guid[] CaptureSessionIds()
    {
        lock (_gate)
        {
            return Store.Workspaces
                .SelectMany(workspace => workspace.Sessions)
                .Select(session => session.Id)
                .ToArray();
        }
    }

    internal Guid[] CaptureWorkspaceIds()
    {
        lock (_gate)
        {
            return Store.Workspaces.Select(workspace => workspace.Id).ToArray();
        }
    }

    internal LiveWindowSessionEvent[] CaptureLifecycleSessions()
    {
        lock (_gate)
        {
            return Store.Workspaces
                .SelectMany(workspace => workspace.Sessions.Select(session =>
                    new LiveWindowSessionEvent(workspace.Id, session.Id, session.DisplayName)))
                .ToArray();
        }
    }

    internal (int? AutoFollowMs, bool SidebarVisible) CaptureWindowListState()
    {
        lock (_gate)
        {
            var tree = Store.ControlTree();
            return (tree.AutoFollowMs, Store.SidebarVisible);
        }
    }

    internal void AttachLive(
        HeadlessControlActions actions,
        Func<Session, ITerminalSurface?> surfaceRealizer,
        IControlDispatchScopeFactory dispatchScopeFactory)
    {
        lock (_gate)
        {
            if (_liveAttached)
                throw new InvalidOperationException($"window is already attached: {WindowId:D}");

            Actions = actions;
            WatchCovers(actions);
            RaiseAttentionChanged();
            actions.Hooks = _hooks;
            actions.PersistentBrowser = _persistentBrowser;
            _dispatcher = new ControlDispatcher(actions);
            _dispatchScopeFactory = dispatchScopeFactory;
            Store.SurfaceRealizer = surfaceRealizer;
            Store.EagerSurfaceRealization = true;
            _liveAttached = true;
        }
    }

    internal void BootstrapLive()
    {
        lock (_gate)
        {
            if (!_liveAttached)
                throw new InvalidOperationException($"window is not attached: {WindowId:D}");
            Store.RealizeAllSessions();
        }
    }

    internal void DetachLive()
    {
        lock (_gate)
        {
            if (!_liveAttached)
                return;

            Store.SurfaceRealizer = null;
            Store.EagerSurfaceRealization = false;
            _dispatchScopeFactory = null;
            Actions = CreateActions();
            WatchCovers(Actions);
            RaiseAttentionChanged();
            _dispatcher = new ControlDispatcher(Actions);
            _liveAttached = false;
        }
    }

    internal void Save()
    {
        lock (_gate) Store.Save();
    }

    internal void ResetSessionFontSizes()
    {
        lock (_gate) Store.ResetSessionFontSizes();
    }

    /// <summary>Raised with the new name after window.rename stores it, outside the host gate and on
    /// the renaming thread; the window marshals it to its title bar.</summary>
    public event Action<string>? Renamed;

    internal void Rename(string name)
    {
        lock (_gate)
        {
            _windowName = name;
            Actions.WindowRename(WindowId.ToString("D"), name);
        }
        Renamed?.Invoke(name);
    }

    internal void CancelPendingSave()
    {
        lock (_gate) Store.CancelPendingSave();
    }

    /// <summary>False while terminal zoom, the dashboard, a pick or a question covers the window
    /// (upstream uiActionsEnabled). Call it under the window's lock.</summary>
    internal bool AttentionSelectable =>
        Actions.Zoom.Target is null && !Actions.Dashboard.IsOpen && !Pick.ModalPending;

    private void WatchCovers(HeadlessControlActions actions)
    {
        actions.Zoom.Changed += RaiseAttentionChanged;
        actions.Dashboard.Changed += RaiseAttentionChanged;
    }

    private void RaiseAttentionChanged() => _attentionChanged?.Invoke();

    private HeadlessControlActions CreateActions() =>
        new(
            Store,
            Ring,
            WindowId,
            _windowName,
            configDirectory: _stateDirectory,
            homeDirectory: _homeDirectory,
            pick: Pick,
            picks: Picks,
            quick: _quick)
        {
            Hooks = _hooks,
            PersistentBrowser = _persistentBrowser,
        };
}