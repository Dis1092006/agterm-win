using AgTerm.Core.Icons;
using AgTerm.Core.Hooks;
using AgTerm.Core.Keymap;
using AgTerm.Core.Model;
using AgTerm.Core.Protocol;

namespace AgTerm.ControlServer;

/// <summary>The app-level quick panel state. Its host owns the retained surface, not a window.</summary>
public sealed class HeadlessQuickTerminal
{
    private readonly Lock _gate = new();
    private readonly TimeProvider _clock;
    private bool _visible;
    private bool _holdsKey;
    private bool _isZoomed;
    private bool _dismissesOnFocusLoss = true;
    private long? _autoHiddenAt;
    private IHeadlessSurface? _surface;

    public HeadlessQuickTerminal(TimeProvider? clock = null) => _clock = clock ?? TimeProvider.System;

    public event Action? Changed;

    public Func<bool> CanShow { get; set; } = static () => true;

    public bool Visible
    {
        get { lock (_gate) return _visible; }
        set { if (value) Show(false); else Hide(); }
    }

    public bool HoldsKey { get { lock (_gate) return _holdsKey; } }
    public bool DismissesOnFocusLoss { get { lock (_gate) return _dismissesOnFocusLoss; } }
    public bool IsZoomed { get { lock (_gate) return _isZoomed; } }
    public IHeadlessSurface? Surface
    {
        get { lock (_gate) return _surface; }
        set { lock (_gate) _surface = value; }
    }

    public void Show(bool dismissOnFocusLoss = true)
    {
        if (!CanShow()) return;
        lock (_gate)
        {
            _dismissesOnFocusLoss &= dismissOnFocusLoss;
            _autoHiddenAt = null;
            _visible = true;
        }
        Changed?.Invoke();
    }

    public void Toggle(bool fromGlobalHotkey = false)
    {
        lock (_gate)
        {
            if (!_visible && !fromGlobalHotkey && _autoHiddenAt is { } hidden
                && _clock.GetElapsedTime(hidden) < TimeSpan.FromMilliseconds(300))
            {
                _autoHiddenAt = null;
                return;
            }
        }
        if (Visible) Hide(); else Show();
    }

    public void Hide()
    {
        lock (_gate)
        {
            _visible = _holdsKey = _isZoomed = false;
            _dismissesOnFocusLoss = true;
        }
        Changed?.Invoke();
    }

    public void SetKeyOwnership(bool holdsKey)
    {
        var hide = false;
        lock (_gate)
        {
            _holdsKey = holdsKey && _visible;
            hide = !holdsKey && _visible && _dismissesOnFocusLoss;
        }
        if (hide)
        {
            Hide();
            lock (_gate) _autoHiddenAt = _clock.GetTimestamp();
        }
        else Changed?.Invoke();
    }

    public bool SetZoom(ControlToggleMode mode)
    {
        lock (_gate)
        {
            if (!_visible) return false;
            _isZoomed = mode.DesiredValue(_isZoomed);
        }
        Changed?.Invoke();
        return true;
    }

    public void ShellExited()
    {
        lock (_gate)
        {
            _surface = null;
            _autoHiddenAt = null;
        }
        Hide();
    }
}

/// <summary>Headless port of the upstream DashboardController (agtermCore): the picked pane cells,
/// the keyboard highlight, the font mode, and the applied font size for the tree read-back.
/// isOpen derives from a non-empty member set, so Close() is the single source of open/closed.</summary>
public sealed class HeadlessDashboard
{
    private IReadOnlyList<DashboardMember> _members = Array.Empty<DashboardMember>();

    public IReadOnlyList<DashboardMember> Members
    {
        get => _members;
        private set
        {
            var wasOpen = IsOpen;
            _members = value;
            if (IsOpen != wasOpen) Changed?.Invoke();
        }
    }

    /// <summary>Raised when the dashboard opens or closes, under the window's lock.</summary>
    public event Action? Changed;

    public DashboardMember? Highlighted { get; private set; }

    public DashboardFontMode FontMode { get; private set; } = new DashboardFontMode.Untouched();

    private readonly Dictionary<DashboardMember, double> _cellFontSizes = [];
    private double? _appliedFontSize;

    /// <summary>Setting it drops every tile's chord size: upstream re-applies the dashboard
    /// override to each member when the applied size is set.</summary>
    public double? AppliedFontSize
    {
        get => _appliedFontSize;
        set
        {
            _appliedFontSize = value;
            _cellFontSizes.Clear();
        }
    }

    /// <summary>Tiles a font chord resized on a sized dashboard (upstream dashboardFontOverride
    /// changed on that surface). Not saved, and dropped when the overrides are re-applied.</summary>
    public IReadOnlyDictionary<DashboardMember, double> CellFontSizes => _cellFontSizes;

    public bool IsOpen => Members.Count > 0;

    /// <summary>The highlight starts on the first member, mirroring DashboardController.open.</summary>
    public void Open(IReadOnlyList<DashboardMember> members, DashboardFontMode fontMode)
    {
        Members = members;
        FontMode = fontMode;
        Highlighted = members.Count > 0 ? members[0] : null;
    }

    public void Close()
    {
        Members = Array.Empty<DashboardMember>();
        Highlighted = null;
        FontMode = new DashboardFontMode.Untouched();
        AppliedFontSize = null;
    }

    public bool Highlight(DashboardMember member)
    {
        if (!Members.Contains(member) || Highlighted == member)
            return false;
        Highlighted = member;
        return true;
    }

    /// <summary>closePrimaryPane moved the split survivor into the primary slot, so a Split cell for
    /// that session now points at nothing: rewrite it to Primary, or drop it when Primary is already a
    /// member. Only the pane-exit path can call this; reconcile cannot tell a closed split from a
    /// promoted one. Like reconcile, a change drops the tiles' chord sizes.</summary>
    public bool PromoteSplitMember(Guid session)
    {
        var promoted = new DashboardMember(session, TerminalZoomSurface.Split);
        var destination = new DashboardMember(session, TerminalZoomSurface.Primary);
        var members = Members.ToList();
        var index = members.IndexOf(promoted);
        if (index < 0)
            return false;
        if (members.Contains(destination))
            members.RemoveAt(index);
        else
            members[index] = destination;
        Members = members;
        _cellFontSizes.Clear();
        if (Highlighted == promoted)
            Highlighted = destination;
        return true;
    }

    public bool Reconcile(IReadOnlySet<DashboardMember> existing)
    {
        var survivors = Members.Where(existing.Contains).ToArray();
        if (survivors.Length == Members.Count)
            return false;
        if (survivors.Length == 0)
        {
            Close();
            return true;
        }

        Members = survivors;
        _cellFontSizes.Clear();
        if (Highlighted is not { } highlighted || !survivors.Contains(highlighted))
            Highlighted = survivors[0];
        return true;
    }

    /// <summary>Apply a font binding action to a member's tile, from its chord size or the applied
    /// size. A reset drops the chord size, so the tile shows the applied size again. The size stays
    /// at least one point, as ghostty clamps it.</summary>
    public bool AdjustCellFontSize(DashboardMember member, string action)
    {
        if (AppliedFontSize is not { } applied || !Members.Contains(member))
            return false;
        if (action == "reset_font_size")
        {
            _cellFontSizes.Remove(member);
            return true;
        }
        var current = _cellFontSizes.GetValueOrDefault(member, applied);
        double target;
        if (ParseFontStep(action, "increase_font_size:") is { } up)
            target = current + up;
        else if (ParseFontStep(action, "decrease_font_size:") is { } down)
            target = current - down;
        else
            return false;
        _cellFontSizes[member] = Math.Max(1, target);
        return true;
    }

    private static double? ParseFontStep(string action, string prefix) =>
        action.StartsWith(prefix, StringComparison.Ordinal) &&
        double.TryParse(action.AsSpan(prefix.Length), System.Globalization.CultureInfo.InvariantCulture,
            out var step)
            ? step
            : null;
}

/// <summary>In-memory theme slots — the headless stand-in for the upstream SettingsModel theme
/// state. Sync (macOS-appearance syncing upstream) derives from a set dark slot; while syncing the
/// single "current" theme is absent and the state rides sync/light/dark, matching the wire shape.</summary>
public sealed class HeadlessThemeSlots
{
    /// <summary>The light/single slot; null = ghostty's built-in default colors.</summary>
    public string? Light { get; set; }

    /// <summary>The dark slot; non-null turns appearance syncing on.</summary>
    public string? Dark { get; set; }

    public bool Sync => Dark is not null;

    public string? Current => Sync ? null : Light;
}

public sealed record HeadlessThemeSnapshot(string? Light, string? Dark, bool Sync);

/// <summary>A validated theme command's intent, replayed against the latest saved slots.</summary>
public sealed record HeadlessThemeUpdate(string? Light, string? Dark)
{
    public HeadlessThemeSnapshot Apply(HeadlessThemeSnapshot current)
    {
        if (string.Equals(Dark, "none", StringComparison.OrdinalIgnoreCase))
            return new(Light ?? current.Light, null, false);
        if (Dark is not null)
            return new(Light ?? (string.IsNullOrEmpty(current.Light) ? "Builtin Light" : current.Light), Dark, true);
        var dark = Light is null ? null : current.Dark;
        return new(Light, dark, dark is not null);
    }
}

public sealed record LiveNotificationRequest(Guid SessionId, string Title, string Body);

public sealed record LiveStatusNotificationRequest(Guid SessionId, AgentStatus Status, string? SoundName);

/// <summary>
/// The headless host's IControlActions: the port of the upstream app-side ControlServer action arms
/// (ControlServer+SessionActions/+SurfaceIO/+AppCommands/+WorkspaceCommands/+WindowCommands and the
/// setDashboard/clearRestoreCommands arms of ControlServer.swift) collapsed onto ONE window: one
/// AppStore, one event ring, one window identity. Target resolution ports ControlTargetResolver with
/// the cross-window search collapsed to the single store — the pinned "no such …"/"ambiguous …"
/// wire error strings come from ControlResolve.ErrorMessage unchanged. Terminal-engine behavior goes
/// through the IHeadlessSurface seam; where upstream would bounded-poll for a surface to realize,
/// the headless host checks once (surfaces attach externally and never realize asynchronously) and
/// answers with the upstream error string for the closest state.
/// </summary>
public sealed record HeadlessSearchUpdate(
    Guid SessionId,
    IHeadlessSurface Surface,
    bool Active,
    string Needle,
    string DisplayText,
    int? Selected,
    bool FocusInput,
    string? RestorePaneId);

public sealed partial class HeadlessControlActions : IControlActions
{
    /// <summary>The pinned wire error for the window arms that need real on-screen windows
    /// (new/close/resize/move/zoom/fullscreen) — a documented headless divergence (PLATFORM-NOTES):
    /// the headless host owns exactly one virtual window and no compositor.</summary>
    public const string WindowManagementUnavailable = "window management is not available in the headless host";

    /// <summary>Upstream DashboardLayout.maxCells — the dashboard grid's pane-cell cap.</summary>
    public const int DashboardMaxCells = 9;

    /// <summary>Upstream DashboardLayout.minFontSize — the auto-size floor.</summary>
    public const double DashboardMinFontSize = 6;

    private const int OnItemIndex = -1; // upstream SidebarDrop.onItemIndex (a drop ON a row)

    private readonly AppStore _store;
    private readonly RecentClosedStore? _recentClosed;
    private readonly ControlEventRing _ring;
    private KeymapStore _keymap;
    private readonly Func<int> _configReload;
    private readonly IReadOnlyList<string> _availableThemes;
    private readonly string _homeDirectory;
    private bool _closeGraceUndoEnabled;

    /// <summary>The closeGraceUndoEnabled setting as the control close paths read it. The Live host
    /// pushes the user setting (default on) under the host gate; headless takes it from the options.</summary>
    public bool CloseGraceUndoEnabled
    {
        get => Volatile.Read(ref _closeGraceUndoEnabled);
        set => Volatile.Write(ref _closeGraceUndoEnabled, value);
    }
    private double _dashboardBaseFontSize;
    private readonly Action<string>? _paneFocusRequested;
    private readonly Action<Guid>? _sessionPanesSwapped;
    private readonly Action<HeadlessSearchUpdate>? _searchUpdated;
    private readonly Action? _quickChanged;
    private readonly Action<bool>? _zoomActiveChanged;
    private readonly Action? _zoomChanged;
    private readonly Action? _dashboardChanged;
    private readonly Action<HeadlessThemeSnapshot>? _themeChanged;
    private readonly Func<LiveNotificationRequest, bool>? _notificationRequested;
    private readonly Action<LiveStatusNotificationRequest>? _statusNotificationRequested;
    private readonly SoundCatalog _sounds;
    private readonly Func<TerminalZoomTarget, bool>? _zoomTargetAvailable;

    public HeadlessControlActions(AppStore store, ControlEventRing ring, Guid windowId,
                                  string windowName, string configDirectory,
                                  IReadOnlyList<string>? availableThemes = null,
                                  Func<int>? configReload = null,
                                  bool restoreRunningCommand = false,
                                  bool closeGraceUndoEnabled = false,
                                  double dashboardBaseFontSize = 13,
                                  string? homeDirectory = null,
                                  Action<string>? paneFocusRequested = null,
                                  Action<Guid>? sessionPanesSwapped = null,
                                  Action<HeadlessSearchUpdate>? searchUpdated = null,
                                  Action? quickChanged = null,
                                  Action<bool>? zoomActiveChanged = null,
                                  Action? zoomChanged = null,
                                  Action? dashboardChanged = null,
                                  Action<HeadlessThemeSnapshot>? themeChanged = null,
                                  Func<LiveNotificationRequest, bool>? notificationRequested = null,
                                  Action<LiveStatusNotificationRequest>? statusNotificationRequested = null,
                                  Func<TerminalZoomTarget, bool>? zoomTargetAvailable = null,
                                  PickController? pick = null,
                                  PickRegistry? picks = null,
                                  SoundCatalog? sounds = null,
                                  HeadlessQuickTerminal? quick = null,
                                  RecentClosedStore? recentClosed = null)
    {
        _recentClosed = recentClosed;
        Quick = quick ?? new HeadlessQuickTerminal();
        Picks = picks ?? new PickRegistry();
        Pick = pick ?? new PickController(Picks.Asks);
        if (pick is null) Picks.Register(windowId, Pick);
        _store = store;
        // one registry per application: terminal asks in any window and GUI asks share it
        _store.Asks = Picks.Asks;
        _ring = ring;
        WindowId = windowId;
        WindowName = windowName;
        _keymap = new KeymapStore(configDirectory);
        _availableThemes = availableThemes ?? Array.Empty<string>();
        // engine-less adaptation: upstream config.reload re-feeds libghostty and reports its
        // diagnostic count; the headless host has no engine, so the count is ctor-injectable.
        _configReload = configReload ?? (() => 0);
        RestoresRunningCommands = () => restoreRunningCommand;
        _closeGraceUndoEnabled = closeGraceUndoEnabled;
        _dashboardBaseFontSize = dashboardBaseFontSize;
        _homeDirectory = homeDirectory ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        _paneFocusRequested = paneFocusRequested;
        _sessionPanesSwapped = sessionPanesSwapped;
        _searchUpdated = searchUpdated;
        _quickChanged = quickChanged;
        _zoomActiveChanged = zoomActiveChanged;
        _zoomChanged = zoomChanged;
        _dashboardChanged = dashboardChanged;
        _themeChanged = themeChanged;
        _notificationRequested = notificationRequested;
        _statusNotificationRequested = statusNotificationRequested;
        _sounds = sounds ?? new SoundCatalog(store.StateDirectory ?? configDirectory);
        _zoomTargetAvailable = zoomTargetAvailable;
        Zoom.TargetResolver = () => TerminalZoomController.ResolveTarget(_store, Quick.Visible);
        _store.ZoomClaim = (id, surface) => Zoom.Target == new TerminalZoomTarget.Session(id, surface);
    }

    public Guid WindowId { get; }

    /// <summary>The single window's name; window.rename mutates it.</summary>
    public string WindowName { get; private set; }

    public HeadlessQuickTerminal Quick { get; }

    public TerminalZoomController Zoom { get; } = new();

    public HeadlessDashboard Dashboard { get; } = new();

    public PickController Pick { get; }

    public PickRegistry Picks { get; }

    public AskRegistry Asks => Picks.Asks;

