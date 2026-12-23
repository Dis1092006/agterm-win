using AgTerm.ControlServer;
using AgTerm.Core.Model;

namespace AgTerm.Xterm;

public sealed record LiveSelectionSnapshot(
    Guid? SessionId,
    string? DisplayName,
    string? WorkspaceName = null,
    string? MainPaneId = null,
    string? SplitPaneId = null,
    bool IsSplit = false,
    bool SplitFocused = false,
    double? SplitRatio = null,
    string? ScratchPaneId = null,
    bool ScratchActive = false,
    string? OverlayPaneId = null,
    bool OverlayVisible = false,
    int? OverlaySizePercent = null,
    string? OverlayBackgroundColor = null,
    string? SearchOwnerPaneId = null,
    bool SearchActive = false,
    string SearchNeedle = "",
    string SearchDisplayText = "",
    int? SearchTotal = null,
    int? SearchSelected = null,
    string? QuickPaneId = null,
    bool QuickVisible = false,
    string? ZoomPaneId = null,
    bool DashboardOpen = false,
    IReadOnlyList<TerminalDashboardCell>? DashboardCells = null,
    string? DashboardHighlighted = null,
    double? DashboardFontSize = null,
    TerminalAskPlacement? TerminalAsk = null,
    TerminalHudPlacement? Hud = null,
    PaneThemeTable? PaneThemes = null,
    bool QuickHoldsKey = false,
    SplitAxis? SplitAxis = null,
    bool OverlayActive = false,
    int? OverlayWidth = null,
    int? OverlayHeight = null,
    HtmlOverlay? HtmlOverlay = null,
    PaneBackgroundTable? PaneBackgrounds = null,
    string? LeftOverlayPaneId = null,
    string? RightOverlayPaneId = null,
    IReadOnlyList<PanePage>? PanePages = null,
    bool IsPage = false)
{
    public TerminalLayout ToTerminalLayout(long generation)
    {
        TerminalLayout baseLayout;
        if (SessionId is null || string.IsNullOrWhiteSpace(DisplayName) || string.IsNullOrWhiteSpace(MainPaneId))
        {
            baseLayout = new TerminalLayout.Empty(generation);
        }
        else if (IsSplit && !string.IsNullOrWhiteSpace(SplitPaneId))
        {
            var ratio = SplitRatio ?? AppStore.SplitRatioDefault;
            // a pane overlay covers its pane alone, in the pane's own frame (upstream #343)
            var left = Covered(MainPaneId, LeftOverlayPaneId);
            var right = Covered(SplitPaneId, RightOverlayPaneId);
            baseLayout = new TerminalLayout.Split(
                generation,
                left,
                right,
                ratio,
                SplitFocused ? right : left,
                DisplayName,
                WorkspaceName,
                SplitAxis ?? Core.Model.SplitAxis.LeftRight);
        }
        else
        {
            var paneId = !IsSplit && SplitFocused && !string.IsNullOrWhiteSpace(SplitPaneId)
                ? Covered(SplitPaneId, RightOverlayPaneId)
                : Covered(MainPaneId, LeftOverlayPaneId);
            baseLayout = new TerminalLayout.Single(generation, paneId, DisplayName, WorkspaceName);
        }

        if (DashboardCells is { Count: > 0 } dashboardCells
            && !string.IsNullOrWhiteSpace(DashboardHighlighted))
        {
            return new TerminalLayout.Dashboard(
                generation,
                dashboardCells,
                DashboardHighlighted,
                DashboardFontSize);
        }

        if (!string.IsNullOrWhiteSpace(ZoomPaneId))
        {
            return new TerminalLayout.Zoomed(
                generation,
                ZoomPaneId,
                DisplayName,
                WorkspaceName);
        }

        if (baseLayout is TerminalLayout.Empty)
        {
            return baseLayout;
        }

        if (OverlayVisible && !string.IsNullOrWhiteSpace(OverlayPaneId))
        {
            return new TerminalLayout.Layered(
                generation,
                baseLayout,
                new TerminalLayer(OverlayPaneId, OverlaySizePercent, OverlayBackgroundColor,
                                  OverlaySizePercent is null ? null : OverlayWidth,
                                  OverlaySizePercent is null ? null : OverlayHeight));
        }

        if (ScratchActive && !string.IsNullOrWhiteSpace(ScratchPaneId))
        {
            return new TerminalLayout.Layered(generation, baseLayout, new TerminalLayer(ScratchPaneId));
        }

        return baseLayout;
    }

    private static string Covered(string paneId, string? overlayPaneId) =>
        string.IsNullOrWhiteSpace(overlayPaneId) ? paneId : overlayPaneId;
}

