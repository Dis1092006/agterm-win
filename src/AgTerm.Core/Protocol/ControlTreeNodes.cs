using System.Text.Json.Serialization;
using AgTerm.Core.Model;

namespace AgTerm.Core.Protocol;

/// <summary>
/// A terminal surface as projected into the tree response. Id is the stable control address for
/// surface.zoom; Kind is the user-facing surface name (left, right, scratch, overlay).
/// </summary>
public sealed record ControlSurfaceNode
{
    [JsonPropertyName("id")]
    public required string Id { get; init; }

    [JsonPropertyName("kind")]
    public required string Kind { get; init; }

    [JsonPropertyName("active")]
    public bool Active { get; init; }

    [JsonPropertyName("visible")]
    public bool Visible { get; init; }

    /// <summary>The token <c>--pane-id</c> resolves; omitted for a slot whose surface carries none.</summary>
    [JsonPropertyName("paneID")]
    public string? PaneId { get; init; }

    /// <summary>The pane's unacked bus messages; omitted at zero.</summary>
    [JsonPropertyName("pendingMessages")]
    public int? PendingMessages { get; init; }
}

/// <summary>A session as projected into the tree response. Field order mirrors the Swift struct.</summary>
public sealed record ControlSessionNode
{
    [JsonPropertyName("id")]
    public required string Id { get; init; }

    /// <summary>The derived sidebar label (displayName), not the raw OSC title.</summary>
    [JsonPropertyName("name")]
    public required string Name { get; init; }

    [JsonPropertyName("cwd")]
    public required string Cwd { get; init; }

    /// <summary>The split (right) pane's working directory, reported for a session that HAS a split
    /// even while it is hidden; null without one. Falls back to the restore seed, then to cwd.</summary>
    [JsonPropertyName("splitCwd")]
    public string? SplitCwd { get; init; }

    /// <summary>The raw terminal title from the latest OSC 0/1/2; null when none was reported.</summary>
    [JsonPropertyName("title")]
    public string? Title { get; init; }

    [JsonPropertyName("active")]
    public bool Active { get; init; }

    [JsonPropertyName("split")]
    public bool Split { get; init; }

    /// <summary>True for a session that HAS a split pane, shown or hidden; null without one. Present
    /// exactly when splitRatio and splitFocused can be, so Split alone means "shown".</summary>
    [JsonPropertyName("hasSplit")]
    public bool? HasSplit { get; init; }

    /// <summary>The divider direction of a session that HAS a split: "vertical" (left/right) or
    /// "horizontal" (top/bottom); null without one.</summary>
    [JsonPropertyName("splitAxis")]
    public string? SplitAxis { get; init; }

    /// <summary>The left-pane fraction (0.05..0.95) of a session that HAS a split; null when no split
    /// or never explicitly set (divider at the default 0.5).</summary>
    [JsonPropertyName("splitRatio")]
    public double? SplitRatio { get; init; }

    /// <summary>For a session that HAS a split: true = the split (right) pane holds focus; null when
    /// the session has no split.</summary>
    [JsonPropertyName("splitFocused")]
    public bool? SplitFocused { get; init; }

    [JsonPropertyName("overlay")]
    public bool Overlay { get; init; }

    /// <summary>For an OPEN overlay: null = full-pane, else the floating panel's percent (1..100).</summary>
    [JsonPropertyName("overlaySizePercent")]
    public int? OverlaySizePercent { get; init; }

    /// <summary>A floating overlay's content size in points, after --width/--height and the cap, from
    /// the session's last layout. Omitted for a full overlay, a HUD, and a session not laid out yet.
    /// The read side of session.overlay.open/.resize --width/--height.</summary>
    [JsonPropertyName("overlayWidth")]
    public double? OverlayWidth { get; init; }

    [JsonPropertyName("overlayHeight")]
    public double? OverlayHeight { get; init; }

    /// <summary>The panes holding an overlay, left then right; omitted when none.</summary>
    [JsonPropertyName("paneOverlays")]
    public string[]? PaneOverlays { get; init; }

    /// <summary>The message panel in the session's overlay slot; overlay reads false beside it.</summary>
    [JsonPropertyName("hud")]
    public ControlHudNode? Hud { get; init; }