    public HeadlessThemeSlots Theme { get; } = new();

    // MARK: - Response helpers

    private static ControlResponse Err(string error) => new() { Ok = false, Error = error };

    private static ControlResponse Ok() => new() { Ok = true };

    private static ControlResponse OkId(Guid id) =>
        new() { Ok = true, Result = new ControlResult { Id = Uuid(id) } };

    /// <summary>The canonical uppercase UUID string (Swift Foundation's uuidString).</summary>
    private static string Uuid(Guid id) => id.ToString("D").ToUpperInvariant();

    private static string? Trimmed(string? value)
    {
        var result = value?.Trim();
        return string.IsNullOrEmpty(result) ? null : result;
    }

    // MARK: - Target resolution (ControlTargetResolver collapsed onto one store)

    private static IReadOnlyList<Guid> AllSessionIds(AppStore store) =>
        store.Workspaces.SelectMany(w => w.Sessions).Select(s => s.Id).ToArray();

    /// <summary>The window gate: null/blank window targets the (only) store; a set value resolves
    /// against the single window id with the pinned resolution errors. The single window is always
    /// open, so the upstream "window not open — window.select it first" arm is unreachable here.</summary>
    private ControlResponse? ResolveWindowGate(string? window)
    {
        if (Trimmed(window) is not { } target) return null;
        var resolution = ControlResolve.Resolve(target, new[] { WindowId }, WindowId);
        if (resolution.Kind == TargetResolution.Outcome.Resolved) return null;
        return Err(ControlResolve.ErrorMessage("window", target, resolution));
    }

    private ControlResponse ResolvePlacementStore(string? window, Func<AppStore, ControlResponse> body) =>
        ResolveWindowGate(window) is { } error ? error : body(_store);

    private static ControlResponse Resolve(string target, IReadOnlyList<Guid> candidates, Guid? active,
                                           string noun, Func<Guid, ControlResponse> body)
    {
        var resolution = ControlResolve.Resolve(target, candidates, active);
        if (resolution.Kind == TargetResolution.Outcome.Resolved) return body(resolution.Id);
        return Err(ControlResolve.ErrorMessage(noun, target, resolution));
    }

    private ControlResponse ResolveSession(string? target, string? window,
                                           Func<AppStore, Guid, ControlResponse> body)
    {
        if (ResolveWindowGate(window) is { } error) return error;
        return Resolve(target ?? "active", AllSessionIds(_store), _store.SelectedSessionId,
            "session", id => body(_store, id));
    }

    /// <summary>Port of upstream resolveWorkspace: "root", an id, a prefix or "active" in this window's
    /// store, the root included.</summary>
    private ControlResponse ResolveWorkspace(string? target, string? window,
                                             Func<AppStore, Guid, ControlResponse> body)
    {
        if (ResolveWindowGate(window) is { } error) return error;
        return ResolveWorkspaceIn(_store, target ?? "active", id => body(_store, id));
    }

    /// <summary>Port of upstream resolveNamedWorkspace: a workspace-only command refuses the root once
    /// the target resolves to it, before its own checks.</summary>
    private ControlResponse ResolveNamedWorkspace(string? target, string? window,
                                                  Func<AppStore, Guid, ControlResponse> body) =>
        ResolveWorkspace(target, window, (store, id) =>
            store.RootRefusal(id) is { } refusal ? Err(refusal) : body(store, id));

    private static ControlResponse ResolveWorkspaceIn(AppStore store, string target, Func<Guid, ControlResponse> body)
    {
        var resolution = store.ResolveWorkspaceTarget(target);
        if (resolution.Kind == TargetResolution.Outcome.Resolved) return body(resolution.Id);
        return Err(ControlResolve.ErrorMessage("workspace", target, resolution));
    }

    private ControlResponse ResolveWindowId(string? target, Func<Guid, ControlResponse> body)
    {
        var t = target ?? "active";
        var resolution = ControlResolve.Resolve(t, new[] { WindowId }, WindowId);
        if (resolution.Kind == TargetResolution.Outcome.Resolved) return body(resolution.Id);
        return Err(ControlResolve.ErrorMessage("window", t, resolution));
    }

    /// <summary>Port of the upstream resolveBatchSessions: the first target fixes the store (the
    /// single one here), the rest resolve against it, deduping by resolved id; any miss propagates.</summary>
    private ControlResponse ResolveBatchSessions(IReadOnlyList<string> targets, string? window,
                                                 Func<AppStore, List<Guid>, ControlResponse> body)
    {
        if (targets.Count == 0) return Err("session command requires at least one --target");
        if (ResolveWindowGate(window) is { } error) return error;
        var candidates = AllSessionIds(_store);
        var ids = new List<Guid>();
        var seen = new HashSet<Guid>();
        foreach (var target in targets)
        {
            var resolution = ControlResolve.Resolve(target, candidates, _store.SelectedSessionId);
            if (resolution.Kind != TargetResolution.Outcome.Resolved)
                return Err(ControlResolve.ErrorMessage("session", target, resolution));
            if (seen.Add(resolution.Id)) ids.Add(resolution.Id);
        }
        return body(_store, ids);
    }

    /// <summary>Port of the upstream resolveAnchorLocation: resolve a --after/--before anchor over
    /// the store's whole session set and hand its (workspace, index, count) location to body.</summary>
    private ControlResponse ResolveAnchorLocation(string anchor, AppStore store,
        Func<(Guid Workspace, int Index, int Count), ControlResponse> body)
    {
        return Resolve(anchor, AllSessionIds(store), store.SelectedSessionId, "session", anchorId =>
        {
            if (store.SessionLocation(anchorId) is not { } location)
                return Err("no such session");
            return body(location);
        });
    }

    // MARK: - tree / events

    public ControlResponse ControlTree(string? window)
    {
        return ResolvePlacementStore(window, store =>
        {
            // the font fields read each pane's live size (omitted when unrealized); quick, zoom, and
            // dashboard read the headless controllers.
            var processes = new ConsoleProcessList();
            var tree = store.ControlTree(
                foreground: session => LiveForeground(session.Surface, processes),
                splitForeground: session => LiveForeground(session.SplitSurface, processes),
                fontSize: session => LiveFontSize(session, session.AddressableSurface),
                splitFontSize: session => LiveFontSize(session, session.SplitSurface),
                scratchFontSize: session => LiveFontSize(session, session.ScratchSurface),
                quickVisible: () => Quick.Visible,
                zoomedSurface: () => Quick.IsZoomed ? "quick" : Zoom.Target?.ControlId,
                dashboardMembers: () => Dashboard.IsOpen
                    ? Dashboard.Members.Select(m => m.ControlRef).ToArray() : null,
                dashboardHighlighted: () => Dashboard.IsOpen ? Dashboard.Highlighted?.ControlRef : null,
                dashboardFontSize: () => Dashboard.IsOpen ? Dashboard.AppliedFontSize : null,
                dashboardFontMode: () => Dashboard.IsOpen ? FontModeWire(Dashboard.FontMode) : null,
                pickPending: () => Pick.PendingId,
                askPending: () => Pick.PendingAsk?.Id,
                realized: session => session.Surface is IHeadlessSurface { IsRealized: true },
                htmlZoom: HtmlZoom);
            return new ControlResponse { Ok = true, Result = new ControlResult { Tree = tree } };
        });
    }

    private static PaneForeground? LiveForeground(ITerminalSurface? surface, ConsoleProcessList processes) =>
        surface is IHeadlessSurface { IsRealized: true } and IForegroundSurface pane ? pane.ReadForeground(processes) : null;

    private static string FontModeWire(DashboardFontMode mode) => mode switch
    {
        DashboardFontMode.Auto => "auto",
        DashboardFontMode.Fixed => "fixed",
        _ => "untouched",
    };

    /// <summary>Port of WindowLibrary.readEvents: a page maps to ok, a cursor failure to ok:false
    /// with the pinned error string AND the ring's current anchor in result.events so the caller can
    /// decide whether to rebaseline.</summary>
    public ControlResponse ReadEvents(ControlEventReadOptions options)
    {
        var read = _ring.Read(options.Cursor, options.Kinds, options.Limit);
        if (read.Error is { } error)
        {
            return new ControlResponse
            {
                Ok = false,
                Error = error.Message(),
                Result = new ControlResult { Events = read.Batch },
            };
        }
        return new ControlResponse { Ok = true, Result = new ControlResult { Events = read.Batch } };
    }

    // MARK: - session.new / duplicate / select / go / close / rename / reveal

    public ControlResponse CreateSession(ControlSessionCreateOptions options) => CreateSession(options, null);

    /// <summary>session.new with an optional creation tint, carried on every placement path.</summary>
    public ControlResponse CreateSession(ControlSessionCreateOptions options, SidebarTint? tint)
    {
        return ResolvePlacementStore(options.Window, store =>
        {
            // anchor-relative placement: the anchor sid names its own workspace.
            if ((options.After ?? options.Before) is { } anchor)
            {
                var placeBefore = options.Before is not null;
                return ResolveAnchorLocation(anchor, store, location =>
                {
                    var index = placeBefore ? location.Index : location.Index + 1;
                    return MakeSessionResponse(store, location.Workspace, options, tint, index);
                });
            }
            // name addressing: reuse-or-create with createWorkspace, else require an existing match.
            if (options.WorkspaceName is { } name)
            {
                if (Trimmed(name) is null)
                    return Err("workspace name must not be blank");
                // a --no-select create must not clear the workspace-focus filter (addWorkspace's
                // auto-reveal), matching the upstream background-create behavior.
                var workspace = options.CreateWorkspace == true
                    ? store.EnsureWorkspace(name, revealNewWorkspace: !options.NoSelect)
                    : store.WorkspaceNamed(name);
                if (workspace is null)
                    return Err($"no workspace named \"{name}\" (pass --create-workspace to add it)");
                return MakeSessionResponse(store, workspace.Id, options, tint);
            }
            // id addressing (default active): "root", the canonical prefix/active resolver.
            return ResolveWorkspaceIn(store, options.Workspace ?? "active",
                workspaceId => MakeSessionResponse(store, workspaceId, options, tint));
        });
    }

    /// <summary>Port of ControlServer.makeSessionResponse (cwd defaults to the home directory).
    /// The upstream focusActiveSession keyboard-focus hop is a headless no-op.</summary>
    private ControlResponse MakeSessionResponse(AppStore store, Guid workspaceId,
                                                ControlSessionCreateOptions options, SidebarTint? tint, int? at = null)
    {
        var cwd = options.Cwd ?? _homeDirectory;
        var session = store.AddSession(workspaceId, cwd, command: options.Command, name: options.Name,
            wait: options.Wait ?? false, at: at, select: !options.NoSelect, tint: tint);
        if (session is null) return Err("could not create session");
        return OkId(session.Id);
    }

    public ControlResponse DuplicateSession(string? target, string? window)
    {
        return ResolveSession(target, window, (store, id) =>
        {
            var session = store.DuplicateSession(id);
            if (session is null) return Err("could not duplicate session");
            return OkId(session.Id);
        });
    }

    public ControlResponse CreateCompanion(string? target, CompanionOptions options, string? window)
    {
        return ResolveSession(target, window, (store, id) =>
        {
            if (store.AddCompanion(id, options) is not { ParentId: { } parentId } companion)
                return Err("could not create companion");
            return new ControlResponse
            {
                Ok = true,
                Result = new ControlResult { Id = Uuid(companion.Id), Parent = Uuid(parentId) },
            };
        });
    }

    public ControlResponse DuplicateAsCompanion(string? target, string? window, bool select) =>
        ResolveSession(target, window, (store, id) => DuplicateAsCompanion(store, id, select));

    /// <summary>Plans every pane before it creates anything, so one refused pane leaves the tree as it was.</summary>
    private ControlResponse DuplicateAsCompanion(AppStore store, Guid id, bool select)
    {
        if (store.SessionWithId(id) is not { } source) return Err("no such session");
        if (source.Content != SessionContent.Terminal) return Err("a page companion has no terminal to duplicate");
        // the program over the panes is what the user sees; a copy of the covered shell would be a surprise
        if (source.ProgramOverlayVisible) return Err("a program overlay covers the session; nothing was created");

        var left = Plan(source.Surface, CommandContext.Pane.Left, OverlayPane.Left);
        if (left.Refusal is { } refusal) return Err(refusal);
        DuplicateReplay.Plan? right = null;
        if (source.HasSplit)
        {
            var split = Plan(source.SplitSurface, CommandContext.Pane.Right, OverlayPane.Right);
            if (split.Refusal is { } splitRefusal) return Err(splitRefusal);
            right = split.Plan;
        }
        if (store.DuplicateAsCompanion(id, left.Plan!, right, source.SplitAxis, source.SplitRatio, select)
            is not { ParentId: { } parentId } copy)
            return Err("could not create companion");
        return new ControlResponse
        {
            Ok = true,
            Result = new ControlResult { Id = Uuid(copy.Id), Parent = Uuid(parentId) },
        };

        DuplicateReplay.Outcome Plan(ITerminalSurface? surface, CommandContext.Pane pane, OverlayPane slot)
        {
            var name = pane == CommandContext.Pane.Left ? "left" : "right";
            if (source.PaneOverlay(slot) is { Html: null, Hidden: false })
                return new(null, $"{name} pane is covered by a program overlay; nothing was created");
            if (surface is not IRealizableSurface { IsRealized: true })
                return new(null, $"{name} pane is not realized; nothing was created");
            return DuplicateReplay.Resolve((surface as IForegroundSurface)?.ReadForeground(), name,
                source.CwdFor(pane), RestoreDenylist, File.Exists, Directory.Exists);
        }
    }

    public ControlResponse CreatePageCompanion(string? target, string? window, ControlSessionOverlayOpenOptions options)
    {
        return ResolveSession(target, window, (store, id) =>
        {
            if (options.Page is not { } source) return Err(OverlayHtmlError.CompanionNeedsPage);
            if (PersistentStoreFailure(options) is { } storeFailure)
                return Err("session.companion.page: " + storeFailure);
            var overlay = HtmlPage(source, options);
            if (store.AddPageCompanion(id, overlay, select: options.Follow, backgroundColor: options.BackgroundColor)
                is not { ParentId: { } parentId } page)
                return Err("could not create page companion");
            return new ControlResponse
            {
                Ok = true,
                Result = new ControlResult { Id = Uuid(page.Id), PageId = Uuid(overlay.Id), Parent = Uuid(parentId) },
            };
        });
    }

    public ControlResponse SetSessionExpansion(string? target, string? window, bool expanded)
    {
        return ResolveSession(target, window, (store, id) =>
            store.SetSessionExpanded(id, expanded) ? OkId(id) : Err("session has no companions"));
    }

    public ControlResponse SelectSession(string? target, string? window)
    {
        return ResolveSession(target, window, (store, id) =>
        {
            store.SelectSession(id);
            return OkId(id);
        });
    }

    public ControlResponse GoSession(string? window, SessionNavigation direction)
    {
        return ResolvePlacementStore(window, store =>
        {
            store.NavigateSession(direction);
            if (store.SelectedSessionId is not { } id)
                return Err("no session to navigate");
            return OkId(id);
        });
    }

    public ControlResponse CloseSession(string? target, string? window, bool undoable = false)
    {
        return ResolveSession(target, window, (store, id) =>
            CloseOne(store, id, undoable && CloseGraceUndoEnabled, undoable));
    }

    public CheckedSessionClose CloseSessionChecked(Guid target, Guid window, IReadOnlySet<Guid> expectCompanions) =>
        window == WindowId
            ? _store.CloseSessionChecked(target, expectCompanions)
            : CheckedSessionClose.Refused(CheckedCloseRefusal.WindowNotFound);

    private static ControlResponse CloseOne(AppStore store, Guid id, bool soft, bool undoable)
    {
        var closed = ClosingGroup(store, [id]);
        if (soft)
        {
            if (!store.SoftCloseSession(id)) return Err("could not close session");
        }
        else
        {
            store.CloseSession(id);
        }
        return new ControlResponse
        {
            Ok = true,
            Result = new ControlResult
            {
                Id = Uuid(id),
                // a parent's group count; a lone session keeps the bare receipt
                Affected = closed.Count > 1 ? closed.Count : null,
                Undoable = undoable ? soft : null,
                Closed = [.. closed.Select(Uuid)],
            },
        };
    }

