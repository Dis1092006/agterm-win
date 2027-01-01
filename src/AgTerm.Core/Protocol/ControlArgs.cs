using System.Text.Json.Serialization;

namespace AgTerm.Core.Protocol;

/// <summary>
/// A bag of optional command parameters. Each command reads only the fields it needs; the rest stay
/// null and are omitted from the JSON, keeping the wire form compact. Property declaration order
/// matches the Swift struct so the encoded field order is identical.
/// </summary>
public sealed record ControlArgs
{
    /// <summary>New name for workspace.new/rename, session.rename; initial session name for
    /// session.new; theme name for theme.set.</summary>
    [JsonPropertyName("name")]
    public string? Name { get; init; }

    /// <summary>Working directory for session.new.</summary>
    [JsonPropertyName("cwd")]
    public string? Cwd { get; init; }

    /// <summary>Ordered session targets for batch-capable commands (session.close, session.move);
    /// also the explicit pane ids for dashboard.</summary>
    [JsonPropertyName("targets")]
    public string[]? Targets { get; init; }

    /// <summary>For session.close: soft-close with the undo grace window instead of closing at once.</summary>
    [JsonPropertyName("undoable")]
    public bool? Undoable { get; init; }

    /// <summary>The companion ids session.close.checked expects; required there, an empty array meaning
    /// none.</summary>
    [JsonPropertyName("expectCompanions")]
    public string[]? ExpectCompanions { get; init; }

    /// <summary>Target workspace (id / unique prefix / "active") for session.new and session.move.</summary>
    [JsonPropertyName("workspace")]
    public string? Workspace { get; init; }

    /// <summary>Target workspace BY NAME for session.new (mutually exclusive with workspace).</summary>
    [JsonPropertyName("workspaceName")]
    public string? WorkspaceName { get; init; }

    /// <summary>With workspaceName: create the named workspace when none exists (reuse-or-create).</summary>
    [JsonPropertyName("createWorkspace")]
    public bool? CreateWorkspace { get; init; }

    /// <summary>For workspace.new: create the workspace already collapsed in the sidebar.</summary>
    [JsonPropertyName("collapsed")]
    public bool? Collapsed { get; init; }

    /// <summary>The tint color for session.tint / workspace.tint set, and the creation tint of
    /// session.new / workspace.new.</summary>
    [JsonPropertyName("tint")]
    public string? Tint { get; init; }

    /// <summary>Which parts the tint colors (icon, name); absent keeps the row's parts on a set and
    /// means the icon at creation.</summary>
    [JsonPropertyName("tintOn")]
    public string[]? TintOn { get; init; }

    /// <summary>For window.new: minimize the window once it is created.</summary>
    [JsonPropertyName("minimized")]
    public bool? Minimized { get; init; }

    /// <summary>For session.new: create in the background without selecting or focusing.</summary>
    [JsonPropertyName("noSelect")]
    public bool? NoSelect { get; init; }

    /// <summary>Text to inject for session.type / quick.type; the search needle for session.search.</summary>
    [JsonPropertyName("text")]
    public string? Text { get; init; }

    /// <summary>Whether session.type may select a never-shown session to realize its surface.</summary>
    [JsonPropertyName("select")]
    public bool? Select { get; init; }

    /// <summary>Mode for the mode-bearing commands (session.split on|off|toggle, session.flag
    /// on|off|toggle|clear, sidebar.mode tree|flagged|toggle, session.background image|text|color|clear,
    /// session.restore set|none|clear, ...).</summary>
    [JsonPropertyName("mode")]
    public string? Mode { get; init; }

    /// <summary>The split's divider direction for session.split: vertical (left/right panes) or
    /// horizontal (top/bottom panes). Absent keeps the session's current axis.</summary>
    [JsonPropertyName("axis")]
    public string? Axis { get; init; }