    /// <summary>The pending terminal question; GUI questions are reported at the tree's top level.</summary>
    [JsonPropertyName("ask")]
    public ControlSessionAsk? Ask { get; init; }

    [JsonPropertyName("scratch")]
    public bool Scratch { get; init; }

    [JsonPropertyName("flagged")]
    public bool Flagged { get; init; }

    /// <summary>What the session is FOR (session.context); null when unset.</summary>
    [JsonPropertyName("context")]
    public string? Context { get; init; }

    /// <summary>Whether a --command session holds its surface after the command exits.</summary>
    [JsonPropertyName("commandWait")]
    public bool? CommandWait { get; init; }

    /// <summary>Whether the split pane's --command holds its surface after the command exits.</summary>
    [JsonPropertyName("splitCommandWait")]
    public bool? SplitCommandWait { get; init; }

    /// <summary>The main pane's live foreground argv; null at the shell prompt.</summary>
    [JsonPropertyName("foreground")]
    public string[]? Foreground { get; init; }

    /// <summary>The split (right) pane's live foreground argv.</summary>
    [JsonPropertyName("splitForeground")]
    public string[]? SplitForeground { get; init; }

    /// <summary>The name of the shell that holds the main pane; null when a program holds it. When
    /// <see cref="Foreground"/> is null too, the pane could not be read.</summary>
    [JsonPropertyName("foregroundShell")]
    public string? ForegroundShell { get; init; }

    /// <summary>The same for the split (right) pane.</summary>
    [JsonPropertyName("splitForegroundShell")]
    public string? SplitForegroundShell { get; init; }

    /// <summary>The main pane's persisted restore override. Tri-state: null = auto-capture,
    /// "" = pinned to nothing, a command = that shell line runs on next launch.</summary>
    [JsonPropertyName("restoreCommand")]
    public string? RestoreCommand { get; init; }

    [JsonPropertyName("splitRestoreCommand")]
    public string? SplitRestoreCommand { get; init; }

    /// <summary>The agent status (active/completed/blocked); null when idle.</summary>
    [JsonPropertyName("status")]
    public string? Status { get; init; }

    /// <summary>Which pane set the status (left|right|scratch); null when idle or unspecified.</summary>
    [JsonPropertyName("statusPane")]
    public string? StatusPane { get; init; }

    [JsonPropertyName("statusBlink")]
    public bool? StatusBlink { get; init; }

    /// <summary>Per-call #rrggbb glyph tint; null = the settings color.</summary>
    [JsonPropertyName("statusColor")]
    public string? StatusColor { get; init; }

    /// <summary>Per-call glyph silhouette; null = the settings shape / plain circle.</summary>
    [JsonPropertyName("statusShape")]
    public string? StatusShape { get; init; }

    /// <summary>Epoch seconds (the ControlEvent ts clock) of the last status write, idle included; absent
    /// for a session that never had one.</summary>
    [JsonPropertyName("statusChangedAt")]
    public double? StatusChangedAt { get; init; }

    /// <summary>Session.LastSelectedAt as epoch seconds; absent when no selection time was recorded.</summary>
    [JsonPropertyName("lastSelectedAt")]
    public double? LastSelectedAt { get; init; }

    /// <summary>The row's tint color name; null when the row is untinted.</summary>
    [JsonPropertyName("tint")]
    public string? Tint { get; init; }

    /// <summary>Which parts the tint colors (icon, name); null when the row is untinted.</summary>
    [JsonPropertyName("tintOn")]
    public string[]? TintOn { get; init; }

    /// <summary>The parent session's id for a companion; absent for a top-level session.</summary>
    [JsonPropertyName("parent")]
    public string? Parent { get; init; }

    /// <summary>True for a parent whose companions are folded; absent when expanded or without any.</summary>
    [JsonPropertyName("collapsed")]
    public bool? Collapsed { get; init; }

    /// <summary>"page" for a page companion; absent for a terminal session.</summary>
    [JsonPropertyName("content")]
    public string? Content { get; init; }

    /// <summary>The session info line's source, as session.info set it; null when there is no line.</summary>
    [JsonPropertyName("info")]
    public string? Info { get; init; }

