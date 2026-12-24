namespace AgTerm.Core.Model;

// Companion sessions (port of AppStore+Companions.swift, umputun/agterm ae558e69)

/// <summary>What a new companion starts with. A null cwd is the parent's focused-pane directory.</summary>
public sealed record CompanionOptions
{
    public string? Cwd { get; init; }
    public string? Command { get; init; }
    public string? Name { get; init; }
    public bool Wait { get; init; }
    public bool Select { get; init; } = true;
    public SidebarTint? Tint { get; init; }
}

/// <summary>What became of a session whose pane exited: it closed, its other pane took over, or a
/// parent got a fresh shell because its companions are still open.</summary>
public enum PrimaryPaneExit { Closed, Promoted, Respawned }

public sealed partial class AppStore
{
    /// <summary>A respawned shell that exits sooner than this closes the group instead: one that exits
    /// at once would respawn forever, saving the store on every turn.</summary>
    internal static readonly TimeSpan RespawnMinimumUptime = TimeSpan.FromSeconds(2);

    /// <summary>The companions listed under a parent, in tree order. Empty for a companion or an unknown id.</summary>
    public IReadOnlyList<Session> Companions(Guid parentId)
    {
        if (LocationOfSession(parentId) is not { } location) return [];
        var sessions = Workspaces[location.WorkspaceIndex].Sessions;
        if (sessions[location.SessionIndex].ParentId is not null) return [];
        var start = location.SessionIndex + 1;
        return sessions.GetRange(start, GroupEnd(location.SessionIndex, sessions) - start);
    }

    /// <summary>The session a companion is listed under, or null for a top-level session.</summary>
    public Session? ParentOf(Session session) => session.ParentId is { } id ? SessionWithId(id) : null;

    /// <summary>The ids a close acts on: a companion named beside its parent leaves the list, because the
    /// parent takes it along.</summary>
    public IReadOnlyList<Guid> CloseRoots(IReadOnlyList<Guid> ids) =>
        [.. ids.Where(id => SessionWithId(id)?.ParentId is not { } parentId || !ids.Contains(parentId))];

    /// <summary>Creates a companion at the end of the target's group. A companion as the target adds a
    /// sibling, because groups are one level deep. Null when no session has the id.</summary>
    public Session? AddCompanion(Guid targetId, CompanionOptions? options = null)
    {
        if (CompanionSlot(targetId) is not { } slot) return null;
        options ??= new CompanionOptions();
        return AddSession(slot.Workspace, options.Cwd ?? slot.Parent.FocusedCwd, options.Command, options.Name,
            options.Wait, at: slot.Index, select: options.Select, tint: options.Tint, parentId: slot.Parent.Id);
    }

    /// <summary>Creates a page companion showing overlay full size, with no shell under it. Null when no
    /// session has the id; a page the slot refuses removes the row again.</summary>
    public Session? AddPageCompanion(Guid targetId, HtmlOverlay overlay, string? name = null, bool select = true,
                                     string? backgroundColor = null)
    {
        if (CompanionSlot(targetId) is not { } slot
            || AddSession(slot.Workspace, slot.Parent.FocusedCwd, name: name, at: slot.Index, select: select,
                parentId: slot.Parent.Id, content: SessionContent.Page) is not { } page)
            return null;
        if (OpenHtmlOverlay(page.Id, overlay, sizePercent: null, backgroundColor: backgroundColor) is null) return page;
        CloseSession(page.Id);
        return null;
    }

