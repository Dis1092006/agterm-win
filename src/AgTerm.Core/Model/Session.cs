using AgTerm.Core.Keymap;

namespace AgTerm.Core.Model;

/// <summary>
/// The host-free surface abstraction a Session's pane slots hold: the Windows host wraps a live
/// terminal (ConPTY + renderer) behind this. PaneToken is the surface's stable spawn token (baked
/// into the shell as AGTERM_PANE_ID) used to resolve pane roles live.
/// </summary>
public interface ITerminalSurface
{
    string? PaneToken { get; }

    /// <summary>Frees the underlying terminal surface and shell. Called when the owning session
    /// (or pane) is closed.</summary>
    void Teardown();

    /// <summary>Reassigns this surface from the split (right) pane role to the primary pane, so its
    /// live pwd/title reports flow to the session's main fields instead of the split fields. Called
    /// when the primary pane's shell exits and the surviving split pane is promoted.</summary>
    void PromoteToPrimaryPane();
}

/// <summary>The role a pane holds in a split session; a swap exchanges them.</summary>
public enum SwappablePaneRole { Primary, Split }

/// <summary>Optional capability of a surface: its live role can change without recreating it
/// (upstream PaneRoleMutableSurface). Only the routing changes; the pane token and the child
/// environment stay as they were at spawn. A surface without it refuses a swap.</summary>
public interface IPaneRoleMutableSurface
{
    void SetPaneRole(SwappablePaneRole role);
}

/// <summary>Optional non-blocking exit-code projection for a terminal process that has already
/// completed. Hosts that cannot report a process status do not implement this interface.</summary>
public interface ICompletedExitCodeSurface
{
    int? CompletedExitCode { get; }
}

/// <summary>Optional: a surface that can sit in a slot without a terminal behind it (pending realize,
/// output stopped). A surface without it counts as realized.</summary>
public interface IRealizableSurface
{
    bool IsRealized { get; }
}

/// <summary>What a session's row shows: a terminal, or one page with no shell under it.</summary>
public enum SessionContent { Terminal, Page }

/// <summary>
/// One shell session: a sidebar row owning a main pane, an optional split pane, an ephemeral
/// scratch shell, and an ephemeral overlay. Pure model state — surfaces are opaque host handles.
/// Not thread-safe; the host confines it to its model context (upstream is @MainActor).
/// </summary>
public sealed partial class Session
{
    public Session(string initialCwd, Guid? id = null, string? customName = null,
                   SessionContent content = SessionContent.Terminal)
    {
        Content = content;
        Id = id ?? Guid.NewGuid();
        InitialCwd = initialCwd;
        CustomName = customName;
    }

    public Guid Id { get; }

    /// <summary>What the row shows. Set at creation, because adding a session saves the store at once
    /// and a page must stay out of that save.</summary>
    public SessionContent Content { get; }

    /// <summary>Whether the session is saved at quit and archived in Recent Closed: a page companion is not.</summary>
    public bool IsPersistable => Content == SessionContent.Terminal;

    /// <summary>Manual rename; wins in DisplayName. A blank rename is stored as null.</summary>
    public string? CustomName { get; set; }

    /// <summary>The live working directory from the latest OSC 7 / PWD report. Captured by
    /// ToSnapshot(), but a bare cd does not trigger a save.</summary>
    public string? CurrentCwd { get; set; }

    public string InitialCwd { get; internal set; }

    /// <summary>The session this one is a companion of: it is listed under that parent and closes with
    /// it. Null for a top-level session. Persisted.</summary>
    public Guid? ParentId { get; internal set; }

    /// <summary>Whether the sidebar shows this parent's companions. Persisted when folded.</summary>
    public bool IsExpanded { get; internal set; } = true;

    /// <summary>How many times this parent's exited shell was replaced by a fresh one. Transient; the
    /// host compares it to know a new surface belongs in the pane.</summary>
    public int PrimaryRespawns { get; internal set; }

    internal DateTimeOffset? LastRespawnAt { get; set; }

    /// <summary>The terminal title from the latest OSC 0/1/2 report. Ephemeral.</summary>
    public string? OscTitle { get; set; }

    /// <summary>The split (right) pane's live cwd/title; null when there is no split pane.</summary>
    public string? SplitCwd { get; set; }
    public string? SplitTitle { get; set; }

    /// <summary>The live agent CLI running in the primary or split pane. Ephemeral.</summary>
    public SessionAgent? Agent { get; set; }
    public SessionAgent? SplitAgent { get; set; }

    /// <summary>Count of unseen terminal notifications while the session wasn't focused. Ephemeral.</summary>
    public int UnseenCount { get; set; }

    /// <summary>The per-session agent status, driven over the control channel. Ephemeral.</summary>
    public AgentIndicator AgentIndicator { get; set; } = new();

