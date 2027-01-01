using AgTerm.Core.Model;

namespace AgTerm.Core.Protocol;

/// <summary>
/// App-facing operations a host must provide for commands routed through ControlDispatcher.
/// The dispatcher owns command parsing and response shape; the host keeps target resolution and
/// platform-specific side effects. The 1:1 port of the Swift ControlActions protocol.
/// </summary>
public interface IControlActions : IMessagePaneHost
{
    ControlResponse ControlTree(string? window);
    ControlResponse ReadEvents(ControlEventReadOptions options);
    ControlResponse CreateSession(ControlSessionCreateOptions options);

    /// <summary>session.new with a creation tint. A host that cannot tint refuses a tint rather
    /// than creating an untinted session and answering ok.</summary>
    ControlResponse CreateSession(ControlSessionCreateOptions options, SidebarTint? tint) =>
        tint is null
            ? CreateSession(options)
            : new ControlResponse { Ok = false, Error = "session.new --tint is not supported on this platform" };
    ControlResponse DuplicateSession(string? target, string? window);
    ControlResponse CreateCompanion(string? target, CompanionOptions options, string? window);
    ControlResponse DuplicateAsCompanion(string? target, string? window, bool select);
    ControlResponse CreatePageCompanion(string? target, string? window, ControlSessionOverlayOpenOptions options);
    ControlResponse SetSessionExpansion(string? target, string? window, bool expanded);
    ControlResponse SelectSession(string? target, string? window);
    ControlResponse GoSession(string? window, SessionNavigation direction);
    ControlResponse CloseSession(string? target, string? window, bool undoable = false);
    ControlResponse CloseSessions(IReadOnlyList<string> targets, string? window, bool undoable = false);
    CheckedSessionClose CloseSessionChecked(Guid target, Guid window, IReadOnlySet<Guid> expectCompanions);
    ControlResponse RenameSession(string? target, string? window, string name);
    ControlResponse RevealSession(string? target, string? window);
    ControlResponse CreateWorkspace(string? window, string? name, bool collapsed);

    /// <summary>workspace.new with a creation tint; a host that cannot tint refuses the tint.</summary>
    ControlResponse CreateWorkspace(string? window, string? name, bool collapsed, SidebarTint? tint) =>
        tint is null
            ? CreateWorkspace(window, name, collapsed)
            : new ControlResponse { Ok = false, Error = "workspace.new --tint is not supported on this platform" };
    ControlResponse SelectWorkspace(string? target, string? window);
    ControlResponse RenameWorkspace(string? target, string? window, string name);
    ControlResponse DeleteWorkspace(string? target, string? window);
    ControlResponse MoveSession(string? target, string? window, ControlSessionMove move);
    ControlResponse MoveSessions(IReadOnlyList<string> targets, string? window, ControlSessionMove move);
    ControlResponse MoveWorkspace(string? target, string? window, ReorderDirection direction);
    ControlResponse FocusWorkspace(string? target, string? window, ControlWorkspaceFocusMode mode);

    /// <summary>workspace.filter: apply or release the sidebar focus filter over the marked set. No
    /// target; the answer is always ok.</summary>
    ControlResponse SetWorkspaceFilter(string? window, ControlToggleMode mode);
    ControlResponse SetWorkspaceExpansion(string? target, string? window, bool expanded);
    /// <summary>workspace.flag: flag or unflag every session of the target workspace as one value;
    /// toggle unflags only when all are flagged.</summary>
    ControlResponse SetWorkspaceFlag(string? target, string? window, ControlToggleMode mode);
    /// <summary>Set or clear a workspace's own terminal theme (the Windows-only workspace.theme); a
    /// null name clears it. The host resolves the target like RenameWorkspace and checks the name
    /// against its theme list.</summary>
    ControlResponse SetWorkspaceTheme(string? target, string? window, string? themeName);
    /// <summary>Set or clear a workspace's own icon (the Windows-only workspace.icon); a null or
    /// blank name clears it. The host resolves the target like RenameWorkspace and checks the name
    /// against the icon catalog.</summary>
    ControlResponse SetWorkspaceIcon(string? target, string? window, string? iconName);
    ControlResponse SetSessionFlag(string? target, string? window, string? mode);

    /// <summary>session.flag move: moves the flagged target just before or after the flagged anchor
    /// in its window's saved flagged order.</summary>
    ControlResponse MoveFlaggedSession(string? target, string? window, string anchor, FlaggedOrderPlacement placement);

