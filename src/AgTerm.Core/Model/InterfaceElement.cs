namespace AgTerm.Core.Model;

/// <summary>
/// A chrome element the user can hide through the hiddenInterfaceElements setting, or show through
/// shownInterfaceElements when it is hidden by default — the port of
/// agtermCore's InterfaceElement. The persisted form is the raw value (the upstream case name), in
/// upstream's declaration order.
/// </summary>
public enum InterfaceElement
{
    // title bar
    SidebarToggle,
    WorkspaceName,
    SessionName,
    WindowName,
    SessionContext,
    RecentSessions,
    Scratch,
    Split,
    OverlayToggle,
    Dashboard,
    QuickTerminal,
    CustomCommands,
    // sidebar
    NewWorkspace,
    NewSession,
    FlaggedView,
    FocusFilter,
    WorkspaceAddSession,
    WorkspaceIcons,
    SessionIcons,
    // Windows-only: the flag glyph on a flagged session row
    SessionFlags,
    // Windows-only: the detected agent CLI icon before a session's name
    AgentIcons,
}

/// <summary>Where the element is drawn, and so the Settings section that lists it.</summary>
public enum InterfaceElementSection { TitleBar, Sidebar }

public static class InterfaceElementExtensions
{
    public static InterfaceElementSection Section(this InterfaceElement element) =>
        element >= InterfaceElement.NewWorkspace ? InterfaceElementSection.Sidebar : InterfaceElementSection.TitleBar;

    /// <summary>The label in Settings. Upstream InterfaceElement.displayName.</summary>
    public static string DisplayName(this InterfaceElement element) => element switch
    {
        InterfaceElement.SidebarToggle => "Sidebar toggle",
        InterfaceElement.WorkspaceName => "Workspace name",
        InterfaceElement.SessionName => "Session name",
        InterfaceElement.WindowName => "Window name",
        InterfaceElement.SessionContext => "Session context",
        InterfaceElement.RecentSessions => "Recent sessions",
        InterfaceElement.Scratch => "Scratch terminal",
        InterfaceElement.Split => "Split view",
        InterfaceElement.OverlayToggle => "Hide overlays",
        InterfaceElement.Dashboard => "Dashboard",
        InterfaceElement.QuickTerminal => "Quick terminal",
        InterfaceElement.CustomCommands => "Custom commands",
        InterfaceElement.NewWorkspace => "New workspace",
        InterfaceElement.NewSession => "New session",
        InterfaceElement.FlaggedView => "Flagged view",
        InterfaceElement.FocusFilter => "Workspace filter",
        InterfaceElement.WorkspaceAddSession => "Workspace add-session",
        InterfaceElement.WorkspaceIcons => "Workspace icons",
        InterfaceElement.SessionIcons => "Session icons",
        InterfaceElement.SessionFlags => "Session flags",
        InterfaceElement.AgentIcons => "Agent icons",
        _ => element.ToString(),
    };

    /// <summary>The elements drawn as text, which have no icon.</summary>
    public static bool IsText(this InterfaceElement element) => element is InterfaceElement.WorkspaceName
        or InterfaceElement.SessionName or InterfaceElement.WindowName or InterfaceElement.SessionContext;

    /// <summary>The elements of a section in the order Settings lists them: text first, then declaration
    /// order. Upstream InterfaceElement.settingsOrder(in:).</summary>
    public static IReadOnlyList<InterfaceElement> SettingsOrder(InterfaceElementSection section) =>
        [.. Enum.GetValues<InterfaceElement>().Where(element => element.Section() == section)
            .OrderBy(element => element.IsText() ? 0 : 1)];

    /// <summary>The raw value stored in settings.json: the upstream Swift case name.</summary>
    public static string RawValue(this InterfaceElement element)
    {
        var name = element.ToString();
        return char.ToLowerInvariant(name[0]) + name[1..];
    }

    /// <summary>Whether the element starts hidden and shows only once it is in shownInterfaceElements.
    /// Upstream InterfaceElement.hiddenByDefault.</summary>
    public static bool HiddenByDefault(this InterfaceElement element) =>
        element is InterfaceElement.WorkspaceName or InterfaceElement.OverlayToggle or InterfaceElement.CustomCommands;

    /// <summary>Which of the two separators in the title bar's trailing button cluster to draw, given
    /// how many visible buttons each group has (A = recent sessions + attention, B = scratch + split,
    /// C = dashboard + quick terminal + custom commands). A separator sits only where two groups that each still show 2+
    /// buttons meet: AfterA between A and B, AfterB between B and C, or, when B is empty, directly
    /// between a full A and a full C. Upstream InterfaceElement.titlebarGroupDividers.</summary>
    public static (bool AfterA, bool AfterB) TitlebarGroupDividers(int countA, int countB, int countC)
    {
        var afterA = countA >= 2 && countB >= 2;
        var afterB = (countB >= 2 && countC >= 2) || (countA >= 2 && countC >= 2 && countB == 0);
        return (afterA, afterB);
    }
}