    /// <summary>The image file path for session.background mode image (PNG or JPEG).</summary>
    [JsonPropertyName("path")]
    public string? Path { get; init; }

    /// <summary>#rrggbb color: watermark text tint / solid background / overlay background /
    /// per-call status glyph tint / HUD panel background (session.hud.open; update validates and
    /// ignores it).</summary>
    [JsonPropertyName("color")]
    public string? Color { get; init; }

    /// <summary>session.hud.open/update text color (#rrggbb); null = the terminal foreground.</summary>
    [JsonPropertyName("textColor")]
    public string? TextColor { get; init; }

    /// <summary>Per-call glyph silhouette for session.status
    /// (circle|square|triangle|diamond|capsule|star).</summary>
    [JsonPropertyName("shape")]
    public string? Shape { get; init; }

    /// <summary>Watermark opacity 0..1 for session.background (image + text); null = engine 1.0.</summary>
    [JsonPropertyName("opacity")]
    public double? Opacity { get; init; }

    /// <summary>Watermark fit (contain|cover|stretch|none); null = contain.</summary>
    [JsonPropertyName("fit")]
    public string? Fit { get; init; }

    /// <summary>Watermark position (center + 8 anchors); null = center. Also the
    /// session.hud.open/update anchor, which also takes top and bottom.</summary>
    [JsonPropertyName("position")]
    public string? Position { get; init; }

    /// <summary>Watermark tiling flag; null = false.</summary>
    [JsonPropertyName("repeats")]
    public bool? Repeats { get; init; }

    /// <summary>Pane selector: session.focus left|right|other; session.text/type/status/restore
    /// pane addressing; the ask and session.hud anchor pane.</summary>
    [JsonPropertyName("pane")]
    public string? Pane { get; init; }

    /// <summary>A surface's stable spawn token for session.status/session.restore/session.restart --pane-id; when it
    /// resolves it overrides the stale role pane.</summary>
    [JsonPropertyName("paneID")]
    public string? PaneId { get; init; }

    /// <summary>Absolute left-pane split fraction (0..1) for session.resize; clamped server-side.
    /// Mutually exclusive with ratioDelta.</summary>
    [JsonPropertyName("ratio")]
    public double? Ratio { get; init; }

    /// <summary>Signed relative divider nudge for session.resize (positive grows the left pane).
    /// Mutually exclusive with ratio.</summary>
    [JsonPropertyName("ratioDelta")]
    public double? RatioDelta { get; init; }

    /// <summary>For session.text / quick.text: read the full screen + scrollback.</summary>
    [JsonPropertyName("all")]
    public bool? All { get; init; }

    /// <summary>For session.text / quick.text: keep only the last N lines.</summary>
    [JsonPropertyName("lines")]
    public int? Lines { get; init; }

    /// <summary>Direction for session.go (next|prev|first|last|*-attention), reorder for
    /// session.move / workspace.move (up|down|top|bottom), and session.search (next|prev|close).</summary>
    [JsonPropertyName("to")]
    public string? To { get; init; }

    /// <summary>Anchor session to place right AFTER (placement form of session.new / session.move).</summary>
    [JsonPropertyName("after")]
    public string? After { get; init; }

    /// <summary>Anchor session to place right BEFORE, the mirror of after.</summary>
    [JsonPropertyName("before")]
    public string? Before { get; init; }

    /// <summary>App-run UUID paired with after for events.read; both omitted = bootstrap read.</summary>
    [JsonPropertyName("run")]
    public string? Run { get; init; }

    /// <summary>Raw event-kind filters for events.read; validated in the dispatcher so unknown future
    /// kinds produce a normal control error, not a decode failure.</summary>
    [JsonPropertyName("kinds")]
    public string[]? Kinds { get; init; }

    /// <summary>Maximum matching events returned by events.read; null = dispatcher default.</summary>
    [JsonPropertyName("limit")]
    public int? Limit { get; init; }