    /// <summary>Every session a close of <paramref name="ids"/> ends, each parent before its companions.</summary>
    private static List<Guid> ClosingGroup(AppStore store, IReadOnlyList<Guid> ids) =>
        [.. store.CloseRoots(ids).SelectMany(id => store.Companions(id).Select(s => s.Id).Prepend(id))];

    public ControlResponse CloseSessions(IReadOnlyList<string> targets, string? window, bool undoable = false)
    {
        return ResolveBatchSessions(targets, window, (store, ids) =>
        {
            if (ids.Count <= 1)
            {
                if (ids.Count == 0) return Err("session.close requires at least one --target");
                return CloseOne(store, ids[0], undoable && CloseGraceUndoEnabled, undoable);
            }
            var soft = CloseGraceUndoEnabled;
            var closed = ClosingGroup(store, ids);
            if (soft)
            {
                // one grouped grace record, the upstream default. The headless default is OFF (see
                // PLATFORM-NOTES): the grace timer finalizes off the host's dispatch lock.
                if (!store.SoftCloseSessions(ids)) closed.Clear();
            }
            else
            {
                foreach (var id in store.CloseRoots(ids)) store.CloseSession(id);
            }
            return new ControlResponse
            {
                Ok = true,
                Result = new ControlResult
                {
                    Affected = closed.Count,
                    Undoable = undoable ? soft && closed.Count > 0 : null,
                    Closed = [.. closed.Select(Uuid)],
                },
            };
        });
    }

    public ControlResponse RenameSession(string? target, string? window, string name)
    {
        return ResolveSession(target, window, (store, id) =>
        {
            store.RenameSession(id, name);
            return OkId(id);
        });
    }

    /// <summary>Upstream reveals the session's focused-pane cwd in Finder; there is no file-viewer
    /// hop headless, so this keeps the upstream cwd gate and selects the session instead — the tree
    /// read-back shows it active (documented adaptation).</summary>
    public ControlResponse RevealSession(string? target, string? window)
    {
        return ResolveSession(target, window, (store, id) =>
        {
            if (store.SessionWithId(id) is not { } session)
                return Err($"no such session: {target ?? "active"}");
            if (!Directory.Exists(session.FocusedCwd))
                return Err("session cwd is not an existing directory");
            store.SelectSession(id);
            return OkId(id);
        });
    }

    // MARK: - workspace commands

    public ControlResponse CreateWorkspace(string? window, string? name, bool collapsed) =>
        CreateWorkspace(window, name, collapsed, null);

    public ControlResponse CreateWorkspace(string? window, string? name, bool collapsed, SidebarTint? tint)
    {
        return ResolvePlacementStore(window, store =>
        {
            var workspace = store.AddWorkspace(Trimmed(name) ?? store.DefaultWorkspaceName, collapsed,
                holdsTarget: !collapsed, tint: tint);
            return OkId(workspace.Id);
        });
    }

    public ControlResponse SelectWorkspace(string? target, string? window)
    {
        return ResolveNamedWorkspace(target, window, (store, id) =>
        {
            store.SelectWorkspace(id);
            return OkId(id);
        });
    }

    public ControlResponse RenameWorkspace(string? target, string? window, string name)
    {
        return ResolveNamedWorkspace(target, window, (store, id) =>
        {
            store.RenameWorkspace(id, name);
            return OkId(id);
        });
    }

    /// <summary>workspace.theme (Windows-only). The name is checked against the same list
    /// theme.set uses, after the target resolves, so a missing workspace or the root reports first.</summary>
    public ControlResponse SetWorkspaceTheme(string? target, string? window, string? themeName)
    {
        var name = Trimmed(themeName);
        return ResolveNamedWorkspace(target, window, (store, id) =>
        {
            if (name is not null && !_availableThemes.Contains(name))
                return Err($"unknown theme: {name}");
            store.SetWorkspaceTheme(id, name);
            return OkId(id);
        });
    }

    /// <summary>workspace.icon (Windows-only). The icon is checked after the target resolves, so a
    /// missing workspace or the root reports first.</summary>
    public ControlResponse SetWorkspaceIcon(string? target, string? window, string? iconName)
    {
        var name = Trimmed(iconName);
        return ResolveNamedWorkspace(target, window, (store, id) =>
        {
            if (name is not null && WorkspaceIconError(name) is { } error)
                return Err(error);
            store.SetWorkspaceIcon(id, name);
            return OkId(id);
        });
    }

    private static string? WorkspaceIconError(string icon) =>
        WorkspaceIconFile.IsFile(icon) ? WorkspaceIconFile.Error(icon, File.Exists)
        : SegoeIconCatalog.TryGet(icon, out _) ? null
        : $"unknown icon: {icon}";

    public ControlResponse DeleteWorkspace(string? target, string? window)
    {
        return ResolveNamedWorkspace(target, window, (store, id) =>
        {
            store.RemoveWorkspace(id);
            return OkId(id);
        });
    }

    public ControlResponse MoveWorkspace(string? target, string? window, ReorderDirection direction)
    {
        return ResolveNamedWorkspace(target, window, (store, id) =>
        {
            store.ReorderWorkspace(id, direction);
            return OkId(id);
        });
    }

    public ControlResponse FocusWorkspace(string? target, string? window, ControlWorkspaceFocusMode mode)
    {
        return ResolveWorkspace(target, window, (store, id) =>
        {
            store.ApplyFocusMode(mode, id); // no-op + no save when unchanged (idempotent)
            return OkId(id);
        });
    }

    public ControlResponse SetWorkspaceFilter(string? window, ControlToggleMode mode)
    {
        return ResolvePlacementStore(window, store =>
        {
            store.ApplyWorkspaceFilter(mode);
            return Ok();
        });
    }

    public ControlResponse SetWorkspaceExpansion(string? target, string? window, bool expanded)
    {
        return ResolveNamedWorkspace(target, window, (store, id) =>
        {
            store.SetWorkspaceExpanded(id, expanded);
            return OkId(id);
        });
    }

    public ControlResponse SetWorkspaceFlag(string? target, string? window, ControlToggleMode mode)
    {
        return ResolveWorkspace(target, window, (store, id) =>
        {
            store.ApplyWorkspaceFlag(mode, id);
            return OkId(id);
        });
    }

    // MARK: - session.move

    private const string CompanionMoveError = "a companion moves only among its siblings";

    /// <summary>Whether a batch that moved nothing was refused for its companions. A batch with a top-level
    /// session in it is an ordinary no-op.</summary>
    private static bool RefusesCompanionMove(AppStore store, IReadOnlyList<Guid> ids) =>
        ids.All(id => store.SessionWithId(id)?.ParentId is not null);

    public ControlResponse MoveSession(string? target, string? window, ControlSessionMove move)
    {
        switch (move)
        {
            case ControlSessionMove.Reorder reorder:
                return ResolveSession(target, window, (store, id) =>
                {
                    store.ReorderSession(id, reorder.Direction);
                    return OkId(id);
                });
            case ControlSessionMove.Workspace workspace:
                // the session and the destination workspace live in the same store: resolve the
                // session first (fixing the store), then the workspace within it.
                return ResolveSession(target, window, (store, sessionId) =>
                    ResolveWorkspaceIn(store, workspace.Name, workspaceId =>
                        {
                            return store.MoveSession(sessionId, workspaceId)
                                ? OkId(sessionId) : Err(CompanionMoveError);
                        }));
            case ControlSessionMove.Place place:
                return PlaceSession(target, window, place.Anchor, place.After);
            default:
                throw new ArgumentOutOfRangeException(nameof(move));
        }
    }

    public ControlResponse MoveSessions(IReadOnlyList<string> targets, string? window, ControlSessionMove move)
    {
        switch (move)
        {
            case ControlSessionMove.Reorder:
                return Err("session.move --target can be repeated only with a workspace or --after/--before");
            case ControlSessionMove.Workspace workspace:
                return ResolveBatchSessions(targets, window, (store, ids) =>
                    ResolveWorkspaceIn(store, workspace.Name, workspaceId =>
                        {
                            var affected = store.MoveSessions(ids, workspaceId);
                            if (affected == 0 && RefusesCompanionMove(store, ids)) return Err(CompanionMoveError);
                            return new ControlResponse
                            {
                                Ok = true, Result = new ControlResult { Affected = affected },
                            };
                        }));
            case ControlSessionMove.Place place:
                return PlaceSessions(targets, window, place.Anchor, place.After);
            default:
                throw new ArgumentOutOfRangeException(nameof(move));
        }
    }

    private ControlResponse PlaceSession(string? target, string? window, string anchor, bool after)
    {
        return ResolveSession(target, window, (store, sessionId) =>
        {
            if (store.SessionLocation(sessionId) is not { } source)
                return Err("no such session");
            return ResolveAnchorLocation(anchor, store, anchorLoc =>
            {
                // a null resolution (anchor==self / already in place) is a successful no-op.
                if (ResolveRelativeDrop((source.Workspace, source.Index), anchorLoc, after) is { } resolution
                    && !store.MoveSession(sessionId, resolution.Workspace, resolution.Destination))
                    return Err(CompanionMoveError);
                return OkId(sessionId);
            });
        });
    }

    private ControlResponse PlaceSessions(IReadOnlyList<string> targets, string? window,
                                          string anchor, bool after)
    {
        return ResolveBatchSessions(targets, window, (store, ids) =>
        {
            var sources = new List<(Guid Workspace, int Index)>();
            foreach (var id in ids)
            {
                if (store.SessionLocation(id) is not { } location)
                    return Err("no such session");
                sources.Add((location.Workspace, location.Index));
            }
            return ResolveAnchorLocation(anchor, store, anchorLoc =>
            {
                var affected = 0;
                if (ResolveSessionsDrop(sources, anchorLoc, after) is { } resolution)
                {
                    affected = store.MoveSessions(ids, resolution.Workspace, resolution.Destination);
                    if (affected == 0 && RefusesCompanionMove(store, ids)) return Err(CompanionMoveError);
                }
                return new ControlResponse { Ok = true, Result = new ControlResult { Affected = affected } };
            });
        });
    }

    /// <summary>Port of SidebarDrop.resolveRelative → resolveSession for a session-row target: the
    /// post-removal off-by-one, cross-workspace index space, and anchor==source no-op verbatim.</summary>
    private static (Guid Workspace, int Destination)? ResolveRelativeDrop(
        (Guid Workspace, int Index) source, (Guid Workspace, int Index, int Count) anchor, bool placeAfter)
    {
        var childIndex = placeAfter ? OnItemIndex : anchor.Index;
        var dropChildIndex = childIndex == OnItemIndex ? anchor.Index + 1 : childIndex;
        var sameWorkspace = source.Workspace == anchor.Workspace;
        var destination = dropChildIndex;
        if (sameWorkspace && source.Index < dropChildIndex) destination = dropChildIndex - 1;
        if (sameWorkspace)
        {
            var landed = Math.Max(0, Math.Min(destination, anchor.Count - 1));
            if (landed == source.Index) return null;
        }
        return (anchor.Workspace, destination);
    }

    /// <summary>Port of SidebarDrop.resolveSessions for a session-row target (the batch place).</summary>
    private static (Guid Workspace, int Destination)? ResolveSessionsDrop(
        IReadOnlyList<(Guid Workspace, int Index)> sources,
        (Guid Workspace, int Index, int Count) anchor, bool placeAfter)
    {
        if (sources.Count == 0) return null;
        var childIndex = placeAfter ? OnItemIndex : anchor.Index;
        var dropChildIndex = childIndex == OnItemIndex ? anchor.Index + 1 : childIndex;
        var rawDestination = dropChildIndex;
        var sourceIndicesInTarget = sources.Where(s => s.Workspace == anchor.Workspace)
            .Select(s => s.Index).OrderBy(i => i).ToList();
        var removedBeforeDestination = sourceIndicesInTarget.Count(i => i < rawDestination);
        var destination = rawDestination - removedBeforeDestination;
        if (sourceIndicesInTarget.Count > 0 && sourceIndicesInTarget.Count == sources.Count)
        {
            var first = sourceIndicesInTarget[0];
            var contiguous = !sourceIndicesInTarget.Where((value, offset) => value != first + offset).Any();
            if (contiguous && destination == first) return null;
        }
        return (anchor.Workspace, destination);
    }

    // MARK: - session.flag / seen / status / restore

    public ControlResponse SetSessionFlag(string? target, string? window, string? mode)
    {
        var effectiveMode = mode ?? "toggle";
        if (effectiveMode == "clear")
        {
            return ResolvePlacementStore(window, store =>
            {
                store.ClearFlags();
                return Ok();
            });
        }
        return ResolveSession(target, window, (store, id) =>
        {
            if (store.SessionWithId(id) is not { } session)
                return Err($"no such session: {target ?? "active"}");
            bool want;
            switch (effectiveMode)
            {
                case "on": want = true; break;
                case "off": want = false; break;
                case "toggle": want = !session.Flagged; break;
                default: return Err($"invalid flag mode: {effectiveMode}");
            }
            store.SetFlag(want, id); // no-op + no save when unchanged (idempotent)
            return OkId(id);
        });
    }

    /// <summary>Port of the upstream moveFlaggedSession: moves the target within its window's saved
    /// flagged order, just before or after anchor, resolved in the same window. Both must be flagged;
    /// an unchanged order still answers ok.</summary>
    public ControlResponse MoveFlaggedSession(string? target, string? window, string anchor, FlaggedOrderPlacement placement)
    {
        return ResolveSession(target, window, (store, id) =>
            Resolve(anchor, AllSessionIds(store), store.SelectedSessionId, "session", anchorId =>
            {
                if (anchorId == id) return Err("a session cannot be its own anchor");
                if (store.SessionWithId(id)?.Flagged != true || store.SessionWithId(anchorId)?.Flagged != true)
                    return Err("session.flag move needs a flagged session and a flagged anchor");
                store.MoveFlagged([id], placement, anchorId);
                return OkId(id);
            }));
    }

    public ControlResponse SetSessionContext(string? target, string? window, string? context)
    {
        return ResolveSession(target, window, (store, id) =>
        {
            store.SetContext(context, id); // no-op + no save when unchanged (idempotent)
            return OkId(id);
        });
    }

    public ControlResponse SetSessionInfo(string? target, string? window, SessionInfo? info)
    {
        return ResolveSession(target, window, (store, id) =>
        {
            if (store.SessionWithId(id) is null)
                return Err($"no such session: {target ?? "active"}");
            // re-arms the expiry even when the line is unchanged, so a caller refreshing it keeps it alive
            store.SetInfo(info, id);
            return OkId(id);
        });
    }

    public ControlResponse SetSessionTint(string? target, string? window, ControlTintUpdate update)
    {
        return ResolveSession(target, window, (store, id) =>
        {
            if (store.SessionWithId(id) is not { } session)
                return Err($"no such session: {target ?? "active"}");
            store.SetSessionTint(id, update.Resolved(session.Tint));
            return OkId(id);
        });
    }

    public ControlResponse SetWorkspaceTint(string? target, string? window, ControlTintUpdate update)
    {
        return ResolveNamedWorkspace(target, window, (store, id) =>
        {
            var current = store.Workspaces.FirstOrDefault(w => w.Id == id)?.Tint;
            store.SetWorkspaceTint(id, update.Resolved(current));
            return OkId(id);
        });
    }

    public ControlResponse MarkSessionSeen(string? target, string? window)
    {
        return ResolveSession(target, window, (store, id) =>
        {
            store.ClearUnseen(id);
            return OkId(id);
        });
    }

    /// <summary>Validate explicit sounds before resolving targets or changing the indicator.</summary>
    public ControlResponse SetSessionStatus(string? target, string? window, ControlSessionStatusUpdate update)
    {
        if (!string.IsNullOrEmpty(update.Sound) && _sounds.Resolve(update.Sound) is null)
            return Err(_sounds.UnknownSoundError(update.Sound));
        return ResolveSession(target, window, (store, id) =>
        {
            var session = store.SessionWithId(id);
            var wasBlocked = session?.AgentIndicator.Status == AgentStatus.Blocked;
            // a --pane-id that resolves against the session's LIVE surfaces overrides the stale role
            // --pane; an absent/unknown token falls back to the baked --pane value.
            var resolvedPane = (update.PaneId is { } token ? session?.PaneRole(token) : null) ?? update.Pane;
            var written = store.ApplyControlStatus(new AgentIndicator(update.Status, update.Blink ?? false,
                update.AutoReset ?? false, update.Color, update.Shape, resolvedPane), id);
            if (written.RefusedOwner is { } owner)
                return Err($"blocked status owned by pane {StatusPanes.Wire(owner)} (write from that pane to change it)");
            if (!string.IsNullOrEmpty(update.Sound) || (update.Status == AgentStatus.Blocked && !wasBlocked))
            {
                _statusNotificationRequested?.Invoke(
                    new LiveStatusNotificationRequest(id, update.Status, update.Sound));
            }
            return OkId(id);
        });
    }

