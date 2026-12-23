using AgTerm.Core.Model;

namespace AgTerm.Xterm;

/// <summary>
/// A session row's icon (upstream WorkspaceSidebar.iconForSession): a rounded terminal with a prompt,
/// a rounded split frame divided by the split axis, or a framed list for a page companion (upstream
/// list.bullet.rectangle). Whether it is filled (upstream's terminal.fill, rectangle.split.*.fill and
/// list.bullet.rectangle.fill): the fill marks a flagged session in the tree; the flagged view lists
/// only flagged sessions, so there it draws the plain icon. The path figures fill even-odd, so a
/// filled terminal knocks out its prompt.
/// </summary>
public static class SidebarSessionIcon
{
    private const string Frame =
        "M2.5,2.5 H13.5 A2,2 0 0 1 15.5,4.5 V10.5 A2,2 0 0 1 13.5,12.5 H2.5 A2,2 0 0 1 0.5,10.5 V4.5 A2,2 0 0 1 2.5,2.5 Z";

    public static string PathData(bool hasSplit, SplitAxis axis, bool isPage = false) =>
        isPage ? Frame + " M3.5,5.5 H4.5 M6.5,5.5 H12.5 M3.5,9.5 H4.5 M6.5,9.5 H12.5"
        : !hasSplit ? Frame + " M3.5,5.5 L5.5,7.5 L3.5,9.5 M7,9.5 H10.5"
        : axis == SplitAxis.TopBottom ? Frame + " M0.5,7.5 H15.5"
        : Frame + " M8,2.5 V12.5";

    public static bool IsFilled(bool flagged, SidebarMode mode) => flagged && mode == SidebarMode.Tree;
}