    /// <summary>Desktop-notification title for notify (defaults to the target session's name); the dialog title for ask.open.</summary>
    [JsonPropertyName("title")]
    public string? Title { get; init; }

    /// <summary>Desktop-notification body for notify (required by the dispatcher).</summary>
    [JsonPropertyName("body")]
    public string? Body { get; init; }

    /// <summary>The program for session.overlay.open / session.new --command; also the shell line
    /// session.restore pins (mode set) or session.restart runs.</summary>
    [JsonPropertyName("command")]
    public string? Command { get; init; }

    /// <summary>Keep the surface open after the command exits (session.overlay.open --wait,
    /// session.new --command --wait).</summary>
    [JsonPropertyName("wait")]
    public bool? Wait { get; init; }

    /// <summary>Floating overlay size (1..100 percent) for session.overlay.open/resize; the HUD
    /// width override for session.hud.open/update.</summary>
    [JsonPropertyName("sizePercent")]
    public int? SizePercent { get; init; }

    /// <summary>For session.overlay.resize: back to the full-pane overlay. Mutually exclusive with
    /// sizePercent.</summary>
    [JsonPropertyName("full")]
    public bool? Full { get; init; }

    /// <summary>For session.overlay.open and session.scratch: select the target after opening (default = background).</summary>
    [JsonPropertyName("follow")]
    public bool? Follow { get; init; }

    /// <summary>ask.open text under the title; the headline for session.hud.open/update.</summary>
    [JsonPropertyName("message")]
    public string? Message { get; init; }

    /// <summary>session.hud.open/update dim block under the message.</summary>
    [JsonPropertyName("detail")]
    public string? Detail { get; init; }

    /// <summary>session.hud.open/update spinner style (bar|braille|circle|blocks|dot), or none for a
    /// static panel; null = static.</summary>
    [JsonPropertyName("spinner")]
    public string? Spinner { get; init; }

    /// <summary>session.hud.open/update auto-hide in seconds (0...86400); null or 0 = the panel stays.</summary>
    [JsonPropertyName("hideAfter")]
    public double? HideAfter { get; init; }

    /// <summary>session.hud.open/update: render the message as markdown; null = plain.</summary>
    [JsonPropertyName("markdown")]
    public bool? Markdown { get; init; }

    /// <summary>session.hud.open/update: flush against the edge or corner position names; null = false.</summary>
    [JsonPropertyName("sticky")]
    public bool? Sticky { get; init; }

    /// <summary>session.hud.open/update: false drops the border, rounding and blank rows; null = true.</summary>
    [JsonPropertyName("frame")]
    public bool? Frame { get; init; }

    /// <summary>pick.open choices. An empty array is sent as [] (an itemless prompt with allowCustom).</summary>
    [JsonPropertyName("items")]
    public ControlPickItem[]? Items { get; init; }

    /// <summary>pick.open placeholder of the query field.</summary>
    [JsonPropertyName("prompt")]
    public string? Prompt { get; init; }

    /// <summary>pick.open initial text of the query field.</summary>
    [JsonPropertyName("query")]
    public string? Query { get; init; }

    /// <summary>pick.open: accept an unmatched non-blank query as a custom answer.</summary>
    [JsonPropertyName("allowCustom")]
    public bool? AllowCustom { get; init; }

    /// <summary>pick.open item id highlighted on open (CLI --select). Its own field because select is
    /// session.type's Bool.</summary>
    [JsonPropertyName("selection")]
    public string? Selection { get; init; }

    /// <summary>ask.open choices in caller order (1...6).</summary>
    [JsonPropertyName("buttons")]
    public ControlAskButton[]? Buttons { get; init; }

    /// <summary>ask.open button id highlighted on open.</summary>
    [JsonPropertyName("defaultButton")]
    public string? DefaultButton { get; init; }

    /// <summary>ask.open style: terminal (default) or gui.</summary>
    [JsonPropertyName("style")]
    public string? Style { get; init; }