    /// <summary>Sets (trimmed, validated text) or clears (null) what a session is about.</summary>
    ControlResponse SetSessionContext(string? target, string? window, string? context);

    /// <summary>Sets or clears (null) the session's sidebar info line; the dispatcher has validated and
    /// parsed it.</summary>
    ControlResponse SetSessionInfo(string? target, string? window, SessionInfo? info);

    /// <summary>session.tint: set or clear a session row's tint; the update resolves over the
    /// row's current tint.</summary>
    ControlResponse SetSessionTint(string? target, string? window, ControlTintUpdate update);

    /// <summary>workspace.tint: set or clear a workspace row's tint.</summary>
    ControlResponse SetWorkspaceTint(string? target, string? window, ControlTintUpdate update);
    ControlResponse MarkSessionSeen(string? target, string? window);
    ControlResponse SetSessionStatus(string? target, string? window, ControlSessionStatusUpdate update);

    /// <summary>Write a pane's PERSISTED restore-command override (consumed on the NEXT launch, never
    /// this run). The host resolves the target session and the live pane slot, then stores the
    /// tri-state value; it also owns the pane rejections that need a session (scratch, right without a
    /// split, an unresolvable paneID given without an explicit pane).</summary>
    ControlResponse SetSessionRestore(string? target, string? window, ControlSessionRestoreUpdate update);

    /// <summary>Ends the shell of one pane and starts a new one there that runs the given line, or the
    /// pane's foreground program again.</summary>
    ControlResponse RestartSession(string? target, string? window, ControlSessionRestartOptions options);

    ControlResponse SplitSession(string? target, string? window, string? mode, SplitAxis? axis = null);

    /// <summary>Closes a session's split pane for good (shown or hidden), tearing its terminal down;
    /// a session without a split answers ok. Keyboard focus goes to the main pane.</summary>
    ControlResponse CloseSessionSplit(string? target, string? window);

    /// <summary>Exchanges a split session's two panes with their live roles and state. A session without
    /// a split, a pane still being realized or a surface that cannot change role answers an error.</summary>
    Task<ControlResponse> SwapSessionPanes(string? target, string? window);
    ControlResponse ScratchSession(string? target, string? window, string? mode, string? command, bool follow = false);
    ControlResponse FocusSessionPane(string? target, string? window, string? pane);
    ControlResponse ResizeSplit(string? target, string? window, ControlSplitResize resize);
    ControlResponse SetSurfaceZoom(string? target, string? window, ControlToggleMode mode);
    /// <summary>Reports a surface's zero-based cursor column. Takes surface.zoom's target vocabulary
    /// (surface:&lt;id&gt;:&lt;kind&gt;, quick, active); a non-empty paneId requires a session target and
    /// picks the pane by its token.</summary>
    ControlResponse ReadSurfaceCursor(string? target, string? window, string? paneId);
    ControlResponse SetDashboard(IReadOnlyList<string> targets, string? window, bool close,
                                 DashboardFontMode fontMode, bool mru);
    ControlResponse Font(string? target, string? window, string? pane, string action);
    ControlResponse ReloadKeymap();
    ControlResponse ListKeymap();
    /// <summary>hooks.reload: re-reads hooks.conf and applies it; result.count is the diagnostic count.</summary>
    ControlResponse ReloadHooks();
    /// <summary>hooks.list: the hooks with their running child, queue depth and last failure.</summary>
    ControlResponse ListHooks();
    /// <summary>browser.clear: empties the saved browser store of --persistent URL pages (upstream #689).</summary>
    Task<ControlResponse> ClearBrowser();
    /// <summary>browser.links: sets the app-wide link-open mode, or reads it when <paramref name="mode"/> is
    /// null; result.text is the effective mode's raw value (upstream e597b63e).</summary>
    ControlResponse LinkOpenMode(Model.LinkOpenMode? mode);
    Task<ControlResponse> RunCustomCommand(string name, string? target, string? window);
    ControlResponse ReloadGhosttyConfig();
    ControlResponse SendNotification(string? target, string? window, string? title, string body);
    ControlResponse SetTheme(ControlArgs? args);
    ControlResponse ListThemes();
    /// <summary>The icon names workspace.icon accepts (the Windows-only icon.list).</summary>
    ControlResponse ListIcons();
    ControlResponse SetSidebarVisibility(ControlToggleMode mode);
    ControlResponse SetSidebarViewMode(ControlSidebarViewMode mode);
    /// <summary>sidebar.flagged-layout: set or toggle the app-wide flagged view layout; result.text is the
    /// resulting layout's raw value.</summary>
    ControlResponse SetFlaggedViewLayout(ControlFlaggedLayoutMode mode);
    ControlResponse ExpandSidebar(string? window);
    ControlResponse CollapseSidebar(string? window);

