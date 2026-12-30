using System.Text.Json.Serialization;

namespace AgTerm.Core.Model;

/// <summary>
/// User-facing appearance settings, persisted independently of the workspace tree (spec §8; port
/// of agtermCore AppSettings.swift, field list pinned by parity/surface.json#settings).
///
/// Every field is optional: null means "use the engine default", and a settings file written
/// before a field existed still decodes — that optionality IS the forward-compat mechanism, so
/// there is no version field (a version bump would only add a discard-on-mismatch path that wipes
/// the user's settings). Raw-string enum fields (toolbarMode, dockBounce, the status shapes,
/// newSessionDirectory, autoFollowAttention, hidden/shownInterfaceElements) decode tolerantly: an
/// unknown future value resolves to the default at the effective* read point instead of failing
/// the whole decode.
/// </summary>
public sealed record AppSettings
{
    /// <summary>The app's out-of-the-box theme — seeded by SettingsStore.Load() on a fresh install
    /// (no saved settings). Distinct from Theme == null, which means the engine's built-in default.</summary>
    public const string DefaultTheme = "agterm";

    public const int DefaultInactivePaneMuteStrength = 5;
    public const int DefaultSidebarBackgroundShift = 5;
    public const double DefaultSidebarFontSize = 13;
    public const double SidebarFontSizeMin = 9;
    public const double SidebarFontSizeMax = 20;
    /// <summary>The Windows body text size; upstream's default is 13, the macOS one.</summary>
    public const double DefaultInterfaceFontSize = 14;
    public const double InterfaceFontSizeMin = 9;
    public const double InterfaceFontSizeMax = 20;

    /// <summary>The built-in status glyph tints: active = muted lavender-grey; blocked/completed
    /// pin the macOS systemOrange/systemGreen light-appearance values (the Windows port has no
    /// dynamic system colors — documented adaptation).</summary>
    public const string DefaultActiveStatusColorHex = "#DBD9E6";
    public const string DefaultBlockedStatusColorHex = "#FF9500";
    public const string DefaultCompletedStatusColorHex = "#28CD41";