public interface ILiveStoreCoordinator : IDisposable
{
    /// <summary>Safe to call from UI code; the store callback is scheduled off UI before it can
    /// enter the host gate. Return only immutable/materialized values from read.</summary>
    Task<T> ReadAsync<T>(Func<AppStore, T> read, CancellationToken cancellationToken = default);

    /// <summary>Capture external immutable state off UI and before the host gate, then combine it
    /// with AppStore under serialized access.</summary>
    Task<TResult> ReadAsync<TSnapshot, TResult>(
        Func<TSnapshot> captureOutsideGate,
        Func<AppStore, TSnapshot, TResult> readUnderGate,
        CancellationToken cancellationToken = default);

    /// <summary>Safe to call from UI code; mutation is scheduled off UI and serialized by the
    /// host gate.</summary>
    Task MutateAsync(Action<AppStore> mutate, CancellationToken cancellationToken = default);

    event Action? SidebarInvalidated;

    event Action<Guid?>? SelectionChanged;

    event Action<LiveSelectionSnapshot>? SelectionSnapshotChanged;
}

public sealed class LiveStoreCoordinator : ILiveStoreCoordinator
{
    private const string UiThreadGateError = "Cannot enter host gate from UI thread.";

    private readonly ILiveControlRuntime _host;
    private readonly Func<bool> _isUiThread;
    private readonly Func<Action, CancellationToken, Task> _scheduler;
    private readonly Action? _afterMutation;
    private readonly Action _onSidebarChanged;
    private readonly Action _onSidebarVisibilityChanged;
    private readonly Action _onSelectionChanged;
    private readonly Action _onAsksChanged;
    private readonly Action _onHudChanged;
    private int _disposed;
    private long _sidebarGeneration;
    private long _selectionNotificationGeneration;
    private long _selectionSnapshotGeneration;

    public event Action? SidebarInvalidated;

    public event Action<Guid?>? SelectionChanged;

    public event Action<LiveSelectionSnapshot>? SelectionSnapshotChanged;

    public LiveStoreCoordinator(HeadlessHost host, Func<bool> isUiThread, Action? afterMutation = null)
        : this(new HeadlessControlRuntime(host), isUiThread,
            static (work, cancellationToken) => Task.Run(work, cancellationToken), afterMutation)
    {
    }

    internal LiveStoreCoordinator(
        ILiveControlRuntime host,
        Func<bool> isUiThread,
        Action? afterMutation = null)
        : this(host, isUiThread,
            static (work, cancellationToken) => Task.Run(work, cancellationToken), afterMutation)
    {
    }

    internal LiveStoreCoordinator(
        HeadlessHost host,
        Func<bool> isUiThread,
        Func<Action, CancellationToken, Task> scheduler,
        Action? afterMutation = null)
        : this(new HeadlessControlRuntime(host), isUiThread, scheduler, afterMutation)
    {
    }

    internal LiveStoreCoordinator(
        ILiveControlRuntime host,
        Func<bool> isUiThread,
        Func<Action, CancellationToken, Task> scheduler,
        Action? afterMutation = null)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _isUiThread = isUiThread ?? throw new ArgumentNullException(nameof(isUiThread));
        _scheduler = scheduler ?? throw new ArgumentNullException(nameof(scheduler));
        _afterMutation = afterMutation;

        _onSidebarChanged = OnSidebarInvalidated;
        _onSidebarVisibilityChanged = OnSidebarInvalidated;
        _onSelectionChanged = OnSelectionChanged;
        _onAsksChanged = OnAsksChanged;
        _onHudChanged = OnHudChanged;