    public ControlResponse SetSessionRestore(string? target, string? window, ControlSessionRestoreUpdate update)
    {
        return ResolveSession(target, window, (store, id) =>
        {
            if (store.SessionWithId(id) is not { } session)
                return Err($"no such session: {target ?? "active"}");
            StatusPane pane;
            // an EMPTY token counts as absent (an older shell exporting no AGTERM_PANE_ID); a
            // non-empty unresolvable token WITHOUT an explicit --pane is an error here (unlike
            // session.status): a bad fallback would overwrite the MAIN pane's persisted command.
            switch (session.ResolvePaneAddress(update.PaneId, update.Pane))
            {
                case PaneAddress.UnknownToken unknown:
                    return Err($"unknown pane id: {unknown.Token}");
                case PaneAddress.Resolved resolved:
                    pane = resolved.Pane ?? StatusPane.Left;
                    break;
                default:
                    return Err("unreachable");
            }
            if (pane == StatusPane.Scratch)
                return Err("the scratch terminal is never restored");
            if (pane == StatusPane.Right && !session.HasSplit)
                return Err("session has no split");
            string? value = update.Pin switch
            {
                ControlRestoreOverride.Pin pin => pin.Command,
                ControlRestoreOverride.PinNone => "",
                _ => null,
            };
            // the ack must not outrun the disk: a failed save is rolled back store-side and refused.
            if (!store.SetRestoreCommand(value, pane, id))
                return Err("failed to save the restore override, the previous value is still in effect");
            var result = new ControlResult { Id = Uuid(id) };
            if (update.Pin is ControlRestoreOverride.Pin && !RestoresRunningCommands())
            {
                result = result with
                {
                    Text = "saved, but \"Restore running commands on restart\" is off, so the override will not run",
                };
            }
            return new ControlResponse { Ok = true, Result = result };
        });
    }

    // MARK: - split / scratch / focus / resize / zoom

    public ControlResponse SplitSession(string? target, string? window, string? mode, SplitAxis? axis = null)
    {
        return ResolveSession(target, window, (store, id) =>
        {
            if (store.SessionWithId(id) is null)
                return Err($"no such session: {target ?? "active"}");
            if (ControlToggleModes.Parse(mode) is not { } parsedMode)
                return Err($"invalid split mode: {mode ?? "toggle"}");
            // upstream then moves keyboard focus (AppActions.focusSplitPane) — a headless no-op;
            // Session.SplitFocused is already maintained by the store.
            switch (parsedMode)
            {
                case ControlToggleMode.On:
                    store.SetSplitVisibility(id, shown: true, axis); // keep-alive show; may transpose
                    break;
                case ControlToggleMode.Off:
                    store.SetSplitVisibility(id, shown: false); // keep-alive hide; never destroys the pane
                    break;
                default:
                    store.ToggleSplit(id, axis);
                    break;
            }
            return OkId(id);
        });
    }

    public ControlResponse CloseSessionSplit(string? target, string? window)
    {
        return ResolveSession(target, window, (store, id) =>
        {
            if (store.SessionWithId(id) is not { } session)
                return Err($"no such session: {target ?? "active"}");
            if (!session.HasSplit)
                return OkId(id);
            store.CloseSplit(id);
            if (!string.IsNullOrEmpty(session.Surface?.PaneToken))
                _paneFocusRequested?.Invoke(session.Surface.PaneToken);
            return OkId(id);
        });
    }

    public Task<ControlResponse> SwapSessionPanes(string? target, string? window)
    {
        return Task.FromResult(ResolveSession(target, window, (store, id) =>
        {
            if (store.SessionWithId(id) is not { } session)
                return Err($"no such session: {target ?? "active"}");
            // a pane still being realized cannot take part; the live host retries this answer outside
            // its gate (upstream polls 12 x 30 ms), so a split created a moment ago still swaps
            if (session.HasSplit && (IsPending(session.Surface) || IsPending(session.SplitSurface)))
                return Err("session not realized");
            if (store.SwapPanes(id) is { } refusal)
            {
                return Err(refusal switch
                {
                    SwapRefusal.NoSession => "session closed during swap",
                    SwapRefusal.NoSplit => "session has no split pane",
                    SwapRefusal.SlotNotRealized => "session not realized",
                    _ => "session panes do not support swapping",
                });
            }
            // a zoomed pane can have changed role under the zoom; drop the zoom if its target is gone
            ReconcileSurfaceZoom();
            _sessionPanesSwapped?.Invoke(id);
            var focused = session.SplitFocused ? session.SplitSurface : session.Surface;
            if (!string.IsNullOrEmpty(focused?.PaneToken))
                _paneFocusRequested?.Invoke(focused.PaneToken);
            return OkId(id);
        }));

        static bool IsPending(ITerminalSurface? surface) => surface is IHeadlessSurface { IsRealized: false };
    }

    public ControlResponse ScratchSession(string? target, string? window, string? mode, string? command, bool follow = false)
    {
        return ResolveSession(target, window, (store, id) =>
        {
            if (store.SessionWithId(id) is not { } session)
                return Err($"no such session: {target ?? "active"}");
            if (ControlToggleModes.Parse(mode) is not { } parsedMode)
                return Err($"invalid scratch mode: {mode ?? "toggle"}");
            var want = parsedMode.DesiredValue(session.ScratchActive);
            // a command on a scratch that is already up tears it down and brings it back: the shown
            // state does not change, so neither teardown nor re-show may emit a visibility event.
            var respawningVisible = want && session.ScratchActive && session.ScratchSurface is not null
                && !string.IsNullOrEmpty(command);
            if (want && command is { Length: > 0 })
            {
                // a scratch is expendable: respawn an already-alive one so the command is never
                // silently ignored (run-once, consumed by the surface factory upstream).
                if (session.ScratchSurface is not null) store.CloseScratch(id, emitVisibility: !respawningVisible);
                session.ScratchCommand = command;
            }
            // showing a scratch does not switch sessions unless asked (upstream #730), the same as overlay.open.
            if (want && follow && store.SelectedSessionId != id)
                store.SelectSession(id);
            if (want != session.ScratchActive)
                store.ToggleScratch(id, emitVisibility: !respawningVisible); // keep-alive hide/show; never tears the shell down
            return OkId(id);
        });
    }

    public ControlResponse FocusSessionPane(string? target, string? window, string? pane)
    {
        return ResolveSession(target, window, (store, id) =>
        {
            if (store.SessionWithId(id) is not { } session)
                return Err($"no such session: {target ?? "active"}");
            if (!session.HasSplit)
                return Err("session has no split");
            if (ControlPaneFocusModes.Parse(pane) is not { } parsedPane)
                return Err($"invalid pane: {pane ?? "other"}");
            // upstream AppActions.setSplitFocus updates the model and asks the live adapter to move
            // keyboard focus. Headless hosts have no subscriber for the pane-token request.
            var splitFocused = parsedPane.WantsSplit(session.SplitFocused);
            if (session.SplitFocused != splitFocused)
            {
                session.SplitFocused = splitFocused;
                // the focus flip changes which pane a hidden split shows (the live deck's renderedPanes watcher)
                store.DropUnrealizedPaneOverlays(session);
                store.NotifySidebar();
            }
            var paneId = splitFocused
                ? session.SplitSurface?.PaneToken
                : session.Surface?.PaneToken;
            if (!string.IsNullOrEmpty(paneId))
            {
                _paneFocusRequested?.Invoke(paneId);
            }
            return OkId(id);
        });
    }

    public ControlResponse ResizeSplit(string? target, string? window, ControlSplitResize resize)
    {
        return ResolveSession(target, window, (store, id) =>
        {
            if (store.SessionWithId(id) is not { } session)
                return Err($"no such session: {target ?? "active"}");
            if (!session.HasSplit)
                return Err("session has no split");
            var requested = resize switch
            {
                ControlSplitResize.Ratio ratio => ratio.Value,
                ControlSplitResize.Delta delta => (session.SplitRatio ?? AppStore.SplitRatioDefault) + delta.Value,
                _ => throw new ArgumentOutOfRangeException(nameof(resize)),
            };
            if (store.ApplySplitRatio(requested, id) is not { } applied)
                return Err($"no such session: {target ?? "active"}");
            // upstream also pokes the live divider view; headless keeps only the stored fraction.
            return new ControlResponse
            {
                Ok = true, Result = new ControlResult { Id = Uuid(id), Ratio = applied },
            };
        });
    }

    public ControlResponse SetSurfaceZoom(string? target, string? window, ControlToggleMode mode)
    {
        var rawTarget = Trimmed(target) ?? "active";
        if (rawTarget == "active")
            return SetActiveSurfaceZoom(window, mode);
        if (rawTarget == "quick")
        {
            if (!Quick.SetZoom(mode))
                return Err("surface not available: quick");
            _quickChanged?.Invoke();
            return new ControlResponse { Ok = true, Result = new ControlResult { Id = "quick" } };
        }
        if (TerminalSurfaceId.FromRawValue(rawTarget) is not { } surfaceId)
            return Err($"invalid surface: {rawTarget}");
        if (ResolveWindowGate(window) is { } error) return error;
        if (_store.SessionWithId(surfaceId.SessionId) is null)
            return Err($"no such surface: {surfaceId.RawValue}");
        var zoomTarget = new TerminalZoomTarget.Session(surfaceId.SessionId, surfaceId.Surface);
        var want = mode.DesiredValue(Zoom.Target == zoomTarget);
        if (want && Zoom.Target != zoomTarget && Pick.PendingModalError is { } pickError) return Err(pickError);
        // hide is idempotent: skip the availability check for off — the desired end state holds.
        if (mode != ControlToggleMode.Off
            && !IsZoomTargetAvailable(zoomTarget))
            return Err($"surface not available: {surfaceId.RawValue}");
        ApplyZoom(mode, zoomTarget);
        return new ControlResponse { Ok = true, Result = new ControlResult { Id = surfaceId.RawValue } };
    }

    public ControlResponse ReadSurfaceCursor(string? target, string? window, string? paneId)
    {
        var rawTarget = Trimmed(target) ?? "active";
        if (paneId is { Length: > 0 })
        {
            if (rawTarget == "quick" || TerminalSurfaceId.FromRawValue(rawTarget) is not null)
                return Err("surface.cursor: --pane-id takes a session target");
            return ResolveSession(rawTarget, window, (store, id) =>
            {
                if (store.SessionWithId(id) is not { } session)
                    return Err($"no such session: {rawTarget}");
                var kind = session.PaneRole(paneId) switch
                {
                    StatusPane.Left => TerminalZoomSurface.Primary,
                    StatusPane.Right => TerminalZoomSurface.Split,
                    StatusPane.Scratch => TerminalZoomSurface.Scratch,
                    _ => (TerminalZoomSurface?)null,
                };
                if (kind is not { } surface)
                    return Err($"unknown pane id: {paneId}");
                return CursorResponse(new TerminalZoomTarget.Session(id, surface));
            });
        }
        if (rawTarget == "quick")
            return Quick.Visible ? CursorResponse(new TerminalZoomTarget.Quick())
                : Err("surface not available: quick");
        if (rawTarget == "active")
        {
            if (ResolveWindowGate(window) is { } gate) return gate;
            var resolved = Zoom.Target ?? TerminalZoomController.ResolveTarget(_store, Quick.Visible);
            return resolved is { } active ? CursorResponse(active) : Err("no active surface");
        }
        if (TerminalSurfaceId.FromRawValue(rawTarget) is not { } surfaceId)
            return Err($"invalid surface: {rawTarget}");
        if (ResolveWindowGate(window) is { } error) return error;
        if (_store.SessionWithId(surfaceId.SessionId) is null)
            return Err($"no such surface: {surfaceId.RawValue}");
        return CursorResponse(new TerminalZoomTarget.Session(surfaceId.SessionId, surfaceId.Surface));
    }

    private ControlResponse CursorResponse(TerminalZoomTarget target)
    {
        var controlId = target.ControlId;
        IHeadlessSurface? surface;
        if (target is TerminalZoomTarget.Quick)
            surface = Quick.Surface;
        else if (target is TerminalZoomTarget.Session s
                 && TerminalZoomController.IsTargetValid(target, _store, Quick.Visible)
                 && _store.SessionWithId(s.SessionId) is { } session)
        {
            surface = s.Surface switch
            {
                TerminalZoomSurface.Primary => session.Surface,
                TerminalZoomSurface.Split => session.SplitSurface,
                TerminalZoomSurface.Scratch => session.ScratchSurface,
                TerminalZoomSurface.OverlayLeft => session.PaneOverlaySurface(OverlayPane.Left),
                TerminalZoomSurface.OverlayRight => session.PaneOverlaySurface(OverlayPane.Right),
                _ => session.OverlaySurface,
            } as IHeadlessSurface;
        }
        else
            return Err($"surface not available: {controlId}");
        if (surface is null)
            return Err($"surface not available: {controlId}");
        if (!surface.IsRealized)
            return Err("surface not realized");
        if (surface.CursorColumn is not { } column)
            return Err("failed to read cursor position");
        return new ControlResponse
        {
            Ok = true,
            Result = new ControlResult { Id = controlId, Cursor = new ControlCursor { Column = column } },
        };
    }

    private ControlResponse SetActiveSurfaceZoom(string? window, ControlToggleMode mode)
    {
        if (ResolveWindowGate(window) is { } error) return error;
        if (Zoom.Target is null && mode != ControlToggleMode.Off && Pick.PendingModalError is { } pickError)
            return Err(pickError);
        TerminalZoomTarget effectiveTarget;
        if (Zoom.Target is { } current)
        {
            effectiveTarget = current;
        }
        else
        {
            if (mode == ControlToggleMode.Off) return Ok(); // already un-zoomed: bare ok
            if (TerminalZoomController.ResolveTarget(_store, Quick.Visible) is not { } zoomTarget)
                return Err("no active surface");
            if (!IsZoomTargetAvailable(zoomTarget))
                return Err($"surface not available: {zoomTarget.ControlId}");
            effectiveTarget = zoomTarget;
        }
        ApplyZoom(mode, effectiveTarget);
        return new ControlResponse { Ok = true, Result = new ControlResult { Id = effectiveTarget.ControlId } };
    }

    private void ApplyZoom(ControlToggleMode mode, TerminalZoomTarget target)
    {
        var previousTarget = Zoom.Target;
        var wasActive = Zoom.Target is not null;
        Zoom.Set(mode, target);
        if (Zoom.Target != previousTarget)
        {
            if (Zoom.Target is not null && _store.ActiveSession is { } activeSession)
                CloseSessionSearch(_store, activeSession);
            if (Zoom.Target is TerminalZoomTarget.Session zoomed
                && zoomed.SessionId != _store.SelectedSessionId
                && _store.SessionWithId(zoomed.SessionId) is { } session)
            {
                CloseSessionSearch(_store, session);
            }
            _zoomChanged?.Invoke();
            DropPaneOverlaysZoomSpared(previousTarget);
        }
        PublishZoomActiveChange(wasActive);
    }

    private void ClearZoom()
    {
        var previousTarget = Zoom.Target;
        var wasActive = Zoom.Target is not null;
        Zoom.Clear();
        if (Zoom.Target != previousTarget)
        {
            _zoomChanged?.Invoke();
            DropPaneOverlaysZoomSpared(previousTarget);
        }
        PublishZoomActiveChange(wasActive);
    }

    // the zoom claim spared a pane overlay slot no pane lays out; once the target moves, nothing
    // hosts it (the live deck's terminalZoom.target watcher)
    private void DropPaneOverlaysZoomSpared(TerminalZoomTarget? previousTarget)
    {
        if (previousTarget is TerminalZoomTarget.Session zoomed && _store.SessionWithId(zoomed.SessionId) is { } session)
            _store.DropUnrealizedPaneOverlays(session);
    }

    private void PublishZoomActiveChange(bool wasActive)
    {
        var isActive = Zoom.Target is not null;
        if (wasActive != isActive)
            _zoomActiveChanged?.Invoke(isActive);
    }