    /// <summary>The most recent time the agent status was set, to any value including idle. The
    /// attention list's sort key and the tree's statusChangedAt, so it must stay a wall-clock value.
    /// Ephemeral.</summary>
    public DateTimeOffset? StatusChangedAt { get; set; }

    /// <summary>When the session last became or stopped being its window's selection, on the same
    /// wall clock as StatusChangedAt. Persisted.</summary>
    public DateTimeOffset? LastSelectedAt { get; set; }

    /// <summary>Whether idle auto-follow has already pulled the user to THIS blocked episode. Ephemeral.</summary>
    public bool AutoFollowConsumed { get; set; }

    /// <summary>Whether this session is in the flagged working-set. Persisted; travels with the session.</summary>
    public bool Flagged { get; set; }

    /// <summary>The main pane's surface, lazily created by the host on first display.</summary>
    public ITerminalSurface? Surface { get; set; }

    /// <summary>Whether the session is currently SHOWN as a side-by-side split.</summary>
    public bool IsSplit { get; set; }

    /// <summary>Whether the session HAS a split pane at all (shown OR hidden/maximized), as opposed
    /// to IsSplit which is only "currently shown". Cleared only when the split is closed.</summary>
    public bool HasSplit { get; set; }

    /// <summary>The split's physical arrangement. A fresh or legacy session is left/right; changing
    /// it while both panes exist transposes the layout without replacing either surface.</summary>
    public SplitAxis SplitAxis { get; set; } = SplitAxis.LeftRight;

    /// <summary>While split, whether the split (second) pane holds focus. Meaningless when not split.
    /// A change schedules the store's pane.focused check.</summary>
    public bool SplitFocused
    {
        get => _splitFocused;
        set
        {
            if (_splitFocused == value) return;
            _splitFocused = value;
            PaneFocusChanged?.Invoke();
        }
    }

    private bool _splitFocused;

    /// <summary>Set by the owning store: told when the focused pane flag flips or a pane identity
    /// changes (a primary exit promotes the split terminal into the left slot).</summary>
    internal Action? PaneFocusChanged { get; set; }

    /// <summary>The identity of the pane that holds focus, which a swap leaves alone: it exchanges both
    /// identities and flips the flag. Keyed on identity so only a real selection change reads as one.</summary>
    internal Guid SelectedPaneIdentity =>
        SplitFocused && SplitPaneIdentity is { } split ? split : PaneIdentity;

    /// <summary>The split divider's left-pane fraction (~0.05..0.95); null = even. Persisted.</summary>
    public double? SplitRatio { get; set; }

    /// <summary>The second pane's surface; survives a hide (the shell stays alive).</summary>
    public ITerminalSurface? SplitSurface { get; set; }

    /// <summary>The directory the split pane re-spawns in on restore (persisted splitCwd), or null
    /// for a fresh split which seeds from EffectiveCwd.</summary>
    public string? InitialSplitCwd { get; set; }

    /// <summary>The terminal font size in points, or null for the engine default. Persisted.</summary>
    public double? FontSize { get; set; }

    /// <summary>The session's background watermark, or null for none. Persisted (LOSSY decode).</summary>
    public BackgroundWatermark? BackgroundWatermark { get; set; }

    /// <summary>Per-pane overrides of BackgroundWatermark; left/right persist, scratch never does.</summary>
    public PaneBackgrounds PaneBackgrounds { get; set; } = new();

    /// <summary>What a pane shows: its own override, else the session default.</summary>
    public BackgroundWatermark? EffectiveBackground(StatusPane pane) => PaneBackgrounds[pane] ?? BackgroundWatermark;

    /// <summary>A command run as the session's process instead of the login shell
    /// (session.new --command). Persisted so a command session re-runs on restore.</summary>
    public string? InitialCommand { get; set; }

    /// <summary>Whether a --command session HOLDS its surface after the command exits
    /// (session.new --command --wait). Meaningful only with InitialCommand. Persisted.</summary>
    public bool CommandWait { get; set; }

    /// <summary>The split pane's creation command, the split analogue of InitialCommand. Persisted so
    /// a pane that a swap moved into the split role keeps its exec lifecycle across a restore.</summary>
    public string? SplitInitialCommand { get; set; }

    /// <summary>The split pane's hold-after-exit policy. Meaningful only with SplitInitialCommand.</summary>
    public bool SplitCommandWait { get; set; }

    /// <summary>The token the main pane's shell will get, chosen ahead because the creation command
    /// already names it. Transient, taken once by TakeInitialPaneToken.</summary>
    internal string? InitialPaneToken { get; set; }

    /// <summary>The split pane's token chosen ahead, the split analogue of InitialPaneToken.</summary>
    internal string? InitialSplitPaneToken { get; set; }

    /// <summary>True when this session was rebuilt from a snapshot rather than freshly created;
    /// gates the InitialCommand re-run. Transient.</summary>
    public bool WasRestored { get; set; }

