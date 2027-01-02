using AgTerm.Core.Protocol;

namespace AgTerm.Core.Model;

/// <summary>
/// The whole per-window app state: the workspace tree and the current selection. Selection is a
/// single session id — workspace rows are non-selectable disclosure headers, so one id is enough;
/// the owning workspace is derived. Not thread-safe; the host confines it to its model context
/// (upstream is @MainActor). Split into partial files mirroring the Swift AppStore+*.swift
/// extensions.
/// </summary>
public sealed partial class AppStore
{
    public List<Workspace> Workspaces { get; set; }

    private Guid? _selectedSessionId;

    /// <summary>A CHANGE drops the fresh workspace: close, removal, undo and reopen all reselect by
    /// assigning here. Writing the same id again keeps it, because single-session navigation and
    /// overlay --follow do that without moving the user.</summary>
    public Guid? SelectedSessionId
    {
        get => _selectedSessionId;
        set
        {
            if (_selectedSessionId == value) return;
            var previous = _selectedSessionId;
            _freshWorkspaceId = null;
            _selectedSessionId = value;
            if (!_restoringSelection)
            {
                var now = DateTimeOffset.UtcNow;
                foreach (var id in new[] { previous, value })
                    if (id is { } sessionId && SessionWithId(sessionId) is { } session) session.LastSelectedAt = now;
            }
            EmitSessionSelected(previous);
        }
    }

    /// <summary>True while Restore runs: a reload is not a selection.</summary>
    private bool _restoringSelection;

    /// <summary>The workspace that holds the target without owning the selection: a foreground
    /// create, or SelectWorkspace on an empty one. Live state, never saved.</summary>
    private Guid? _freshWorkspaceId;

    internal void ForgetFreshWorkspace(Guid workspaceId)
    {
        if (_freshWorkspaceId == workspaceId) _freshWorkspaceId = null;
    }

    /// <summary>Transient sidebar multi-selection. Not persisted: it is UI command state, while
    /// SelectedSessionId remains the durable active terminal target.</summary>
    internal List<Guid> SidebarSelectionRaw = new();

    /// <summary>Whether this window's sidebar is shown. Per-window UI state, persisted in the
    /// snapshot; flipped by the sidebar control command and the host UI.</summary>
    public bool SidebarVisible { get; set; } = true;

    /// <summary>Which view this window's sidebar renders: the normal workspace tree or a flat list
    /// of the flagged working-set. Persisted.</summary>
    public SidebarMode SidebarMode { get; set; } = SidebarMode.Tree;

    /// <summary>How the flagged view lays out its sessions. App-wide and not persisted here: the host
    /// sets it on every window's store from AppSettings.flaggedViewLayout. A change redraws the sidebar.</summary>
    public FlaggedViewLayout FlaggedLayout
    {
        get => _flaggedLayout;
        set
        {
            if (_flaggedLayout == value) return;
            _flaggedLayout = value;
            NotifySidebar();
        }
    }

    private FlaggedViewLayout _flaggedLayout = FlaggedViewLayout.Flat;

    /// <summary>Where a clicked web link opens. App-wide and not persisted here: the host sets it on every
    /// window's store from AppSettings.linkOpenMode, and the tree reports it.</summary>
    public LinkOpenMode LinkMode { get; set; } = LinkOpenMode.Browser;

    /// <summary>Whether the sidebar shows workspace rows: always in the ordinary tree, and in the
    /// flagged view only in its tree layout. Gates the workspace folds.</summary>
    public bool RendersWorkspaceRows =>
        SidebarMode == SidebarMode.Tree || FlaggedLayout == FlaggedViewLayout.Tree;

    /// <summary>The workspaces marked in the sidebar focus set. Persisted. A member leaves when its
    /// workspace is removed. The set is kept when the filter is switched off.</summary>
    public HashSet<Guid> FocusedWorkspaceIds { get; set; } = new();

    /// <summary>Whether the focus filter applies to the marked set, so the tree shows only those
    /// workspaces. Persisted. Never true with an empty set (the mutators clamp it). Switched off, with
    /// the set kept, when a session outside the set becomes selected.</summary>
    public bool FocusEnabled { get; set; }

    /// <summary>This window's sidebar width in points. Persisted; clamped on restore.</summary>
    public double SidebarWidth { get; set; } = SidebarWidthDefault;

    /// <summary>The sidebar width default and drag/restore bounds, shared so a hand-edited snapshot
    /// can't drive an out-of-range frame.</summary>
    public const double SidebarWidthDefault = 220;
    public const double SidebarWidthMin = 160;
    public const double SidebarWidthMax = 560;

    /// <summary>The persisted split-divider left-pane fraction bounds. The live capture skips
    /// degenerate extremes outside this range and Restore clamps to it.</summary>
    public const double SplitRatioMin = 0.05;
    public const double SplitRatioMax = 0.95;

    /// <summary>The even split fraction a never-moved divider renders at; the base for a relative
    /// session.resize when Session.SplitRatio is still null.</summary>
    public const double SplitRatioDefault = 0.5;

    /// <summary>Clamp a left-pane split fraction to SplitRatioMin...SplitRatioMax.</summary>
    public static double ClampSplitRatio(double ratio) =>
        Math.Min(SplitRatioMax, Math.Max(SplitRatioMin, ratio));

    /// <summary>Most-recently-selected session ids, front = current. Drives the Ctrl-Tab switcher
    /// (Items[1] is the previous session). Persisted in the snapshot.</summary>
    public RecencyStack<Guid> SessionRecency { get; private set; } = new();

    /// <summary>The latest session/workspace close that can still be undone. The hidden
    /// sessions/workspaces live in the pending-close records; this observed summary is the host-free
    /// state the host presents.</summary>
    public PendingCloseSummary? PendingCloseSummary { get; set; }

    internal readonly Dictionary<Guid, PendingCloseRecord> PendingCloseRecords = new();
    internal readonly List<Guid> PendingCloseOrder = new();
    internal readonly Dictionary<Guid, CancellationTokenSource> PendingCloseTasks = new();

    public Action<Action>? PendingCloseFinalizationScheduler { get; set; }

    /// <summary>Arms a HUD auto-hide: run the action after the delay; disposing the result cancels it.
    /// Null uses Task.Delay and runs the action through PendingCloseFinalizationScheduler, so the expiry
    /// lands on the host's model lock. Tests set it to fire timers by hand.</summary>
    public Func<TimeSpan, Action, IDisposable>? HudAutoHideScheduler { get; set; }

    /// <summary>Arms a session info line's expiry, the same way HudAutoHideScheduler arms a HUD's.</summary>
    public Func<TimeSpan, Action, IDisposable>? InfoExpiryScheduler { get; set; }

    private readonly PersistenceStore _persistence;
    internal readonly RecentClosedStore? RecentClosedStore;
    internal Action? RecentClosedDidChange;
    internal readonly Action<ControlEventDraft>? ControlEventSink;

    /// <summary>Coalesces the high-frequency selection/font saves: a click-storm or a font ramp
    /// schedules one write ~0.3 s after the burst settles instead of hitting disk per event. Save
    /// cancels any pending scheduled save, so the quit-flush still captures the latest.</summary>
    private readonly Debouncer _saveDebouncer = new();

    /// <summary>The quiet window before a scheduled (selection/font) save writes to disk.</summary>
    private const double SaveDebounceInterval = 0.3;

    /// <summary>The idle timeout in seconds after which the window auto-jumps its selection to the
    /// oldest blocked session, or null when auto-follow is off (the default).</summary>
    internal double? AutoFollowTimeout;

    /// <summary>Whether auto-follow suppresses the jump while the current session is active (the
    /// opt-in "don't auto-follow away from a running session" toggle). Default false.</summary>
    internal bool AutoFollowStayOnActive;

    /// <summary>Whether next/previous attention navigation also stops on an active session
    /// (attentionIncludesActive, default off). Pushed to every window's store with the settings.</summary>
    public bool AttentionIncludesActive { get; set; }

    /// <summary>Whether the attention shortcuts and palette steps cross windows
    /// (attentionNavigationAcrossWindows, default off). Window-scoped navigation reads only its own store.</summary>
    public bool AttentionNavigationAcrossWindows { get; set; }

    /// <summary>The last time the user interacted with this window (a keystroke or a manual
    /// selection), stamped unconditionally by NoteUserActivity so the idle metric is independent of
    /// the feature being on. Null until the first interaction.</summary>
    internal DateTimeOffset? LastActivityAt;

    /// <summary>Coalesces user activity into a single deferred AutoFollowFire: each NoteUserActivity
    /// reschedules, so the fire runs only once the user has been idle for AutoFollowTimeout.
    /// Internal so tests can drive its Flush seam.</summary>
    internal readonly Debouncer AutoFollowDebouncer = new();