    public void ReconcileSurfaceZoom()
    {
        if (Zoom.Target is { } target
            && !IsZoomTargetAvailable(target))
        {
            ClearZoom();
        }
    }

    private bool IsZoomTargetAvailable(TerminalZoomTarget target) =>
        TerminalZoomController.IsTargetValid(target, _store, Quick.Visible)
        && (_zoomTargetAvailable?.Invoke(target) ?? true);

    public void SetDashboardBaseFontSize(double fontSize)
    {
        if (!double.IsFinite(fontSize) || fontSize <= 0)
            throw new ArgumentOutOfRangeException(nameof(fontSize));
        _dashboardBaseFontSize = fontSize;
        RecomputeDashboardFontSize();
    }

    public void RecomputeDashboardFontSize()
    {
        if (Dashboard.IsOpen)
        {
            Dashboard.AppliedFontSize = AppliedDashboardFontSize(
                Dashboard.FontMode,
                Dashboard.Members.Count,
                _dashboardBaseFontSize);
        }
    }

    // MARK: - dashboard

    /// <summary>Port of ControlServer.setDashboard onto the headless dashboard state. The 9-cell cap
    /// counts PANES (after split expansion); unresolved ids and dropped panes are reported in
    /// result.text, never silently.</summary>
    public ControlResponse SetDashboard(IReadOnlyList<string> targets, string? window, bool close,
                                        DashboardFontMode fontMode, bool mru)
    {
        return ResolvePlacementStore(window, store =>
        {
            if (close)
            {
                var wasOpen = Dashboard.IsOpen;
                Dashboard.Close();
                if (wasOpen)
                    _dashboardChanged?.Invoke();
                return Ok();
            }
            if (Pick.PendingModalError is { } pickError) return Err(pickError);
            var resolvedTargets = new List<ResolvedDashboardTarget>();
            var unresolved = new List<string>();
            if (mru)
            {
                var recent = store.RecentSessions(DashboardMaxCells);
                if (recent.Count == 0)
                    return Err("no recent sessions");
                resolvedTargets = recent.Select(id => new ResolvedDashboardTarget(id, null)).ToList();
            }
            else
            {
                var candidates = AllSessionIds(store);
                foreach (var target in targets)
                {
                    if (DashboardTarget.Parse(target) is not { } parsed)
                    {
                        unresolved.Add(target);
                        continue;
                    }
                    var resolution = ControlResolve.Resolve(parsed.Head, candidates, store.SelectedSessionId);
                    if (resolution.Kind != TargetResolution.Outcome.Resolved
                        || store.SessionWithId(resolution.Id) is not { } session
                        // a :right ref to a session with no split is a miss, not a malformed command.
                        || (parsed.Pane == TerminalZoomSurface.Split && !session.HasSplit))
                    {
                        unresolved.Add(target);
                        continue;
                    }
                    resolvedTargets.Add(new ResolvedDashboardTarget(resolution.Id, parsed.Pane));
                }
            }
            // DashboardMembers dedups by session and pane, so a bare id next to a pane ref cannot
            // host one surface twice.
            var (members, droppedPanes) = store.DashboardMembers(resolvedTargets, DashboardMaxCells);
            // guard the expansion: a :right ref to an unsplit session resolves but expands to
            // nothing, and opening empty would clear the zoom and close a live dashboard.
            if (members.Count == 0)
                return Err("no dashboard sessions resolved");
            // zoom and dashboard are mutually exclusive: drop any active zoom on open.
            ClearZoom();
            Dashboard.Open(members, fontMode);
            // set the applied size synchronously so the dashboardFontSize tree read-back is
            // authoritative at command return (the upstream setAppliedFontSize call).
            Dashboard.AppliedFontSize = AppliedDashboardFontSize(fontMode, members.Count, _dashboardBaseFontSize);
            _dashboardChanged?.Invoke();
            var notes = new List<string>();
            if (unresolved.Count > 0) notes.Add($"unresolved: {string.Join(", ", unresolved)}");
            if (droppedPanes > 0)
                notes.Add($"dropped {droppedPanes} pane(s) beyond the {DashboardMaxCells}-cell limit");
            if (notes.Count == 0) return Ok();
            return new ControlResponse
            {
                Ok = true, Result = new ControlResult { Text = string.Join("; ", notes) },
            };
        });
    }

    /// <summary>Port of DashboardFontMode.appliedFontSize + DashboardLayout's grid/auto-size math
    /// (agtermCore has them app-free; the C# core does not carry them yet, so the headless host owns
    /// this small copy).</summary>
    internal static double? AppliedDashboardFontSize(DashboardFontMode mode, int memberCount, double baseSize)
    {
        switch (mode)
        {
            case DashboardFontMode.Untouched:
                return null;
            case DashboardFontMode.Fixed fixedMode:
                return fixedMode.Value;
            case DashboardFontMode.Auto:
                var n = Math.Min(Math.Max(memberCount, 1), DashboardMaxCells);
                var cols = (int)Math.Ceiling(Math.Sqrt(n));
                var rows = (int)Math.Ceiling(n / (double)cols);
                var factor = (cols, rows) switch
                {
                    (1, 1) => 1.00,
                    (2, 1) => 0.85,
                    (2, 2) => 0.75,
                    (3, 2) => 0.62,
                    (3, 3) => 0.55,
                    _ => 0.55,
                };
                return Math.Max(DashboardMinFontSize,
                    Math.Round(baseSize * factor, MidpointRounding.AwayFromZero));
            default:
                return null;
        }
    }

    // MARK: - surface I/O (font / type / copy / paste / selectall / search / text)

    public ControlResponse Font(string? target, string? window, string? pane, string action) =>
        Font(target, window, pane, action, overPage: true);

    /// <param name="overPage">Whether a pane a page hides zooms the page; the dashboard chord passes
    /// false, since upstream gives the page no keys while the dashboard is open.</param>
    public ControlResponse Font(string? target, string? window, string? pane, string action, bool overPage)
    {
        return ResolveSession(target, window, (store, id) =>
        {
            if (store.SessionWithId(id) is not { } session)
                return Err("session not realized");
            ITerminalSurface? chosen;
            switch (pane)
            {
                case null or "left":
                    chosen = session.AddressableSurface;
                    break;
                case "right":
                    if (session.SplitSurface is not { } split)
                        return Err("session has no split pane");
                    chosen = split;
                    break;
                case "scratch":
                    if (session.ScratchSurface is not { } scratch)
                        return Err("session has no scratch terminal");
                    chosen = scratch;
                    break;
                default:
                    return Err($"invalid pane: {pane}");
            }
            // after the pane checks, so a missing pane keeps its error, and before the realized one,
            // since a page zooms without its terminal (upstream #670)
            if (overPage && session.HtmlHidesTerminal(pane == "scratch" ? StatusPane.Scratch : pane == "right" ? StatusPane.Right : null))
            {
                StepHtmlZoom(action);
                return OkId(id);
            }
            var member = DashboardMemberFor(id, session, chosen);
            // upstream: a dashboard member carries dashboardFontOverride, and a font change on it
            // resizes the tile without reporting the size to the session.
            if (member is { } tile && Dashboard.AdjustCellFontSize(tile, action))
            {
                _dashboardChanged?.Invoke();
                return OkId(id);
            }
            if (chosen is not IHeadlessSurface surface)
                return Err("session not realized");
            if (!surface.PerformBindingAction(action))
                return Err("session not realized");
            return OkId(id);
        });
    }

    /// <summary>The dashboard cell a pane surface would occupy: the main slot is Primary, the split
    /// slot is Split, anything else (scratch, overlay, none) has no cell.</summary>
    private static DashboardMember? DashboardMemberFor(Guid id, Session session, ITerminalSurface? surface) =>
        surface is null ? null
        : ReferenceEquals(surface, session.Surface) ? new DashboardMember(id, TerminalZoomSurface.Primary)
        : ReferenceEquals(surface, session.SplitSurface) ? new DashboardMember(id, TerminalZoomSurface.Split)
        : null;

    /// <summary>The size a pane renders at, as the tree reports it (upstream currentFontSize reads
    /// ghostty's font_size): a tile on a sized dashboard shows its chord size or the applied size,
    /// otherwise the pane's own size. Null when the pane is missing or not realized.</summary>
    private double? LiveFontSize(Session session, ITerminalSurface? surface)
    {
        if (surface is not IHeadlessSurface pane || !pane.IsRealized)
            return null;
        if (Dashboard.IsOpen && Dashboard.AppliedFontSize is { } applied &&
            DashboardMemberFor(session.Id, session, surface) is { } member &&
            Dashboard.Members.Contains(member))
            return Dashboard.CellFontSizes.GetValueOrDefault(member, applied);
        return pane.FontSize;
    }

    /// <summary>Async in the interface because the upstream arm bounded-polls for surface
    /// realization; headless surfaces attach externally and never realize asynchronously, so this
    /// checks once (after the select, when asked for) and completes synchronously.</summary>
    public Task<ControlResponse> TypeSession(string? target, string? window, ControlSessionTypeOptions options)
    {
        var response = ResolveSession(target, window, (store, id) =>
            InjectText(options.Text, id, store, options.Select, options.Pane, options.PaneId));
        return Task.FromResult(response);
    }

    private static ControlResponse OkIdPane(Guid id, string pane) =>
        new() { Ok = true, Result = new ControlResult { Id = Uuid(id), Pane = pane } };

    /// <summary>The shared --pane-id rule: a live token wins over --pane, an empty token counts as
    /// absent, an unknown token falls back to an explicit --pane and is an error without one. An
    /// invalid --pane is refused first, as without a token. Returns the pane wire name to act on
    /// (null = none given) or the error response.</summary>
    private static ControlResponse? ResolvePaneSelector(Session? session, string? pane, string? paneId,
                                                       out string? effective)
    {
        effective = pane;
        if (paneId is not { Length: > 0 } || session is null)
            return null;
        StatusPane? explicitPane = null;
        if (pane is not null)
        {
            explicitPane = StatusPanes.FromControlName(pane);
            if (explicitPane is null)
                return Err($"invalid pane: {pane}");
        }
        switch (session.ResolvePaneAddress(paneId, explicitPane))
        {
            case PaneAddress.UnknownToken unknown:
                return Err($"unknown pane id: {unknown.Token}");
            case PaneAddress.Resolved { Pane: { } resolved }:
                effective = StatusPanes.Wire(resolved);
                return null;
            default:
                return null;
        }
    }

    private ControlResponse InjectText(string text, Guid id, AppStore store, bool select, string? requestedPane,
                                       string? paneId)
    {
        var response = InjectTextCore(text, id, store, select, requestedPane, paneId);
        if (response.Ok && text.Length > 0 && response.Result?.Pane is { } wire
            && StatusPanes.FromWire(wire) is { } pane
            && store.SessionWithId(id) is { } session
            && session.AgentIndicator.ClearedBy(pane, InterruptKeystroke.Classify(text), StatusReset))
        {
            // injected text counts as typing in that pane, like a keystroke, but is no activity signal
            store.SetAgentIndicator(new AgentIndicator(), id);
        }
        return response;
    }

    private ControlResponse InjectTextCore(string text, Guid id, AppStore store, bool select, string? requestedPane,
                                           string? paneId)
    {
        var session = store.SessionWithId(id);
        if (ResolvePaneSelector(session, requestedPane, paneId, out var pane) is { } rejected)
            return rejected;
        switch (pane)
        {
            case null or "left":
                break;
            case "right":
            {
                if (session?.SplitSurface is not { } split)
                    return Err("session has no split pane");
                if (split is not IHeadlessSurface surface || !surface.Inject(text))
                    return Err("session not realized");
                return OkIdPane(id, "right");
            }
            case "scratch":
            {
                if (session?.ScratchSurface is not { } scratch)
                    return Err("session has no scratch terminal");
                if (scratch is not IHeadlessSurface surface || !surface.Inject(text))
                    return Err("session not realized");
                return OkIdPane(id, "scratch");
            }
            default:
                return Err($"invalid pane: {pane}");
        }
        // main pane: inject if realized; otherwise select when asked and check once more. Upstream polls
        // ~360 ms here; the headless dispatch holds the host gate, so a sleep would see no progress.
        if (session?.Surface is IHeadlessSurface main && main.Inject(text))
            return OkIdPane(id, "left");
        if (select)
            store.SelectSession(id);
        if (store.SessionWithId(id)?.Surface is IHeadlessSurface selected && selected.Inject(text))
            return OkIdPane(id, "left");
        return Err("session not realized");
    }

    public ControlResponse CopySessionSelection(string? target, string? window)
    {
        return ResolveSession(target, window, (store, id) =>
        {
            // addressableSurface, not Surface: it must resolve the SAME pane session.selectall acted
            // on, including a promoted split survivor.
            if (store.SessionWithId(id)?.AddressableSurface is not IHeadlessSurface surface || !surface.IsRealized)
                return Err("session not realized");
            var text = surface.SelectedText;
            if (string.IsNullOrEmpty(text))
                return Err("no selection");
            return new ControlResponse { Ok = true, Result = new ControlResult { Text = text } };
        });
    }

    public ControlResponse PasteSession(string? target, string? window, StatusPane? pane)
    {
        if (pane is null or StatusPane.Left)
            return SurfaceBindingAction(target, window, surface => surface.Paste());
        return ResolveSession(target, window, (store, id) =>
        {
            var session = store.SessionWithId(id);
            var surface = pane == StatusPane.Right ? session?.SplitSurface : session?.ScratchSurface;
            if (surface is null)
                return Err(pane == StatusPane.Right ? "session has no split pane" : "session has no scratch terminal");
            if (surface is not IHeadlessSurface headless || !headless.Paste())
                return Err("session not realized");
            return OkId(id);
        });
    }

    public ControlResponse SelectAllSession(string? target, string? window) =>
        SurfaceBindingAction(target, window, surface =>
        {
            if (!surface.IsRealized) return false;
            surface.SelectAll();
            return true;
        });

    /// <summary>Port of the upstream surfaceBindingAction: run the action on the session's
    /// addressable surface. A never-shown session (no attached surface) and an action that
    /// reports false both answer "session not realized".</summary>
    private ControlResponse SurfaceBindingAction(string? target, string? window, Func<IHeadlessSurface, bool> action)
    {
        return ResolveSession(target, window, (store, id) =>
        {
            if (store.SessionWithId(id)?.AddressableSurface is not IHeadlessSurface surface || !action(surface))
                return Err("session not realized");
            return OkId(id);
        });
    }

    /// <summary>session.search. The headless adaptation of the async libghostty search: the match
    /// count is computed synchronously by counting needle occurrences in the search surface's full
    /// buffer (no SEARCH_TOTAL callback to await), and next/prev step Session.SearchSelected with
    /// wraparound. Open/pin/close semantics and every error string mirror the upstream arm.</summary>
    public Task<ControlResponse> SearchSession(string? target, string? window, string? text, string? to)
    {
        // resolve first, matching the upstream error ORDER: target lookup wins over `to` validation.
        var response = ResolveSession(target, window, (store, id) => SearchSessionResolved(store, id, text, to));
        return Task.FromResult(response);
    }

    private void CloseSessionSearch(AppStore store, Session session)
    {
        if (session.SearchSurface is not IHeadlessSurface searchOwner)
            return;
        var restorePaneId = store.SelectedSessionId == session.Id
            ? session.TopmostSurface?.PaneToken
            : null;
        session.ClearSearch();
        store.NotifySidebar();
        _searchUpdated?.Invoke(new HeadlessSearchUpdate(
            session.Id,
            searchOwner,
            Active: false,
            Needle: "",
            DisplayText: "",
            Selected: null,
            FocusInput: false,
            RestorePaneId: restorePaneId));
    }