    /// <summary>version: the running app's identity and, when different, the one installed on disk.</summary>
    ControlResponse AppVersion();

    /// <summary>recent.list: the recently closed entries, newest first.</summary>
    ControlResponse ListRecentClosed();

    /// <summary>recent.clear: empty the recently closed list.</summary>
    ControlResponse ClearRecentClosed();

    /// <summary>recent.open: reopen an entry (the newest when target is null) into a window.</summary>
    ControlResponse OpenRecentClosed(string? target, string? window);

    /// <summary>sidebar.width: set the sidebar width in points (clamped); the result echoes the stored width.</summary>
    ControlResponse SetSidebarWidth(double points, string? window);

    /// <summary>workspace.go: step to the next or previous visible workspace of a window, wrapping.</summary>
    ControlResponse GoWorkspace(string? window, WorkspaceNavigation direction);

    /// <summary>window.go: raise the next or previous open window in library order, wrapping.</summary>
    Task<ControlResponse> WindowGo(WorkspaceNavigation direction);
    ControlResponse SetQuickTerminal(string? mode);
    Task<ControlResponse> TypeQuick(string text);
    Task<ControlResponse> ReadQuickText(bool all, int? lines);
    Task<ControlResponse> TypeSession(string? target, string? window, ControlSessionTypeOptions options);
    ControlResponse CopySessionSelection(string? target, string? window);
    /// <summary>session.paste. A null pane is the main pane through AddressableSurface, which still reaches a
    /// promoted split survivor; Right and Scratch name those panes directly.</summary>
    ControlResponse PasteSession(string? target, string? window, StatusPane? pane);
    ControlResponse SelectAllSession(string? target, string? window);
    Task<ControlResponse> SearchSession(string? target, string? window, string? text, string? to);
    ControlResponse OpenSessionOverlay(string? target, string? window, ControlSessionOverlayOpenOptions options);
    /// <summary>session.overlay.close: the session-wide overlay, or with a pane that pane's overlay.</summary>
    ControlResponse CloseSessionOverlay(string? target, string? window, OverlayPane? pane);
    ControlResponse ResizeSessionOverlay(string? target, string? window, int? sizePercent);
    /// <summary>session.overlay.resize --width/--height: with a percent the points replace the
    /// overrides whole, without one only the given axes of a floating overlay change.</summary>
    ControlResponse ResizeSessionOverlay(string? target, string? window, int? sizePercent, OverlayPointSize points);
    /// <summary>session.overlay.result: the exit code of the session-wide overlay, or with a pane that pane's.</summary>
    ControlResponse SessionOverlayResult(string? target, string? window, OverlayPane? pane);
    /// <summary>session.overlay.copy: the selection inside the overlay, not the pane under it.</summary>
    ControlResponse CopySessionOverlaySelection(string? target, string? window, OverlayPane? pane);
    /// <summary>session.overlay.text: the overlay's terminal buffer as plain text.</summary>
    ControlResponse ReadSessionOverlayText(string? target, string? window, ControlSessionOverlayTextOptions options);
    /// <summary>Answers the page in the overlay slot with value and closes it, as the page would.</summary>
    ControlResponse SubmitSessionOverlay(string? target, string? window, OverlayPane? pane, string value);
    /// <summary>Hides, shows or toggles the session's overlays, or one pane's; a hidden overlay keeps running.</summary>
    ControlResponse SetSessionOverlayVisibility(string? target, string? window, OverlayPane? pane, OverlayVisibilityMode mode);
    /// <summary>Reloads the page in the overlay slot: the source it opened with, or with current the page shown now.</summary>
    ControlResponse ReloadSessionOverlay(string? target, string? window, OverlayPane? pane, bool current);
    /// <summary>Steps the page's history, opens it in the browser, or reveals its file.</summary>
    ControlResponse NavigateSessionOverlay(string? target, string? window, OverlayPane? pane, HtmlNavigation navigation);
    ControlResponse SetSessionBackground(string? target, string? window, ControlSessionBackgroundOptions options);
    ControlResponse ReadSessionText(string? target, string? window, ControlSessionTextOptions options);
    ControlResponse WindowNew(string? name, bool minimized);
    ControlResponse WindowList();
    Task<ControlResponse> WindowSelect(string? target);
    Task<ControlResponse> WindowClose(string? target);
    ControlResponse WindowRename(string? target, string name);
    ControlResponse WindowDelete(string? target);
    ControlResponse WindowResize(string? target, int width, int height);
    ControlResponse WindowMove(string? target, int x, int y, int? display);
    ControlResponse WindowZoom(string? target);
    ControlResponse WindowFullscreen(string? target);
    /// <summary>Minimizes the window, restores it, or toggles between the two.</summary>
    ControlResponse WindowMinimize(string? target, ControlToggleMode mode);
    ControlResponse ClearRestoreCommands();
    /// <summary>Saves what each pane runs now as the command it starts with at the next launch.</summary>
    ControlResponse CaptureRestoreCommands();
    ControlResponse OpenPick(PendingPick pick, string? window, bool follow);
    ControlResponse PickResult(string target, string? window);
    ControlResponse CancelPick(string target, string? window);
    ControlResponse OpenAsk(PendingAsk ask, string? target, string? window, ControlAskPlacement placement, bool follow);
    ControlResponse AskResult(string target, string? window);
    ControlResponse CancelAsk(string target, string? window);
    ControlResponse OpenHud(string? target, string? window, HudSpec spec, ControlHudPlacement placement);
    ControlResponse UpdateHud(string? target, string? window, HudSpec spec, ControlHudPlacement placement);
    ControlResponse CloseHud(string? target, string? window);
}

