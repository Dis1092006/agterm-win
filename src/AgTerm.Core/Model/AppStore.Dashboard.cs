namespace AgTerm.Core.Model;

// Port of AppStore+Dashboard.swift (+ DashboardMember from DashboardController.swift)

/// <summary>One dashboard cell's identity: a session plus which of its panes the cell hosts. A
/// non-split session yields a single Primary member; a split session yields both Primary and Split,
/// so each pane gets its own cell. Surface is always Primary or Split for the dashboard.</summary>
public readonly record struct DashboardMember(Guid Session, TerminalZoomSurface Surface)
{
    /// <summary>The pane ref the control tree reports for this cell: &lt;UUID&gt;:left|right.</summary>
    public string ControlRef => $"{Session.ToString("D").ToUpperInvariant()}:{Surface.WireName()}";
}

public sealed partial class AppStore
{
    /// <summary>Expand resolved targets into dashboard pane cells IN ORDER: a null Pane yields the
    /// session's Primary cell plus a Split cell when it HasSplit (both shells alive, shown OR hidden),
    /// and an explicit pane yields that cell alone. Unresolvable ids are skipped and repeated cells
    /// collapse, so a bare id next to a pane ref for the same session cannot host one surface twice.
    /// An explicit pane is trusted to exist: the host checks it first so it can name the token in its
    /// unresolved note. UNCAPPED: the caller applies the cell cap and reports the dropped-pane count.</summary>
    public List<DashboardMember> DashboardPaneCells(IReadOnlyList<ResolvedDashboardTarget> targets)
    {
        var members = new List<DashboardMember>();
        var seen = new HashSet<DashboardMember>();
        foreach (var target in targets)
        {
            if (SessionWithId(target.Session) is not { Content: SessionContent.Terminal } session) continue;
            var cells = new List<DashboardMember> { new(target.Session, target.Pane ?? TerminalZoomSurface.Primary) };
            if (target.Pane is null && session.HasSplit)
                cells.Add(new DashboardMember(target.Session, TerminalZoomSurface.Split));
            foreach (var cell in cells)
                if (seen.Add(cell)) members.Add(cell);
        }
        return members;
    }

    /// <summary>The bare-id form of DashboardPaneCells: every id takes all of its panes.</summary>
    public List<DashboardMember> DashboardPaneCells(IReadOnlyList<Guid> ids) =>
        DashboardPaneCells(ids.Select(id => new ResolvedDashboardTarget(id, null)).ToList());

    /// <summary>Expand ids into dashboard pane cells and cap the result to limit cells, returning
    /// the capped cells plus the number of panes dropped past the cap. The single expansion + cap
    /// used by both the control dashboard command and the GUI toggle; Dropped feeds the control
    /// path's "dropped N pane(s) beyond the N-cell limit" note.</summary>
    public (List<DashboardMember> Members, int Dropped) DashboardMembers(IReadOnlyList<Guid> ids, int limit) =>
        DashboardMembers(ids.Select(id => new ResolvedDashboardTarget(id, null)).ToList(), limit);

    /// <summary>The resolved-target form of DashboardMembers: the control dashboard path, where a
    /// target may name one pane.</summary>
    public (List<DashboardMember> Members, int Dropped) DashboardMembers(
        IReadOnlyList<ResolvedDashboardTarget> targets, int limit)
    {
        var expanded = DashboardPaneCells(targets);
        var capped = expanded.Take(limit).ToList();
        return (capped, expanded.Count - capped.Count);
    }

    /// <summary>The window's most-recently-used sessions expanded into capped dashboard pane cells —
    /// the GUI toggle's MRU open. limit bounds BOTH the session pull and the pane cap; empty when
    /// the window has no recent sessions.</summary>
    public List<DashboardMember> DashboardMruMembers(int limit) =>
        DashboardMembers(RecentSessions(limit), limit).Members;
}