    /// <summary>ask.open button block alignment: left, center or right (default).</summary>
    [JsonPropertyName("align")]
    public string? Align { get; init; }

    /// <summary>ask.open button id drawn as destructive.</summary>
    [JsonPropertyName("destructiveButton")]
    public string? DestructiveButton { get; init; }

    /// <summary>ask.open button id that ends the dialog like Esc, returning escaped with no payload.</summary>
    [JsonPropertyName("cancelButton")]
    public string? CancelButton { get; init; }

    /// <summary>ask.open text field mode: line or multiline.</summary>
    [JsonPropertyName("input")]
    public string? Input { get; init; }

    /// <summary>ask.open hint shown while the input field is empty.</summary>
    [JsonPropertyName("placeholder")]
    public string? Placeholder { get; init; }

    /// <summary>ask.open list items, shown as radio buttons or, with multiple, checkboxes (1...50).</summary>
    [JsonPropertyName("choices")]
    public ControlAskChoice[]? Choices { get; init; }

    /// <summary>ask.open makes the choices checkboxes instead of radio buttons.</summary>
    [JsonPropertyName("multiple")]
    public bool? Multiple { get; init; }

    /// <summary>ask.open choice ids selected on open; a radio list takes at most one.</summary>
    [JsonPropertyName("checked")]
    public string[]? Checked { get; init; }

    /// <summary>ask.open placeholder of a free-form row after the choices; its text answers as text.</summary>
    [JsonPropertyName("other")]
    public string? Other { get; init; }

    /// <summary>Target window (id / prefix / "active" = frontmost) for session/workspace/tree/font
    /// commands.</summary>
    [JsonPropertyName("window")]
    public string? Window { get; init; }

    /// <summary>window.resize width in points, ask.open panel width as an integer percent of the anchor
    /// (10...100), or a floating overlay's content width in points for session.overlay.open/resize.</summary>
    [JsonPropertyName("width")]
    public int? Width { get; init; }

    /// <summary>New window frame height in points for window.resize, or a floating overlay's content
    /// height in points for session.overlay.open/resize.</summary>
    [JsonPropertyName("height")]
    public int? Height { get; init; }

    /// <summary>Sidebar width in points for sidebar.width; the host clamps it to 160...560.</summary>
    [JsonPropertyName("sidebarWidth")]
    public double? SidebarWidth { get; init; }

    /// <summary>New window top-left x for window.move, relative to the target display's top-left.</summary>
    [JsonPropertyName("x")]
    public int? X { get; init; }

    /// <summary>New window top-left y for window.move (measured down from the display's top edge).</summary>
    [JsonPropertyName("y")]
    public int? Y { get; init; }

    /// <summary>Target display index for window.move; null = the window's current display.</summary>
    [JsonPropertyName("display")]
    public int? Display { get; init; }

    /// <summary>Agent state for session.status (idle|active|completed|blocked).</summary>
    [JsonPropertyName("status")]
    public string? Status { get; init; }

    /// <summary>Whether the session.status indicator pulses for attention.</summary>
    [JsonPropertyName("blink")]
    public bool? Blink { get; init; }

    /// <summary>Whether the session.status indicator resets to idle once the session is visited.</summary>
    [JsonPropertyName("autoReset")]
    public bool? AutoReset { get; init; }

    /// <summary>One-shot sound when session.status is set: default/beep = system alert, other =
    /// a named system sound; unknown name errors without changing the status.</summary>
    [JsonPropertyName("sound")]
    public string? Sound { get; init; }

    /// <summary>The light/single theme slot for theme.set (alias of name; both at once is an error).</summary>
    [JsonPropertyName("light")]
    public string? Light { get; init; }

    /// <summary>The dark theme slot for theme.set; its presence enables appearance tracking,
    /// the reserved "none" clears it.</summary>
    [JsonPropertyName("dark")]
    public string? Dark { get; init; }