    /// <summary>The main pane's foreground argv for the next launch, captured at quit or by
    /// restore.capture. Persisted; null when the pane was at its prompt.</summary>
    public string[]? ForegroundCommand { get; set; }

    /// <summary>The split pane's captured foreground argv, the split analogue of ForegroundCommand.</summary>
    public string[]? SplitForegroundCommand { get; set; }

    /// <summary>The main pane's PERSISTED restore-command override (session.restore). Tri-state:
    /// null = no override (auto-capture), "" = pinned to nothing, "cmd" = run that shell line.
    /// Sticky: fires again after every restart until cleared.</summary>
    public string? RestoreCommand { get; set; }

    /// <summary>The split pane's persisted restore-command override.</summary>
    public string? SplitRestoreCommand { get; set; }

    /// <summary>What the session is FOR (a PR, an issue, a task), set by session.context and shown in
    /// the title bar. Persisted; stays until cleared. Never copied by a duplicate.</summary>
    public string? Context { get; set; }

    /// <summary>The sidebar row's tint (session.tint), or null for none. Persisted; never copied
    /// by a duplicate.</summary>
    public SidebarTint? Tint { get; set; }

    /// <summary>The caller-set line under the sidebar row (session.info), or null for none. Runtime
    /// only: never saved, never copied by a duplicate.</summary>
    public SessionInfo? Info { get; internal set; }

    /// <summary>Moves on every info set and discard, so a stale expiry can tell it was armed for an
    /// earlier line.</summary>
    internal int InfoRevision { get; set; }

    /// <summary>The main pane's TRANSIENT override payload for THIS launch, copied from the persisted
    /// RestoreCommand by an app-bootstrap restore and consumed by TakePendingRestoreOverride. Never
    /// persisted — a command written over the socket during this run can never execute during this run.</summary>
    public string? PendingRestoreCommand { get; set; }

    /// <summary>The split pane's transient override payload; seeded only when the restored snapshot's
    /// split was SHOWN.</summary>
    public string? PendingSplitRestoreCommand { get; set; }

    /// <summary>The main pane's captured command armed for THIS launch, consumed by
    /// TakePendingForegroundCommand. Never persisted: the saved capture is off the disk before it runs,
    /// so it runs once.</summary>
    public string[]? PendingForegroundCommand { get; set; }

    /// <summary>The split pane's captured command armed for this launch.</summary>
    public string[]? PendingSplitForegroundCommand { get; set; }

    /// <summary>Makes the next shell of the pane start with its pin, as after an app launch. For a pane
    /// whose process is gone while the app keeps running.</summary>
    public void RearmRestoreCommand(StatusPane pane)
    {
        if (pane == StatusPane.Left) PendingRestoreCommand ??= RestoreCommand;
        else if (pane == StatusPane.Right) PendingSplitRestoreCommand ??= SplitRestoreCommand;
    }

    /// <summary>Whether an ephemeral overlay terminal occupies this session's overlay slot, hidden or
    /// not. Where focus, coverage or input is decided, ask OverlayVisible instead. Never persisted.</summary>
    public bool OverlayActive { get; set; }

    /// <summary>Whether the overlay is hidden: its program keeps running, but it covers nothing.
    /// Cleared when the overlay closes, so a new overlay starts shown. Never persisted.</summary>
    public bool OverlayHidden { get; set; }

    /// <summary>The overlay's surface, kept, hidden or not, until its program exits or the control
    /// channel closes it.</summary>
    public ITerminalSurface? OverlaySurface { get; set; }

    /// <summary>The command the overlay runs as its process.</summary>
    public string? OverlayCommand { get; set; }

    /// <summary>The overlay's working directory, or null to inherit EffectiveCwd.</summary>
    public string? OverlayCwd { get; set; }

    /// <summary>The overlay's own solid background color as #rrggbb, or null for the theme default.</summary>
    public string? OverlayBackgroundColor { get; set; }

    /// <summary>Whether the overlay keeps its surface open after the command exits.</summary>
    public bool OverlayWait { get; set; }

    /// <summary>The overlay program's exit status, recorded on teardown; reset when a new overlay opens.</summary>
    public int? OverlayExitCode { get; set; }

    /// <summary>For a floating overlay, the percent of the pane the panel occupies (1..100); null for
    /// the default full-pane overlay.</summary>
    public int? OverlaySizePercent { get; set; }

    /// <summary>A floating overlay's per-axis point overrides of OverlaySizePercent; empty otherwise.
    /// Cleared on open and close, never persisted.</summary>
    public OverlayPointSize OverlayPoints { get; set; }

    /// <summary>A floating program or page's content size in points in the session area the page last
    /// reported: the read-back of --width/--height and of --size-percent alike. Null for a full
    /// overlay, a HUD, no overlay, and before the page has laid the session out.</summary>
    public (double Width, double Height)? OverlayContentSize =>
        OverlayActive && OverlaySizePercent is { } percent
                      && HudMetrics?.Session is { Width: > 0, Height: > 0 } area
            ? OverlayPointSize.ContentSize((area.Width, area.Height), percent, OverlayPoints, HtmlOverlay?.Chrome ?? 0)
            : null;

