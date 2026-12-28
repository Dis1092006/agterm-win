using AgTerm.Core.Model;

namespace AgTerm.Xterm;

/// <summary>The icon Settings shows beside an interface element: the one the title bar or the sidebar draws.
/// Text elements have none.</summary>
public static class InterfaceElementIcon
{
    /// <summary>A Segoe Fluent Icons character, or null when the element is drawn as a path or as text.</summary>
    public static string? Glyph(InterfaceElement element) => element switch
    {
        InterfaceElement.SidebarToggle => "\uE700",
        InterfaceElement.RecentSessions => "\uE81C",
        InterfaceElement.QuickTerminal => "\uE756",
        InterfaceElement.CustomCommands => "\uE712",
        InterfaceElement.WorkspaceAddSession => "\uE710",
        _ => null,
    };

    /// <summary>A stroked 16x15 geometry, or null when the element is drawn as a glyph or as text.</summary>
    public static string? PathData(InterfaceElement element) => element switch
    {
        InterfaceElement.Scratch => "M0.5,2.5 H15.5 V12.5 H0.5 Z",
        InterfaceElement.Split => "M0.5,2.5 H15.5 V12.5 H0.5 Z M8,2.5 V12.5",
        InterfaceElement.OverlayToggle => "M4.5,5.5 V1.5 H15.5 V9.5 H11.5 M0.5,5.5 H11.5 V13.5 H0.5 Z",
        InterfaceElement.Dashboard => "M0.5,2.5 H15.5 V12.5 H0.5 Z M8,2.5 V12.5 M0.5,7.5 H15.5",
        InterfaceElement.NewWorkspace => "M3.5,0.5 H12.5 M1.5,2.5 H14.5 M0.5,4.5 H15.5 V14.5 H0.5 Z M8,7 V12 M5.5,9.5 H10.5",
        InterfaceElement.NewSession => "M0.5,2.5 H15.5 V12.5 H0.5 Z M8,5 V10 M5.5,7.5 H10.5",
        InterfaceElement.FlaggedView or InterfaceElement.SessionFlags =>
            "M3.5,0.5 V14.5 M3.5,1.5 H13 L10.5,5 L13,8.5 H3.5 Z",
        InterfaceElement.FocusFilter or InterfaceElement.WorkspaceIcons =>
            "M1.5,1.5 H6.5 V6.5 H1.5 Z M9.5,1.5 H14.5 V6.5 H9.5 Z M1.5,8.5 H6.5 V13.5 H1.5 Z M9.5,8.5 H14.5 V13.5 H9.5 Z",
        InterfaceElement.SessionIcons => SidebarSessionIcon.PathData(false, default, false),
        InterfaceElement.AgentIcons => SidebarAgentIcon.PathData(SessionAgent.Copilot),
        _ => null,
    };
}