    /// <summary>Whether the info line is markdown; null when there is no line.</summary>
    [JsonPropertyName("infoMarkdown")]
    public bool? InfoMarkdown { get; init; }

    /// <summary>The info line's configured expiry in seconds, 0 for none; null when there is no line.</summary>
    [JsonPropertyName("infoHideAfter")]
    public double? InfoHideAfter { get; init; }

    /// <summary>The background watermark spec; null when none is set.</summary>
    [JsonPropertyName("background")]
    public BackgroundWatermark? Background { get; init; }

    /// <summary>The per-pane background overrides (never the effective value); null when no pane has one.</summary>
    [JsonPropertyName("paneBackgrounds")]
    public PaneBackgrounds? PaneBackgrounds { get; init; }

    /// <summary>Unseen-notification badge count; null when zero. Ephemeral.</summary>
    [JsonPropertyName("unseen")]
    public int? Unseen { get; init; }

    /// <summary>The default/left pane's live font size in points; null when not realized.</summary>
    [JsonPropertyName("fontSize")]
    public double? FontSize { get; init; }

    [JsonPropertyName("splitFontSize")]
    public double? SplitFontSize { get; init; }

    [JsonPropertyName("scratchFontSize")]
    public double? ScratchFontSize { get; init; }

    /// <summary>Addressable terminal surfaces owned by this session (hidden-but-alive included).</summary>
    [JsonPropertyName("surfaces")]
    public ControlSurfaceNode[]? Surfaces { get; init; }

    /// <summary>Whether the main pane's terminal surface exists (a lazily created pane reads false until
    /// first shown). Always reported.</summary>
    [JsonPropertyName("realized")]
    public bool? Realized { get; init; }

    /// <summary>The pages in this session's overlay slots; null when none holds one (upstream 11fe64eb).
    /// The port has only the session-wide slot.</summary>
    [JsonPropertyName("htmlOverlays")]
    public ControlHtmlOverlayNode[]? HtmlOverlays { get; init; }

    /// <summary>The hidden overlay slots by name ("session"); null when none is hidden. A hidden
    /// overlay still counts in overlay, which reports occupancy.</summary>
    [JsonPropertyName("hiddenOverlays")]
    public string[]? HiddenOverlays { get; init; }
}

/// <summary>A page in an overlay slot as projected into the tree (upstream ControlHtmlOverlayNode).
/// state, javascript, chromeless, persistent and browse are always written; navigation and hidden
/// only when true; the rest only when known.</summary>
public sealed record ControlHtmlOverlayNode
{
    [JsonPropertyName("pane")]
    public string? Pane { get; init; }

    [JsonPropertyName("file")]
    public string? File { get; init; }

    [JsonPropertyName("cwd")]
    public string? Cwd { get; init; }

    [JsonPropertyName("url")]
    public string? Url { get; init; }

    [JsonPropertyName("image")]
    public string? Image { get; init; }

    [JsonPropertyName("markdown")]
    public string? Markdown { get; init; }

    [JsonPropertyName("state")]
    public required string State { get; init; }

    [JsonPropertyName("error")]
    public string? Error { get; init; }

    [JsonPropertyName("page")]
    public string? Page { get; init; }

    [JsonPropertyName("title")]
    public string? Title { get; init; }

    [JsonPropertyName("canGoBack")]
    public bool? CanGoBack { get; init; }

    [JsonPropertyName("canGoForward")]
    public bool? CanGoForward { get; init; }

    [JsonPropertyName("navigation")]
    public bool? Navigation { get; init; }

    [JsonPropertyName("javascript")]
    public bool Javascript { get; init; }

    [JsonPropertyName("chromeless")]
    public bool Chromeless { get; init; }

    [JsonPropertyName("persistent")]
    public bool Persistent { get; init; }

    [JsonPropertyName("browse")]
    public bool Browse { get; init; }

    [JsonPropertyName("zoom")]
    public double? Zoom { get; init; }

    [JsonPropertyName("id")]
    public string? Id { get; init; }

    [JsonPropertyName("hidden")]
    public bool? Hidden { get; init; }

    [JsonPropertyName("remote")]
    public bool? Remote { get; init; }

    [JsonPropertyName("replica")]
    public bool? Replica { get; init; }
}