    [JsonPropertyName("fontFamily")] public string? FontFamily { get; init; }
    [JsonPropertyName("fontSize")] public double? FontSize { get; init; }
    [JsonPropertyName("theme")] public string? Theme { get; init; }
    [JsonPropertyName("darkTheme")] public string? DarkTheme { get; init; }
    [JsonPropertyName("followSystemAppearance")] public bool? FollowSystemAppearance { get; init; }
    [JsonPropertyName("backgroundOpacity")] public double? BackgroundOpacity { get; init; }
    [JsonPropertyName("backgroundBlur")] public int? BackgroundBlur { get; init; }
    /// <summary>Keeps the window's opacity while Windows Transparency effects are off; absent follows Windows.</summary>
    [JsonPropertyName("ignoreReduceTransparency")] public bool? IgnoreReduceTransparency { get; init; }
    [JsonPropertyName("notificationsEnabled")] public bool? NotificationsEnabled { get; init; }
    [JsonPropertyName("notificationBadgeEnabled")] public bool? NotificationBadgeEnabled { get; init; }
    [JsonPropertyName("toolbarMode")] public string? ToolbarMode { get; init; }
    [JsonPropertyName("compactToolbar")] public bool? CompactToolbar { get; init; }
    [JsonPropertyName("activeStatusColorHex")] public string? ActiveStatusColorHex { get; init; }
    [JsonPropertyName("blockedStatusColorHex")] public string? BlockedStatusColorHex { get; init; }
    [JsonPropertyName("completedStatusColorHex")] public string? CompletedStatusColorHex { get; init; }
    [JsonPropertyName("activeStatusShape")] public string? ActiveStatusShape { get; init; }
    [JsonPropertyName("blockedStatusShape")] public string? BlockedStatusShape { get; init; }
    [JsonPropertyName("completedStatusShape")] public string? CompletedStatusShape { get; init; }
    [JsonPropertyName("configDirectory")] public string? ConfigDirectory { get; init; }
    [JsonPropertyName("mouseScrollMultiplier")] public double? MouseScrollMultiplier { get; init; }
    [JsonPropertyName("inactivePaneMuteStrength")] public int? InactivePaneMuteStrength { get; init; }
    [JsonPropertyName("sidebarBackgroundShift")] public int? SidebarBackgroundShift { get; init; }
    [JsonPropertyName("restoreRunningCommand")] public bool? RestoreRunningCommand { get; init; }
    [JsonPropertyName("inheritGlobalGhosttyConfig")] public bool? InheritGlobalGhosttyConfig { get; init; }
    [JsonPropertyName("attentionButtonEnabled")] public bool? AttentionButtonEnabled { get; init; }
    [JsonPropertyName("dockBounce")] public string? DockBounce { get; init; }
    [JsonPropertyName("notificationSoundName")] public string? NotificationSoundName { get; init; }
    [JsonPropertyName("blockedStatusSoundName")] public string? BlockedStatusSoundName { get; init; }
    [JsonPropertyName("statusReset")] public string? StatusReset { get; init; }
    [JsonPropertyName("rightClickPaste")] public bool? RightClickPaste { get; init; }
    [JsonPropertyName("newSessionDirectory")] public string? NewSessionDirectory { get; init; }
    [JsonPropertyName("newSessionCustomDirectory")] public string? NewSessionCustomDirectory { get; init; }
    /// <summary>Where New Session puts the session in its workspace: "end" or "afterCurrent"; null means the
    /// end. Resolved by NewSessionsGoAfterCurrent.</summary>
    [JsonPropertyName("newSessionPlacement")] public string? NewSessionPlacement { get; init; }
    [JsonPropertyName("confirmCloseSession")] public bool? ConfirmCloseSession { get; init; }
    /// <summary>Whether the quit action asks first; null means on.</summary>
    [JsonPropertyName("confirmQuit")] public bool? ConfirmQuit { get; init; }
    /// <summary>Whether the welcome of the first launch was shown on this state directory. It has no Settings row.</summary>
    [JsonPropertyName("welcomeShown")] public bool? WelcomeShown { get; init; }
    [JsonPropertyName("closeGraceUndoEnabled")] public bool? CloseGraceUndoEnabled { get; init; }
    [JsonPropertyName("autoFollowAttention")] public string? AutoFollowAttention { get; init; }
    [JsonPropertyName("autoFollowStayOnActive")] public bool? AutoFollowStayOnActive { get; init; }
    [JsonPropertyName("attentionIncludesActive")] public bool? AttentionIncludesActive { get; init; }
    [JsonPropertyName("attentionNavigationAcrossWindows")] public bool? AttentionNavigationAcrossWindows { get; init; }
    [JsonPropertyName("sidebarFontSize")] public double? SidebarFontSize { get; init; }
    /// <summary>The text size of the palettes, the session switcher and the title bar menus. Resolved by
    /// EffectiveInterfaceFontSize.</summary>
    [JsonPropertyName("interfaceFontSize")] public double? InterfaceFontSize { get; init; }
    /// <summary>The raw CursorStyle; null means block. Resolved by EffectiveCursorStyle.</summary>
    [JsonPropertyName("cursorStyle")] public string? CursorStyle { get; init; }
    /// <summary>Whether the cursor blinks. Null blinks and lets a program change it with DEC mode 12; a set value
    /// makes the terminal ignore that mode. DECSCUSR works in every case.</summary>
    [JsonPropertyName("cursorBlink")] public bool? CursorBlink { get; init; }
    [JsonPropertyName("hiddenInterfaceElements")] public IReadOnlyList<string>? HiddenInterfaceElements { get; init; }
    [JsonPropertyName("shownInterfaceElements")] public IReadOnlyList<string>? ShownInterfaceElements { get; init; }
    [JsonPropertyName("autoHideSidebarInactiveWindows")] public bool? AutoHideSidebarInactiveWindows { get; init; }
    /// <summary>The raw SessionInfoDisplay for the sidebar info line; null means always. Resolved by
    /// EffectiveSessionInfoDisplay.</summary>
    [JsonPropertyName("sessionInfoDisplay")] public string? SessionInfoDisplay { get; init; }
    /// <summary>The raw FlaggedViewLayout for the flagged sidebar view; null means flat. Resolved by
    /// EffectiveFlaggedViewLayout.</summary>
    [JsonPropertyName("flaggedViewLayout")] public string? FlaggedViewLayout { get; init; }
    /// <summary>The raw LinkOpenMode for a clicked web link; null means browser. Resolved by
    /// EffectiveLinkOpenMode.</summary>
    [JsonPropertyName("linkOpenMode")] public string? LinkOpenMode { get; init; }
    /// <summary>Whether a click on a workspace row folds it; null means off (upstream: on). The chevron and the keyboard
    /// fold it either way.</summary>
    [JsonPropertyName("workspaceRowClickExpands")] public bool? WorkspaceRowClickExpands { get; init; }
    /// <summary>The quick terminal's share of its screen in percent; null means the built-in size. Resolved
    /// by EffectiveQuickTerminalSizePercent.</summary>
    [JsonPropertyName("quickTerminalSizePercent")] public int? QuickTerminalSizePercent { get; init; }
    /// <summary>The page zoom every HTML overlay shares; null means actual size. Resolved by
    /// EffectiveHtmlOverlayZoom; it has no Settings row, the font keys and commands over a page step it.</summary>
    [JsonPropertyName("htmlOverlayZoom"), JsonConverter(typeof(Protocol.FiniteDoubleConverter))]
    public double? HtmlOverlayZoom { get; init; }
    // Windows-only (parity/windows-only.json): "row" or "label"; absent or unknown means off
    [JsonPropertyName("sidebarThemeStyle")] public string? SidebarThemeStyle { get; init; }

