namespace AgTerm.Core.Model;

// Session moves (port of AppStore+SessionMoves.swift)

public sealed partial class AppStore
{
    /// <summary>
    /// Moves a session to another workspace (or reorders within the same one), keeping the SAME
    /// Session instance so its attached surface and live shell survive. index is the destination
    /// position in the target's session list AFTER the session's removal (clamped to bounds); null
    /// appends. A parent takes its companions along, and an index inside another group lands after
    /// that group. SelectedSessionId is unaffected. Moving the ACTIVE session out of the marked set
    /// switches the focus filter off. False when the session or workspace is unknown, or when a
    /// companion would leave its group.
    /// </summary>
    public bool MoveSession(Guid sessionId, Guid toWorkspace, int? at = null)
    {
        if (LocationOfSession(sessionId) is not { } source) return false;
        var target = Workspaces.Find(w => w.Id == toWorkspace);
        if (target is null) return false;
        var session = Workspaces[source.WorkspaceIndex].Sessions[source.SessionIndex];
        if (session.ParentId is not null)
            return Workspaces[source.WorkspaceIndex].Id == toWorkspace && MoveCompanions([sessionId], at);

        List<Session> block = [session, .. Companions(sessionId)];
        Relocate(block, target, InsertionAnchor(new HashSet<Guid> { sessionId }, block, target, at));
        return true;
    }

    /// <summary>Moves selected sessions in their current tree order. With index == null, a
    /// multi-session context move appends cross-workspace sessions and leaves sessions already in
    /// the target in place; a one-session call matches MoveSession and appends even within that
    /// workspace. With an explicit index, this is a drag drop: remove every dragged session first,
    /// then insert the dragged block at that post-removal target index. A parent brings its
    /// companions, and a companion named beside a parent does not move on its own. Returns the
    /// number of sessions actually moved.</summary>
    public int MoveSessions(IReadOnlyList<Guid> sessionIds, Guid toWorkspace, int? at = null)
    {
        var target = Workspaces.Find(w => w.Id == toWorkspace);
        if (target is null) return 0;
        var selected = OrderedSessionIds(new HashSet<Guid>(sessionIds));
        if (selected.Count == 0) return 0;
        // A one-element batch is wire-equivalent to MoveSession: even within the destination
        // workspace it moves to the end. Multi-selection context moves leave existing members in place.
        if (selected.Count == 1)
        {
            var affected = 1 + Companions(selected[0]).Count;
            return MoveSession(selected[0], toWorkspace, at) ? affected : 0;
        }
        var parents = selected.Where(id => SessionWithId(id)!.ParentId is null).ToList();
        if (parents.Count == 0)
        {
            return WorkspaceForSession(selected[0])!.Id == toWorkspace && MoveCompanions(selected, at)
                ? selected.Count : 0;
        }
        if (at is null) parents.RemoveAll(id => WorkspaceForSession(id)!.Id == toWorkspace);
        if (parents.Count == 0) return 0;

        var block = parents.SelectMany(id => Companions(id).Prepend(SessionWithId(id)!)).ToList();
        Relocate(block, target, InsertionAnchor(selected.ToHashSet(), block, target, at));
        return block.Count;
    }

    /// <summary>Whether a move of these sessions would do anything the group rules allow; a drag shows
    /// its drop marker by it.</summary>
    public bool CanMoveSessions(IReadOnlyList<Guid> sessionIds, Guid toWorkspace, int? at = null)
    {
        if (!Workspaces.Any(w => w.Id == toWorkspace)) return false;
        var selected = OrderedSessionIds(new HashSet<Guid>(sessionIds));
        if (selected.Count == 0) return false;
        var parents = selected.Where(id => SessionWithId(id)!.ParentId is null).ToList();
        if (parents.Count == 0)
        {
            return WorkspaceForSession(selected[0])!.Id == toWorkspace
                && CompanionDestination(selected, at) is not null;
        }
        if (selected.Count == 1 || at is not null) return true;
        return parents.Any(id => WorkspaceForSession(id)!.Id != toWorkspace);
    }