/// <summary>A workspace and its sessions as projected into the tree response.</summary>
public sealed record ControlWorkspaceNode
{
    /// <summary>The root container's label in the CLI tree listing and the sidebar.</summary>
    public const string RootLabel = "Top-Level Sessions";

    /// <summary>The workspace target that names the root container.</summary>
    public const string RootTarget = "root";

    [JsonPropertyName("id")]
    public required string Id { get; init; }

    [JsonPropertyName("name")]
    public required string Name { get; init; }

    [JsonPropertyName("active")]
    public bool Active { get; init; }

    /// <summary>Whether the sidebar tree is FOCUSED to this workspace; null when not.</summary>
    [JsonPropertyName("focused")]
    public bool? Focused { get; init; }

    /// <summary>Whether this workspace is collapsed in the sidebar; null when expanded (the default).</summary>
    [JsonPropertyName("collapsed")]
    public bool? Collapsed { get; init; }

    /// <summary>The workspace row's own tint color name; null when untinted.</summary>
    [JsonPropertyName("tint")]
    public string? Tint { get; init; }

    /// <summary>Which parts the workspace tint colors (icon, name); null when untinted.</summary>
    [JsonPropertyName("tintOn")]
    public string[]? TintOn { get; init; }

    /// <summary>True on the root container's node; absent on a named workspace.</summary>
    [JsonPropertyName("root")]
    public bool? Root { get; init; }

    [JsonPropertyName("sessions")]
    public required ControlSessionNode[] Sessions { get; init; }

    /// <summary>The workspace's own terminal theme as stored, also when the theme catalog lacks
    /// it; null when it has none. Windows-only (parity/windows-only.json); written last so the
    /// upstream fields keep upstream order.</summary>
    [JsonPropertyName("theme")]
    public string? Theme { get; init; }

    /// <summary>The workspace's own icon name as stored; null when it has none. Windows-only
    /// (parity/windows-only.json); written after theme.</summary>
    [JsonPropertyName("icon")]
    public string? Icon { get; init; }
}

/// <summary>The whole workspace tree, the payload of a tree response.</summary>
public sealed record ControlTree
{
    [JsonPropertyName("workspaces")]
    public required ControlWorkspaceNode[] Workspaces { get; init; }

    /// <summary>Milliseconds since the last user input in the projected window; null before any activity.</summary>
    [JsonPropertyName("idleMs")]
    public int? IdleMs { get; init; }

    /// <summary>The window's auto-follow-blocked timeout in ms; null when disabled.</summary>
    [JsonPropertyName("autoFollowMs")]
    public int? AutoFollowMs { get; init; }

    /// <summary>Whether attention navigation also stops on active sessions (upstream #807).</summary>
    [JsonPropertyName("attentionIncludesActive")]
    public bool? AttentionIncludesActive { get; init; }

    /// <summary>Whether the GUI attention shortcuts cross windows (upstream #824). session go stays
    /// window-scoped; this is a read-back for scripts.</summary>
    [JsonPropertyName("attentionNavigationAcrossWindows")]
    public bool? AttentionNavigationAcrossWindows { get; init; }

    /// <summary>Whether the projected window's sidebar is visible (live).</summary>
    [JsonPropertyName("sidebarVisible")]
    public bool? SidebarVisible { get; init; }

    /// <summary>The sidebar view mode (tree | flagged), live.</summary>
    [JsonPropertyName("sidebarMode")]
    public string? SidebarMode { get; init; }

    /// <summary>How the flagged view arranges its sessions (flat | plain | tree). App-wide, so every
    /// window's tree reports the same value, and reported under the ordinary tree too, where it is
    /// dormant. The read side of sidebar.flagged-layout.</summary>
    [JsonPropertyName("sidebarFlaggedLayout")]
    public string? SidebarFlaggedLayout { get; init; }

    /// <summary>The window's saved flagged order as session ids, the flat and plain rows' order and
    /// the read side of session.flag move; omitted when nothing is flagged.</summary>
    [JsonPropertyName("flaggedOrder")]
    public string[]? FlaggedOrder { get; init; }