    /// <summary>Windows-only (not in the upstream surface): re-render each main/split pane's saved
    /// output after a relaunch. Absent means on; see docs/PLATFORM-NOTES.md.</summary>
    [JsonPropertyName("restoreScrollback")] public bool? RestoreScrollback { get; init; }
    // Windows-only: absent keeps the theme brush rather than choosing a numeric default.
    [JsonPropertyName("overlayOpacity"), JsonConverter(typeof(Protocol.FiniteDoubleConverter))]
    public double? OverlayOpacity { get; init; }
    /// <summary>Windows-only: whether a shell pane closes when its shell exits, "always", "graceful"
    /// (on exit code 0 only) or "never". Absent means graceful; see docs/PLATFORM-NOTES.md.</summary>
    [JsonPropertyName("closeOnShellExit")] public string? CloseOnShellExit { get; init; }
    /// <summary>Windows-only: where a mouse selection is copied, "selection", "clipboard" or "off".
    /// Absent or unknown means selection; see docs/PLATFORM-NOTES.md.</summary>
    [JsonPropertyName("copyOnSelect"), JsonConverter(typeof(CopyOnSelectConverter))]
    public string? CopyOnSelect { get; init; }
    /// <summary>Windows-only: install hooks in Claude Code, Copilot CLI and Codex that pin each agent
    /// session's resume command on its pane. Absent means off; see docs/PLATFORM-NOTES.md.</summary>
    [JsonPropertyName("resumeAgentSessions")] public bool? ResumeAgentSessions { get; init; }

    /// <summary>Windows-only: the two Windows keyboard layout identifiers (KLIDs) the layout
    /// conversion switches between, for example ["00000409","00000419"]. Absent means automatic;
    /// see docs/PLATFORM-NOTES.md.</summary>
    [JsonPropertyName("layoutConversionPair"), JsonConverter(typeof(LayoutConversionPairConverter))]
    public IReadOnlyList<string>? LayoutConversionPair { get; init; }

    /// <summary>The Windows keyboard layout identifier (KLID) held while a terminal has the keyboard. Absent means
    /// off. Upstream stores a macOS input source id; see docs/PLATFORM-NOTES.md.</summary>
    [JsonPropertyName("terminalInputSource")] public string? TerminalInputSource { get; init; }