    /// <summary>Non-zero while a non-terminal editor or transient overlay in this window owns first
    /// responder. AutoFollowFire no-ops while this is positive. A COUNT (not a bool) so the several
    /// independent suppressors can overlap safely.</summary>
    internal int AutoFollowSuppressionCount;

    /// <summary>Diagnostics sink for swallowed save failures; null writes nowhere.</summary>
    internal Action<string>? LogSink;

    /// <summary>
    /// The host's surface factory — the port's stand-in for "SwiftUI renders the shown pane and its
    /// surface realizes" (upstream realizes on show via Observation; the port has no runloop, so
    /// the two show paths call this directly — same pattern as the auto-follow re-arm seam,
    /// PLATFORM-NOTES). Invoked when a session is SHOWN (selected, or created selected) and its
    /// main pane has no surface yet; returning null leaves it unrealized (the arms report the
    /// pinned "session not realized" errors). Null realizer = headless behavior: surfaces only
    /// attach externally.
    /// </summary>
    public Func<Session, ITerminalSurface?>? SurfaceRealizer;

    /// <summary>The live app's "eager deck": every session gets its surface AT CREATION (upstream:
    /// each session's view exists from the moment it appears in the deck), so session.type reaches
    /// background sessions without a select. Default false = headless behavior, which preserves
    /// the pinned "session not realized" parity error (PLATFORM-NOTES, phase 4).</summary>
    public bool EagerSurfaceRealization { get; set; }

    /// <summary>Selection moved (select, deselect, or a session created selected) — the C# event
    /// replacing upstream's Observation of selectedSessionID for the window chrome (which pane is
    /// visible). Same precedent as AutoFollowed / SidebarVisibilityChanged (PLATFORM-NOTES).</summary>
    public event Action? SelectionChanged;

    /// <summary>Coarse sidebar invalidation: SOMETHING a sidebar row renders (structure, names,
    /// selection, flags, collapse/focus/mode/visibility, indicators, unseen counts) changed — the
    /// C# event replacing upstream's per-field Observation for the sidebar view (same precedent as
    /// SelectionChanged, PLATFORM-NOTES). Fired by every sidebar-relevant mutator; the view snaps a
    /// row projection under the host gate and diffs. Deliberately NOT tied to the event ring —
    /// flag/collapse/focus/mode do not emit tree.changed (wire parity).</summary>
    public event Action? SidebarChanged;

    /// <summary>Raise SidebarChanged — public so the HOST can invalidate for out-of-band row
    /// changes the store never sees as mutators (live OSC title/cwd reports feeding displayName,
    /// the notify arm's unseen bump).</summary>
    public void NotifySidebar() => SidebarChanged?.Invoke();

    /// <summary>Realize the shown session's main pane through the host seam, once. A page companion has none.</summary>
    private void RealizeIfShown(Session session)
    {
        if (session is { Surface: null, Content: SessionContent.Terminal } && SurfaceRealizer is { } realize)
            session.Surface = realize(session);
    }

    /// <summary>Realize the CURRENTLY selected session — the launch-bootstrap show: Restore()
    /// installs the persisted selection without going through SelectSession, but the window
    /// renders that session immediately (upstream realizes it on first draw). Host calls this
    /// once after a snapshot restore.</summary>
    public void RealizeActiveSession()
    {
        if (ActiveSession is { } shown) RealizeIfShown(shown);
    }

    /// <summary>Realize EVERY session's main pane (the eager-deck bootstrap: the live host calls
    /// this after a snapshot restore instead of RealizeActiveSession). Already-realized panes are
    /// left alone; a null realizer makes this a no-op.</summary>
    public void RealizeAllSessions()
    {
        foreach (var workspace in Workspaces)
        {
            foreach (var session in workspace.Sessions) RealizeIfShown(session);
        }
    }

    public AppStore(List<Workspace>? workspaces = null, Guid? selectedSessionId = null,
                    PersistenceStore? persistence = null,
                    RecentClosedStore? recentClosedStore = null,
                    Action? recentClosedDidChange = null,
                    Action<ControlEventDraft>? controlEventSink = null,
                    string? stateDirectory = null)
    {
        Workspaces = workspaces ?? new List<Workspace>();
        SelectedSessionId = selectedSessionId;
        _persistence = persistence ?? new PersistenceStore();
        _stateDirectory = stateDirectory;
        RecentClosedStore = recentClosedStore;
        RecentClosedDidChange = recentClosedDidChange;
        ControlEventSink = controlEventSink;
        ResetPaneFocusBaseline();
    }

    /// <summary>The state dir this store's side files (rendered .text watermarks) live under. Null
    /// falls back to the process default — the app passes its own root so a window never touches
    /// another window's files.</summary>
    private readonly string? _stateDirectory;

    /// <summary>The state dir this store resolves its side files against, for hosts that write the
    /// same files (the rendered .text PNG) and must land in the same place.</summary>
    public string? StateDirectory => _stateDirectory;

    /// <summary>The currently selected session, derived from SelectedSessionId.</summary>
    public Session? ActiveSession =>
        SelectedSessionId is { } id ? SessionWithId(id) : null;

    /// <summary>The workspace a new session should land in: a freshly created workspace, else in the
    /// tree view the sole focused workspace when the selection sits outside it, else the selected
    /// session's workspace (the root included), else the last named workspace, else the root (null
    /// when there are no workspaces).</summary>
    public Guid? CurrentWorkspaceId
    {
        get
        {
            if (_freshWorkspaceId is { } fresh && Workspaces.Any(w => w.Id == fresh))
                return fresh;
            var selected = SelectedSessionId is { } id ? WorkspaceForSession(id)?.Id : null;
            if (SidebarMode == SidebarMode.Tree && SoleFocusedWorkspaceId is { } sole && sole != selected)
                return sole;
            return selected ?? NamedWorkspaces.LastOrDefault()?.Id ?? RootWorkspace?.Id;
        }
    }

    /// <summary>The auto-generated name for the next new workspace (workspace 1, workspace 2, …).</summary>
    public string DefaultWorkspaceName => $"workspace {NamedWorkspaces.Count + 1}";

    private static string[]? ProgramArgv(PaneForeground? pane) =>
        pane is { IsIdleShell: false, Argv: { } argv } ? [.. argv] : null;

