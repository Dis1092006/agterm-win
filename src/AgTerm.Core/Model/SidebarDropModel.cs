namespace AgTerm.Core.Model;

/// <summary>What a dragged session block was dropped on in the sidebar.</summary>
public abstract record SidebarSessionDrop
{
    /// <summary>A gap in the tree or the flagged tree: Slot counts the workspace's rendered session rows
    /// above the gap.</summary>
    public sealed record Gap(Guid Workspace, int Slot) : SidebarSessionDrop;

    /// <summary>A gap among a parent's nested companions in the ordinary tree: Slot counts the companions
    /// above the gap.</summary>
    public sealed record CompanionGap(Guid Parent, int Slot) : SidebarSessionDrop;

    /// <summary>A gap in the flat or plain flagged list: Slot is the list index.</summary>
    public sealed record ListGap(int Slot) : SidebarSessionDrop;

    public sealed record OnWorkspace(Guid Workspace) : SidebarSessionDrop;

    public sealed record OnSession(Guid Session) : SidebarSessionDrop;
}

/// <summary>The store move a sidebar session drop performs.</summary>
public abstract record SidebarSessionMove
{
    /// <summary>AppStore.MoveFlagged arguments: the flat and plain flagged list.</summary>
    public sealed record Reorder(IReadOnlyList<Guid> Ids, FlaggedOrderPlacement Placement, Guid Anchor) : SidebarSessionMove
    {
        public bool Equals(Reorder? other) =>
            other is not null && Ids.SequenceEqual(other.Ids) && Placement == other.Placement && Anchor == other.Anchor;

        public override int GetHashCode() => HashCode.Combine(Placement, Anchor);
    }

    /// <summary>AppStore.MoveSessions arguments for the dragged ids: the tree and the flagged tree.
    /// Destination is the index after the dragged sessions are removed.</summary>
    public sealed record Sessions(Guid Workspace, int Destination) : SidebarSessionMove;
}