    [JsonIgnore] public bool EffectiveResumeAgentSessions => ResumeAgentSessions == true;

    [JsonIgnore] public bool EffectiveRestoreScrollback => RestoreScrollback ?? true;

    [JsonIgnore] public bool EffectiveAttentionIncludesActive => AttentionIncludesActive == true;

    [JsonIgnore] public bool EffectiveAttentionNavigationAcrossWindows => AttentionNavigationAcrossWindows == true;

    /// <summary>The explicit sessionInfoDisplay when it is a known raw value, else always.</summary>
    // Model. qualifies the enum: inside this record the string property of the same name hides it
    [JsonIgnore] public Model.SessionInfoDisplay EffectiveSessionInfoDisplay =>
        SessionInfoDisplays.FromRaw(SessionInfoDisplay) ?? Model.SessionInfoDisplay.Always;

    /// <summary>The explicit flaggedViewLayout when it is a known raw value, else flat.</summary>
    [JsonIgnore] public Model.FlaggedViewLayout EffectiveFlaggedViewLayout =>
        FlaggedViewLayouts.FromRaw(FlaggedViewLayout) ?? Model.FlaggedViewLayout.Flat;

    /// <summary>The explicit linkOpenMode when it is a known raw value, else browser.</summary>
    [JsonIgnore] public Model.LinkOpenMode EffectiveLinkOpenMode =>
        LinkOpenModes.FromRaw(LinkOpenMode) ?? Model.LinkOpenMode.Browser;

    /// <summary>The explicit cursorStyle when it is a known raw value, else block.</summary>
    [JsonIgnore] public Model.CursorStyle EffectiveCursorStyle =>
        CursorStyles.FromRaw(CursorStyle) ?? Model.CursorStyle.Block;

    [JsonIgnore] public double EffectiveInterfaceFontSize =>
        ClampInterfaceFontSize(InterfaceFontSize ?? DefaultInterfaceFontSize);

    /// <summary>Only the exact raw value "afterCurrent" moves new sessions from the end.</summary>
    [JsonIgnore] public bool NewSessionsGoAfterCurrent => NewSessionPlacement == "afterCurrent";

    [JsonIgnore] public bool EffectiveWorkspaceRowClickExpands => WorkspaceRowClickExpands ?? false;

    /// <summary>The sizes the Settings picker offers, as upstream.</summary>
    public static IReadOnlyList<int> QuickTerminalSizePercentChoices { get; } = [40, 50, 60, 70, 80, 90];

    /// <summary>The explicit quickTerminalSizePercent when it is one of the choices, else null.</summary>
    [JsonIgnore] public int? EffectiveQuickTerminalSizePercent =>
        QuickTerminalSizePercent is { } percent && QuickTerminalSizePercentChoices.Contains(percent) ? percent : null;

    [JsonIgnore] public double EffectiveHtmlOverlayZoom => HtmlZoom.Resolve(HtmlOverlayZoom);

    /// <summary>These settings with the page zoom moved by a font binding action, actual size stored as
    /// absent; null for an action that is not a font action.</summary>
    public AppSettings? SteppingHtmlOverlayZoom(string action) =>
        HtmlZoom.Applying(action, EffectiveHtmlOverlayZoom) is { } zoom
            ? this with { HtmlOverlayZoom = zoom == 1 ? null : zoom }
            : null;

    /// <summary>A value is matched exactly, like upstream's enum decode of other settings.</summary>
    public CopyOnSelectMode EffectiveCopyOnSelect() => CopyOnSelect switch
    {
        "clipboard" => CopyOnSelectMode.Clipboard,
        "off" => CopyOnSelectMode.Off,
        _ => CopyOnSelectMode.Selection,
    };

    /// <summary>The configured pair when it is two different KLIDs, else null (automatic). Whether
    /// the layouts are installed is the chooser's call. Identifiers compare ignoring case, as there.</summary>
    public IReadOnlyList<string>? EffectiveLayoutConversionPair() =>
        LayoutConversionPair is [{ } first, { } second] && IsKlid(first) && IsKlid(second)
            && !string.Equals(first, second, StringComparison.OrdinalIgnoreCase)
            ? [first, second]
            : null;