    private ControlResponse SearchSessionResolved(AppStore store, Guid id, string? text, string? to)
    {
        if (to is not null && to is not ("next" or "prev" or "close"))
            return Err("session.search --to must be next|prev|close");
        if (store.SessionWithId(id) is not { } session)
            return Err("no such session");

        // close exits search without selecting; with no open search there is no owner — clean no-op.
        if (to == "close")
        {
            CloseSessionSearch(store, session);
            return OkId(id);
        }
        if (Pick.PendingModalError is { } pickError) return Err(pickError);
        if (Zoom.Target is not null)
            return Err("terminal zoom active");

        // open/needle/navigate select the target; a covering scratch wins (OnScreenSurface), like
        // upstream. No realize poll: an unattached surface errors at once.
        store.SelectSession(id);
        if (session.OnScreenSurface is not IHeadlessSurface openSurface)
            return Err("session not realized");
        var opened = !session.SearchActive;
        if (opened)
        {
            // startSearch: upstream's async START callback pins the owner; headless pins directly.
            session.SearchActive = true;
            session.SearchSurface = openSurface;
        }
        var surface = session.SearchSurface as IHeadlessSurface ?? openSurface;
        if (text is not null)
        {
            session.SearchNeedle = text;
            if (text.Length == 0)
            {
                // an explicitly-empty needle clears the query; nothing to count.
                session.SearchTotal = null;
                session.SearchSelected = null;
                store.NotifySidebar();
                _searchUpdated?.Invoke(new HeadlessSearchUpdate(
                    id,
                    surface,
                    Active: true,
                    Needle: "",
                    DisplayText: "",
                    Selected: null,
                    FocusInput: opened,
                    RestorePaneId: null));
                return OkId(id);
            }
            var buffer = surface.ReadScreenText(all: true, lines: null) ?? "";
            session.SearchTotal = CountOccurrences(buffer, text);
            session.SearchSelected = null;
        }
        if (session.SearchTotal is { } total && total > 0)
        {
            switch (to)
            {
                case "next":
                    session.SearchSelected = session.SearchSelected is { } selected ? selected % total + 1 : 1;
                    break;
                case "prev":
                    session.SearchSelected = session.SearchSelected is { } current
                        ? (current <= 1 ? total : current - 1)
                        : total;
                    break;
            }
        }
        var display = session.SearchDisplayText;
        store.NotifySidebar();
        _searchUpdated?.Invoke(new HeadlessSearchUpdate(
            id,
            surface,
            Active: true,
            Needle: session.SearchNeedle,
            DisplayText: display,
            Selected: session.SearchSelected,
            FocusInput: opened,
            RestorePaneId: null));
        return new ControlResponse
        {
            Ok = true,
            Result = new ControlResult
            {
                Text = display.Length == 0 ? null : display,
                Count = session.SearchTotal,
            },
        };
    }

    private static int CountOccurrences(string haystack, string needle)
    {
        if (needle.Length == 0) return 0;
        var count = 0;
        var index = 0;
        while ((index = haystack.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            count += 1;
            index += needle.Length;
        }
        return count;
    }

    public ControlResponse ReadSessionText(string? target, string? window, ControlSessionTextOptions options)
    {
        // validated here too, not only in the dispatcher/CLI, so a raw client can't bypass it.
        if (options.All && options.Lines is not null)
            return Err("use either --all or --lines, not both");
        if (options.Lines is <= 0)
            return Err("--lines must be greater than 0");
        return ResolveSession(target, window, (store, id) =>
        {
            if (store.SessionWithId(id) is not { } session)
                return Err("session not realized");
            if (ResolvePaneSelector(session, options.Pane, options.PaneId, out var requestedPane) is { } rejected)
                return rejected;
            ITerminalSurface? chosen;
            switch (requestedPane)
            {
                case null:
                    // omitted = the surface ON SCREEN (scratch-aware), same as session.search.
                    chosen = session.OnScreenSurface;
                    break;
                case "left":
                    chosen = session.Surface;
                    break;
                case "right":
                    if (session.SplitSurface is not { } split)
                        return Err("session has no split pane");
                    chosen = split;
                    break;
                case "scratch":
                    // kept alive while hidden, so readable whether or not it is on screen.
                    if (session.ScratchSurface is not { } scratch)
                        return Err("session has no scratch terminal");
                    chosen = scratch;
                    break;
                default:
                    return Err($"invalid pane: {requestedPane}");
            }
            if (chosen is not IHeadlessSurface surface)
                return Err("session not realized");
            if (surface.ReadScreenText(options.All, options.Lines) is not { } text)
                return Err("failed to read surface buffer");
            // named by the identity of the surface actually read, as upstream does
            var readPane = ReferenceEquals(chosen, session.ScratchSurface) ? "scratch"
                : ReferenceEquals(chosen, session.SplitSurface) ? "right" : "left";
            return new ControlResponse { Ok = true, Result = new ControlResult { Text = text, Pane = readPane } };
        });
    }

    // MARK: - overlay

    public ControlResponse OpenSessionOverlay(string? target, string? window,
                                              ControlSessionOverlayOpenOptions options)
    {
        return ResolveSession(target, window, (store, id) =>
        {
            // a hidden overlay still holds the slot; name it so the caller knows to show or close it
            if (store.SessionWithId(id) is { } hidden && hidden.OverlayHiddenOf(options.Pane))
                return Err(OverlayVisibilityError.Hidden);
            // the control path is synchronous: a file on slow storage stalls the gate while it is read
            if (options.Page is HtmlSource.Image image)
                return ImageProbe.Load(image.Path, out var failure) is { } probe
                    ? OpenImageOverlay(store, id, image.Path, probe, options)
                    : Err("session.overlay.open: " + failure);
            if (options.Page is HtmlSource.Markdown markdown && !MarkdownProbe.Check(markdown.Path, out var refusal))
                return Err("session.overlay.open: " + refusal);
            // the reason a saved store cannot be used reaches the caller before the page is accepted
            if (PersistentStoreFailure(options) is { } storeFailure)
                return Err("session.overlay.open: " + storeFailure);
            if (options.Page is { } source)
                return OpenHtmlPage(store, id, source, options);
            if (options.Pane is { } pane)
            {
                switch (store.OpenPaneOverlay(id, pane, options.Command, options.Cwd, options.Wait,
                            options.BackgroundColor))
                {
                    case PaneOverlayOpenFailure.UnknownSession: return Err($"no such session: {target ?? "active"}");
                    case PaneOverlayOpenFailure.AlreadyOpen: return Err(PaneOverlayError.AlreadyOpen);
                    case PaneOverlayOpenFailure.PaneNotVisible: return Err(PaneOverlayError.PaneNotVisible);
                }
                if (options.Follow) store.SelectSession(id);
                return OkId(id);
            }
            if (!store.OpenOverlay(id, options.Command, options.Cwd, options.Wait,
                    options.SizePercent, options.BackgroundColor, options.Points))
                return Err("overlay already open");
            // the overlay runs without an implicit select; --follow is the user-facing jump.
            if (options.Follow) store.SelectSession(id);
            return OkId(id);
        });
    }

    private string? PersistentStoreFailure(ControlSessionOverlayOpenOptions options) =>
        !options.Persistent ? null
        : PersistentBrowser is { } browser ? browser.Failure() : OverlayHtmlError.PersistentUnavailable;

    private static HtmlOverlay HtmlPage(HtmlSource source, ControlSessionOverlayOpenOptions options) => new(source)
    {
        Navigation = options.Navigation, Javascript = options.Javascript, Browse = options.Browse,
        Persistent = options.Persistent, Chromeless = options.Chromeless,
    };

    private static ControlResponse OpenHtmlPage(AppStore store, Guid id, HtmlSource source,
                                                ControlSessionOverlayOpenOptions options)
    {
        var page = HtmlPage(source, options);
        if (store.OpenHtmlOverlay(id, page, options.SizePercent, options.Points, options.BackgroundColor, options.Pane)
            is { } failure)
            return Err(failure.Message(options.Pane));
        if (options.Follow) store.SelectSession(id);
        return new ControlResponse
        {
            Ok = true, Result = new ControlResult { Id = Uuid(id), PageId = Uuid(page.Id) },
        };
    }

    /// <summary>The pixel density of the screen the window is on, which a picture's natural size is
    /// measured at. The app keeps it current; 1 without one.</summary>
    public double DisplayScale
    {
        get => Volatile.Read(ref _displayScale);
        set => Volatile.Write(ref _displayScale, double.IsFinite(value) && value > 0 ? value : 1);
    }

    private double _displayScale = 1;

    /// <summary>Opens a probed picture. A session-wide panel the caller gave no size is sized once to the
    /// picture, inside the session area at the display scale and page zoom; a later resize replaces it
    /// (upstream openImageOverlay, #844). A pane page fills its pane. It reads nothing, so the control
    /// path's synchronous probe and a click's off-gate one share it.</summary>
    private ControlResponse OpenImageOverlay(AppStore store, Guid id, string path, ImageProbe probe,
                                             ControlSessionOverlayOpenOptions options)
    {
        if (store.SessionWithId(id) is { } session && session.OverlayHiddenOf(options.Pane))
            return Err(OverlayVisibilityError.Hidden);
        if (options.Pane is not null || options.SizePercent is not null || !options.Points.IsEmpty)
            return OpenHtmlPage(store, id, new HtmlSource.Image(path), options);
        var points = ImagePage.Points(probe.Natural(DisplayScale), HtmlZoom, store.SessionWithId(id)?.HudMetrics?.Session);
        return OpenHtmlPage(store, id, new HtmlSource.Image(path),
            new ControlSessionOverlayOpenOptions("", null, false, ImagePage.BasePercent, options.BackgroundColor,
                options.Follow, points));
    }

    /// <summary>Whether a clicked picture could show over session now: a HUD would be closed for good
    /// and a zoomed terminal would hide the page, so both refuse it up front (upstream
    /// canShowLinkOverlay). Called under the gate, before and again after the file is read.</summary>
    public bool CanShowLinkOverlay(Guid session) =>
        _store.SessionWithId(session) is { HudActive: false } && Zoom.Target is null;

    /// <summary>Shows a clicked picture probed off the gate over session, sized to the picture, and says
    /// whether it did; false reveals the file instead (upstream openImageLink). Called under the gate.</summary>
    public bool OpenImageLink(Guid session, string path, ImageProbe probe) =>
        CanShowLinkOverlay(session)
        && OpenImageOverlay(_store, session, path, probe,
            new ControlSessionOverlayOpenOptions("", null, false, null, null)).Ok;

    /// <summary>Renders a clicked markdown file checked off the gate over session at the link mode's size,
    /// 95 in browser mode, and says whether it did; false reveals the file instead (upstream
    /// openMarkdownLink, #866). Called under the gate.</summary>
    public bool OpenMarkdownLink(Guid session, string path) =>
        CanShowLinkOverlay(session)
        && _store.SessionWithId(session) is { OverlayHidden: false }
        && OpenHtmlPage(_store, session, new HtmlSource.Markdown(path),
            new ControlSessionOverlayOpenOptions("", null, false, LinkOpenMode.MarkdownSizePercent(), null)).Ok;

    /// <summary>Shows a clicked web link as a browsing page over session at the link mode's size, and says
    /// whether it did; false opens it in the browser instead (upstream openLinkOverlay, #708). The page keeps
    /// its login in the saved browser store. Called under the gate.</summary>
    public bool OpenWebLink(Guid session, Uri url) =>
        CanShowLinkOverlay(session)
        && OpenSessionOverlay(Uuid(session), null,
            new ControlSessionOverlayOpenOptions("", null, false, LinkOpenMode.OverlaySizePercent(), null,
                Page: new HtmlSource.Url(url), Navigation: true, Javascript: true, Browse: true,
                Persistent: true)).Ok;

    public ControlResponse SubmitSessionOverlay(string? target, string? window, OverlayPane? pane, string value) =>
        ResolveSession(target, window, (store, id) =>
            store.SubmitHtmlOverlay(id, pane, value) is { } failure ? Err(failure.Message()) : OkId(id));

    public ControlResponse ReloadSessionOverlay(string? target, string? window, OverlayPane? pane, bool current) =>
        ResolveSession(target, window, (store, id) =>
            store.ReloadHtmlOverlay(id, pane, current ? HtmlReloadTarget.Current : HtmlReloadTarget.Original)
                is { } failure
                ? Err(failure.Message())
                : OkId(id));

    /// <summary>Runs a history or hand-off action on page id in the app's web view and answers its
    /// error, or null when it ran. Null without an app: there is no web view to step or to open in a
    /// browser.</summary>
    public Func<Guid, HtmlNavigation, string?>? HtmlOverlayNavigator { get; set; }

    public ControlResponse NavigateSessionOverlay(string? target, string? window, OverlayPane? pane,
                                                  HtmlNavigation navigation) =>
        ResolveSession(target, window, (store, id) =>
        {
            if (store.HtmlOverlayCommandFailure(id, pane) is { } failure) return Err(failure.Message());
            if (HtmlOverlayNavigator is not { } navigator) return Err(OverlayHtmlError.NotRealized);
            return navigator(store.HtmlOverlayPage(id, pane)!.Id, navigation) is { } error ? Err(error) : OkId(id);
        });

    public ControlResponse CloseSessionOverlay(string? target, string? window, OverlayPane? pane)
    {
        return ResolveSession(target, window, (store, id) =>
        {
            // a pane close takes down only that pane's overlay, never a HUD
            if (pane is { } scoped)
                return store.ClosePaneOverlay(id, scoped) ? OkId(id) : Err("no overlay");
            // the courtesy path for the whole slot, so it takes a HUD down too
            if (store.CloseHud(id) || store.CloseOverlay(id))
                return OkId(id);
            return Err("no overlay");
        });
    }

    public ControlResponse ResizeSessionOverlay(string? target, string? window, int? sizePercent)
    {
        return ResolveSession(target, window, (store, id) =>
        {
            if (store.SessionWithId(id) is { HudActive: true })
            {
                // a HUD must never cover the session it is a message about
                if (sizePercent is not { } percent) return Err(HudErrors.FullResize);
                store.ResizeHud(id, percent);
                return OkId(id);
            }
            if (!store.ResizeOverlay(id, sizePercent))
                return Err("no overlay");
            return OkId(id);
        });
    }

    public ControlResponse ResizeSessionOverlay(string? target, string? window, int? sizePercent, OverlayPointSize points)
    {
        return ResolveSession(target, window, (store, id) =>
            store.ResizeOverlayInPoints(id, sizePercent, points) is { } failure
                ? Err(OverlayPointError.Message(failure))
                : OkId(id));
    }

    public ControlResponse SessionOverlayResult(string? target, string? window, OverlayPane? pane)
    {
        return ResolveSession(target, window, (store, id) =>
        {
            if (store.SessionWithId(id) is not { } session)
                return Err("no such session");
            // a page reports no status, and reading it would wait forever
            if (session.HtmlCovers(pane))
                return Err(OverlayHtmlError.NoResult);
            if (pane is { } scoped)
            {
                if (session.PaneOverlay(scoped) is not null)
                    return Err(OverlayResultError.StillRunning);
                if (session.PaneOverlayExitCode(scoped) is not { } paneCode)
                    return Err(OverlayResultError.NoResult);
                return new ControlResponse
                {
                    Ok = true, Result = new ControlResult { Id = Uuid(id), ExitCode = paneCode },
                };
            }
            if (session.OverlayActive)
                return Err(OverlayResultError.StillRunning);
            // the slot holds a message, not a program that could report a status
            if (session.HudActive)
                return Err(HudErrors.NoOverlayResult);
            if (session.OverlayExitCode is not { } code)
                return Err(OverlayResultError.NoResult);
            return new ControlResponse
            {
                Ok = true, Result = new ControlResult { Id = Uuid(id), ExitCode = code },
            };
        });
    }

    public ControlResponse CopySessionOverlaySelection(string? target, string? window, OverlayPane? pane) =>
        ResolveSession(target, window, (store, id) =>
        {
            if (store.SessionWithId(id) is not { } session)
                return Err("no such session");
            if (OverlayReadSurface(session, pane, out var surface) is { } rejected)
                return rejected;
            var text = surface!.SelectedText;
            if (string.IsNullOrEmpty(text))
                return Err("no selection");
            return new ControlResponse { Ok = true, Result = new ControlResult { Text = text } };
        });

    public ControlResponse ReadSessionOverlayText(string? target, string? window,
                                                  ControlSessionOverlayTextOptions options) =>
        ResolveSession(target, window, (store, id) =>
        {
            if (store.SessionWithId(id) is not { } session)
                return Err("no such session");
            if (OverlayReadSurface(session, options.Pane, out var surface) is { } rejected)
                return rejected;
            if (surface!.ReadScreenText(options.All, options.Lines) is not { } text)
                return Err("failed to read surface buffer");
            return new ControlResponse { Ok = true, Result = new ControlResult { Text = text } };
        });

    /// <summary>The surface session.overlay.copy and .text read, or the refusal they return as is. A page
    /// and a HUD hold the slot but have no terminal to read. A pane reads its own overlay; the HUD
    /// check applies to the session slot only.</summary>
    private static ControlResponse? OverlayReadSurface(Session session, OverlayPane? pane, out IHeadlessSurface? surface)
    {
        surface = null;
        if (session.HtmlCovers(pane))
            return Err(OverlayHtmlError.NoRead);
        if (pane is null && session.HudActive)
            return Err(HudErrors.NoRead);
        var occupied = pane is { } scoped ? session.PaneOverlay(scoped) is not null : session.OverlayActive;
        if (!occupied)
            return Err("no overlay");
        var candidate = pane is { } p ? session.PaneOverlaySurface(p) : session.OverlaySurface;
        if (candidate is not IHeadlessSurface view || !view.IsRealized)
            return Err("overlay not realized");
        surface = view;
        return null;
    }

    public ControlResponse SetSessionOverlayVisibility(string? target, string? window, OverlayPane? pane,
                                                      OverlayVisibilityMode mode) =>
        ResolveSession(target, window, (store, id) =>
        {
            if (store.ApplyOverlayVisibility(id, pane, mode) is { } failure)
                return Err(OverlayVisibilityError.Message(failure));
            var shown = store.SessionWithId(id)!.AnyOverlayShown(pane);
            return new ControlResponse
            {
                Ok = true, Result = new ControlResult { Id = Uuid(id), Text = shown ? "shown" : "hidden" },
            };
        });

    // MARK: - hud

    public ControlResponse OpenHud(string? target, string? window, HudSpec spec, ControlHudPlacement placement) =>
        ResolveSession(target, window, (store, id) =>
        {
            if (store.SessionWithId(id) is not { } session) return Err("no such session");
            if (session.OverlayHidden) return Err(OverlayVisibilityError.Hidden);
            if (!PanePlacement.TryResolve(placement.Pane, placement.PaneId, session, requireVisible: true,
                    HudErrors.InvalidPane, out var resolved, out var error))
                return Err(error!);
            return store.OpenHud(id, spec, resolved.Identity) ? OkId(id) : Err("overlay already open");
        });

    /// <summary>Opens a failed custom command's panel over its session. An explicit pane the HUD
    /// would refuse falls back to the whole session, since the message matters more than its place.
    /// Runs under the host gate.</summary>
    public CommandFailureHudResult OpenCommandFailureHud(Guid sessionId, HudSpec spec, OverlayPane? pane)
    {
        if (_store.SessionWithId(sessionId) is not { } session)
            return new CommandFailureHudResult(Err("no such session"), null);
        // a rejection leaves `resolved` session-wide, which is the fallback
        PanePlacement.TryResolve(pane, null, session, requireVisible: true,
            HudErrors.InvalidPane, out var resolved, out var rejection);
        var response = _store.OpenHud(sessionId, spec, resolved.Identity) ? OkId(sessionId) : Err("overlay already open");
        return new CommandFailureHudResult(response, rejection);
    }

    public ControlResponse UpdateHud(string? target, string? window, HudSpec spec, ControlHudPlacement placement) =>
        ResolveSession(target, window, (store, id) =>
        {
            if (store.SessionWithId(id) is not { } session || !session.HudActive) return Err(HudErrors.NoHud);
            // a hidden pane keeps its HUD, so an update may still address it
            if (!PanePlacement.TryResolve(placement.Pane, placement.PaneId, session, requireVisible: false,
                    HudErrors.InvalidPane, out var resolved, out var error))
                return Err(error!);
            store.UpdateHud(id, spec, resolved.Identity);
            return OkId(id);
        });

    public ControlResponse CloseHud(string? target, string? window) =>
        ResolveSession(target, window, (store, id) => store.CloseHud(id) ? OkId(id) : Err(HudErrors.NoHud));

    // MARK: - background

    public ControlResponse SetSessionBackground(string? target, string? window,
                                                ControlSessionBackgroundOptions options)
    {
        var watermark = options.Watermark;
        if (watermark is { Kind: WatermarkKind.Image })
        {
            if (watermark.ImagePath is not { Length: > 0 } path)
                return Err("session.background image requires a path");
            // upstream WatermarkRenderer.isSupportedImage: extension in png|jpg|jpeg.
            var extension = Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
            if (extension is not ("png" or "jpg" or "jpeg"))
                return Err($"unsupported image (PNG or JPEG only): {path}");
            if (!File.Exists(path))
                return Err($"no such image file: {path}");
        }
        return ResolveSession(target, window, (store, id) =>
        {
            if (store.SessionWithId(id) is not { } session)
                return Err("no such session");
            // an override for a pane that does not exist would outlive nothing and land on the next one.
            if (options.Pane == StatusPane.Right && !session.HasSplit)
                return Err("session has no split pane");
            if (options.Pane == StatusPane.Scratch && session.ScratchSurface is null)
                return Err("session has no scratch terminal");
            // gate on a real change like upstream; an unchanged spec is an idempotent ok.
            if (!store.SetBackgroundWatermark(watermark, id, options.Pane))
                return OkId(id);
            // clearing the default drops any rendered .text PNG so the state dir doesn't accumulate.
            if (watermark is null && options.Pane is null)
                WatermarkStorage.RemoveRenderedText(id, _store.StateDirectory);
            // upstream then applies the spec to the realized surfaces — no renderer headless.
            return OkId(id);
        });
    }

    // MARK: - app commands (keymap / config / notify / theme / sidebar / quick / restore.clear)

    /// <summary>The parsed keymap after a keymap.reload (fired under the dispatch gate) — the
    /// live window re-arms its hotkey router from it (headless has no key handling).</summary>
    public event Action<Keymap>? KeymapReloaded;
    public event Action<HeadlessThemeUpdate>? ThemeUpdateRequested;

    /// <summary>sidebar.flagged-layout changed the app-wide layout (fired under the dispatch gate). The live
    /// app persists it through the shared settings, and the fan-out sets it on every window.</summary>
    public event Action<FlaggedViewLayout>? FlaggedLayoutChangeRequested;

    /// <summary>A font command over a page moved the page zoom every HTML overlay shares (fired under the
    /// dispatch gate). The live app persists it through the shared settings and applies it to the pages.</summary>
    public event Action<double>? HtmlZoomChangeRequested;

    /// <summary>The page zoom of every HTML overlay, mirrored from the settings; the tree reports it.</summary>
    public double HtmlZoom
    {
        get => Volatile.Read(ref _htmlZoom);
        private set => Volatile.Write(ref _htmlZoom, value);
    }

    private double _htmlZoom = 1;

    /// <summary>browser.links changed where a clicked web link opens (fired under the dispatch gate). The
    /// live app persists it through the shared settings, and the fan-out sets it on every window.</summary>
    public event Action<LinkOpenMode>? LinkOpenModeChangeRequested;

    /// <summary>Where a clicked web link opens, mirrored from the settings; the tree reports it.</summary>
    public LinkOpenMode LinkOpenMode
    {
        get => (LinkOpenMode)Volatile.Read(ref _linkOpenMode);
        private set
        {
            Volatile.Write(ref _linkOpenMode, (int)value);
            _store.LinkMode = value;
        }
    }

    private int _linkOpenMode = (int)AgTerm.Core.Model.LinkOpenMode.Browser;

    /// <summary>The keymap.conf the actions load; ApplySettings can move it to a new config directory.</summary>
    public string KeymapPath => Volatile.Read(ref _keymap).Path;

    /// <summary>The statusReset mode for text injected by session.type, read from the settings. The live
    /// host keeps it current beside its own settings mirror.</summary>
    public StatusReset StatusReset
    {
        get => (StatusReset)Volatile.Read(ref _statusReset);
        set => Volatile.Write(ref _statusReset, (int)value);
    }

    private int _statusReset = (int)AgTerm.Core.Model.StatusReset.FirstKey;

    /// <summary>Called under the host gate. Restart-only and deferred settings are not applied here.</summary>
    public void ApplySettings(SettingsSnapshot snapshot, string defaultConfigDirectory)
    {
        var settings = snapshot.Settings;
        StatusReset = settings.EffectiveStatusReset;
        _store.AttentionIncludesActive = settings.EffectiveAttentionIncludesActive;
        _store.AttentionNavigationAcrossWindows = settings.EffectiveAttentionNavigationAcrossWindows;
        _store.FlaggedLayout = settings.EffectiveFlaggedViewLayout;
        HtmlZoom = settings.EffectiveHtmlOverlayZoom;
        LinkOpenMode = settings.EffectiveLinkOpenMode;
        Theme.Light = settings.Theme;
        Theme.Dark = settings.FollowSystemAppearance == true ? settings.DarkTheme : null;
        var keymap = new KeymapStore(settings.ConfigDirectory ?? defaultConfigDirectory);
        Hooks?.UseConfigDirectory(settings.ConfigDirectory ?? defaultConfigDirectory);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!string.Equals(Path.GetFullPath(_keymap.Path), Path.GetFullPath(keymap.Path), comparison))
        {
            _keymap = keymap;
            ReloadKeymap();
        }
    }