    /// <summary>
    /// Projects this store's workspace/session model into the control-channel tree payload.
    /// Foreground command lookup is supplied by the host because live process inspection is
    /// platform-specific.
    /// </summary>
    public ControlTree ControlTree(Func<Session, PaneForeground?>? foreground = null,
                                   Func<Session, PaneForeground?>? splitForeground = null,
                                   Func<Session, double?>? fontSize = null,
                                   Func<Session, double?>? splitFontSize = null,
                                   Func<Session, double?>? scratchFontSize = null,
                                   Func<bool?>? quickVisible = null,
                                   Func<string?>? zoomedSurface = null,
                                   Func<string[]?>? dashboardMembers = null,
                                   Func<string?>? dashboardHighlighted = null,
                                   Func<double?>? dashboardFontSize = null,
                                   Func<string?>? dashboardFontMode = null,
                                   Func<string?>? pickPending = null,
                                   Func<string?>? askPending = null,
                                   Func<Session, bool>? realized = null,
                                   double? htmlZoom = null)
    {
        var activeId = SelectedSessionId;
        var activeWorkspaceId = activeId is { } id ? WorkspaceForSession(id)?.Id : null;
        var nodes = Workspaces.Select(workspace =>
        {
            var sessions = workspace.Sessions.Select(session =>
            {
                var idle = session.AgentIndicator.Status == AgentStatus.Idle;
                var status = idle ? null : StatusWire(session.AgentIndicator.Status);
                var statusPane = idle ? null : session.AgentIndicator.StatusPane is { } p ? PaneWire(p) : null;
                var surfaces = TerminalZoomSurfaces.AllCases
                    .Where(surface => surface.IsAvailable(session))
                    .Select(surface => new ControlSurfaceNode
                    {
                        Id = new TerminalSurfaceId(session.Id, surface).RawValue,
                        Kind = surface.WireName(),
                        Active = surface.IsActive(session),
                        Visible = surface.IsVisible(session),
                        PaneId = surface.PaneRole() is { } role && session.PaneToken(role) is { Length: > 0 } token
                            ? token
                            : null,
                        PendingMessages = surface.PaneRole() is { } mailRole ? PendingMessages(session.PaneToken(mailRole)) : null,
                    })
                    .ToArray();
                var left = foreground?.Invoke(session);
                var right = splitForeground?.Invoke(session);
                return new ControlSessionNode
                {
                    Id = session.Id.ToString("D").ToUpperInvariant(),
                    Name = session.DisplayName,
                    Cwd = (session.Content == SessionContent.Page ? ParentOf(session) : null)?.EffectiveCwd
                        ?? session.EffectiveCwd,
                    SplitCwd = session.HasSplit ? session.CwdFor(AgTerm.Core.Keymap.CommandContext.Pane.Right) : null,
                    Title = session.OscTitle,
                    Active = session.Id == activeId,
                    Parent = session.ParentId?.ToString("D").ToUpperInvariant(),
                    Collapsed = !session.IsExpanded && Companions(session.Id).Count > 0 ? true : null,
                    Content = session.Content == SessionContent.Page ? "page" : null,
                    Split = session.IsSplit,
                    HasSplit = session.HasSplit ? true : null,
                    SplitAxis = session.HasSplit ? SplitAxes.Wire(session.SplitAxis) : null,
                    SplitRatio = session.HasSplit ? session.SplitRatio : null,
                    SplitFocused = session.HasSplit ? session.SplitFocused : null,
                    Overlay = session.OverlayActive,
                    OverlaySizePercent = session.OverlayActive ? session.OverlaySizePercent : null,
            OverlayWidth = session.OverlayContentSize?.Width,
            OverlayHeight = session.OverlayContentSize?.Height,
                    PaneOverlays = session.OpenPaneOverlays is { Count: > 0 } paneOverlays
                        ? [.. paneOverlays.Select(OverlayPanes.Wire)]
                        : null,
                    HtmlOverlays = HtmlOverlayNodes(session, htmlZoom),
                    HiddenOverlays = session.HiddenOverlayNames is { Count: > 0 } hidden ? [.. hidden] : null,
                    Hud = HudNode(session),
                    Ask = session.AskPending is { } ask
                        ? new ControlSessionAsk
                        {
                            Id = ask.Id,
                            Pane = session.AskTargetPane is { } pane ? OverlayPanes.Wire(pane) : null,
                        }
                        : null,
                    Scratch = session.ScratchActive,
                    Flagged = session.Flagged,
                    Context = session.Context,
                    CommandWait = session.InitialCommand is not null && session.CommandWait ? true : null,
                    SplitCommandWait = session.SplitInitialCommand is not null && session.SplitCommandWait ? true : null,
                    Foreground = ProgramArgv(left),
                    SplitForeground = ProgramArgv(right),
                    ForegroundShell = left?.ShellName,
                    SplitForegroundShell = right?.ShellName,
                    // the PERSISTED overrides, never the transient pending payloads, so a read after
                    // one fired still reports what stays pinned.
                    RestoreCommand = session.RestoreCommand,
                    SplitRestoreCommand = session.SplitRestoreCommand,
                    Status = status,
                    StatusPane = statusPane,
                    StatusBlink = idle ? null : session.AgentIndicator.Blink ? true : null,
                    StatusColor = idle ? null : session.AgentIndicator.Color,
                    StatusShape = idle ? null
                        : session.AgentIndicator.Shape is { } shape ? ShapeWire(shape) : null,
                    StatusChangedAt = session.StatusChangedAt?.ToUnixTimeMilliseconds() / 1000.0,
                    LastSelectedAt = session.LastSelectedAt?.ToUnixTimeMilliseconds() / 1000.0,
                    Tint = session.Tint?.ColorName,
                    TintOn = session.Tint?.PartNames,
                    Info = session.Info?.Source,
                    InfoMarkdown = session.Info?.Markdown,
                    InfoHideAfter = session.Info?.HideAfter,
                    Background = session.BackgroundWatermark,
                    PaneBackgrounds = session.PaneBackgrounds.IsEmpty ? null : session.PaneBackgrounds,
                    Unseen = session.UnseenCount > 0 ? session.UnseenCount : null,
                    FontSize = fontSize?.Invoke(session),
                    SplitFontSize = splitFontSize?.Invoke(session),
                    ScratchFontSize = scratchFontSize?.Invoke(session),
                    Surfaces = surfaces,
                    Realized = realized?.Invoke(session) ?? false,
                };
            }).ToArray();
            return new ControlWorkspaceNode
            {
                Id = workspace.Id.ToString("D").ToUpperInvariant(),
                Name = workspace.Name,
                Active = workspace.Id == activeWorkspaceId,
                Focused = FocusedWorkspaceIds.Contains(workspace.Id) ? true : null,
                Collapsed = workspace.IsExpanded ? null : true,
                Tint = workspace.Tint?.ColorName,
                TintOn = workspace.Tint?.PartNames,
                Root = workspace.IsRoot ? true : null,
                Sessions = sessions,
                Theme = workspace.ThemeName,
                Icon = workspace.IconName,
            };
        }).ToArray();
        return new ControlTree
        {
            Workspaces = nodes,
            IdleMs = IdleMs(),
            AutoFollowMs = AutoFollowMs,
            AttentionIncludesActive = AttentionIncludesActive,
            AttentionNavigationAcrossWindows = AttentionNavigationAcrossWindows,
            SidebarVisible = SidebarVisible,
            SidebarMode = SidebarMode == SidebarMode.Flagged ? "flagged" : "tree",
            SidebarFlaggedLayout = FlaggedLayout.RawValue(),
            FlaggedOrder = FlaggedOrderReadback,
            LinkOpenMode = LinkMode.RawValue(),
            WorkspaceFilter = FocusEnabled,
            QuickVisible = quickVisible?.Invoke(),
            ZoomedSurface = zoomedSurface?.Invoke(),
            DashboardMembers = dashboardMembers?.Invoke(),
            DashboardHighlighted = dashboardHighlighted?.Invoke(),
            DashboardFontSize = dashboardFontSize?.Invoke(),
            DashboardFontMode = dashboardFontMode?.Invoke(),
            PickPending = pickPending?.Invoke(),
            AskPending = askPending?.Invoke(),
        };
    }

    private static string StatusWire(AgentStatus status) => status switch
    {
        AgentStatus.Idle => "idle",
        AgentStatus.Active => "active",
        AgentStatus.Completed => "completed",
        AgentStatus.Blocked => "blocked",
        _ => throw new ArgumentOutOfRangeException(nameof(status)),
    };

    private static string PaneWire(StatusPane pane) => pane switch
    {
        StatusPane.Left => "left",
        StatusPane.Right => "right",
        StatusPane.Scratch => "scratch",
        _ => throw new ArgumentOutOfRangeException(nameof(pane)),
    };

    private static string ShapeWire(StatusShape shape) => shape switch
    {
        StatusShape.Circle => "circle",
        StatusShape.Square => "square",
        StatusShape.Triangle => "triangle",
        StatusShape.Diamond => "diamond",
        StatusShape.Capsule => "capsule",
        StatusShape.Star => "star",
        _ => throw new ArgumentOutOfRangeException(nameof(shape)),
    };

    /// <summary>Creates a workspace and inserts it after the other named workspaces, before the root.
    /// When revealNewWorkspace (the default) and the focus filter is on, the new (empty) workspace
    /// joins the marked set so it is immediately
    /// visible. Pass collapsed: true to create it already collapsed in the sidebar (backs
    /// workspace.new --collapsed). An optional tint is set before the first save (workspace.new
    /// --tint). The new workspace becomes the current one until the selection
    /// moves when holdsTarget is true; null follows revealNewWorkspace.</summary>
    public Workspace AddWorkspace(string name, bool collapsed = false, bool revealNewWorkspace = true, bool? holdsTarget = null,
                                  SidebarTint? tint = null)
    {
        var workspace = new Workspace(TerminalText.Sanitized(name), isExpanded: !collapsed) { Tint = tint };
        Workspaces.Insert(NamedEndIndex, workspace);
        if (revealNewWorkspace) RevealNewFocusMember(workspace.Id);
        if (holdsTarget ?? revealNewWorkspace) _freshWorkspaceId = workspace.Id;
        ScheduleTreeChanged();
        Save();
        return workspace;
    }

    /// <summary>Backs workspace.select. A workspace with sessions selects its first one and takes
    /// the target back from a fresh workspace (the first session may already be the selection, which
    /// alone would not move it). An empty workspace has nothing to select: it joins the marked set
    /// while the focus filter is on, so it is not hidden, and it becomes the target. The root is not
    /// a workspace here.</summary>
    public bool SelectWorkspace(Guid workspaceId)
    {
        if (NamedWorkspaceIndex(workspaceId) is not { } index) return false;
        var workspace = Workspaces[index];
        if (workspace.Sessions.FirstOrDefault() is { } first)
        {
            SelectSession(first.Id);
            _freshWorkspaceId = null;
            return true;
        }
        var marked = new HashSet<Guid>(FocusedWorkspaceIds);
        RevealNewFocusMember(workspaceId);
        _freshWorkspaceId = workspaceId;
        if (!FocusedWorkspaceIds.SetEquals(marked)) Save();
        return true;
    }