    private static bool IsKlid(string value) => value.Length == 8 && value.All(char.IsAsciiHexDigit);

    public bool TaskbarFlashEnabled() => DockBounce is "once" or "untilFocused";

    public double? AutoFollowTimeout() => AutoFollowAttention switch
    {
        "s5" => 5,
        "s10" => 10,
        "s30" => 30,
        "s60" => 60,
        "m5" => 300,
        _ => null,
    };

    /// <summary>Windows keeps its title bar for hidden mode. Unknown values retain the upstream
    /// legacy fallback; an explicit hidden value always runs as compact.</summary>
    public Model.ToolbarMode EffectiveToolbarMode() => ToolbarMode switch
    {
        "normal" => Model.ToolbarMode.Normal,
        "compact" or "hidden" => Model.ToolbarMode.Compact,
        _ => CompactToolbar == false ? Model.ToolbarMode.Normal : Model.ToolbarMode.Compact,
    };

    /// <summary>Whether a shell pane closes when its shell exits with this code. A value is matched
    /// exactly, like upstream's enum decode of other settings; an unknown one reads as graceful.</summary>
    public bool ClosesPaneOnShellExit(int exitCode) => CloseOnShellExit switch
    {
        "always" => true,
        "never" => false,
        _ => exitCode == 0,
    };

    /// <summary>The settings a window is drawn with, never the ones to save. While Windows Transparency
    /// effects are off, Acrylic is a solid color, so blur goes even when the window keeps its opacity.</summary>
    public AppSettings ForTransparencyEffects(bool enabled) => enabled ? this : this with
    {
        BackgroundOpacity = IgnoreReduceTransparency == true ? BackgroundOpacity : null,
        BackgroundBlur = null,
    };

    /// <summary>Null keeps the theme brush; a number selects the opaque theme base at that opacity.</summary>
    public double? EffectiveOverlayOpacity(bool advancedEffectsEnabled) =>
        !advancedEffectsEnabled ? 1 :
        OverlayOpacity is { } opacity && double.IsFinite(opacity) ? Math.Clamp(opacity, 0, 1) : null;