    /// <summary>Whether dashboard closes the open dashboard (mutually exclusive with everything else).</summary>
    [JsonPropertyName("close")]
    public bool? Close { get; init; }

    /// <summary>Absolute dashboard cell font size in points; must be positive. Mutually exclusive
    /// with autoSize. Also the HUD panel's point size for session.hud.open (6...72).</summary>
    [JsonPropertyName("fontSize")]
    public double? FontSize { get; init; }

    /// <summary>Size dashboard cells relative to the default font, shrinking as the grid grows.
    /// Mutually exclusive with fontSize.</summary>
    [JsonPropertyName("autoSize")]
    public bool? AutoSize { get; init; }

    /// <summary>Populate the dashboard from the window's MRU sessions instead of explicit ids.</summary>
    [JsonPropertyName("mru")]
    public bool? Mru { get; init; }

    /// <summary>session.overlay.open: the absolute path of a local HTML file to show instead of a command.</summary>
    [JsonPropertyName("html")]
    public string? Html { get; init; }

    /// <summary>session.overlay.reload: reload the page shown now rather than the one the overlay opened with.</summary>
    [JsonPropertyName("current")]
    public bool? Current { get; init; }

    /// <summary>session.overlay.open: give a page its navigation buttons.</summary>
    [JsonPropertyName("navigation")]
    public bool? Navigation { get; init; }

    /// <summary>session.overlay.open: an absolute http or https URL to show instead of a command.</summary>
    [JsonPropertyName("url")]
    public string? Url { get; init; }

    /// <summary>session.overlay.open: let a page run its own JavaScript (the CLI flag is --js).</summary>
    [JsonPropertyName("javascript")]
    public bool? Javascript { get; init; }

    /// <summary>session.overlay.open: show an --html page, or a --url page on a loopback host,
    /// without agterm's strip (upstream #678, #750).</summary>
    [JsonPropertyName("chromeless")]
    public bool? Chromeless { get; init; }

    /// <summary>session.overlay.open: open a --url page on the saved browser store instead of an
    /// in-memory one (upstream #689).</summary>
    [JsonPropertyName("persistent")]
    public bool? Persistent { get; init; }

    /// <summary>session.overlay.open: let a --url page leave its first origin for any http or https
    /// site (upstream #708).</summary>
    [JsonPropertyName("browse")]
    public bool? Browse { get; init; }

    /// <summary>session.overlay.open: an absolute path of a png, jpg, gif or webp picture to show
    /// instead of a command (upstream #844).</summary>
    [JsonPropertyName("image")]
    public string? Image { get; init; }

    /// <summary>session.overlay.open: an absolute path of a .md or .markdown file to show rendered
    /// instead of a command (upstream #866).</summary>
    [JsonPropertyName("markdownFile")]
    public string? MarkdownFile { get; init; }

    /// <summary>ask.open initial text of the input field; session.overlay.submit the answer handed back
    /// to the page's caller, empty included.</summary>
    [JsonPropertyName("value")]
    public string? Value { get; init; }

    /// <summary>session.overlay.result: the id of the HTML page whose outcome to read, as
    /// session.overlay.open --html returned it.</summary>
    [JsonPropertyName("page")]
    public string? Page { get; init; }

    /// <summary>The SESSION:PANE addresses msg.send --to names; the scalar to keeps its navigation meaning.</summary>
    [JsonPropertyName("recipients")]
    public string[]? Recipients { get; init; }

    /// <summary>The SESSION:PANE-ID the caller acts as on msg.*.</summary>
    [JsonPropertyName("identity")]
    public string? Identity { get; init; }

    /// <summary>Makes msg.read remove the batch it returns.</summary>
    [JsonPropertyName("ack")]
    public bool? Ack { get; init; }

    /// <summary>The message ids msg.ack removes.</summary>
    [JsonPropertyName("ids")]
    public string[]? Ids { get; init; }
}