    /// <summary>Whether a FULL-coverage overlay is up: active with no size percent.</summary>
    public bool FullOverlayActive => OverlayActive && OverlaySizePercent is null;

    /// <summary>Whether a FLOATING overlay is up: active WITH a size percent.</summary>
    public bool FloatingOverlayActive => OverlayActive && OverlaySizePercent is not null;

    /// <summary>Whether an overlay covers the session now: active and drawn (SessionSlotShown).</summary>
    public bool OverlayVisible => OverlayActive && SessionSlotShown;

    /// <summary>FullOverlayActive minus a hidden overlay: whether the panes are covered.</summary>
    public bool FullOverlayVisible => FullOverlayActive && SessionSlotShown;

    /// <summary>FloatingOverlayActive minus a hidden overlay.</summary>
    public bool FloatingOverlayVisible => FloatingOverlayActive && SessionSlotShown;

    /// <summary>The page in the overlay slot instead of a program; null for a program, a HUD and an
    /// empty slot. Never persisted.</summary>
    public HtmlOverlay? HtmlOverlay { get; set; }

    /// <summary>Whether a page occupies the overlay slot, hidden or not.</summary>
    public bool HtmlOverlayActive => OverlayActive && HtmlOverlay is not null;

    /// <summary>HtmlOverlayActive minus a hidden page.</summary>
    public bool HtmlOverlayVisible => HtmlOverlayActive && SessionSlotShown;

    /// <summary>Whether a program occupies the overlay slot: an overlay that is not a page.</summary>
    public bool ProgramOverlayActive => OverlayActive && HtmlOverlay is null;

    /// <summary>ProgramOverlayActive minus a hidden program: the overlay terminal on screen.</summary>
    public bool ProgramOverlayVisible => ProgramOverlayActive && SessionSlotShown;

    /// <summary>Whether a program or a page occupies the overlay slot.</summary>
    public bool CoverOverlayActive => ProgramOverlayActive || HtmlOverlayActive;

    /// <summary>Whether the slot pane scopes holds a page: the session-wide slot for null, else that pane's.</summary>
    public bool HtmlCovers(OverlayPane? pane) => pane is { } p ? PaneOverlayIsHtml(p) : HtmlOverlayActive;

    /// <summary>Whether a page covers the terminal a --pane font command addresses: the session-wide
    /// page covers both split panes and a shown scratch; a pane page covers its own pane only.</summary>
    public bool HtmlHidesTerminal(StatusPane? pane) => pane switch
    {
        StatusPane.Scratch => HtmlOverlayVisible && ScratchActive,
        StatusPane.Right => HtmlOverlayVisible || PaneOverlayVisible(OverlayPane.Right) && PaneOverlayIsHtml(OverlayPane.Right),
        _ => HtmlOverlayVisible || PaneOverlayVisible(OverlayPane.Left) && PaneOverlayIsHtml(OverlayPane.Left),
    };

    /// <summary>The page that takes the keyboard when focus returns to this session; null when a
    /// terminal is on top: the session-wide page, else the page over the focused pane unless a program
    /// overlay or the scratch sits above it.</summary>
    public HtmlOverlay? TopmostHtmlOverlay
    {
        get
        {
            if (HtmlOverlayVisible) return HtmlOverlay;
            if (ProgramOverlayVisible || ScratchActive) return null;
            return FocusedOverlayPane is { } pane ? PaneOverlay(pane)?.Html : null;
        }
    }

    /// <summary>Whether the scratch terminal is shown on top of this session. Never persisted.</summary>
    public bool ScratchActive { get; set; }

    /// <summary>The scratch terminal's surface; alive-but-hidden across hides, freed only on close.</summary>
    public ITerminalSurface? ScratchSurface { get; set; }

    /// <summary>A command run as the scratch's process instead of a login shell. RUN-ONCE: read and
    /// cleared by the scratch surface factory. Transient.</summary>
    public string? ScratchCommand { get; set; }

    /// <summary>Whether the in-terminal search bar is shown over this session's focused pane. Ephemeral.</summary>
    public bool SearchActive { get; set; }

    /// <summary>The current search query. Ephemeral.</summary>
    public string SearchNeedle { get; set; } = "";

    /// <summary>The number of matches for SearchNeedle; null before a query runs. Ephemeral.</summary>
    public int? SearchTotal { get; set; }

    /// <summary>The 1-based index of the selected match; null when none is selected. Ephemeral.</summary>
    public int? SearchSelected { get; set; }

    /// <summary>The surface that owns the open search bar, pinned so the bar keeps driving the SAME
    /// surface even if split focus moves afterwards. Ephemeral.</summary>
    public ITerminalSurface? SearchSurface { get; set; }