    private sealed record LoadedKeymap(Keymap Keymap, IReadOnlyList<KeymapDiagnostic> Diagnostics);

    // Written by the window thread at bootstrap and by the dispatch gate on reload, read under
    // the gate: one immutable snapshot keeps the keymap and its diagnostics from tearing apart.
    private volatile LoadedKeymap _loadedKeymap = new(Keymap.Empty, []);

    /// <summary>Starts a custom command in a session and returns null, or the reason it did not
    /// start. Runs inside the dispatch gate: it must not wait on UI or store-coordinator work,
    /// which would deadlock.</summary>
    public Func<AppStore, Guid, CustomCommand, string?>? CustomCommandRunner { get; set; }

    /// <summary>The current keymap for the window's hotkey bootstrap (same file the reload arm
    /// reads; diagnostics are the arm's concern).</summary>
    internal IReadOnlyList<KeymapDiagnostic> KeymapDiagnostics => _loadedKeymap.Diagnostics;

    public Keymap LoadKeymap() => Load().Keymap;

    private LoadedKeymap Load()
    {
        var (keymap, diagnostics) = _keymap.Load();
        return _loadedKeymap = new LoadedKeymap(keymap, diagnostics.AsReadOnly());
    }

    public ControlResponse ListKeymap()
    {
        var loaded = _loadedKeymap;
        return new ControlResponse
        {
            Ok = true,
            Result = new ControlResult
            {
                Keymap = ControlKeymapProjection.Project(loaded.Keymap, loaded.Diagnostics, _keymap.Path),
            },
        };
    }

    public Task<ControlResponse> RunCustomCommand(string name, string? target, string? window)
    {
        if (_loadedKeymap.Keymap.Commands.FirstOrDefault(c => c.Name == name) is not { } command)
            return Task.FromResult(Err($"no custom command named {name}"));
        if (CustomCommandRunner is not { } runner)
            return Task.FromResult(Err("custom commands are not available"));

        var response = ResolveSession(target, window, (store, id) =>
            runner(store, id, command) is { } reason
                ? Err($"{name} did not start: {reason}")
                : OkId(id));
        return Task.FromResult(response);
    }

    public ControlResponse ReloadKeymap()
    {
        var loaded = Load();
        KeymapReloaded?.Invoke(loaded.Keymap);
        return new ControlResponse { Ok = true, Result = new ControlResult { Count = loaded.Diagnostics.Count } };
    }

    public ControlResponse ReloadHooks() =>
        Hooks is { } hooks
            ? new ControlResponse { Ok = true, Result = new ControlResult { Count = hooks.Reload() } }
            : Err(HooksUnavailable);

    public ControlResponse ListHooks() =>
        Hooks is { } hooks
            ? new ControlResponse { Ok = true, Result = new ControlResult { Hooks = hooks.List() } }
            : Err(HooksUnavailable);

    /// <summary>The wire error when the host runs no hooks (no launcher was supplied).</summary>
    public const string HooksUnavailable = "hooks are not available";

    /// <summary>The app-wide hooks owner behind hooks.reload and hooks.list. Null when the host runs no
    /// hooks. The live host shares one controller across every window's actions.</summary>
    public HooksController? Hooks { get; set; }

    public async Task<ControlResponse> ClearBrowser()
    {
        if (PersistentBrowser is not { } browser)
            return Err("browser.clear: " + OverlayHtmlError.PersistentUnavailable);
        return await browser.ClearAsync() is { } failure ? Err("browser.clear: " + failure) : new ControlResponse { Ok = true };
    }

    /// <summary>The app-wide saved browser store of --persistent URL pages. Null when the host has
    /// none, which answers that persistent storage is not available. The live host shares one store
    /// across every window's actions.</summary>
    public PersistentBrowserStore? PersistentBrowser { get; set; }

    public ControlResponse ReloadGhosttyConfig() =>
        new() { Ok = true, Result = new ControlResult { Count = _configReload() } };

    /// <summary>notify: record the event in the ring, bump the unseen badge. The headless host has
    /// no banner surface at all, so every successful post takes the upstream banners-off path and
    /// returns the shared BannersOffNote in result.text (the badge tracked, no banner appeared).</summary>
    public ControlResponse SendNotification(string? target, string? window, string? title, string body)
    {
        return ResolveSession(target, window, (store, id) =>
        {
            if (store.SessionWithId(id) is not { } session)
                return Err($"no such session: {target ?? "active"}");
            var resolvedTitle = string.IsNullOrEmpty(title) ? session.DisplayName : title;
            if (store.RecordNotificationEvent(id, resolvedTitle, body) is null)
                return Err("session's window is not open");
            session.UnseenCount += 1;
            var bannerRequested = _notificationRequested?.Invoke(
                new LiveNotificationRequest(id, resolvedTitle, body)) == true;
            return new ControlResponse
            {
                Ok = true,
                Result = new ControlResult
                {
                    Id = Uuid(id),
                    Text = bannerRequested ? null : ControlNotify.BannersOffNote,
                },
            };
        });
    }

    /// <summary>Port of ControlServer+AppCommands.setTheme over the in-memory slots (no live config
    /// feed headless; the slots are the read-back).</summary>
    public ControlResponse SetTheme(ControlArgs? args)
    {
        var name = ResolvedThemeName(args?.Name);
        var light = ResolvedThemeName(args?.Light);
        var dark = ResolvedThemeName(args?.Dark);
        if (name is not null && light is not null)
            return Err("theme.set takes either a name or --light, not both");
        var lightSlot = name ?? light;
        var clearDark = dark?.ToLowerInvariant() == "none";
        foreach (var theme in new[] { lightSlot, clearDark ? null : dark })
        {
            if (theme is null) continue;
            if (!_availableThemes.Contains(theme))
                return Err($"unknown theme: {theme}");
        }
        var update = new HeadlessThemeUpdate(lightSlot, dark);
        var next = update.Apply(new(Theme.Light, Theme.Dark, Theme.Sync));
        Theme.Light = next.Light;
        Theme.Dark = next.Dark;
        _themeChanged?.Invoke(next);
        ThemeUpdateRequested?.Invoke(update);
        return ThemeStateResponse(themes: null);
    }

    public ControlResponse ListIcons() => new()
    {
        Ok = true,
        Result = new ControlResult { Icons = SegoeIconCatalog.All.Select(icon => icon.Name).ToArray() },
    };

    public ControlResponse ListThemes() => ThemeStateResponse(themes: _availableThemes.ToArray());

    private ControlResponse ThemeStateResponse(string[]? themes) => new()
    {
        Ok = true,
        Result = new ControlResult
        {
            Theme = Theme.Current,
            Themes = themes,
            Sync = Theme.Sync,
            Light = Theme.Sync ? Theme.Light : null,
            Dark = Theme.Sync ? Theme.Dark : null,
        },
    };

    /// <summary>ThemeCatalog.resolvedName: nil/whitespace-only selects the built-in default (null);
    /// otherwise the trimmed name for exact matching.</summary>
    private static string? ResolvedThemeName(string? name) => Trimmed(name);

    public ControlResponse SetSidebarVisibility(ControlToggleMode mode)
    {
        // the headless window always exists, so the upstream "no open window" arm is unreachable.
        _store.SetSidebarVisible(mode.DesiredValue(_store.SidebarVisible));
        return Ok();
    }