    /// <summary>Whether a workspace step has somewhere to go: false in flagged mode, whatever its
    /// layout, and with no visible named workspace. The root is never a step target. A lone visible
    /// workspace is a dead end only while it is already current and the selection is inside it: when
    /// the current one is filtered out, or the sole focused one holds sessions the selection is not
    /// on, entering it is the point.</summary>
    public bool CanStepWorkspaces
    {
        get
        {
            if (SidebarMode != SidebarMode.Tree) return false;
            var ids = VisibleWorkspaces.Where(w => !w.IsRoot).Select(w => w.Id).ToList();
            if (ids.Count == 0) return false;
            if (CurrentWorkspaceId is not { } current || !ids.Contains(current)) return true;
            if (!(ids.Count == 1 && current == SoleFocusedWorkspaceId)) return ids.Count > 1;
            var selected = SelectedSessionId is { } id ? WorkspaceForSession(id)?.Id : null;
            return selected != current && Workspaces.Any(w => w.Id == current && w.Sessions.Count > 0);
        }
    }

    /// <summary>Steps the current workspace one place through the named VisibleWorkspaces, wrapping,
    /// via SelectWorkspace, so a focus filter confines it. Collapse state is not a term. A current
    /// workspace outside that set (the root included) lands on the end the step comes from. Returns
    /// the workspace it landed on, or null when there is nowhere to step. Backs wire workspace.go.</summary>
    public Guid? NavigateWorkspace(WorkspaceNavigation direction)
    {
        if (!CanStepWorkspaces) return null;
        var ids = VisibleWorkspaces.Where(w => !w.IsRoot).Select(w => w.Id).ToList();
        Guid target;
        var index = CurrentWorkspaceId is { } current ? ids.IndexOf(current) : -1;
        if (index >= 0)
        {
            var step = direction == WorkspaceNavigation.Next ? 1 : -1;
            target = ids[((index + step) % ids.Count + ids.Count) % ids.Count];
        }
        else
            target = direction == WorkspaceNavigation.Next ? ids[0] : ids[^1];
        return SelectWorkspace(target) ? target : null;
    }

    /// <summary>The first workspace whose name exactly equals name (case-sensitive, trimmed), or
    /// null when none matches or the name is blank. Backs session.new --workspace-name.</summary>
    public Workspace? WorkspaceNamed(string name)
    {
        if (Session.TrimmedOrNull(TerminalText.Sanitized(name)) is not { } needle) return null;
        return Workspaces.FirstOrDefault(w => w.Name == needle);
    }

    /// <summary>The workspace named name, created if none exists (idempotent); revealNewWorkspace
    /// (default true) is forwarded to AddWorkspace on the create path. Null only when blank. Backs
    /// --workspace-name --create-workspace.</summary>
    public Workspace? EnsureWorkspace(string name, bool revealNewWorkspace = true)
    {
        if (Session.TrimmedOrNull(TerminalText.Sanitized(name)) is not { } needle) return null;
        return WorkspaceNamed(needle) ?? AddWorkspace(needle, revealNewWorkspace: revealNewWorkspace, holdsTarget: revealNewWorkspace);
    }

    /// <summary>Creates a session in the given workspace and, when select is true (the default),
    /// selects it; select: false appends it in the background, leaving selection/focus/recency
    /// untouched (backs session.new --no-select). An optional name seeds CustomName (trimmed; blank
    /// = the auto basename). index null appends (default); set inserts at the clamped position,
    /// backing session.new --after/--before; a place inside another session's group moves past that
    /// group. An optional tint is set before the first save (session.new --tint). parentId makes the
    /// session a companion, and content says what its row shows. configure sets the rest before the session is shown,
    /// because showing it starts its process. Returns null if no workspace matches.</summary>
    public Session? AddSession(Guid toWorkspace, string cwd, string? command = null,
                               string? name = null, bool wait = false, int? at = null, bool select = true,
                               SidebarTint? tint = null, Guid? parentId = null,
                               SessionContent content = SessionContent.Terminal,
                               Action<Session>? configure = null)
    {
        var wsIndex = Workspaces.FindIndex(w => w.Id == toWorkspace);
        if (wsIndex < 0) return null;
        var session = new Session(TerminalText.Sanitized(cwd),
            customName: name is null ? null : Session.TrimmedOrNull(TerminalText.Sanitized(name)), content: content)
        {
            InitialCommand = command,
            CommandWait = wait,
            Tint = tint,
            ParentId = parentId,
        };
        configure?.Invoke(session);
        WatchPaneFocus(session);
        var siblings = Workspaces[wsIndex].Sessions;
        siblings.Insert(at is null && parentId is null
            ? siblings.Count : InsertionIndex(session, at ?? siblings.Count, siblings), session);
        // a background add (session.new --no-select) leaves selection/focus/recency untouched —
        // and, headless, stays UNREALIZED (upstream: no view is shown, so no surface exists until
        // a select). The live host's eager deck realizes it right here instead.
        if (select)
        {
            EmitSessionCreated(session, toWorkspace); // ahead of the selection: a consumer hears of the session before its selection
            SelectedSessionId = session.Id;
            DisableFocusIfSelectionOutsideSet(session.Id); // a control-driven add into another workspace must reveal it
            RecordRecency();
            RealizeIfShown(session);
            SelectionChanged?.Invoke();
        }
        else
        {
            if (EagerSurfaceRealization) RealizeIfShown(session);
            EmitSessionCreated(session, toWorkspace);
        }
        Save();
        return session;
    }

    /// <summary>
    /// Selects a session (or clears the selection when passed null) and persists. A non-null id
    /// that matches no session is ignored, leaving the current selection untouched; null always
    /// deselects. Visiting a session clears its unseen badge. An autoReset agent indicator (the
    /// one-time completed flash) is reset to idle on BOTH the session moved to and the one moved
    /// from; a non-autoReset indicator is left untouched (keep-state).
    /// </summary>
    public void SelectSession(Guid? sessionId, IReadOnlyList<Guid>? sidebarSelection = null)
    {
        if (sessionId is { } wanted && SessionWithId(wanted) is null) return;
        var previous = SelectedSessionId;
        SelectedSessionId = sessionId;
        if (sessionId is { } shown && SessionWithId(shown) is { } visible) RealizeIfShown(visible);
        if (sidebarSelection is not null)
        {
            SetSidebarSelection(sidebarSelection);
        }
        else
        {
            ReplaceSidebarSelection(sessionId);
        }
        DisableFocusIfSelectionOutsideSet(sessionId);
        if (sessionId is { } visited) ClearUnseen(visited);
        ClearAutoResetIndicator(sessionId); // visit: you've seen it
        ClearAutoResetIndicator(previous);  // leave: a one-time status must not linger on the row you left
        RecordRecency();
        ScheduleSave(); // selection fires on every click/keystroke — coalesce the writes
        SelectionChanged?.Invoke();
        NotifySidebar(); // the debounced save must not delay the row-highlight refresh
    }


    /// <summary>Reset a session's agent indicator to idle when it is marked autoReset (the one-time
    /// completed flash). No-op for null / an unknown id / a non-autoReset indicator.</summary>
    private void ClearAutoResetIndicator(Guid? id)
    {
        if (id is not { } target) return;
        if (SessionWithId(target) is not { } session || !session.AgentIndicator.AutoReset) return;
        SetAgentIndicator(new AgentIndicator(), target);
    }

    /// <summary>Clears a session's unseen-notification badge — it's been looked at. No-op for an
    /// unknown id. Not persisted (the count is ephemeral), so it never triggers a Save.</summary>
    public void ClearUnseen(Guid sessionId)
    {
        if (SessionWithId(sessionId) is not { } session) return;
        session.UnseenCount = 0;
        NotifySidebar();
    }

    /// <summary>Pushes the current selection to the front of the recency stack (the Ctrl-Tab
    /// order). No-op when nothing is selected.</summary>
    internal void RecordRecency()
    {
        if (SelectedSessionId is { } id) SessionRecency.Push(id);
    }

    internal void RemoveFromRecency(Guid id) => SessionRecency.Remove(id);

