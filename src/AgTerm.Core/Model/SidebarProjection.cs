using System.Text;

namespace AgTerm.Core.Model;

public enum SidebarRowKind
{
    Workspace,
    Session,
}

/// <summary>
/// One sidebar row's render content — a value record so the view reconciles by equality (the port
/// of upstream's RowContent diff: a changed row reloads, an identical one is left alone, and only
/// a ShapeKey change rebuilds the whole list).
/// </summary>
public sealed record SidebarRow(SidebarRowKind Kind, Guid Id, string Label)
{
    // both: a collapsed workspace, or a parent whose companions are folded away
    public bool Collapsed { get; init; }

    // workspace rows
    public bool Focused { get; init; }

    // session rows
    public bool Selected { get; init; }
    public bool Flagged { get; init; }
    public bool HasSplit { get; init; }
    public SplitAxis SplitAxis { get; init; }
    public AgentIndicator Indicator { get; init; }

    // both (session count / workspace roll-up)
    public int Unseen { get; init; }

    // both: a session row carries the workspace it lives in, and the theme it shows
    public Guid WorkspaceId { get; init; }
    public string? ThemeName { get; init; }

    // both: the row's own tint; a workspace tint never reaches its session rows
    public SidebarTint? Tint { get; init; }

    // workspace rows
    public string? IconName { get; init; }

    // session rows: the caller-set info line, drawn under the name when the display setting allows it
    public SessionInfo? Info { get; init; }

    // session rows (Windows-only): the agent CLI running in the focused pane, and whether the label
    // comes from a manual rename
    public SessionAgent? Agent { get; init; }
    public bool HasCustomName { get; init; }

    /// <summary>The bare name a rename edits: the label of a flagged row adds the parent and the
    /// workspace to it.</summary>
    public string Name { get; init; } = Label;

    // session rows, companions: ParentId is set only where the row nests under its parent (the ordinary
    // tree). HasCompanions gives a parent its chevron there.
    public bool IsCompanion { get; init; }
    public Guid? ParentId { get; init; }
    public bool HasCompanions { get; init; }

    // session rows: a page companion, whose content is its page and not a terminal
    public bool IsPage { get; init; }

    /// <summary>The names of a folded parent's companions that need attention, or null.</summary>
    public string? CompanionsNeedingAttention { get; init; }
}

/// <summary>
/// The host-free projection of an AppStore into ordered sidebar rows. Tree mode: the focus-filtered
/// VisibleWorkspaces, each workspace open on screen followed by its session rows (a collapsed one keeps
/// only its roll-up row; a reveal opens one without saving it, see AppStore.SyncSidebarReveal). A
/// companion nests under its parent there, and every flagged layout lists it unindented.
/// Flagged mode follows the flagged layout: flat is the flagged list labeled
/// "name : workspace", plain is the same list labeled by name, and tree nests the flagged sessions
/// under rows for the workspaces that have one, ignoring the focus filter (upstream WorkspaceSidebar's
/// flagged projection, 902cd853 + f8c3eba3). Pure reads — call under the host gate and hand the rows
/// to the UI thread.
/// </summary>
public static class SidebarProjection
{
    public static IReadOnlyList<SidebarRow> Project(AppStore store)
    {
        var rows = new List<SidebarRow>();
        if (store.SidebarMode == SidebarMode.Flagged)
        {
            if (store.FlaggedLayout == FlaggedViewLayout.Tree)
            {
                foreach (var workspace in store.DisplayWorkspaces)
                {
                    var flagged = workspace.Sessions.Where(s => s.Flagged).ToList();
                    if (flagged.Count == 0) continue;
                    if (!workspace.IsRoot)
                    {
                        rows.Add(WorkspaceRow(store, workspace, unseen: flagged.Sum(s => s.UnseenCount)));
                        if (!store.IsWorkspaceOpenInSidebar(workspace)) continue;
                    }
                    foreach (var session in flagged)
                        rows.Add(SessionRow(store, workspace, session, store.ListLabel(session)));
                }
                return rows;
            }
            foreach (var session in store.OrderedFlaggedSessions)
            {
                var workspace = store.WorkspaceForSession(session.Id);
                var label = store.ListLabel(session);
                if (store.FlaggedLayout == FlaggedViewLayout.Flat && workspace is { Name.Length: > 0 })
                    label += $" : {workspace.Name}";
                rows.Add(SessionRow(store, workspace, session, label));
            }
            return rows;
        }

        // until the sidebar draws the root's own block, its sessions lead the list with no header row
        foreach (var workspace in store.VisibleWorkspaces)
        {
            if (!workspace.IsRoot)
            {
                rows.Add(WorkspaceRow(store, workspace, workspace.UnseenCount));
                if (!store.IsWorkspaceOpenInSidebar(workspace)) continue;
            }
            AddNestedRows(rows, store, workspace);
        }
        return rows;
    }