/// <summary>The host side of msg.*: address resolution and the message event. The defaults are a host
/// without the bus.</summary>
public interface IMessagePaneHost
{
    /// <summary>Resolves a bus address to a live pane.</summary>
    MessagePaneResult<MessageRecipient> ResolveMessagePane(MessageAddress address) => MessagePaneError.Unsupported;

    /// <summary>msg.send --all: every live pane in scope (a workspace, a window, or the whole app).</summary>
    MessagePaneResult<IReadOnlyList<MessageRecipient>> MessagePanes(string? workspace, string? window) =>
        MessagePaneError.Unsupported;

    /// <summary>msg.send queued a message for these panes; the host records one message event per pane.</summary>
    void MessageQueued(Guid messageId, string? from, IReadOnlyList<MessageRecipient> recipients) { }
}

public sealed record ControlSessionTypeOptions(string Text, bool Select, string? Pane, string? PaneId = null);

/// <summary>The pane selectors of ask.open, resolved by the host against the target session:
/// PaneId is a live pane token that overrides Pane.</summary>
public sealed record ControlAskPlacement(OverlayPane? Pane = null, string? PaneId = null);

/// <summary>The pane selectors of session.hud.open and update, resolved by the host against the
/// target session: PaneId is a live pane token that overrides Pane.</summary>
public sealed record ControlHudPlacement(OverlayPane? Pane = null, string? PaneId = null);

/// <summary>Points overrides SizePercent per axis; the dispatcher passes it only beside a percent.
/// Page is set for --html: Command is then empty and Cwd null (the grant root lives in Page).</summary>
public sealed record ControlSessionOverlayOpenOptions(
    string Command, string? Cwd, bool Wait, int? SizePercent, string? BackgroundColor,
    bool Follow = false, OverlayPointSize Points = default,
    HtmlSource? Page = null, bool Navigation = false, bool Javascript = false, bool Browse = false,
    bool Persistent = false, bool Chromeless = false, OverlayPane? Pane = null);

/// <summary>A null pane sets the session default; a pane sets only that pane's override.</summary>
public sealed record ControlSessionBackgroundOptions(BackgroundWatermark? Watermark, StatusPane? Pane = null);

public sealed record ControlSessionTextOptions(string? Pane, bool All, int? Lines, string? PaneId = null);

/// <summary>A null Pane is the session-wide overlay.</summary>
public sealed record ControlSessionOverlayTextOptions(OverlayPane? Pane, bool All, int? Lines);