    /// <summary>Stable identity of the left pane slot's shell, so an ask anchored to a pane can
    /// tell the pane it covered from the one that replaced it (upstream paneIdentity). Not the
    /// surface's pane token: a session that is not realized has no surface.</summary>
    public Guid PaneIdentity { get; private set; } = Guid.NewGuid();

    private Guid? _splitPaneIdentity;

    /// <summary>The split pane's identity while the session has a split (shown or hidden).</summary>
    public Guid? SplitPaneIdentity => HasSplit ? _splitPaneIdentity ??= Guid.NewGuid() : null;

    /// <summary>Takes the saved identities; a pane saved without one keeps its new one.</summary>
    internal void RestorePaneIdentities(Guid? pane, Guid? split)
    {
        PaneIdentity = pane ?? PaneIdentity;
        _splitPaneIdentity = split;
    }

    /// <summary>The surviving split shell becomes the left pane, and keeps its identity.</summary>
    internal void PromoteSplitPaneIdentity()
    {
        PaneIdentity = _splitPaneIdentity ?? Guid.NewGuid();
        _splitPaneIdentity = null;
        PaneFocusChanged?.Invoke();
    }

    internal void ForgetSplitPaneIdentity()
    {
        _splitPaneIdentity = null;
        PaneFocusChanged?.Invoke();
    }

    /// <summary>A swap: each terminal keeps its identity and moves to the other slot.</summary>
    internal void SwapPaneIdentities()
    {
        var split = _splitPaneIdentity ?? Guid.NewGuid();
        _splitPaneIdentity = PaneIdentity;
        PaneIdentity = split;
        PaneFocusChanged?.Invoke();
    }

    public OverlayPane? PaneRole(Guid identity)
    {
        if (identity == PaneIdentity) return OverlayPane.Left;
        if (identity == SplitPaneIdentity) return OverlayPane.Right;
        return null;
    }

    /// <summary>Whether the detail area lays this pane out now: both panes while the split is
    /// shown, else the focused one.</summary>
    public bool RendersPane(OverlayPane pane) =>
        Content == SessionContent.Terminal && (IsSplit || pane == FocusedPane);

    /// <summary>The session's pending terminal question, independent of the overlay slot.
    /// AppStore owns every change, so the registry retains the outcome before the slot clears.</summary>
    public PendingAsk? AskPending { get; internal set; }

    /// <summary>The pending question's unsubmitted input; it lives as long as AskPending, so
    /// hiding the dialog keeps it.</summary>
    public AskDraft? AskDraft { get; internal set; }

    /// <summary>The covered pane's identity; null covers the whole session.</summary>
    public Guid? AskPaneIdentity { get; internal set; }

    /// <summary>The covered pane's current role; null for a session-wide question.</summary>
    public OverlayPane? AskTargetPane => AskPaneIdentity is { } identity ? PaneRole(identity) : null;

    /// <summary>The session's HUD, a passive message panel in the session-wide slot. Its own state
    /// rather than OverlayActive: a HUD runs no process, and OverlayActive makes the live host reserve
    /// a terminal surface. AppStore owns every change. Never persisted.</summary>
    public HudSpec? Hud { get; internal set; }

    /// <summary>The anchor pane's identity; null places the HUD over the whole session.</summary>
    public Guid? HudPaneIdentity { get; internal set; }

    /// <summary>The size the HUD took, measured or forced; null while no HUD is up.</summary>
    public HudPanelSize? HudPanelSize { get; internal set; }

    /// <summary>The width session.overlay.resize forced; it holds through re-measures until the next
    /// open or update.</summary>
    public int? HudForcedWidthPercent { get; internal set; }

    /// <summary>Moves on every open, update and close, so a stale auto-hide and a redraw can tell the
    /// HUD they were made for from the one in the slot now.</summary>
    public int HudRevision { get; internal set; }

    public bool HudActive => Hud is not null;

    /// <summary>The anchor pane's current role; null for a session-wide HUD.</summary>
    public OverlayPane? HudTargetPane => HudPaneIdentity is { } identity ? PaneRole(identity) : null;

    /// <summary>The font the HUD measures and draws at, fixed at open as upstream, so a later session
    /// zoom does not resize the panel; null until some font is known. AppStore owns every change.</summary>
    public double? HudFontSize { get; internal set; }

    /// <summary>The last metrics the page reported for this session, kept with no HUD up so the next
    /// open measures at once. Never persisted.</summary>
    public HudSessionMetrics? HudMetrics { get; internal set; }