    /// <summary>Records compare by value; a list property needs an explicit sequence comparison.</summary>
    public bool Equals(AppSettings? other) =>
        other is not null &&
        (FontFamily, FontSize, Theme, DarkTheme, FollowSystemAppearance, BackgroundOpacity,
         BackgroundBlur, NotificationsEnabled, NotificationBadgeEnabled, ToolbarMode, CompactToolbar,
         ActiveStatusColorHex, BlockedStatusColorHex, CompletedStatusColorHex) ==
        (other.FontFamily, other.FontSize, other.Theme, other.DarkTheme, other.FollowSystemAppearance,
         other.BackgroundOpacity, other.BackgroundBlur, other.NotificationsEnabled,
         other.NotificationBadgeEnabled, other.ToolbarMode, other.CompactToolbar,
         other.ActiveStatusColorHex, other.BlockedStatusColorHex, other.CompletedStatusColorHex) &&
        (ActiveStatusShape, BlockedStatusShape, CompletedStatusShape, ConfigDirectory,
         MouseScrollMultiplier, InactivePaneMuteStrength, SidebarBackgroundShift,
         RestoreRunningCommand, InheritGlobalGhosttyConfig, AttentionButtonEnabled, DockBounce,
         NotificationSoundName, BlockedStatusSoundName, RightClickPaste) ==
        (other.ActiveStatusShape, other.BlockedStatusShape, other.CompletedStatusShape,
         other.ConfigDirectory, other.MouseScrollMultiplier, other.InactivePaneMuteStrength,
         other.SidebarBackgroundShift, other.RestoreRunningCommand, other.InheritGlobalGhosttyConfig,
         other.AttentionButtonEnabled, other.DockBounce, other.NotificationSoundName,
         other.BlockedStatusSoundName, other.RightClickPaste) &&
        (NewSessionDirectory, NewSessionCustomDirectory, ConfirmCloseSession, CloseGraceUndoEnabled,
         AutoFollowAttention, AutoFollowStayOnActive, SidebarFontSize,
         AutoHideSidebarInactiveWindows, SidebarThemeStyle, RestoreScrollback, OverlayOpacity,
         CloseOnShellExit) ==
        (other.NewSessionDirectory, other.NewSessionCustomDirectory, other.ConfirmCloseSession,
         other.CloseGraceUndoEnabled, other.AutoFollowAttention, other.AutoFollowStayOnActive,
         other.SidebarFontSize, other.AutoHideSidebarInactiveWindows,
         other.SidebarThemeStyle, other.RestoreScrollback, other.OverlayOpacity,
         other.CloseOnShellExit) &&
        IgnoreReduceTransparency == other.IgnoreReduceTransparency &&
        CopyOnSelect == other.CopyOnSelect && StatusReset == other.StatusReset &&
        SessionInfoDisplay == other.SessionInfoDisplay &&
        FlaggedViewLayout == other.FlaggedViewLayout &&
        LinkOpenMode == other.LinkOpenMode &&
        NewSessionPlacement == other.NewSessionPlacement &&
        WorkspaceRowClickExpands == other.WorkspaceRowClickExpands &&
        QuickTerminalSizePercent == other.QuickTerminalSizePercent &&
        HtmlOverlayZoom == other.HtmlOverlayZoom &&
        AttentionIncludesActive == other.AttentionIncludesActive &&
        ConfirmQuit == other.ConfirmQuit && WelcomeShown == other.WelcomeShown &&
        AttentionNavigationAcrossWindows == other.AttentionNavigationAcrossWindows &&
        ResumeAgentSessions == other.ResumeAgentSessions &&
        InterfaceFontSize == other.InterfaceFontSize &&
        TerminalInputSource == other.TerminalInputSource &&
        CursorStyle == other.CursorStyle && CursorBlink == other.CursorBlink &&
        SameList(HiddenInterfaceElements, other.HiddenInterfaceElements) &&
        SameList(ShownInterfaceElements, other.ShownInterfaceElements) &&
        SameList(LayoutConversionPair, other.LayoutConversionPair);

    private static bool SameList(IReadOnlyList<string>? a, IReadOnlyList<string>? b) =>
        a is null ? b is null : b is not null && a.SequenceEqual(b);

    public override int GetHashCode() => HashCode.Combine(FontFamily, FontSize, Theme, SidebarFontSize);

    /// <summary>How sidebar rows of a workspace with its own theme show that theme's colors. A value
    /// is matched exactly, like upstream's enum decode of other settings; absent or unknown is off,
    /// as upstream shows no theme colors on sidebar rows.</summary>
    // Model. qualifies the enum: inside this record the string property of the same name hides it
    public Model.SidebarThemeStyle EffectiveSidebarThemeStyle() => SidebarThemeStyle switch
    {
        "row" => Model.SidebarThemeStyle.Row,
        "label" => Model.SidebarThemeStyle.Label,
        _ => Model.SidebarThemeStyle.Off,
    };

    /// <summary>Whether a chrome element is hidden. An element hidden by default is hidden unless it is
    /// in shownInterfaceElements; any other element is hidden only when it is in hiddenInterfaceElements.
    /// A raw value matches exactly, as upstream's enum decode does. Upstream
    /// resolvedHiddenInterfaceElements.</summary>
    public bool IsInterfaceElementHidden(InterfaceElement element) => element.HiddenByDefault()
        ? ShownInterfaceElements?.Contains(element.RawValue(), StringComparer.Ordinal) != true
        : HiddenInterfaceElements?.Contains(element.RawValue(), StringComparer.Ordinal) == true;

    /// <summary>The SwiftUI-overlay opacity for an inactive-pane mute strength: clamped to 0…10,
    /// scaled by 0.08 (0 → 0, 5 → 0.4 — the historical default, 10 → 0.8).</summary>
    public static double MuteOpacity(int strength) => Math.Clamp(strength, 0, 10) * 0.08;