    /// <summary>Removes a session, tears down its surfaces, and — if it was the active session —
    /// reselects the most-recently-active surviving session in scope, falling back to the
    /// positional neighbor. A parent takes its companions with it, under one Recent Closed entry,
    /// whose id is the answer when one was written.</summary>
    public Guid? CloseSession(Guid sessionId)
    {
        if (LocationOfSession(sessionId) is not { } location) return null;
        var workspace = Workspaces[location.WorkspaceIndex];
        var companions = Companions(sessionId);
        Session[] group = [.. companions.Reverse(), workspace.Sessions[location.SessionIndex]];
        var wasActive = group.Any(s => s.Id == SelectedSessionId);
        foreach (var member in group)
        {
            CancelPendingAsk(member);
            CloseHudOf(member);
            ClearInfoOf(member);
        }
        workspace.Sessions.RemoveRange(location.SessionIndex, group.Length);
        foreach (var member in group) EmitSessionClosed(member, workspace.Id);
        var recent = RecordRecentClosedSession(group[^1], workspace.Id, workspace.Name,
            location.WorkspaceIndex, location.SessionIndex, companions: companions);
        foreach (var member in group)
        {
            member.Surface?.Teardown();
            member.SplitSurface?.Teardown();
            member.OverlaySurface?.Teardown();
            ReleasePanePagesOf(member);
            member.TeardownPaneOverlays();
            ReleaseHtmlOverlayOf(member);
            member.ScratchSurface?.Teardown();
            WatermarkStorage.RemoveRenderedText(member.Id, _stateDirectory); // drop any rendered .text PNG; the session is gone
            ScrollbackStorage.Remove(member.Id, _stateDirectory);
            SessionRecency.Remove(member.Id);
        }
        if (wasActive)
        {
            SelectedSessionId = CloseReselectionTarget(location, sessionId);
            ReplaceSidebarSelection(SelectedSessionId);
            DisableFocusIfSelectionOutsideSet(SelectedSessionId); // the reselected session may live outside the marked set
            RecordRecency();
        }
        else
        {
            PruneSidebarSelection();
        }
        DropFromFlaggedOrder(group.Select(s => s.Id));
        FinalizeParkedCompanions([sessionId]);
        Save();
        return recent;
    }

    /// <summary>Closes a session and its companions only while the companions are exactly the expected
    /// ones, so that one opened after the caller read the tree is not closed with the rest.</summary>
    public CheckedSessionClose CloseSessionChecked(Guid sessionId, IReadOnlySet<Guid> expectCompanions)
    {
        if (SessionWithId(sessionId) is null)
            return CheckedSessionClose.Refused(CheckedCloseRefusal.MissingSession);
        // by parent and not by position: a copy of the target listed first would hide the companions of the other
        var companions = Workspaces.SelectMany(w => w.Sessions).Where(s => s.ParentId == sessionId)
            .Select(s => s.Id).ToArray();
        if (!expectCompanions.SetEquals(companions))
            return CheckedSessionClose.Refused(CheckedCloseRefusal.CompanionsChanged);
        Guid[] closing = [sessionId, .. companions];
        var closingIds = closing.ToHashSet();
        var liveMatches = Workspaces.SelectMany(w => w.Sessions).Count(s => closingIds.Contains(s.Id));
        if (liveMatches != closingIds.Count || PendingHeldSessionIds().Overlaps(closingIds))
            return CheckedSessionClose.Refused(CheckedCloseRefusal.AmbiguousSession);
        // CloseSession takes the rows listed under the target, so a companion stored apart from them would stay open
        if (!Companions(sessionId).Select(s => s.Id).ToHashSet().SetEquals(companions))
            return CheckedSessionClose.Refused(CheckedCloseRefusal.AmbiguousSession);
        // CloseSession would end their undo
        if (PendingCloseMemberSessions().Any(s => s.ParentId is { } parent && closingIds.Contains(parent)))
            return CheckedSessionClose.Refused(CheckedCloseRefusal.ParkedCompanions);
        return new CheckedSessionClose(closing, CloseSession(sessionId));
    }

    /// <summary>Whether a named workspace may be removed: the last one may go too, leaving the root.</summary>
    public bool CanRemoveWorkspace => NamedWorkspaces.Count > 0;

    /// <summary>Removes a named workspace and every session in it, tearing down each session's surfaces
    /// and pruning them from the recency stack. No-op for the root or an unknown id. If
    /// the active session lived in the removed workspace, reselects the first session of a
    /// remaining workspace, or null when no sessions remain.</summary>
    public void RemoveWorkspace(Guid workspaceId)
    {
        if (NamedWorkspaceIndex(workspaceId) is not { } index) return;
        var workspace = Workspaces[index];
        foreach (var session in workspace.Sessions)
        {
            CancelPendingAsk(session);
            CloseHudOf(session);
            ClearInfoOf(session);
        }
        var removingActive = SelectedSessionId is { } active
            && workspace.Sessions.Any(s => s.Id == active);
        // the membership is recorded BEFORE DropFocusMember prunes it, so Reopen Recent can re-mark it
        RecordRecentClosedWorkspace(workspace, removingActive ? SelectedSessionId : null,
            focusMember: FocusedWorkspaceIds.Contains(workspaceId));
        foreach (var session in workspace.Sessions) EmitSessionClosed(session, workspace.Id);
        if (workspace.Sessions.Count == 0) ScheduleTreeChanged();
        foreach (var session in workspace.Sessions)
        {
            session.Surface?.Teardown();
            session.SplitSurface?.Teardown();
            session.OverlaySurface?.Teardown();
            ReleasePanePagesOf(session);
            session.TeardownPaneOverlays();
            ReleaseHtmlOverlayOf(session);
            session.ScratchSurface?.Teardown();
            WatermarkStorage.RemoveRenderedText(session.Id, _stateDirectory); // drop any rendered .text PNG; the session is gone
            ScrollbackStorage.Remove(session.Id, _stateDirectory);
            SessionRecency.Remove(session.Id);
        }
        DropFocusMember(workspaceId); // a marked root is gone; the filter goes with the last member
        Workspaces.RemoveAt(index);
        ForgetFreshWorkspace(workspaceId);
        if (removingActive)
        {
            SelectedSessionId = WorkspaceRemovalTarget(index);
            ReplaceSidebarSelection(SelectedSessionId);
            DisableFocusIfSelectionOutsideSet(SelectedSessionId); // the reselected session may live outside the marked set
            RecordRecency();
        }
        else
        {
            PruneSidebarSelection();
        }
        DropFromFlaggedOrder(workspace.Sessions.Select(s => s.Id));
        FinalizeParkedCompanions(workspace.Sessions.Select(s => s.Id));
        Save();
    }

    /// <summary>Moves a named workspace to index among the named workspaces, mirroring MoveSession's
    /// remove/clamp/insert/save shape; the root stays last. No-op on the root or an unknown id.</summary>
    public void MoveWorkspace(Guid id, int at)
    {
        if (NamedWorkspaceIndex(id) is not { } current) return;
        var before = Workspaces.Select(w => w.Id).ToArray();
        var workspace = Workspaces[current];
        Workspaces.RemoveAt(current);
        var dest = Math.Max(0, Math.Min(at, NamedEndIndex));
        Workspaces.Insert(dest, workspace);
        if (!before.SequenceEqual(Workspaces.Select(w => w.Id))) ScheduleTreeChanged();
        Save();
    }

    /// <summary>Reorders a named workspace one relative step among the named workspaces, reusing
    /// MoveWorkspace. No-op (no write) on the root, an unknown id, or when the move would leave order
    /// unchanged.</summary>
    public void ReorderWorkspace(Guid id, ReorderDirection direction)
    {
        if (NamedWorkspaceIndex(id) is not { } current) return;
        if (direction.DestinationIndex(current, NamedWorkspaces.Count) is not { } dest) return;
        MoveWorkspace(id, dest);
    }

    /// <summary>The owning workspace id, the session's index within it, and that workspace's session
    /// count, or null for an unknown id.</summary>
    public (Guid Workspace, int Index, int Count)? SessionLocation(Guid ofSession)
    {
        if (LocationOfSession(ofSession) is not { } loc) return null;
        var workspace = Workspaces[loc.WorkspaceIndex];
        return (workspace.Id, loc.SessionIndex, workspace.Sessions.Count);
    }