    /// <summary>
    /// The sidebar label: a non-blank CustomName wins; then, for a page companion, the page's file name
    /// or origin; otherwise the non-blank terminal title of the
    /// focused pane; otherwise the basename of the focused pane's cwd. Both name sources are trimmed,
    /// so a whitespace-only value falls through. Basename pins: root "/" → "/"; a trailing slash is
    /// ignored ("/a/b/" → "b"); an empty path → "~".
    /// </summary>
    public string DisplayName
    {
        get
        {
            if (TrimmedOrNull(CustomName) is { } custom) return custom;
            if (Content == SessionContent.Page && TrimmedOrNull(HtmlOverlay?.Identity) is { } page) return page;
            if (TrimmedOrNull(FocusedOscTitle) is { } title) return title;
            var path = FocusedCwd;
            return path.Length == 0 ? "~" : LastPathComponent(path);
        }
    }

    /// <summary>
    /// The cwd of the pane currently in focus: the split pane's while it has focus AND its surface
    /// exists (so a promoted survivor can't mask the migrated main-pane cwd), otherwise the primary's
    /// (CurrentCwd, falling back to InitialCwd).
    /// </summary>
    public string FocusedCwd
    {
        get
        {
            if (SplitFocused && SplitSurface is not null && SplitCwd is { } cwd) return cwd;
            return CurrentCwd ?? InitialCwd;
        }
    }

    private string? FocusedOscTitle => SplitFocused && SplitSurface is not null ? SplitTitle : OscTitle;

    /// <summary>The running agent CLI of the focused pane, following SplitFocused and SplitSurface.</summary>
    public SessionAgent? FocusedAgent => SplitFocused && SplitSurface is not null ? SplitAgent : Agent;

    /// <summary>
    /// The detail line shown after the workspace name (palette, switcher, title bar): the focused
    /// pane's terminal title when it isn't already the DisplayName (so it ADDS context), else the
    /// focused cwd. Surfaces the remote location of an SSH session instead of the stale local path.
    /// </summary>
    public string SubtitleDetail
    {
        get
        {
            if (TrimmedOrNull(FocusedOscTitle) is { } title && title != DisplayName) return title;
            return FocusedCwd;
        }
    }

    /// <summary>
    /// The session's effective working directory: the live CurrentCwd once a PWD report has arrived,
    /// otherwise InitialCwd. Always the PRIMARY pane's (NOT focus-aware). It seeds a new
    /// split/overlay/quick terminal; custom commands use CwdFor.
    /// </summary>
    public string EffectiveCwd => CurrentCwd ?? InitialCwd;

    /// <summary>The working directory of one pane, for a custom command fired there: the split
    /// pane's live cwd, then its restored one, then the primary's.</summary>
    public string CwdFor(CommandContext.Pane pane) => pane switch
    {
        CommandContext.Pane.Right => SplitCwd ?? InitialSplitCwd ?? EffectiveCwd,
        _ => EffectiveCwd,
    };

    /// <summary>The directory a relative link clicked in one of this session's panes is joined to: the
    /// pane's own directory, its start directory or last report, which the session's fields get only later,
    /// then the pane's directory as <see cref="CwdFor"/> gives it (upstream linkClickCwd and
    /// Session.cwd(for:), #874; the scratch as upstream 82910bb8, #981).</summary>
    public string LinkCwd(StatusPane pane, string? paneCwd) => paneCwd ?? pane switch
    {
        StatusPane.Right => CwdFor(CommandContext.Pane.Right),
        _ => EffectiveCwd,
    };

    /// <summary>The surface of the pane currently in focus: the split pane while it has focus and
    /// exists, otherwise the primary.</summary>
    public ITerminalSurface? ActiveSurface =>
        SplitFocused && SplitSurface is not null ? SplitSurface : Surface;

    /// <summary>
    /// The session's one addressable pane for the control arms that act on "the session" rather than
    /// a named --pane (session.copy/paste/selectall, font.*): the main pane; the split fallback only
    /// keeps those arms answering should the main slot ever be empty while a split shell lives.
    /// Deliberately NOT focus-aware.
    /// </summary>
    public ITerminalSurface? AddressableSurface => Surface ?? SplitSurface;

    /// <summary>The surface currently on top and owning keyboard focus: none under a shown page, else a
    /// visible overlay, else the scratch, else the active pane.</summary>
    public ITerminalSurface? TopmostSurface
    {
        get
        {
            if (HtmlOverlayVisible) return null;
            if (OverlayVisible) return OverlaySurface;
            if (ScratchActive) return ScratchSurface;
            if (FocusedOverlayPane is { } pane) return PaneOverlaySurface(pane);
            return ActiveSurface;
        }
    }

    /// <summary>Where pane focus goes when asked for the split (or the primary): under a session-wide cover
    /// the TopmostSurface, else the pane's own overlay when one covers it, else the pane itself. Null for a
    /// covering pane overlay whose surface does not exist yet.</summary>
    public ITerminalSurface? FocusTarget(bool wantSplit)
    {
        if (CoverOverlayVisible || ScratchActive) return TopmostSurface;
        var pane = wantSplit ? OverlayPane.Right : OverlayPane.Left;
        if (PaneOverlayVisible(pane)) return PaneOverlaySurface(pane);
        return wantSplit ? SplitSurface : Surface;
    }

