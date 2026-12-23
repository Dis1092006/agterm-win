using AgTerm.Core.Model;

namespace AgTerm.Xterm;

/// <summary>
/// The text an inline rename starts from: the session's bare name, so what a list label adds, the
/// "parent › " head of a companion or the " : workspace" tail of the flat flagged list, never gets
/// committed into the custom name. The star of a Claude title stays off when the row hides it.
/// </summary>
public static class SidebarRenameSeed
{
    public static string Of(SidebarRow row, AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(row);
        return SidebarAgentIcon.HidesStar(row, settings)
            ? SidebarAgentIcon.StripLeadingClaudeStar(row.Name)
            : row.Name;
    }
}