        _host.RunLocked(() =>
        {
            _host.Store.SidebarChanged += _onSidebarChanged;
            _host.Store.SidebarVisibilityChanged += _onSidebarVisibilityChanged;
            _host.Store.SelectionChanged += _onSelectionChanged;
            _host.Store.AsksChanged += _onAsksChanged;
            _host.Store.HudChanged += _onHudChanged;
            _host.Actions.Quick.Changed += OnQuickStateChanged;
        });
    }

    public async Task<T> ReadAsync<T>(
        Func<AppStore, T> read,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(read);
        ThrowIfDisposed();
        cancellationToken.ThrowIfCancellationRequested();

        T result = default!;
        await _scheduler(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            ThrowIfDisposed();
            // The public API is callable from UI. This guard validates the scheduled callback,
            // immediately before it can enter the host gate.
            ThrowIfUiThread();

            _host.RunLocked(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                ThrowIfDisposed();
                result = read(_host.Store);
            });
        }, cancellationToken).ConfigureAwait(false);

        return result;
    }

    public async Task<TResult> ReadAsync<TSnapshot, TResult>(
        Func<TSnapshot> captureOutsideGate,
        Func<AppStore, TSnapshot, TResult> readUnderGate,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(captureOutsideGate);
        ArgumentNullException.ThrowIfNull(readUnderGate);
        ThrowIfDisposed();
        cancellationToken.ThrowIfCancellationRequested();

        TResult result = default!;
        await _scheduler(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            ThrowIfDisposed();
            ThrowIfUiThread();

            var snapshot = captureOutsideGate();
            cancellationToken.ThrowIfCancellationRequested();
            ThrowIfDisposed();
            _host.RunLocked(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                ThrowIfDisposed();
                result = readUnderGate(_host.Store, snapshot);
            });
        }, cancellationToken).ConfigureAwait(false);

        return result;
    }

    public async Task MutateAsync(
        Action<AppStore> mutate,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(mutate);
        ThrowIfDisposed();
        cancellationToken.ThrowIfCancellationRequested();

        await _scheduler(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            ThrowIfDisposed();
            ThrowIfUiThread();

            _host.RunLocked(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                ThrowIfDisposed();
                mutate(_host.Store);
                _afterMutation?.Invoke();
            });
        }, cancellationToken).ConfigureAwait(false);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _host.RunLocked(() =>
        {
            _host.Store.SidebarChanged -= _onSidebarChanged;
            _host.Store.SidebarVisibilityChanged -= _onSidebarVisibilityChanged;
            _host.Store.SelectionChanged -= _onSelectionChanged;
            _host.Store.AsksChanged -= _onAsksChanged;
            _host.Store.HudChanged -= _onHudChanged;
            _host.Actions.Quick.Changed -= OnQuickStateChanged;
        });
    }

    private void OnSidebarInvalidated()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        var snapshot = CaptureSelectionSnapshot();

        var generation = Interlocked.Increment(ref _sidebarGeneration);
        var sidebarInvalidated = SidebarInvalidated;
        if (sidebarInvalidated is not null)
        {
            QueueEvent(() =>
            {
                if (generation == Volatile.Read(ref _sidebarGeneration))
                    sidebarInvalidated();
            });
        }

        PublishSelectionSnapshot(snapshot);
    }

    private void OnAsksChanged()
    {
        if (Volatile.Read(ref _disposed) != 0)
            return;
        PublishSelectionSnapshot(CaptureSelectionSnapshot());
    }

    private void OnHudChanged()
    {
        if (Volatile.Read(ref _disposed) != 0)
            return;
        PublishSelectionSnapshot(CaptureSelectionSnapshot());
    }

    private void OnSelectionChanged()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        var snapshot = CaptureSelectionSnapshot();

        var generation = Interlocked.Increment(ref _selectionNotificationGeneration);
        var selectionChanged = SelectionChanged;
        if (selectionChanged is not null)
        {
            QueueEvent(() =>
            {
                if (generation == Volatile.Read(ref _selectionNotificationGeneration))
                {
                    selectionChanged(snapshot.SessionId);
                }
            });
        }

        PublishSelectionSnapshot(snapshot);
    }

    private LiveSelectionSnapshot CaptureSelectionSnapshot()
    {
        _host.Actions.ReconcileSurfaceZoom();
        var selectedSessionId = _host.Store.SelectedSessionId;
        var dashboardCells = CaptureDashboardCells();
        var dashboardHighlighted = _host.Actions.Dashboard.IsOpen
            ? _host.Actions.Dashboard.Highlighted?.ControlRef
            : null;
        var dashboardFontSize = _host.Actions.Dashboard.IsOpen
            ? _host.Actions.Dashboard.AppliedFontSize
            : null;
        var terminalAsk = TerminalAskVisibility.For(
            _host.Store, _host.Actions.Zoom.Target is not null, _host.Actions.Dashboard.IsOpen, QuickTerminalShown());
        var hud = TerminalHudVisibility.For(
            _host.Store, _host.Actions.Zoom.Target is not null, _host.Actions.Dashboard.IsOpen, QuickTerminalShown());
        if (selectedSessionId is not { } id)
        {
            return new LiveSelectionSnapshot(
                selectedSessionId,
                null,
                null,
                QuickPaneId: _host.Actions.Quick.Surface?.PaneToken,
                QuickVisible: _host.Actions.Quick.Visible,
                ZoomPaneId: CaptureZoomPaneId(),
                DashboardOpen: _host.Actions.Dashboard.IsOpen,
                DashboardCells: dashboardCells,
                DashboardHighlighted: dashboardHighlighted,
                DashboardFontSize: dashboardFontSize,
                PaneThemes: PaneThemeAssignment.For(_host.Store),
                QuickHoldsKey: _host.Actions.Quick.HoldsKey,
                PaneBackgrounds: PaneBackgroundAssignment.For(_host.Store));
        }

        var selectedSession = _host.Store.SessionWithId(id);
        var selectedDisplayName = selectedSession?.DisplayName;
        var selectedWorkspaceName = _host.Store.WorkspaceForSession(id)?.Name;

        return new LiveSelectionSnapshot(
            selectedSessionId,
            selectedDisplayName,
            selectedWorkspaceName,
            selectedSession?.Surface?.PaneToken,
            selectedSession?.SplitSurface?.PaneToken,
            selectedSession?.IsSplit ?? false,
            selectedSession?.SplitFocused ?? false,
            selectedSession?.SplitRatio,
            selectedSession?.ScratchSurface?.PaneToken,
            selectedSession?.ScratchActive ?? false,
            selectedSession?.OverlaySurface?.PaneToken,
            selectedSession?.OverlayVisible ?? false,
            selectedSession?.OverlaySizePercent,
            selectedSession?.OverlayBackgroundColor,
            selectedSession?.SearchSurface?.PaneToken,
            selectedSession?.SearchActive ?? false,
            selectedSession?.SearchNeedle ?? "",
            selectedSession?.SearchDisplayText ?? "",
            selectedSession?.SearchTotal,
            selectedSession?.SearchSelected,
            _host.Actions.Quick.Surface?.PaneToken,
            _host.Actions.Quick.Visible,
            CaptureZoomPaneId(),
            _host.Actions.Dashboard.IsOpen,
            dashboardCells,
            dashboardHighlighted,
            dashboardFontSize,
            TerminalAsk: terminalAsk,
            Hud: hud,
            PaneThemes: PaneThemeAssignment.For(_host.Store),
            QuickHoldsKey: _host.Actions.Quick.HoldsKey,
            SplitAxis: selectedSession?.SplitAxis,
            OverlayActive: selectedSession?.OverlayActive ?? false,
            OverlayWidth: selectedSession?.OverlayPoints.Width,
            OverlayHeight: selectedSession?.OverlayPoints.Height,
            // a copy: the store changes its own page off the UI thread
            HtmlOverlay: selectedSession?.HtmlOverlayActive == true ? selectedSession.HtmlOverlay!.Copy() : null,
            PaneBackgrounds: PaneBackgroundAssignment.For(_host.Store),
            LeftOverlayPaneId: ShownPaneOverlayToken(selectedSession, OverlayPane.Left),
            RightOverlayPaneId: ShownPaneOverlayToken(selectedSession, OverlayPane.Right),
            PanePages: ShownPanePages(selectedSession),
            IsPage: selectedSession?.Content == SessionContent.Page);
    }

    // the token is the pane terminal's: a page has no terminal, so the layout keeps the pane's own
    private static IReadOnlyList<PanePage> ShownPanePages(Session? session)
    {
        if (session is null) return [];
        var pages = new List<PanePage>(2);
        foreach (var pane in Enum.GetValues<OverlayPane>())
        {
            var token = pane == OverlayPane.Left ? session.Surface?.PaneToken : session.SplitSurface?.PaneToken;
            if (session.PaneOverlayVisible(pane) && session.PaneOverlay(pane) is { Html: { } page } overlay
                && !string.IsNullOrWhiteSpace(token))
                pages.Add(new PanePage(pane, token, page.Copy(), overlay.BackgroundColor));
        }
        // the empty list is shared, so two snapshots without pages stay equal
        return pages.Count == 0 ? [] : pages;
    }

    private static string? ShownPaneOverlayToken(Session? session, OverlayPane pane) =>
        session is not null && session.PaneOverlayVisible(pane)
            ? session.PaneOverlaySurface(pane)?.PaneToken
            : null;

    private bool QuickTerminalShown() =>
        _host.Actions.Quick.Visible && !string.IsNullOrWhiteSpace(_host.Actions.Quick.Surface?.PaneToken);

    private async void OnQuickStateChanged()
    {
        try
        {
            await ReadAsync(_ =>
            {
                PublishSelectionSnapshotLocked();
                return true;
            }).ConfigureAwait(false);
        }
        catch (ObjectDisposedException) when (Volatile.Read(ref _disposed) != 0) { }
        catch (Exception ex) { System.Diagnostics.Trace.TraceError($"Quick panel snapshot failed: {ex}"); }
    }

    private IReadOnlyList<TerminalDashboardCell> CaptureDashboardCells()
    {
        if (!_host.Actions.Dashboard.IsOpen)
            return Array.Empty<TerminalDashboardCell>();

        var cells = new List<TerminalDashboardCell>(_host.Actions.Dashboard.Members.Count);
        foreach (var member in _host.Actions.Dashboard.Members)
        {
            var session = _host.Store.SessionWithId(member.Session);
            var paneId = member.Surface switch
            {
                TerminalZoomSurface.Primary => session?.Surface?.PaneToken,
                TerminalZoomSurface.Split => session?.SplitSurface?.PaneToken,
                _ => null,
            };
            if (!string.IsNullOrWhiteSpace(paneId))
            {
                cells.Add(new TerminalDashboardCell(
                    paneId,
                    member.ControlRef,
                    _host.Actions.Dashboard.CellFontSizes.TryGetValue(member, out var size) ? size : null));
            }
        }
        return cells.ToArray();
    }

    private string? CaptureZoomPaneId() => _host.Actions.Zoom.Target switch
    {
        TerminalZoomTarget.Quick => _host.Actions.Quick.Surface?.PaneToken,
        TerminalZoomTarget.Session target => CaptureSessionZoomPaneId(target),
        null => null,
        _ => throw new InvalidOperationException("Unknown terminal zoom target."),
    };

    private string? CaptureSessionZoomPaneId(TerminalZoomTarget.Session target)
    {
        var session = _host.Store.SessionWithId(target.SessionId);
        return target.Surface switch
        {
            TerminalZoomSurface.Primary => session?.Surface?.PaneToken,
            TerminalZoomSurface.Split => session?.SplitSurface?.PaneToken,
            TerminalZoomSurface.Scratch => session?.ScratchSurface?.PaneToken,
            TerminalZoomSurface.Overlay => session?.OverlaySurface?.PaneToken,
            TerminalZoomSurface.OverlayLeft => session?.PaneOverlaySurface(OverlayPane.Left)?.PaneToken,
            TerminalZoomSurface.OverlayRight => session?.PaneOverlaySurface(OverlayPane.Right)?.PaneToken,
            _ => throw new ArgumentOutOfRangeException(nameof(target)),
        };
    }

    internal void PublishSelectionSnapshotLocked() =>
        PublishSelectionSnapshot(CaptureSelectionSnapshot());

    private void PublishSelectionSnapshot(LiveSelectionSnapshot snapshot)
    {
        var generation = Interlocked.Increment(ref _selectionSnapshotGeneration);
        var selectionSnapshotChanged = SelectionSnapshotChanged;
        if (selectionSnapshotChanged is null)
        {
            return;
        }

        QueueEvent(() =>
        {
            if (generation == Volatile.Read(ref _selectionSnapshotGeneration))
            {
                selectionSnapshotChanged(snapshot);
            }
        });
    }

    private void QueueEvent(Action delivery)
    {
        Task task;
        try
        {
            task = _scheduler(() =>
            {
                if (Volatile.Read(ref _disposed) == 0)
                    delivery();
            }, CancellationToken.None);
        }
        catch
        {
            return;
        }

        _ = task.ContinueWith(
            static task => System.Diagnostics.Debug.WriteLine(
                $"LiveStoreCoordinator event subscriber failed: {task.Exception}"),
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private void ThrowIfDisposed()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            throw new ObjectDisposedException(nameof(LiveStoreCoordinator));
        }
    }

    private void ThrowIfUiThread()
    {
        if (_isUiThread())
        {
            throw new InvalidOperationException(UiThreadGateError);
        }
    }
}