    /// <summary>Creates a companion copying a layout: left as its primary pane and, with right, a shown
    /// split on the axis at the ratio. A program plan becomes that pane's creation command, with the
    /// source's session id and pane tokens in its arguments replaced by the copy's. Null when no session
    /// has the id.</summary>
    public Session? DuplicateAsCompanion(Guid sourceId, DuplicateReplay.Plan left, DuplicateReplay.Plan? right,
                                         SplitAxis axis = SplitAxis.LeftRight, double? ratio = null, bool select = true)
    {
        if (SessionWithId(sourceId) is not { } source || CompanionSlot(sourceId) is not { } slot
            || AddSession(slot.Workspace, left.WorkingDirectory, at: slot.Index, select: select,
                parentId: slot.Parent.Id, configure: Prepare) is not { } copy)
            return null;
        if (right is not null)
        {
            SetSplitVisibility(copy.Id, shown: true, axis);
            copy.SplitFocused = false;
            if (ratio is { } fraction) ApplySplitRatio(fraction, copy.Id);
        }
        Save();
        return copy;

        void Prepare(Session session)
        {
            var ids = new Dictionary<string, string> { [WireId(source.Id)] = WireId(session.Id) };
            session.InitialPaneToken = CopiedToken(source.Surface, ids);
            session.InitialSplitPaneToken = right is null ? null : CopiedToken(source.SplitSurface, ids);
            session.InitialCommand = left.Rebinding(ids).Command;
            session.SplitInitialCommand = right?.Rebinding(ids).Command;
            session.InitialSplitCwd = right?.WorkingDirectory;
        }

        static string WireId(Guid id) => id.ToString("D").ToUpperInvariant();
    }

    /// <summary>A token for the copy of a pane, entered in the map beside the token it replaces.</summary>
    private static string? CopiedToken(ITerminalSurface? source, Dictionary<string, string> ids)
    {
        if (source?.PaneToken is not { Length: > 0 } token) return null;
        return ids[token] = Guid.NewGuid().ToString("N");
    }

    /// <summary>Where a new companion of the target goes: after the last companion of its parent.</summary>
    private (Guid Workspace, Session Parent, int Index)? CompanionSlot(Guid targetId)
    {
        if (SessionWithId(targetId) is not { } target) return null;
        var parent = ParentOf(target) ?? target;
        if (LocationOfSession(parent.Id) is not { } location) return null;
        var workspace = Workspaces[location.WorkspaceIndex];
        return (workspace.Id, parent, GroupEnd(location.SessionIndex, workspace.Sessions));
    }

    /// <summary>Folds or unfolds a parent's companions. False when the session is unknown or has none.</summary>
    public bool SetSessionExpanded(Guid sessionId, bool expanded)
    {
        if (SessionWithId(sessionId) is not { } session || Companions(sessionId).Count == 0) return false;
        // the saved value may already be the asked one while a reveal shows the companions
        var folded = !expanded && _sidebarRevealedParentIds.Remove(sessionId);
        if (session.IsExpanded == expanded)
        {
            if (folded) NotifySidebar();
            return true;
        }
        session.IsExpanded = expanded;
        ScheduleTreeChanged();
        Save();
        return true;
    }

    /// <summary>The companions a folded parent has to answer for: blocked, completed or with unread
    /// notifications.</summary>
    public IReadOnlyList<Session> CompanionsNeedingAttention(Guid parentId) =>
    [
        .. Companions(parentId).Where(s =>
            s.AgentIndicator.Status is AgentStatus.Blocked or AgentStatus.Completed || s.UnseenCount > 0),
    ];

    private bool RespawnsOnLastPaneExit(Session session, DateTimeOffset now) =>
        Companions(session.Id).Count > 0
        && (session.LastRespawnAt is not { } last || now - last >= RespawnMinimumUptime);