    /// <summary>The pane-or-scratch surface actually ON SCREEN: the scratch when it covers the panes
    /// (and no visible overlay is up), else the focused pane — what session.text (no --pane) and
    /// session.search resolve through.</summary>
    public ITerminalSurface? OnScreenSurface =>
        ScratchActive && !OverlayVisible ? TopmostSurface : ActiveSurface;

    /// <summary>
    /// Resolves a surface's stable spawn token to the pane role of the slot it CURRENTLY occupies —
    /// left for the main slot, right for the split, scratch for the scratch. Live slot occupancy, so
    /// a promoted split survivor resolves left even though its shell was baked with a stale right
    /// role. Null for an empty or unknown token, so the caller falls back to the baked --pane value.
    /// </summary>
    public StatusPane? PaneRole(string token)
    {
        if (token.Length == 0) return null;
        if (Surface?.PaneToken == token) return StatusPane.Left;
        if (SplitSurface?.PaneToken == token) return StatusPane.Right;
        if (ScratchSurface?.PaneToken == token) return StatusPane.Scratch;
        return null;
    }

    /// <summary>
    /// Resolves a command's --pane-id and --pane pair: a live token wins over the role, an empty or
    /// null token counts as absent, and an unknown token with no role beside it is refused.
    /// </summary>
    public PaneAddress ResolvePaneAddress(string? token, StatusPane? pane)
    {
        if (string.IsNullOrEmpty(token)) return new PaneAddress.Resolved(pane);
        return (PaneRole(token) ?? pane) is { } resolved
            ? new PaneAddress.Resolved(resolved)
            : new PaneAddress.UnknownToken(token);
    }

    /// <summary>The stable token of the surface in a pane's slot; empty for an empty slot or a
    /// surface that carries none.</summary>
    public string PaneToken(StatusPane pane) => pane switch
    {
        StatusPane.Left => Surface?.PaneToken ?? "",
        StatusPane.Right => SplitSurface?.PaneToken ?? "",
        StatusPane.Scratch => ScratchSurface?.PaneToken ?? "",
        _ => "",
    };

    /// <summary>Takes the token chosen for the pane before it started, or null for a pane that names
    /// itself. A pane that starts again gets a new one.</summary>
    public string? TakeInitialPaneToken(StatusPane pane)
    {
        string? token = null;
        if (pane == StatusPane.Left) (token, InitialPaneToken) = (InitialPaneToken, null);
        else if (pane == StatusPane.Right) (token, InitialSplitPaneToken) = (InitialSplitPaneToken, null);
        return token;
    }

    /// <summary>
    /// Takes the pane's PENDING restore-command override, clearing it so a second surface for the
    /// same pane this launch gets a plain shell. The PERSISTED overrides are neither read nor written
    /// here — they are sticky and must fire again after the next restart. Scratch always returns null.
    /// </summary>
    public string? TakePendingRestoreOverride(StatusPane pane)
    {
        switch (pane)
        {
            case StatusPane.Left:
                var pending = PendingRestoreCommand;
                PendingRestoreCommand = null;
                return pending;
            case StatusPane.Right:
                var pendingSplit = PendingSplitRestoreCommand;
                PendingSplitRestoreCommand = null;
                return pendingSplit;
            default:
                return null;
        }
    }

    /// <summary>Takes the pane's captured command armed for this launch, so a second shell of the same
    /// pane does not run it again. Scratch always returns null.</summary>
    public string[]? TakePendingForegroundCommand(StatusPane pane)
    {
        string[]? pending = null;
        if (pane == StatusPane.Left) (pending, PendingForegroundCommand) = (PendingForegroundCommand, null);
        else if (pane == StatusPane.Right)
            (pending, PendingSplitForegroundCommand) = (PendingSplitForegroundCommand, null);
        return pending;
    }

    /// <summary>Gives back what was taken for a pane whose shell never started, so its next opening gets
    /// it. A value set in the meantime wins.</summary>
    public void ReturnPendingCommands(StatusPane pane, string? restoreOverride, string[]? foregroundCommand)
    {
        if (pane == StatusPane.Left)
        {
            PendingRestoreCommand ??= restoreOverride;
            PendingForegroundCommand ??= foregroundCommand;
        }
        else if (pane == StatusPane.Right)
        {
            PendingSplitRestoreCommand ??= restoreOverride;
            PendingSplitForegroundCommand ??= foregroundCommand;
        }
    }

    /// <summary>Drops the unconsumed override and capture payloads, leaving the persisted fields alone —
    /// called where a live Session leaves the tree but may come back as the SAME object (the
    /// soft-close grace window).</summary>
    public void ClearPendingRestoreOverrides()
    {
        PendingRestoreCommand = null;
        PendingSplitRestoreCommand = null;
        ClearPendingForegroundCommands();
    }