    public ControlResponse SetSidebarViewMode(ControlSidebarViewMode mode)
    {
        var want = mode switch
        {
            ControlSidebarViewMode.Tree => SidebarMode.Tree,
            ControlSidebarViewMode.Flagged => SidebarMode.Flagged,
            ControlSidebarViewMode.Toggle =>
                _store.SidebarMode == SidebarMode.Tree ? SidebarMode.Flagged : SidebarMode.Tree,
            _ => throw new ArgumentOutOfRangeException(nameof(mode)),
        };
        _store.SetSidebarMode(want); // no-op + no save when unchanged (idempotent)
        return Ok();
    }

    /// <summary>Moves the page zoom every HTML overlay shares by a font binding action and asks the host
    /// to save it; an action that leaves the zoom where it is asks nothing. Call under the dispatch gate.</summary>
    public void StepHtmlZoom(string action)
    {
        if (AgTerm.Core.Model.HtmlZoom.Applying(action, HtmlZoom) is not { } zoom || zoom == HtmlZoom)
            return;
        HtmlZoom = zoom;
        HtmlZoomChangeRequested?.Invoke(zoom);
    }

    /// <summary>sidebar.flagged-layout (upstream 902cd853): set or toggle the app-wide flagged view layout and
    /// echo the result. Toggle flips between the flat list and the tree; from plain it goes to the tree. An
    /// unchanged layout answers ok without asking the host to save.</summary>
    public ControlResponse SetFlaggedViewLayout(ControlFlaggedLayoutMode mode)
    {
        var current = _store.FlaggedLayout;
        var want = mode.Resolve(current);
        if (want != current)
        {
            _store.FlaggedLayout = want;
            FlaggedLayoutChangeRequested?.Invoke(want);
        }
        return new ControlResponse { Ok = true, Result = new ControlResult { Text = want.RawValue() } };
    }

    /// <summary>browser.links (upstream e597b63e): set or read where a clicked web link opens and echo the
    /// mode. An unchanged mode answers ok without asking the host to save.</summary>
    ControlResponse IControlActions.LinkOpenMode(LinkOpenMode? mode)
    {
        if (mode is { } want && want != LinkOpenMode)
        {
            LinkOpenMode = want;
            LinkOpenModeChangeRequested?.Invoke(want);
        }
        return new ControlResponse { Ok = true, Result = new ControlResult { Text = LinkOpenMode.RawValue() } };
    }

    /// <summary>sidebar.expand: expand every workspace. Upstream drives the live outline through a
    /// notification; headless mirrors the outcome directly on the store. A graceful no-op in flagged
    /// mode (no workspace rows), like upstream.</summary>
    public ControlResponse ExpandSidebar(string? window)
    {
        return ResolvePlacementStore(window, store =>
        {
            store.ExpandAllWorkspaces();
            return Ok();
        });
    }

    /// <summary>sidebar.collapse: collapse every workspace except the current one (the same
    /// resolution as --target active). Graceful no-op in flagged mode.</summary>
    public ControlResponse CollapseSidebar(string? window)
    {
        return ResolvePlacementStore(window, store =>
        {
            store.CollapseOtherWorkspaces();
            return Ok();
        });
    }

    /// <summary>version: the running build. Headless has no installed executable to compare with, so
    /// installed stays absent.</summary>
    public ControlResponse AppVersion() => new()
    {
        Ok = true,
        Result = AppIdentity.Result(AppIdentity.Running(typeof(HeadlessControlActions).Assembly), installed: null),
    };

    /// <summary>recent.list: the recently closed entries, newest first.</summary>
    public ControlResponse ListRecentClosed() => new()
    {
        Ok = true,
        Result = new ControlResult
        {
            Recent = (_recentClosed?.Load() ?? new List<RecentClosedItem>())
                .Select(ControlRecentItem.From).ToArray(),
        },
    };

    /// <summary>recent.clear: empty the list. The store reports whether the empty list was written,
    /// so a close recorded right after does not read as a failed clear.</summary>
    public ControlResponse ClearRecentClosed() =>
        _recentClosed?.Clear() is false ? Err("could not clear recent items") : Ok();

    /// <summary>recent.open: reopen an entry (the newest by default) into the one window. The entry is
    /// consumed only when the restore placed every session; otherwise it stays so a later open can finish.</summary>
    public ControlResponse OpenRecentClosed(string? target, string? window)
    {
        if (ResolveWindowGate(window) is { } gate) return gate;
        var items = _recentClosed?.Load() ?? new List<RecentClosedItem>();
        var resolved = RecentClosedTarget.Resolve(Trimmed(target), items);
        if (resolved.Error is { } error) return Err(error);
        var item = items.First(i => i.Id == resolved.Id);
        // a companion comes back only under its parent, so the parent's own entry goes first
        if (item.ParentSessionId is { } parentId && _store.SessionWithId(parentId) is null)
        {
            if (items.FirstOrDefault(i => i.HoldsTopLevelSession(parentId)) is not { } parentItem)
                return Err("parent session is not open or in Recent Closed");
            if (_store.RestoreRecentClosed(parentItem, new HashSet<Guid>()).Complete)
                _recentClosed?.Remove(parentItem.Id);
        }
        var outcome = _store.RestoreRecentClosed(item, new HashSet<Guid>());
        if (!outcome.Restored) return Err($"could not reopen {Uuid(item.Id)}");
        if (outcome.Complete) _recentClosed?.Remove(item.Id);
        var stillListed = _recentClosed?.Load().Any(i => i.Id == item.Id) ?? false;
        return new ControlResponse
        {
            Ok = true,
            Result = new ControlResult
            {
                RecentOpen = new ControlRecentOpen
                {
                    Item = ControlRecentItem.From(item), Window = Uuid(WindowId), Complete = !stillListed,
                },
            },
        };
    }

    /// <summary>sidebar.width: store the clamped width and echo what was stored.</summary>
    public ControlResponse SetSidebarWidth(double points, string? window)
    {
        return ResolvePlacementStore(window, store =>
        {
            store.SetSidebarWidth(points);
            return new ControlResponse { Ok = true, Result = new ControlResult { SidebarWidth = store.SidebarWidth } };
        });
    }

    /// <summary>workspace.go: step to the next or previous visible workspace, wrapping; the reply carries
    /// the workspace now current.</summary>
    public ControlResponse GoWorkspace(string? window, WorkspaceNavigation direction)
    {
        return ResolvePlacementStore(window, store =>
            store.NavigateWorkspace(direction) is { } id ? OkId(id) : Err("no other workspace to navigate to"));
    }

    /// <summary>window.go: the headless host has one window, so there is never another to reach.</summary>
    public Task<ControlResponse> WindowGo(WorkspaceNavigation direction) =>
        Task.FromResult(Err("no other open window to navigate to"));

    public ControlResponse SetQuickTerminal(string? mode)
    {
        if (ControlToggleModes.Parse(mode, onToken: "show", offToken: "hide") is not { } parsedMode)
            return Err($"invalid quick mode: {mode ?? "toggle"}");
        var want = parsedMode.DesiredValue(Quick.Visible);
        if (want && Pick.PendingModalError is { } pickError) return Err(pickError);
        if (want) Quick.Show(dismissOnFocusLoss: false);
        else Quick.Hide();
        _quickChanged?.Invoke();
        return Ok();
    }

    /// <summary>quick.type. The upstream mount/realize poll collapses to a single check: an attached
    /// quick surface acts; no surface while hidden = never shown ("quick terminal not open"); no
    /// surface while visible = the mounted-but-unrealized state ("quick terminal not realized").</summary>
    public Task<ControlResponse> TypeQuick(string text)
    {
        ControlResponse response;
        if (Quick.Surface is { } surface)
        {
            response = surface.Inject(text) ? Ok() : Err("quick terminal not realized");
        }
        else
        {
            response = Quick.Visible ? Err("quick terminal not realized") : Err("quick terminal not open");
        }
        return Task.FromResult(response);
    }

    /// <summary>quick.text — the single-check twin of TypeQuick with the read-side error strings.</summary>
    public Task<ControlResponse> ReadQuickText(bool all, int? lines)
    {
        ControlResponse response;
        if (Quick.Surface is { } surface)
        {
            response = surface.ReadScreenText(all, lines) is { } text
                ? new ControlResponse { Ok = true, Result = new ControlResult { Text = text } }
                : Err("failed to read surface buffer");
        }
        else
        {
            response = Quick.Visible ? Err("failed to read surface buffer") : Err("quick terminal not open");
        }
        return Task.FromResult(response);
    }


    // MARK: - pick

    public ControlResponse OpenPick(PendingPick pick, string? window, bool follow) =>
        // follow (raise + take frontmost) needs the window controller, so the live application host
        // applies it after this succeeds; the headless host has nothing to raise
        ResolvePlacementStore(window, _ =>
        {
            if (Pick.Open(pick))
                return new ControlResponse { Ok = true, Result = new ControlResult { Id = pick.Id } };
            return Err(Pick.IsClosed ? PickRegistry.WindowNotOpenError : Pick.SlotTakenError);
        });

    public ControlResponse PickResult(string target, string? window) =>
        window is null ? Picks.Result(target, null) : ResolveWindowId(window, id => Picks.Result(target, id));

    public ControlResponse CancelPick(string target, string? window) =>
        window is null ? Picks.Cancel(target, null) : ResolveWindowId(window, id => Picks.Cancel(target, id));

    // MARK: - ask

    public ControlResponse OpenAsk(PendingAsk ask, string? target, string? window, ControlAskPlacement placement, bool follow)
    {
        // follow is applied by the live application host after this succeeds, as for pick.open
        if (ask.Style == ControlAskStyle.Terminal)
        {
            return ResolveSession(target, window, (store, id) => OpenTerminalAsk(store, id, ask, placement));
        }
        if (target is not null)
            return ResolveSession(target, window, (store, id) => OpenGuiAsk(store, id, ask, placement));
        return ResolvePlacementStore(window, store => OpenGuiAsk(store, null, ask, placement));
    }

    private ControlResponse OpenTerminalAsk(AppStore store, Guid sessionId, PendingAsk ask, ControlAskPlacement placement)
    {
        if (store.SessionWithId(sessionId) is not { } session) return Err("no such session");
        if (!PanePlacement.TryResolve(placement.Pane, placement.PaneId, session, requireVisible: true,
                PanePlacement.AskInvalidPaneError, out var resolved, out var error))
            return Err(error!);
        if (!store.OpenAsk(sessionId, ask, resolved.Identity, WindowId))
            return Err(PickController.AskAlreadyPendingError);
        return OkAsk(ask.Id, resolved.Pane);
    }

    private ControlResponse OpenGuiAsk(AppStore store, Guid? sessionId, PendingAsk ask, ControlAskPlacement placement)
    {
        AskAnchor? anchor = null;
        if (sessionId is { } id)
        {
            if (store.SessionWithId(id) is not { } session) return Err("no such session");
            if (store.SelectedSessionId != id || Zoom.Target is not null || Dashboard.IsOpen)
                return Err("session not visible");
            if (!PanePlacement.TryResolve(placement.Pane, placement.PaneId, session, requireVisible: true,
                    PanePlacement.AskInvalidPaneError, out var resolved, out var error))
                return Err(error!);
            anchor = new AskAnchor(id, resolved.Pane, resolved.Identity);
        }
        if (!Pick.OpenAsk(ask with { Anchor = anchor }, WindowId))
            return Err(Pick.IsClosed ? PickRegistry.WindowNotOpenError : Pick.SlotTakenError);
        return OkAsk(ask.Id, anchor?.Pane);
    }

    private static ControlResponse OkAsk(string id, OverlayPane? pane) => new()
    {
        Ok = true,
        Result = new ControlResult { Id = id, Pane = pane is { } role ? OverlayPanes.Wire(role) : null },
    };

    public ControlResponse AskResult(string target, string? window) =>
        window is null ? Asks.Result(target, null) : ResolveWindowId(window, id => Asks.Result(target, id));

    public ControlResponse CancelAsk(string target, string? window) =>
        window is null ? CancelAskIn(target, null) : ResolveWindowId(window, id => CancelAskIn(target, id));

    private ControlResponse CancelAskIn(string target, Guid? windowId)
    {
        if (Asks.Find(target) is not { } found || (windowId is { } wanted && found.WindowId != wanted))
            return AskRegistry.Unknown(target);
        if (found.Result.Result != ControlAskOutcome.Pending) return Ok();
        // the live application host routes a cancel to the owner's window; this window cannot
        // reach another window's model
        if (found.WindowId != WindowId) return AskRegistry.Unknown(target);
        switch (found.LiveOwner)
        {
            case AskOwner.Window:
                Pick.CancelAsk(target);
                break;
            case AskOwner.Session owner:
                _store.CancelAsk(owner.SessionId, target);
                break;
        }
        return Ok();
    }

    /// <summary>A GUI question anchored to a session ends once its session or pane leaves the
    /// screen, as upstream's view cancels it. Runs under the host lock after model changes.</summary>
    public void ReconcileAskAnchor()
    {
        if (Pick.PendingAsk is { Anchor: { } anchor } ask && !AskAnchors.IsShown(_store, anchor))
            Pick.CancelAsk(ask.Id);
    }

    // MARK: - window commands
    //
    // The headless host owns exactly ONE virtual window (never on screen). Arms that only need the
    // window IDENTITY keep full upstream semantics: list, select (the one window is already
    // frontmost), rename, delete (pinned "cannot delete last window" — exactly what upstream answers
    // for the last window). Arms that need a real compositor window (new/close/resize/move/zoom/
    // fullscreen/minimize) resolve the target first (so the pinned "no such window: …" errors stay
    // intact) and then answer the documented headless refusal. Each divergence goes to PLATFORM-NOTES.

    public ControlResponse WindowNew(string? name, bool minimized) =>
        // upstream opens a second on-screen window; the headless host is single-window by design.
        Err(WindowManagementUnavailable);

    public ControlResponse WindowList()
    {
        var node = new ControlWindowNode
        {
            Id = Uuid(WindowId),
            Name = WindowName,
            Open = true,   // the headless window is always "open" (its store is always loaded)
            Active = true, // and always frontmost
            // AutoFollowMs is projected through the public tree builder (the same value upstream's
            // window.list reads off the store).
            AutoFollowMs = _store.ControlTree().AutoFollowMs,
            SidebarVisible = _store.SidebarVisible,
            // no on-screen frame headless: geometry/fullscreen/zoomed/minimized stay null, the same
            // shape an upstream CLOSED window reports (documented adaptation).
        };
        return new ControlResponse { Ok = true, Result = new ControlResult { Windows = new[] { node } } };
    }

    public Task<ControlResponse> WindowSelect(string? target) =>
        // the single window is already frontmost, so a resolved select is an immediate ok+id.
        Task.FromResult(ResolveWindowId(target, OkId));

    public Task<ControlResponse> WindowClose(string? target) =>
        // upstream closes the on-screen window; headless cannot close its only virtual window.
        Task.FromResult(ResolveWindowId(target, _ => Err(WindowManagementUnavailable)));

    public ControlResponse WindowRename(string? target, string name)
    {
        return ResolveWindowId(target, id =>
        {
            if (Session.TrimmedOrNull(TerminalText.Sanitized(name)) is { } cleaned) WindowName = cleaned;
            return OkId(id);
        });
    }

    public ControlResponse WindowDelete(string? target) =>
        // keep-at-least-one applies verbatim: with exactly one window upstream answers this too.
        ResolveWindowId(target, _ => Err("cannot delete last window"));

    public ControlResponse WindowResize(string? target, int width, int height) =>
        ResolveWindowId(target, _ => Err(WindowManagementUnavailable));

    public ControlResponse WindowMove(string? target, int x, int y, int? display) =>
        // upstream validates the display index against the screen list first; headless has no
        // screens to enumerate, so the whole arm is the documented refusal.
        ResolveWindowId(target, _ => Err(WindowManagementUnavailable));

    public ControlResponse WindowZoom(string? target) =>
        ResolveWindowId(target, _ => Err(WindowManagementUnavailable));

    public ControlResponse WindowFullscreen(string? target) =>
        ResolveWindowId(target, _ => Err(WindowManagementUnavailable));

    public ControlResponse WindowMinimize(string? target, ControlToggleMode mode) =>
        ResolveWindowId(target, _ => Err(WindowManagementUnavailable));
}

/// <summary>The outcome of opening a command failure panel; <see cref="Fallback"/> is the
/// placement rejection text when the panel went over the whole session instead.</summary>
public sealed record CommandFailureHudResult(ControlResponse Response, string? Fallback);