    /// <summary>
    /// Steps the selection through the flattened VISIBLE/FILTERED session list (NavigableSessions),
    /// in the sidebar's visual order. Next/Previous move one and WRAP at the ends WITHIN the
    /// filtered set; First/Last jump to the ends of the filtered list. With no/invalid current
    /// selection, Next/Previous land on its first session. No-op when the filtered list is empty.
    /// Routes through SelectSession, inheriting recency, badge clearing, persistence, and workspace
    /// derivation.
    /// </summary>
    public void NavigateSession(SessionNavigation direction)
    {
        var sessions = NavigableSessions;
        var ids = sessions.Select(s => s.Id).ToList();
        if (ids.Count == 0) return;
        var first = ids[0];
        var last = ids[^1];
        Guid target;
        switch (direction)
        {
            case SessionNavigation.First:
                target = first;
                break;
            case SessionNavigation.Last:
                target = last;
                break;
            case SessionNavigation.Next:
            case SessionNavigation.Previous:
                if (SelectedSessionId is { } current && ids.IndexOf(current) is var i and >= 0)
                {
                    var step = direction == SessionNavigation.Next ? 1 : -1;
                    target = ids[((i + step) % ids.Count + ids.Count) % ids.Count]; // cycle within the filtered set
                }
                else
                {
                    target = first; // no/invalid selection -> first
                }
                break;
            case SessionNavigation.NextAttention:
            case SessionNavigation.PreviousAttention:
                if (AttentionTarget(sessions, forward: direction == SessionNavigation.NextAttention)
                    is not { } found) return;
                target = found;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(direction));
        }
        SelectSession(target);
    }

    /// <summary>The next/previous session needing attention (status blocked or completed) in the
    /// flattened order, scanning from the current selection and WRAPPING around. The current session
    /// is excluded, so repeated steps cycle through the others. With no/invalid selection the scan
    /// starts from the tree end opposite the direction. Null when no other attention session exists.</summary>
    private Guid? AttentionTarget(IReadOnlyList<Session> sessions, bool forward)
    {
        var ids = sessions.Select(s => s.Id).ToList();
        var count = ids.Count;
        if (count == 0) return null;
        var step = forward ? 1 : -1;
        int? curIndex = SelectedSessionId is { } current && ids.IndexOf(current) is var found and >= 0
            ? found : null;
        var start = curIndex ?? (forward ? -1 : count);
        for (var k = 1; k <= count; k++)
        {
            var idx = ((start + step * k) % count + count) % count;
            if (curIndex is { } cur && idx == cur) break; // wrapped back to the current session, none other
            if (StopsAttentionNavigation(sessions[idx])) return ids[idx];
        }
        return null;
    }

    /// <summary>Whether next/previous attention navigation stops on this session: blocked or
    /// completed, plus active when attentionIncludesActive is on. NeedsAttention itself is unchanged,
    /// so auto-follow, the bell and the attention list keep their rule.</summary>
    public bool StopsAttentionNavigation(Session session) =>
        session.AgentIndicator.Status.NeedsAttention()
        || (AttentionIncludesActive && session.AgentIndicator.Status == AgentStatus.Active);

    /// <summary>Records a session's terminal font size (points) and persists it. No-ops when
    /// unchanged. The save is debounced (~0.3 s) so a font ramp coalesces into one write.</summary>
    public void SetFontSize(Guid sessionId, double size)
    {
        if (SessionWithId(sessionId) is not { } session || session.FontSize == size) return;
        session.FontSize = size;
        ScheduleSave();
    }

    /// <summary>Clears every session's per-session font-size override (back to the app default).
    /// No-ops (no write) when nothing was overridden.</summary>
    public void ResetSessionFontSizes()
    {
        var changed = false;
        foreach (var workspace in Workspaces)
        {
            foreach (var session in workspace.Sessions.Where(s => s.FontSize is not null))
            {
                session.FontSize = null;
                changed = true;
            }
        }
        if (changed) Save();
    }

    /// <summary>Raised whenever the sidebar visibility actually changes — the analogue of the
    /// upstream .agtermSidebarVisibilityChanged notification the control server observes to refresh
    /// its window.list cache.</summary>
    public event Action? SidebarVisibilityChanged;

    /// <summary>Sets this window's sidebar visibility and persists it. Clean no-op (no write) when
    /// unchanged, so callers can delta-compute their desired state without duplicating the
    /// persistence gate.</summary>
    public void SetSidebarVisible(bool visible)
    {
        if (SidebarVisible == visible) return;
        SidebarVisible = visible;
        Save();
        SidebarVisibilityChanged?.Invoke();
    }

    /// <summary>Flips this window's sidebar visibility and persists the new state.</summary>
    public void ToggleSidebarVisible() => SetSidebarVisible(!SidebarVisible);

    /// <summary>Sets this window's sidebar width clamped to the drag bounds and persists it; a clean
    /// no-op (no write) when the clamped width is already current. The divider drag keeps writing the
    /// property per tick and saves once on release, so it does not come through here.</summary>
    public void SetSidebarWidth(double width)
    {
        var clamped = Math.Clamp(width, SidebarWidthMin, SidebarWidthMax);
        if (SidebarWidth == clamped) return;
        SidebarWidth = clamped;
        Save();
    }

    /// <summary>Sets the sidebar mode and persists it. Clean no-op (no write) when unchanged.</summary>
    public void SetSidebarMode(SidebarMode mode)
    {
        if (SidebarMode == mode) return;
        SidebarMode = mode;
        PruneSidebarSelection();
        ReselectIfSelectionHidden();
        Save();
    }


    /// <summary>Sets one named workspace's expand/collapse state and persists it. Clean no-op (no write)
    /// for the root, an unknown id or when unchanged. A collapse also folds a workspace the sidebar reveal
    /// opened, which changes the rows but saves nothing.</summary>
    public void SetWorkspaceExpanded(Guid id, bool expanded)
    {
        if (NamedWorkspaceIndex(id) is not { } index) return;
        var folded = !expanded && ForgetRevealedWorkspace(id);
        if (Workspaces[index].IsExpanded == expanded)
        {
            if (folded) NotifySidebar();
            return;
        }
        Workspaces[index].IsExpanded = expanded;
        Save();
    }

    /// <summary>Marks each named workspace expanded iff its id is in expandedIds and persists the
    /// collapse state; the root is left alone. One Save for the whole diff; a clean no-op (no write)
    /// when nothing changed. The sidebar reveal keeps open only the workspaces in the set.</summary>
    public void SetWorkspacesExpanded(IReadOnlySet<Guid> expandedIds)
    {
        var changed = false;
        var folded = KeepRevealedWorkspaces(expandedIds);
        foreach (var workspace in NamedWorkspaces)
        {
            var expanded = expandedIds.Contains(workspace.Id);
            if (workspace.IsExpanded != expanded)
            {
                workspace.IsExpanded = expanded;
                changed = true;
            }
        }
        if (changed) Save();
        else if (folded) NotifySidebar();
    }

    /// <summary>Expands every workspace (wire sidebar.expand, palette Expand Workspaces). A no-op while
    /// the sidebar shows no workspace rows (the flat flagged layouts).</summary>
    public void ExpandAllWorkspaces()
    {
        if (!RendersWorkspaceRows) return;
        SetWorkspacesExpanded(Workspaces.Select(w => w.Id).ToHashSet());
    }

    /// <summary>Collapses every workspace except the current one (wire sidebar.collapse, palette
    /// Collapse Workspaces), the same resolution as --target active. A no-op while the sidebar shows
    /// no workspace rows.</summary>
    public void CollapseOtherWorkspaces()
    {
        if (!RendersWorkspaceRows) return;
        var keep = new HashSet<Guid>();
        if (CurrentWorkspaceId is { } current)
            keep.Add(current);
        SetWorkspacesExpanded(keep);
    }


    /// <summary>Sets (or clears) a session's flag — the durable flagged working-set membership.
    /// Persists the change. Clean no-op (no write) for an unknown id or when the flag is already in
    /// the requested state.</summary>
    public void SetFlag(bool on, Guid forSession)
    {
        if (SessionWithId(forSession) is not { } session || session.Flagged == on) return;
        session.Flagged = on;
        if (on) AppendFlaggedArrivals();
        else DropFromFlaggedOrder([forSession]);
        PruneSidebarSelection();
        ReselectIfSelectionHidden();
        Save();
    }

    /// <summary>Sets (or clears) multiple sessions' flags in one save. Unknown ids are ignored.</summary>
    public void SetFlag(bool on, IReadOnlyList<Guid> forSessions)
    {
        var targetIds = new HashSet<Guid>(forSessions);
        if (targetIds.Count == 0) return;
        var changed = false;
        foreach (var workspace in Workspaces)
        {
            foreach (var session in workspace.Sessions
                         .Where(s => targetIds.Contains(s.Id) && s.Flagged != on))
            {
                session.Flagged = on;
                changed = true;
            }
        }
        if (changed)
        {
            if (on) AppendFlaggedArrivals();
            else DropFromFlaggedOrder(targetIds);
            PruneSidebarSelection();
            ReselectIfSelectionHidden(); // the batch can unflag the active session too
            Save();
        }
    }

    /// <summary>Whether every session of the workspace is flagged; false for an empty or unknown
    /// workspace. The one predicate behind the row menu's Flag All/Unflag All label and
    /// workspace.flag toggle.</summary>
    public bool AllSessionsFlagged(Guid workspaceId) =>
        Workspaces.FirstOrDefault(w => w.Id == workspaceId) is { Sessions.Count: > 0 } workspace
        && workspace.Sessions.All(s => s.Flagged);

    /// <summary>Applies one workspace.flag mode to EVERY session of the workspace, including ones the
    /// flagged view hides. Toggle unflags all only when all are flagged, otherwise flags all, so a
    /// mixed workspace converges instead of inverting per session.</summary>
    public void ApplyWorkspaceFlag(ControlToggleMode mode, Guid workspaceId)
    {
        if (Workspaces.FirstOrDefault(w => w.Id == workspaceId) is not { } workspace) return;
        SetFlag(mode.DesiredValue(AllSessionsFlagged(workspaceId)), workspace.Sessions.Select(s => s.Id).ToList());
    }

    /// <summary>Sets (or clears) a session's background watermark and persists it. With a pane it sets
    /// or clears only that pane's override; without one only the session default, never an override.
    /// Clean no-op (no write) for an unknown id or when the spec is unchanged, so a repeated
    /// session.background set is idempotent. Returns whether the spec actually CHANGED, so the host
    /// can gate the per-surface config apply on a real change.</summary>
    public bool SetBackgroundWatermark(BackgroundWatermark? watermark, Guid forSession, StatusPane? pane = null)
    {
        if (SessionWithId(forSession) is not { } session)
            return false;
        var previous = pane is { } p ? session.PaneBackgrounds[p] : session.BackgroundWatermark;
        if (previous == watermark)
            return false;
        if (pane is { } target)
        {
            session.PaneBackgrounds = session.PaneBackgrounds.With(target, watermark);
            Save();
            return true;
        }
        session.BackgroundWatermark = watermark;
        // a .text watermark owns a rendered <id>.png; switching to anything that isn't .text leaves
        // it id-keyed but unreferenced, so drop it here.
        if (previous?.Kind == WatermarkKind.Text && watermark?.Kind != WatermarkKind.Text)
        {
            WatermarkStorage.RemoveRenderedText(forSession, _stateDirectory);
        }
        Save();
        return true;
    }

    /// <summary>Unflags every session across all workspaces in one Save. No-ops (no write) when
    /// nothing is flagged. Backs the Clear Flagged action and the session.flag clear control mode.</summary>
    public void ClearFlags()
    {
        // parked pending-close ids go too, so an undo after the clear appends
        _flaggedOrder.Clear();
        var changed = false;
        foreach (var workspace in Workspaces)
        {
            foreach (var session in workspace.Sessions.Where(s => s.Flagged))
            {
                session.Flagged = false;
                changed = true;
            }
        }
        if (changed)
        {
            PruneSidebarSelection();
            Save();
        }
    }

    /// <summary>The session set navigation operates over — the VISIBLE/FILTERED set, not the whole
    /// tree: the flagged sessions in flagged sidebar mode, in the order the layout shows them, the
    /// marked workspaces' sessions while the focus filter is on, else all sessions.</summary>
    public List<Session> NavigableSessions =>
        SidebarMode != SidebarMode.Flagged
            ? VisibleWorkspaces.SelectMany(w => w.Sessions).ToList()
            : FlaggedLayout == FlaggedViewLayout.Tree ? FlaggedSessions : OrderedFlaggedSessions;

    // MARK: - Persistence

    /// <summary>Builds a Snapshot value of the current tree. Each session captures its live
    /// CurrentCwd (or InitialCwd if no PWD report has arrived).</summary>
    public Snapshot Snapshot()
    {
        var workspaceSnapshots = Workspaces.Select(workspace => new WorkspaceSnapshot
        {
            Id = workspace.Id,
            Name = workspace.Name,
            Sessions = workspace.Sessions.Where(s => s.IsPersistable).Select(SessionSnapshot).ToArray(),
            // only a collapsed workspace writes the flag; an expanded one omits it (null) so an
            // all-expanded tree serializes identically to a legacy snapshot.
            Collapsed = workspace.IsExpanded ? null : true,
            Tint = workspace.Tint,
            Root = workspace.IsRoot ? true : null,
            Theme = workspace.ThemeName,
            Icon = workspace.IconName,
        }).ToArray();
        var saved = workspaceSnapshots.SelectMany(w => w.Sessions).Select(s => s.Id).ToHashSet();
        var recency = SessionRecency.Items.Where(saved.Contains).ToArray();
        return new Snapshot
        {
            SelectedSessionId = SavedSelection(saved, recency),
            Workspaces = workspaceSnapshots,
            SidebarWidth = SidebarWidth,
            SidebarVisible = SidebarVisible,
            SidebarMode = SidebarMode,
            FocusedWorkspaceIds = FocusedWorkspaceIds.Count == 0
                ? null
                : Workspaces.Where(w => FocusedWorkspaceIds.Contains(w.Id)).Select(w => w.Id).ToArray(),
            FocusEnabled = FocusEnabled ? true : null,
            SessionRecency = recency,
            FlaggedOrder = FlaggedOrderReadbackIds(saved),
        };
    }

    // a page companion is not in the snapshot, so naming it would restore a window with nothing selected
    private Guid? SavedSelection(HashSet<Guid> saved, Guid[] recency)
    {
        if (SelectedSessionId is not { } selected) return null;
        if (saved.Contains(selected)) return selected;
        return recency.Length > 0 ? recency[0]
            : DisplayWorkspaces.SelectMany(w => w.Sessions).FirstOrDefault(s => saved.Contains(s.Id))?.Id;
    }

    private Guid[]? FlaggedOrderReadbackIds(HashSet<Guid> saved)
    {
        var ids = OrderedFlaggedSessions.Select(s => s.Id).Where(saved.Contains).ToArray();
        return ids.Length == 0 ? null : ids;
    }

    /// <summary>
    /// Rebuilds the tree from a snapshot: fresh Sessions (surfaces and shells spawn lazily on first
    /// display) keyed by the persisted ids so the restored SelectedSessionId still resolves.
    /// Replaces the current state wholesale. Deliberately does NOT call Save: it loads what was
    /// just read from disk. launchRestore marks an APP-BOOTSTRAP restore and is the only thing that
    /// arms a persisted session.restore override for this launch; it defaults to false because a
    /// mid-process window reload must not execute anything.
    /// </summary>
    public void Restore(Snapshot snapshot, bool launchRestore = false)
    {
        _restoringSelection = true;
        try
        {
            RestoreCore(snapshot, launchRestore);
        }
        finally
        {
            _restoringSelection = false;
        }
    }

    private void RestoreCore(Snapshot snapshot, bool launchRestore)
    {
        _freshWorkspaceId = null;
        ForgetSidebarReveal();
        // fold workspaces sharing an id, and a second root, into the first occurrence, and keep only
        // the first snapshot of any repeated session id, wherever it sits: a file written by a build that could
        // duplicate either stays unreachable past the first match otherwise, and re-saves the corruption.
        var seenSessionIds = new HashSet<Guid>();
        var restored = new List<Workspace>();
        foreach (var workspaceSnapshot in snapshot.Workspaces)
        {
            var sessions = workspaceSnapshot.Sessions
                .Where(s => seenSessionIds.Add(s.Id))
                .Select(s => SessionFrom(s, launchRestore))
                .ToList();
            var isRoot = workspaceSnapshot.Root == true;
            var existing = restored.FindIndex(w => w.Id == workspaceSnapshot.Id || (isRoot && w.IsRoot));
            if (existing >= 0)
            {
                restored[existing].Sessions.AddRange(sessions);
                continue;
            }
            // absent/null collapsed → expanded (back-compat with snapshots written before the field existed).
            restored.Add(new Workspace(workspaceSnapshot.Id, workspaceSnapshot.Name, sessions,
                isExpanded: !(workspaceSnapshot.Collapsed ?? false), isRoot: isRoot)
            {
                Tint = workspaceSnapshot.Tint,
                ThemeName = workspaceSnapshot.Theme,
                IconName = workspaceSnapshot.Icon,
            });
        }
        foreach (var workspace in restored) RegroupCompanions(workspace);
        Workspaces = restored;
        // clamp on restore (not just null-default) so a corrupt or hand-edited snapshot can't drive
        // an out-of-range frame width; the drag path clamps to the same bounds.
        SidebarWidth = Math.Min(SidebarWidthMax,
            Math.Max(SidebarWidthMin, snapshot.SidebarWidth ?? SidebarWidthDefault));
        SidebarVisible = snapshot.SidebarVisible ?? true;
        SidebarMode = snapshot.SidebarMode ?? SidebarMode.Tree;
        RestoreFlaggedOrder(snapshot.FlaggedOrder);
        RestoreFocus(snapshot);
        if (snapshot.SelectedSessionId is { } id && SessionWithId(id) is null)
        {
            SelectedSessionId = null;
        }
        else
        {
            SelectedSessionId = snapshot.SelectedSessionId;
        }
        ReplaceSidebarSelection(SelectedSessionId);
        // re-seed the Ctrl-Tab order from the persisted list (dropping ids not in the restored tree)
        // so the switcher works right after relaunch; the restored selection floats to the front.
        var restoredIds = Workspaces.SelectMany(w => w.Sessions).Select(s => s.Id).ToHashSet();
        SessionRecency = new RecencyStack<Guid>(
            items: (snapshot.SessionRecency ?? Array.Empty<Guid>()).Where(restoredIds.Contains));
        RecordRecency();
        // LAST, after the recency stack is re-seeded: the pick is most-recent-first, so earlier it finds an empty stack.
        ReselectIfSelectionHidden();
        ResetPaneFocusBaseline();
    }

    /// <summary>Persists the current state eagerly. Called after every structural mutation and on
    /// terminate. Cancels any pending debounced save first. A write failure is logged and
    /// swallowed — a transient disk error must not bring down the model.</summary>
    public void Save()
    {
        SaveChecked();
        // every persisted mutation is (at least potentially) a sidebar-visible change; the event
        // is a coarse invalidation and the view's diff makes over-notification cheap
        NotifySidebar();
    }

    /// <summary>Save that REPORTS whether the write landed instead of swallowing the failure, for a
    /// caller whose acknowledgement must not outrun the disk (SetRestoreCommand). A failed save is
    /// rolled back by that caller so memory keeps matching disk.</summary>
    public bool SaveChecked()
    {
        _saveDebouncer.Cancel();
        try
        {
            _persistence.Save(Snapshot());
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log($"save failed: {e.Message}");
            return false;
        }
    }

    /// <summary>Debounces a Save ~0.3 s out, coalescing the rapid selection/font writes. Used only
    /// by SelectSession/SetFontSize; structural mutations call Save immediately.</summary>
    private void ScheduleSave()
    {
        _saveDebouncer.Schedule(SaveDebounceInterval, Save);
    }

    /// <summary>Drops any pending debounced save WITHOUT writing — unlike Save, which cancels then
    /// writes. Used when the owning window is being deleted: the per-window file is about to be
    /// removed, so a scheduled save must be dropped rather than flushed.</summary>
    public void CancelPendingSave() => _saveDebouncer.Cancel();

    private void Log(string message) => LogSink?.Invoke(message);

    // MARK: - Derivation

    /// <summary>The workspace that owns the given session, if any.</summary>
    public Workspace? WorkspaceForSession(Guid sessionId)
    {
        if (LocationOfSession(sessionId) is not { } location) return null;
        return Workspaces[location.WorkspaceIndex];
    }

    /// <summary>The session with the given id across all workspaces, if any.</summary>
    public Session? SessionWithId(Guid sessionId)
    {
        foreach (var workspace in Workspaces)
        {
            if (workspace.Sessions.FirstOrDefault(s => s.Id == sessionId) is { } session) return session;
        }
        return null;
    }

    internal (int WorkspaceIndex, int SessionIndex)? LocationOfSession(Guid sessionId)
    {
        for (var wi = 0; wi < Workspaces.Count; wi++)
        {
            var si = Workspaces[wi].Sessions.FindIndex(s => s.Id == sessionId);
            if (si >= 0) return (wi, si);
        }
        return null;
    }

    private List<Guid> OrderedSessionIds(IReadOnlySet<Guid> matching) =>
        DisplayWorkspaces.SelectMany(w => w.Sessions).Select(s => s.Id).Where(matching.Contains).ToList();

    /// <summary>Picks the next selection after removing the session at location. Prefers the
    /// session that shifted into the removed slot, then the previous one in that workspace, then
    /// the first session of any remaining workspace in display order.</summary>
    internal Guid? ReselectionTarget((int WorkspaceIndex, int SessionIndex) after)
    {
        var sessions = Workspaces[after.WorkspaceIndex].Sessions;
        if (after.SessionIndex < sessions.Count) return sessions[after.SessionIndex].Id;
        if (after.SessionIndex > 0 && sessions.Count > 0)
        {
            return sessions[Math.Min(after.SessionIndex - 1, sessions.Count - 1)].Id;
        }
        foreach (var workspace in DisplayWorkspaces)
        {
            if (workspace.Sessions.FirstOrDefault() is { } first) return first.Id;
        }
        return null;
    }

    internal SessionSnapshot SessionSnapshot(Session session) => session.ToSnapshot();

    internal WorkspaceSnapshot WorkspaceSnapshot(Workspace workspace) => workspace.ToSnapshot();

    /// <summary>Rebuilds one session from its snapshot. launchRestore marks an APP-BOOTSTRAP
    /// restore, the only path allowed to arm a persisted restoreCommand override for this launch by
    /// copying it into the transient PendingRestoreCommand the surface factory consumes.
    ///
    /// A split hidden at the last quit comes back hidden, with the focus on the left pane. Split
    /// fields of a session saved without a split are DROPPED here, the same rule CloseSplit applies
    /// when the pane goes away.
    ///
    /// Captured foreground commands are armed only by the launch restore, like the override.</summary>
    internal Session SessionFrom(SessionSnapshot snapshot, bool launchRestore = false)
    {
        var session = new Session(snapshot.Cwd, snapshot.Id, snapshot.CustomName)
        {
            IsSplit = snapshot.IsSplit ?? false,
            FontSize = snapshot.FontSize,
            InitialSplitCwd = snapshot.SplitCwd,
            SplitRatio = snapshot.SplitRatio is { } ratio ? ClampSplitRatio(ratio) : null,
            Flagged = snapshot.Flagged ?? false,
            Context = snapshot.Context,
            Tint = snapshot.Tint,
            InitialCommand = snapshot.InitialCommand,
            CommandWait = snapshot.CommandWait ?? false,
            WasRestored = true,
            BackgroundWatermark = snapshot.BackgroundWatermark,
            RestoreCommand = snapshot.RestoreCommand,
            LastSelectedAt = EpochSecondsOrNull(snapshot.LastSelectedAt),
            ParentId = snapshot.ParentId,
            IsExpanded = !(snapshot.Collapsed ?? false),
        };
        session.HasSplit = session.IsSplit || (snapshot.HasSplit ?? false);
        session.RestorePaneIdentities(snapshot.PaneIdentity, session.HasSplit ? snapshot.SplitPaneIdentity : null);
        session.SplitAxis = session.HasSplit ? snapshot.SplitAxis ?? SplitAxis.LeftRight : SplitAxis.LeftRight;
        session.SplitRestoreCommand = session.HasSplit ? snapshot.SplitRestoreCommand : null;
        session.SplitInitialCommand = session.HasSplit ? snapshot.SplitInitialCommand : null;
        session.SplitCommandWait = session.HasSplit && (snapshot.SplitCommandWait ?? false);
        session.PaneBackgrounds = new PaneBackgrounds
        {
            Left = snapshot.PaneBackgrounds?.Left,
            Right = session.HasSplit ? snapshot.PaneBackgrounds?.Right : null,
        };
        if (launchRestore)
        {
            session.PendingRestoreCommand = snapshot.RestoreCommand;
            if (session.HasSplit) session.PendingSplitRestoreCommand = session.SplitRestoreCommand;
            session.PendingForegroundCommand = snapshot.ForegroundCommand;
            if (session.HasSplit) session.PendingSplitForegroundCommand = snapshot.SplitForegroundCommand;
        }
        WatchPaneFocus(session);
        return session;
    }

    /// <summary>A saved epoch-seconds stamp as a time; null when absent or outside what
    /// DateTimeOffset holds, so a hand-edited value cannot fail the restore.</summary>
    private static DateTimeOffset? EpochSecondsOrNull(double? seconds)
    {
        const double min = -62_135_596_800; // DateTimeOffset.MinValue
        const double max = 253_402_300_799; // DateTimeOffset.MaxValue
        return seconds is { } s && s >= min && s <= max
            ? DateTimeOffset.FromUnixTimeMilliseconds((long)Math.Round(s * 1000))
            : null;
    }

    internal Workspace WorkspaceFrom(WorkspaceSnapshot snapshot) =>
        new(snapshot.Id, snapshot.Name,
            RegroupedCompanions([.. snapshot.Sessions.Select(s => SessionFrom(s))]),
            isExpanded: !(snapshot.Collapsed ?? false))
        {
            Tint = snapshot.Tint,
            ThemeName = snapshot.Theme,
            IconName = snapshot.Icon,
        };
}