    internal void ClearPendingForegroundCommands()
    {
        PendingForegroundCommand = null;
        PendingSplitForegroundCommand = null;
    }

    /// <summary>
    /// The match counter shown in the search bar and returned by session.search: empty before a query
    /// runs, "no matches" at zero, "N matches" while none is selected, "S of N" once one is —
    /// with S clamped to N so a stale index never reads "3 of 2".
    /// </summary>
    public string SearchDisplayText
    {
        get
        {
            if (SearchTotal is not { } total) return "";
            if (total <= 0) return "no matches";
            if (SearchSelected is not { } selected) return $"{total} matches";
            return $"{Math.Min(selected, total)} of {total}";
        }
    }

    /// <summary>Resets all search state to its defaults — called from the pane-teardown/promote paths
    /// so a session whose searched pane was destroyed doesn't keep a stuck, no-op bar.</summary>
    public void ClearSearch()
    {
        SearchActive = false;
        SearchNeedle = "";
        SearchTotal = null;
        SearchSelected = null;
        SearchSurface = null;
    }

    /// <summary>Captures the persisted value of this session: the live cwd (or the initial one before
    /// any PWD report), the split cwd or its restore seed, and CommandWait only when set.</summary>
    public SessionSnapshot ToSnapshot() => new()
    {
        Id = Id,
        PaneIdentity = PaneIdentity,
        SplitPaneIdentity = SplitPaneIdentity,
        CustomName = CustomName,
        Cwd = CurrentCwd ?? InitialCwd,
        IsSplit = IsSplit,
        HasSplit = HasSplit ? true : null,
        SplitAxis = HasSplit ? SplitAxis : null,
        FontSize = FontSize,
        SplitCwd = SplitCwd ?? InitialSplitCwd,
        SplitRatio = SplitRatio,
        Flagged = Flagged,
        Context = Context,
        Tint = Tint,
        ForegroundCommand = ForegroundCommand,
        SplitForegroundCommand = SplitForegroundCommand,
        InitialCommand = InitialCommand,
        CommandWait = CommandWait ? true : null,
        SplitInitialCommand = SplitInitialCommand,
        SplitCommandWait = SplitCommandWait ? true : null,
        BackgroundWatermark = BackgroundWatermark,
        PaneBackgrounds = PaneBackgrounds.Persisted,
        RestoreCommand = RestoreCommand,
        SplitRestoreCommand = SplitRestoreCommand,
        LastSelectedAt = LastSelectedAt?.ToUnixTimeMilliseconds() / 1000.0,
        ParentId = ParentId,
        Collapsed = IsExpanded ? null : true,
    };

    /// <summary>The longest context the control API stores, in UTF-8 bytes.</summary>
    public const int ContextByteLimit = 256;

    /// <summary>The outcome of <see cref="ValidateContext"/>: the trimmed value, or the wire error.</summary>
    public readonly record struct ContextValidation(string? Value, string? Error)
    {
        public bool IsValid => Error is null;
    }

    /// <summary>Trims a context and checks it against the rules the control API and the snapshot decode
    /// share. The control-character scan runs on the RAW text, so a trailing newline is rejected, not
    /// repaired. Messages are the upstream wire strings.</summary>
    public static ContextValidation ValidateContext(string raw)
    {
        var trimmed = raw.Trim();
        if (trimmed.Length == 0)
            return new(null, "context must not be empty (use --clear to remove it)");
        if (System.Text.Encoding.UTF8.GetByteCount(trimmed) > ContextByteLimit)
            return new(null, $"context must be at most {ContextByteLimit} UTF-8 bytes");
        foreach (var c in raw)
            if (char.IsControl(c) || c is '\u2028' or '\u2029')
                return new(null, "context must not contain control characters or line breaks");
        return new(trimmed, null);
    }

    /// <summary>The string trimmed of whitespace, or null if the result is empty — the single
    /// normalizer for the rename/DisplayName "blank after trim" rule.</summary>
    public static string? TrimmedOrNull(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    /// <summary>
    /// The last path component, honoring both separators (the upstream rule is POSIX-only; Windows
    /// paths are accepted equally — see PLATFORM-NOTES): a lone root stays itself, a trailing
    /// separator is ignored.
    /// </summary>
    internal static string LastPathComponent(string path)
    {
        var end = path.Length;
        while (end > 1 && IsSeparator(path[end - 1])) end--;
        if (end == 1 && IsSeparator(path[0])) return path[..1];
        var trimmed = path[..end];
        var idx = trimmed.LastIndexOfAny(Separators);
        return idx >= 0 ? trimmed[(idx + 1)..] : trimmed;

        static bool IsSeparator(char c) => c is '/' or '\\';
    }

    private static readonly char[] Separators = { '/', '\\' };
}