    /// <summary>The ordinary tree's session rows: each parent, then its companions while it is open.</summary>
    private static void AddNestedRows(List<SidebarRow> rows, AppStore store, Workspace workspace)
    {
        foreach (var session in workspace.Sessions)
        {
            if (session.ParentId is not null) continue;
            var companions = store.Companions(session.Id);
            var folded = companions.Count > 0 && !store.IsSessionOpenInSidebar(session);
            rows.Add(SessionRow(store, workspace, session, session.DisplayName) with
            {
                HasCompanions = companions.Count > 0,
                Collapsed = folded,
                CompanionsNeedingAttention = folded ? AttentionNames(store, session) : null,
            });
            if (folded) continue;
            foreach (var companion in companions)
                rows.Add(SessionRow(store, workspace, companion, companion.DisplayName) with { ParentId = session.Id });
        }
    }

    private static string? AttentionNames(AppStore store, Session parent) =>
        store.CompanionsNeedingAttention(parent.Id) is { Count: > 0 } waiting
            ? string.Join(", ", waiting.Select(s => s.DisplayName))
            : null;

    /// <summary>The list's identity/order fingerprint: ordered row ids + mode (and, in flagged mode, the
    /// layout) + the companion nesting + the collapse set + the focus filter. A changed key means rows appeared/vanished/moved —
    /// rebuild the list; an unchanged key lets the view diff row contents in place (a rename never
    /// rebuilds).</summary>
    public static string ShapeKey(AppStore store)
    {
        var key = new StringBuilder(store.SidebarMode == SidebarMode.Flagged
            ? $"flagged-{store.FlaggedLayout.RawValue()}:"
            : "tree:");
        foreach (var row in Project(store))
        {
            key.Append(row.Id.ToString("N"));
            if (row.ParentId is not null) key.Append('>');
            if (row.Collapsed) key.Append('-');
            key.Append('|');
        }
        return key.ToString();
    }

    private static SidebarRow WorkspaceRow(AppStore store, Workspace workspace, int unseen) =>
        new(SidebarRowKind.Workspace, workspace.Id, workspace.Name)
        {
            Collapsed = !store.IsWorkspaceOpenInSidebar(workspace),
            Focused = store.FocusedWorkspaceIds.Contains(workspace.Id),
            Unseen = unseen,
            WorkspaceId = workspace.Id,
            ThemeName = workspace.ThemeName,
            IconName = workspace.IconName,
            Tint = workspace.Tint,
        };

    private static SidebarRow SessionRow(AppStore store, Workspace? workspace, Session session, string label) =>
        new(SidebarRowKind.Session, session.Id, label)
        {
            Name = session.DisplayName,
            IsCompanion = session.ParentId is not null,
            IsPage = session.Content == SessionContent.Page,
            WorkspaceId = workspace?.Id ?? Guid.Empty,
            ThemeName = SessionThemeName(workspace, session),
            Selected = store.SelectedSessionId == session.Id,
            Flagged = session.Flagged,
            HasSplit = session.HasSplit,
            SplitAxis = session.SplitAxis,
            Indicator = session.AgentIndicator,
            Unseen = session.UnseenCount,
            Tint = session.Tint,
            Info = session.Info,
            Agent = session.FocusedAgent,
            HasCustomName = Session.TrimmedOrNull(session.CustomName) is not null,
        };

    // stage 3 (a theme per session) changes only this: the session's own theme first
    private static string? SessionThemeName(Workspace? workspace, Session session) => workspace?.ThemeName;
}