    /// <summary>The signed sidebar background shift: clamped to 0…10 and measured from the neutral
    /// center 5 (5 → 0, 0 → -0.30 full lighten, 10 → +0.30 full darken). The magnitude is the wash
    /// opacity; positive darkens (black wash), negative lightens (white wash).</summary>
    public static double SidebarShiftAmount(int strength) => (Math.Clamp(strength, 0, 10) - 5) * 0.06;

    /// <summary>The clamped sidebar row-text point size (9…20) — a stray persisted value can't
    /// produce a degenerate row.</summary>
    public static double ClampSidebarFontSize(double size) =>
        Math.Clamp(size, SidebarFontSizeMin, SidebarFontSizeMax);

    public static double ClampInterfaceFontSize(double size) =>
        Math.Clamp(size, InterfaceFontSizeMin, InterfaceFontSizeMax);

    /// <summary>The sidebar row height for a font size: the clamped point size plus a fixed 15pt of
    /// vertical padding (the default 13pt maps to the historical 28pt row).</summary>
    public static double SidebarRowHeight(double fontSize) =>
        Math.Round(ClampSidebarFontSize(fontSize), MidpointRounding.AwayFromZero) + 15;

    /// <summary>The resolved status-reset mode: the explicit statusReset when a KNOWN raw value, else
    /// firstKey.</summary>
    [JsonIgnore] public Model.StatusReset EffectiveStatusReset => StatusResets.FromWire(StatusReset) ?? Model.StatusReset.FirstKey;

    /// <summary>The configured glyph silhouette for one agent status: the raw name when it is a
    /// KNOWN shape, else null (= the default plain circle at the glyph site). Idle renders no
    /// glyph and so has no shape. A per-call session.status --shape overrides this upstream of
    /// here (AgentIndicator.Shape).</summary>
    public StatusShape? EffectiveStatusShape(AgentStatus status) => status switch
    {
        AgentStatus.Active => ActiveStatusShape is { } raw ? StatusShapes.FromWire(raw) : null,
        AgentStatus.Blocked => BlockedStatusShape is { } raw ? StatusShapes.FromWire(raw) : null,
        AgentStatus.Completed => CompletedStatusShape is { } raw ? StatusShapes.FromWire(raw) : null,
        _ => null,
    };

    /// <summary>The glyph tint for one agent status: a VALID per-call #rrggbb override wins, then
    /// the configured hex, then the built-in default. Idle never renders a glyph; it resolves to
    /// the active default harmlessly.</summary>
    public string EffectiveStatusColorHex(AgentStatus status, string? overrideHex)
    {
        if (IsHexColor(overrideHex)) return overrideHex!;
        var configured = status switch
        {
            AgentStatus.Blocked => BlockedStatusColorHex,
            AgentStatus.Completed => CompletedStatusColorHex,
            _ => ActiveStatusColorHex,
        };
        if (IsHexColor(configured)) return configured!;
        return status switch
        {
            AgentStatus.Blocked => DefaultBlockedStatusColorHex,
            AgentStatus.Completed => DefaultCompletedStatusColorHex,
            _ => DefaultActiveStatusColorHex,
        };
    }

    /// <summary>The working directory a new session opens in, resolving the newSessionDirectory
    /// mode against the active session's focused-pane cwd and home. An unknown/nil mode, a blank
    /// current cwd, or a blank custom path all fall back to home.</summary>
    public string ResolveNewSessionCwd(string? currentSessionCwd, string home) =>
        NewSessionDirectory switch
        {
            "currentSession" => string.IsNullOrEmpty(currentSessionCwd) ? home : currentSessionCwd,
            "custom" => string.IsNullOrEmpty(NewSessionCustomDirectory) ? home : NewSessionCustomDirectory,
            _ => home,
        };

    /// <summary>#rrggbb, case-insensitive — the same shape session.status --color validates.</summary>
    public static bool IsHexColor(string? hex) =>
        hex is { Length: 7 } && hex[0] == '#' && hex.Skip(1).All(Uri.IsHexDigit);
}