    /// <summary>Clears an exited parent down to a session with no pane surface, so the host starts a
    /// plain shell in the last directory. The pane keeps its identity; its command does not run again.</summary>
    private void RespawnPrimaryPane(Session session, DateTimeOffset now)
    {
        session.LastRespawnAt = now;
        if (session.AskPaneIdentity == session.PaneIdentity) CancelPendingAsk(session);
        if (session.HudPaneIdentity == session.PaneIdentity) CloseHudOf(session);
        var (primary, split) = (session.Surface, session.SplitSurface);
        DisposeMailbox(primary);
        DisposeMailbox(split);
        if (session.SearchSurface is not { } searched
            || ReferenceEquals(searched, primary) || ReferenceEquals(searched, split))
        {
            session.ClearSearch();
        }
        session.Surface = null;
        session.SplitSurface = null;
        primary?.Teardown();
        split?.Teardown();
        session.ForgetSplitPaneIdentity();
        session.IsSplit = false;
        session.HasSplit = false;
        session.SplitFocused = false;
        session.InitialCwd = session.CurrentCwd ?? session.InitialCwd;
        session.InitialCommand = null;
        session.CommandWait = false;
        session.ForegroundCommand = null;
        session.ClearPendingRestoreOverrides();
        session.OscTitle = null;
        session.Agent = null;
        ReleasePanePageOf(session, OverlayPane.Left);
        session.TeardownPaneOverlay(OverlayPane.Left);
        if (session.AgentIndicator.Status != AgentStatus.Idle
            && session.AgentIndicator.StatusPane != StatusPane.Scratch)
        {
            SetAgentIndicator(new AgentIndicator(), session.Id);
        }
        session.PrimaryRespawns++;
        ScheduleTreeChanged();
        Save();
    }

    /// <summary>The index just past the group that starts at <paramref name="index"/>.</summary>
    internal static int GroupEnd(int index, IReadOnlyList<Session> sessions)
    {
        var end = index + 1;
        while (end < sessions.Count && sessions[end].ParentId is not null) end++;
        return end;
    }

    /// <summary>Where a top-level session asked for at <paramref name="index"/> goes, never between a
    /// parent and its companions.</summary>
    internal static int TopLevelInsertionIndex(int index, IReadOnlyList<Session> sessions)
    {
        var slot = Math.Clamp(index, 0, sessions.Count);
        while (slot < sessions.Count && sessions[slot].ParentId is not null) slot++;
        return slot;
    }

    /// <summary>Where a new session goes to stand right after the selected one, or null (the end) when the
    /// selection is not in that workspace (upstream newSessionInsertionIndex). AddSession moves the place
    /// past the selected session's companions.</summary>
    public int? IndexAfterSelection(Guid workspaceId) =>
        SelectedSessionId is { } id && LocationOfSession(id) is { } at && Workspaces[at.WorkspaceIndex].Id == workspaceId
            ? at.SessionIndex + 1
            : null;

    internal static int InsertionIndex(Session session, int near, IReadOnlyList<Session> sessions)
    {
        var parent = session.ParentId is { } id ? IndexOfSession(id, sessions) : -1;
        return parent < 0
            ? TopLevelInsertionIndex(near, sessions)
            : Math.Min(Math.Max(near, parent + 1), GroupEnd(parent, sessions));
    }

    /// <summary>Rebuilds a session list so each parent is followed by its companions, and clears a link
    /// that names no top-level session of the list.</summary>
    internal static List<Session> RegroupedCompanions(IReadOnlyList<Session> sessions)
    {
        var parents = sessions.Where(s => s.ParentId is null).Select(s => s.Id).ToHashSet();
        foreach (var session in sessions)
        {
            if (session.ParentId is { } id && !parents.Contains(id)) session.ParentId = null;
        }
        var companions = sessions.Where(s => s.ParentId is not null).ToLookup(s => s.ParentId!.Value);
        return sessions.Where(s => s.ParentId is null)
            .SelectMany(s => companions[s.Id].Prepend(s))
            .ToList();
    }

    private static void RegroupCompanions(Workspace workspace)
    {
        var regrouped = RegroupedCompanions(workspace.Sessions);
        workspace.Sessions.Clear();
        workspace.Sessions.AddRange(regrouped);
    }

    private static int IndexOfSession(Guid id, IReadOnlyList<Session> sessions)
    {
        for (var i = 0; i < sessions.Count; i++)
        {
            if (sessions[i].Id == id) return i;
        }
        return -1;
    }
}