/// <summary>
/// The part of the store a sidebar session drop reads, captured in one read so the view can check a drop
/// while the pointer moves and the controller can apply it under the host gate with the same rules
/// (upstream 8088e146 WorkspaceSidebar+DragDrop validateDrop/acceptDrop). Workspaces hold every session,
/// including those the rows hide.
/// </summary>
public sealed record SidebarDropModel(
    SidebarMode Mode,
    FlaggedViewLayout Layout,
    IReadOnlyList<(Guid Id, IReadOnlyList<Guid> Sessions)> Workspaces,
    IReadOnlySet<Guid> Flagged,
    IReadOnlyList<Guid> FlaggedOrder)
{
    public static SidebarDropModel From(AppStore store) => new(
        store.SidebarMode,
        store.FlaggedLayout,
        store.Workspaces.Select(w => (w.Id, (IReadOnlyList<Guid>)w.Sessions.Select(s => s.Id).ToList())).ToList(),
        store.Workspaces.SelectMany(w => w.Sessions).Where(s => s.Flagged).Select(s => s.Id).ToHashSet(),
        store.OrderedFlaggedSessions.Select(s => s.Id).ToList())
    {
        Parents = store.Workspaces.SelectMany(w => w.Sessions).Where(s => s.ParentId is not null)
            .ToDictionary(s => s.Id, s => s.ParentId!.Value),
    };

    /// <summary>The parent of each companion. A companion's row nests under it in the ordinary tree.</summary>
    public IReadOnlyDictionary<Guid, Guid> Parents { get; init; } = new Dictionary<Guid, Guid>();

    /// <summary>AppStore.CanMoveSessions over the captured tree.</summary>
    public bool CanMoveSessions(IReadOnlyList<Guid> sessions, Guid workspace, int? at = null)
    {
        if (Workspace(workspace) is null) return false;
        var selected = Workspaces.SelectMany(w => w.Sessions).Where(sessions.Contains).ToList();
        if (selected.Count == 0) return false;
        var topLevel = selected.Where(id => !Parents.ContainsKey(id)).ToList();
        if (topLevel.Count == 0) return CompanionsFit(selected, workspace, at);
        return selected.Count == 1 || at is not null || topLevel.Any(id => Locate(id)!.Value.Workspace != workspace);
    }

    /// <summary>The workspaces the row menu's "Move to" offers: some of the sessions live elsewhere, and the
    /// workspace would take them.</summary>
    public IReadOnlyList<Guid> MoveTargets(IReadOnlyList<Guid> sessions)
    {
        var owners = sessions.Select(Locate).OfType<(Guid Workspace, int Index)>().Select(l => l.Workspace).ToHashSet();
        return
        [
            .. Workspaces.Select(w => w.Id)
                .Where(id => owners.Any(owner => owner != id) && CanMoveSessions(sessions, id)),
        ];
    }

    /// <summary>Companions of one parent stay in its workspace, below it and inside its group. at counts
    /// once they are out of the list.</summary>
    private bool CompanionsFit(IReadOnlyList<Guid> companions, Guid workspace, int? at)
    {
        var parent = Parents[companions[0]];
        if (companions.Any(id => Parents[id] != parent)) return false;
        var remaining = Workspace(workspace)!.Except(companions).ToList();
        var index = remaining.IndexOf(parent);
        if (index < 0) return false;
        var end = index + 1 + remaining.Skip(index + 1).TakeWhile(Parents.ContainsKey).Count();
        return at is not { } destination || (destination > index && destination <= end);
    }

    private bool IsFlaggedList => Mode == SidebarMode.Flagged && Layout != FlaggedViewLayout.Tree;

    /// <summary>The move that dropping dragged (in sidebar order) on drop performs, or null when it changes
    /// nothing on screen or does not fit the layout.</summary>
    public SidebarSessionMove? Resolve(IReadOnlyList<Guid> dragged, SidebarSessionDrop drop)
    {
        if (IsFlaggedList)
        {
            var reorder = drop switch
            {
                SidebarSessionDrop.ListGap(var slot) => SidebarDrop.ResolveFlaggedReorder(FlaggedOrder, dragged, null, slot),
                SidebarSessionDrop.OnSession(var row) =>
                    SidebarDrop.ResolveFlaggedReorder(FlaggedOrder, dragged, row, SidebarDrop.OnItemIndex),
                _ => null,
            };
            return reorder is { } move ? new SidebarSessionMove.Reorder(move.Ids, move.Placement, move.Anchor) : null;
        }

        var sources = new List<SidebarDrop.SessionSource>(dragged.Count);
        foreach (var id in dragged)
        {
            if (Locate(id) is not { } source) return null;
            sources.Add(new SidebarDrop.SessionSource(source.Workspace, source.Index));
        }
        if (Mode == SidebarMode.Tree && !KeepsGroupsWhole(dragged, drop)) return null;
        if (Target(drop) is not { } target) return null;
        if (SidebarDrop.ResolveSessions(sources, target.Target, target.ChildIndex) is not { } resolution) return null;
        if (Mode == SidebarMode.Flagged && !new SidebarDrop.FlaggedTree(Workspaces, Flagged).ChangesView(dragged, resolution))
            return null;
        if (!CanMoveSessions(dragged, resolution.Workspace, resolution.Destination)) return null;
        // the ordinary tree nests companions, so a drop on a row means the gap below it at that row's level
        if (Mode == SidebarMode.Tree && drop is SidebarSessionDrop.OnSession)
            return Resolve(dragged, GapBelow(resolution, dragged));
        return new SidebarSessionMove.Sessions(resolution.Workspace, resolution.Destination);
    }

    private SidebarSessionDrop GapBelow(SidebarDrop.SessionResolution resolution, IReadOnlyList<Guid> dragged)
    {
        var sessions = Workspace(resolution.Workspace)!;
        if (SharedParent(dragged) is { } parent && Locate(parent) is { } row && row.Workspace == resolution.Workspace)
            return new SidebarSessionDrop.CompanionGap(parent, resolution.DropChildIndex - row.Index - 1);
        return new SidebarSessionDrop.Gap(resolution.Workspace,
            sessions.Take(resolution.DropChildIndex).Count(id => !Parents.ContainsKey(id)));
    }

    private Guid? SharedParent(IReadOnlyList<Guid> dragged)
    {
        if (!Parents.TryGetValue(dragged[0], out var parent)) return null;
        return dragged.All(id => Parents.TryGetValue(id, out var other) && other == parent) ? parent : null;
    }

    /// <summary>Among the ordinary tree's top-level rows a companion moves only with its parent, and a gap
    /// among a parent's companions takes only that parent's own.</summary>
    private bool KeepsGroupsWhole(IReadOnlyList<Guid> dragged, SidebarSessionDrop drop) => drop switch
    {
        SidebarSessionDrop.Gap or SidebarSessionDrop.OnWorkspace =>
            dragged.All(id => !Parents.TryGetValue(id, out var parent) || dragged.Contains(parent)),
        SidebarSessionDrop.CompanionGap(var parent, _) => SharedParent(dragged) == parent,
        _ => true,
    };

    private (SidebarDrop.SessionDropTarget Target, int ChildIndex)? Target(SidebarSessionDrop drop)
    {
        switch (drop)
        {
            case SidebarSessionDrop.Gap(var id, var slot) when Workspace(id) is { } sessions:
                // the slot counts the rows on that level: the flagged ones, or the tree's top-level ones
                var visible = Enumerable.Range(0, sessions.Count)
                    .Where(i => Mode == SidebarMode.Flagged ? Flagged.Contains(sessions[i]) : !Parents.ContainsKey(sessions[i]))
                    .ToList();
                return (new SidebarDrop.SessionDropTarget.WorkspaceRow(id, sessions.Count),
                        SidebarDrop.FlaggedTreeChildIndex(visible, slot));
            case SidebarSessionDrop.CompanionGap(var id, var slot) when Mode == SidebarMode.Tree && Locate(id) is { } parent:
                return (new SidebarDrop.SessionDropTarget.WorkspaceRow(parent.Workspace, Workspace(parent.Workspace)!.Count),
                        SidebarDrop.CompanionChildIndex(parent.Index, slot));
            case SidebarSessionDrop.OnWorkspace(var id) when Workspace(id) is { } sessions:
                return (new SidebarDrop.SessionDropTarget.WorkspaceRow(id, sessions.Count), SidebarDrop.OnItemIndex);
            case SidebarSessionDrop.OnSession(var id) when Locate(id) is { } row:
                return (new SidebarDrop.SessionDropTarget.SessionRow(row.Workspace, row.Index, Workspace(row.Workspace)!.Count),
                        SidebarDrop.OnItemIndex);
            default:
                return null;
        }
    }

    private IReadOnlyList<Guid>? Workspace(Guid id) =>
        Workspaces.Where(w => w.Id == id).Select(w => w.Sessions).FirstOrDefault();

    private (Guid Workspace, int Index)? Locate(Guid session)
    {
        foreach (var (id, sessions) in Workspaces)
        {
            for (var index = 0; index < sessions.Count; index++)
                if (sessions[index] == session) return (id, index);
        }
        return null;
    }
}