    /// <summary>Where a clicked web link opens (browser | overlay | overlay95 | overlay75 | overlay50).
    /// App-wide, so every window's tree reports the same value. The read side of browser.links.</summary>
    [JsonPropertyName("linkOpenMode")]
    public string? LinkOpenMode { get; init; }

    /// <summary>Whether the sidebar focus filter is applied (live). Reported even when false; the
    /// marked set itself is each workspace node's focused flag. Read side of workspace.filter.</summary>
    [JsonPropertyName("workspaceFilter")]
    public bool? WorkspaceFilter { get; init; }

    /// <summary>Whether the projected window's quick terminal is visible (live).</summary>
    [JsonPropertyName("quickVisible")]
    public bool? QuickVisible { get; init; }

    /// <summary>The control id of the zoomed surface (surface:&lt;session-id&gt;:&lt;kind&gt; or quick);
    /// null when nothing is zoomed.</summary>
    [JsonPropertyName("zoomedSurface")]
    public string? ZoomedSurface { get; init; }

    /// <summary>Pane refs (&lt;uuid&gt;:left|right, grid order) of the open dashboard's cells.</summary>
    [JsonPropertyName("dashboardMembers")]
    public string[]? DashboardMembers { get; init; }

    /// <summary>Pane ref of the dashboard's highlighted cell.</summary>
    [JsonPropertyName("dashboardHighlighted")]
    public string? DashboardHighlighted { get; init; }

    /// <summary>Absolute font size applied to dashboard cells; null when closed or untouched.</summary>
    [JsonPropertyName("dashboardFontSize")]
    public double? DashboardFontSize { get; init; }

    /// <summary>The dashboard's font mode: auto | fixed | untouched; null when no dashboard is open.</summary>
    [JsonPropertyName("dashboardFontMode")]
    public string? DashboardFontMode { get; init; }

    /// <summary>The pending pick id of the projected window; null when none.</summary>
    [JsonPropertyName("pickPending")]
    public string? PickPending { get; init; }

    /// <summary>The pending GUI question id of the projected window; null when none.</summary>
    [JsonPropertyName("askPending")]
    public string? AskPending { get; init; }
}

/// <summary>
/// An open window's on-screen frame, in the SAME coordinate system window.move/window.resize accept:
/// x/y are the top-left relative to display's top-left (y down), width/height in points, display the
/// index into the screen list.
/// </summary>
public sealed record ControlWindowFrame
{
    [JsonPropertyName("x")]
    public int X { get; init; }

    [JsonPropertyName("y")]
    public int Y { get; init; }

    [JsonPropertyName("width")]
    public int Width { get; init; }

    [JsonPropertyName("height")]
    public int Height { get; init; }

    [JsonPropertyName("display")]
    public int Display { get; init; }
}

/// <summary>A window as projected into the window.list response.</summary>
public sealed record ControlWindowNode
{
    [JsonPropertyName("id")]
    public required string Id { get; init; }

    [JsonPropertyName("name")]
    public required string Name { get; init; }

    /// <summary>Whether its on-screen window is up.</summary>
    [JsonPropertyName("open")]
    public bool Open { get; init; }

    /// <summary>Whether it is the frontmost window.</summary>
    [JsonPropertyName("active")]
    public bool Active { get; init; }

    /// <summary>Auto-follow-blocked timeout in ms; null when disabled.</summary>
    [JsonPropertyName("autoFollowMs")]
    public int? AutoFollowMs { get; init; }

    /// <summary>Sidebar visibility; null for a closed window with no live store.</summary>
    [JsonPropertyName("sidebarVisible")]
    public bool? SidebarVisible { get; init; }

    /// <summary>The current on-screen frame; null for a closed window.</summary>
    [JsonPropertyName("geometry")]
    public ControlWindowFrame? Geometry { get; init; }

    /// <summary>Native fullscreen state; null for a closed window.</summary>
    [JsonPropertyName("fullscreen")]
    public bool? Fullscreen { get; init; }

    /// <summary>Zoomed (maximized-to-screen) state; null for a closed window.</summary>
    [JsonPropertyName("zoomed")]
    public bool? Zoomed { get; init; }

    /// <summary>Minimized state; null for a closed window.</summary>
    [JsonPropertyName("minimized")]
    public bool? Minimized { get; init; }
}