    /// <summary>Reorders a session one relative step within its own workspace (up/down/top/bottom).
    /// A top-level session steps over whole groups; a companion moves among its siblings. No-op (no
    /// write) on an unknown id or when the move would leave order unchanged.</summary>
    public void ReorderSession(Guid id, ReorderDirection direction)
    {
        if (LocationOfSession(id) is not { } location) return;
        var workspace = Workspaces[location.WorkspaceIndex];
        var sessions = workspace.Sessions;
        var current = location.SessionIndex;
        if (sessions[current].ParentId is { } parentId)
        {
            var first = IndexOfSession(parentId, sessions) + 1;
            if (direction.DestinationIndex(current - first, Companions(parentId).Count) is { } sibling)
                MoveSession(id, workspace.Id, first + sibling);
            return;
        }
        var units = Enumerable.Range(0, sessions.Count).Where(i => sessions[i].ParentId is null).ToList();
        if (direction.DestinationIndex(units.IndexOf(current), units.Count) is not { } destination) return;
        units.Remove(current);
        // MoveSession wants the index the list has once this session is out of it
        var flat = destination < units.Count
            ? units[destination] - (units[destination] > current ? 1 : 0)
            : sessions.Count - 1;
        MoveSession(id, workspace.Id, flat);
    }

    /// <summary>The session the block goes in front of, or null for the end of the workspace.</summary>
    private static Session? InsertionAnchor(IReadOnlySet<Guid> movingIds, IReadOnlyList<Session> block,
                                            Workspace target, int? at)
    {
        if (at is not { } index) return null;
        var remaining = target.Sessions.Where(s => !movingIds.Contains(s.Id)).ToList();
        return remaining.Skip(Math.Max(0, index)).FirstOrDefault(s => s.ParentId is null && !block.Contains(s));
    }

    private void Relocate(IReadOnlyList<Session> block, Workspace target, Session? before)
    {
        var order = TreeOrder();
        foreach (var session in block)
        {
            if (LocationOfSession(session.Id) is { } location)
                Workspaces[location.WorkspaceIndex].Sessions.RemoveAt(location.SessionIndex);
        }
        var destination = before is null ? target.Sessions.Count : target.Sessions.IndexOf(before);
        target.Sessions.InsertRange(destination, block);
        if (SelectedSessionId is { } selected && block.Any(s => s.Id == selected))
            DisableFocusIfSelectionOutsideSet(selected);
        FinishMove(order);
    }

    private bool MoveCompanions(IReadOnlyList<Guid> ids, int? at)
    {
        if (CompanionDestination(ids, at) is not { } destination) return false;
        var order = TreeOrder();
        var sessions = WorkspaceForSession(ids[0])!.Sessions;
        var block = sessions.Where(s => ids.Contains(s.Id)).ToList();
        sessions.RemoveAll(block.Contains);
        sessions.InsertRange(destination, block);
        FinishMove(order);
        return true;
    }

    /// <summary>Where companions of one parent land, counted once they are out of the list. Null when they
    /// have different parents or the place is outside their group.</summary>
    private int? CompanionDestination(IReadOnlyList<Guid> ids, int? at)
    {
        var sessions = WorkspaceForSession(ids[0])!.Sessions;
        var moving = ids.ToHashSet();
        var block = sessions.Where(s => moving.Contains(s.Id)).ToList();
        if (block.Count != moving.Count || block[0].ParentId is not { } parentId
            || block.Any(s => s.ParentId != parentId)) return null;
        var remaining = sessions.Where(s => !moving.Contains(s.Id)).ToList();
        var parent = IndexOfSession(parentId, remaining);
        if (parent < 0) return null;
        var end = GroupEnd(parent, remaining);
        var destination = at ?? end;
        return destination > parent && destination <= end ? destination : null;
    }

    private Guid[][] TreeOrder() => [.. Workspaces.Select(w => w.Sessions.Select(s => s.Id).ToArray())];

    private void FinishMove(Guid[][] before)
    {
        PruneSidebarSelection();
        if (TreeOrderChanged(before)) ScheduleTreeChanged();
        Save();
    }

    private bool TreeOrderChanged(Guid[][] before)
    {
        if (before.Length != Workspaces.Count) return true;
        for (var i = 0; i < before.Length; i++)
        {
            if (!before[i].SequenceEqual(Workspaces[i].Sessions.Select(s => s.Id))) return true;
        }
        return false;
    }
}
