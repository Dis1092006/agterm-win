namespace AgTerm.Core.Model;

/// <summary>
/// The pure index arithmetic for sidebar drag-and-drop reorder (port of agtermCore
/// SidebarDrop.swift), so the trickiest part of the drop handling — post-removal off-by-one,
/// drop-on-row redirect, cross-workspace vs same-parent index spaces, no-op detection — is
/// host-free and table-testable. The WinUI/store glue resolves the dragged/target ids, feeds
/// indices in, and applies the returned destination via AppStore.MoveSession(s)/MoveWorkspace.
/// </summary>
public static class SidebarDrop
{
    /// <summary>Mirrors AppKit's NSOutlineViewDropOnItemIndex: a drop landing ON a row rather than
    /// between rows.</summary>
    public const int OnItemIndex = -1;

    /// <summary>Prevents an accidental Explorer multi-selection from spawning an unbounded number
    /// of shells.</summary>
    public const int MaximumDirectoryImportCount = 20;

    /// <summary>Resolves the workspace for an Explorer directory drop. Folder import is a tree-only
    /// affordance. A drop on a row lands in that row's workspace. An empty-space drop takes
    /// fallbackWorkspaceId when the caller can name an unambiguous one (the sole marked workspace
    /// while the focus filter applies), else the current workspace.</summary>
    public static Guid? ResolveDirectoryWorkspace(SidebarMode sidebarMode, Guid? rowWorkspaceId,
                                                  Guid? fallbackWorkspaceId, Guid? currentWorkspaceId)
    {
        if (sidebarMode != SidebarMode.Tree) return null;
        return rowWorkspaceId ?? fallbackWorkspaceId ?? currentWorkspaceId;
    }

    /// <summary>The destination of a dragged session (Destination is the POST-removal index
    /// AppStore.MoveSession expects; DropChildIndex is the PRE-removal slot to highlight, or
    /// OnItemIndex to append).</summary>
    public readonly record struct SessionResolution(Guid Workspace, int DropChildIndex, int Destination);

    /// <summary>A dragged session's original location before a batch move removes anything.</summary>
    public readonly record struct SessionSource(Guid Workspace, int Index);

    /// <summary>The row a session was dropped onto: a workspace row uses the child index directly;
    /// a session row redirects to its owner workspace, landing just after it when dropped ON the
    /// row.</summary>
    public abstract record SessionDropTarget
    {
        public sealed record WorkspaceRow(Guid Id, int SessionCount) : SessionDropTarget;

        public sealed record SessionRow(Guid Workspace, int SessionIndex, int SessionCount) : SessionDropTarget;
    }

    /// <summary>Resolves a session drop into the move it would perform, or null for a no-op.
    /// childIndex is the proposed child index (OnItemIndex for a drop ON the target). For a
    /// same-workspace DOWNWARD move the slot shifts up by one after the removal, so 1 is
    /// subtracted; cross-workspace and upward moves pass through. A same-workspace move that lands
    /// the session back in its current slot (including appending an already-last session) is a
    /// no-op.</summary>
    public static SessionResolution? ResolveSession(Guid sourceWorkspace, int sourceIndex,
                                                    SessionDropTarget target, int childIndex)
    {
        var (workspace, targetCount, dropChildIndex) = Unpack(target, childIndex);

        var sameWorkspace = sourceWorkspace == workspace;
        var destination = dropChildIndex;
        if (dropChildIndex == OnItemIndex)
        {
            destination = targetCount;
        }
        else if (sameWorkspace && sourceIndex < dropChildIndex)
        {
            destination = dropChildIndex - 1;
        }

        if (sameWorkspace)
        {
            // MoveSession removes the source first (shrinking the list to targetCount - 1), then
            // clamps, so the landed slot is the clamped destination; equal to the source slot
            // means no change.
            var landed = Math.Max(0, Math.Min(destination, targetCount - 1));
            if (landed == sourceIndex) return null;
        }
        return new SessionResolution(workspace, dropChildIndex, destination);
    }

    /// <summary>Resolves a batch session drop into one remove-all/insert-block move. sources must
    /// be in the dragged block's intended order. The returned Destination is the target index
    /// AFTER all dragged sessions have been removed from their original workspaces.</summary>
    public static SessionResolution? ResolveSessions(IReadOnlyList<SessionSource> sources,
                                                     SessionDropTarget target, int childIndex)
    {
        if (sources.Count == 0) return null;
        var (workspace, targetCount, dropChildIndex) = Unpack(target, childIndex);

        var rawDestination = dropChildIndex == OnItemIndex ? targetCount : dropChildIndex;
        var sourceIndicesInTarget = sources.Where(s => s.Workspace == workspace)
            .Select(s => s.Index).OrderBy(i => i).ToList();
        var removedBeforeDestination = sourceIndicesInTarget.Count(i => i < rawDestination);
        var destination = rawDestination - removedBeforeDestination;

        if (sourceIndicesInTarget.Count > 0 &&
            sourceIndicesInTarget.Count == sources.Count &&
            sourceIndicesInTarget.SequenceEqual(
                Enumerable.Range(sourceIndicesInTarget[0], sourceIndicesInTarget.Count)) &&
            destination == sourceIndicesInTarget[0])
        {
            return null;
        }

        return new SessionResolution(workspace, dropChildIndex, destination);
    }

    /// <summary>Resolves an anchor-relative session placement (control --after/--before) into the
    /// same move ResolveSession produces for a drag. placeAfter lands just after the anchor row
    /// (via OnItemIndex → anchorIndex + 1); otherwise it lands at the anchor's slot. Reuses the
    /// drop math verbatim, so the post-removal off-by-one, cross-workspace index space, and
    /// anchor==source no-op all fall out unchanged.</summary>
    public static SessionResolution? ResolveRelative((Guid Workspace, int Index) source,
                                                     (Guid Workspace, int Index, int Count) anchor,
                                                     bool placeAfter)
    {
        var target = new SessionDropTarget.SessionRow(anchor.Workspace, anchor.Index, anchor.Count);
        var childIndex = placeAfter ? OnItemIndex : anchor.Index;
        return ResolveSession(source.Workspace, source.Index, target, childIndex);
    }

    /// <summary>The destination of a dragged workspace (Destination is the POST-removal index
    /// AppStore.MoveWorkspace expects), or null for a no-op. Same downward childIndex - 1
    /// adjustment as sessions.</summary>
    public readonly record struct WorkspaceResolution(int DropChildIndex, int Destination);

    /// <summary>Maps a drop slot read off the RENDERED workspace rows onto the full workspace array's
    /// index space, which ResolveWorkspace and AppStore.MoveWorkspace work in. visibleIndices holds the
    /// full-array indices of the rendered workspace rows, in order; under the focus filter they can be
    /// non-contiguous. slot counts the rendered rows whose midpoint sits above the cursor. A drop lands
    /// next to the visible row it was aimed at, never across the hidden workspaces between rows: above
    /// the first rendered row it takes that row's own index, otherwise the index just after the last
    /// rendered row above the cursor. With every workspace rendered it returns slot unchanged. Returns
    /// 0 when nothing is rendered.</summary>
    public static int WorkspaceInsertIndex(IReadOnlyList<int> visibleIndices, int slot)
    {
        if (visibleIndices.Count == 0) return 0;
        if (slot <= 0) return visibleIndices[0];
        return visibleIndices[Math.Min(slot, visibleIndices.Count) - 1] + 1;
    }

    /// <summary>Resolves a top-level workspace reorder (validity — a between-rows root drop — is
    /// the caller's to enforce). count is the pre-removal workspace count.</summary>
    public static WorkspaceResolution? ResolveWorkspace(int sourceIndex, int count, int childIndex)
    {
        var dropChildIndex = childIndex == OnItemIndex ? count : childIndex;
        var destination = dropChildIndex;
        if (sourceIndex < dropChildIndex) destination = dropChildIndex - 1;
        if (sourceIndex == destination) return null;
        return new WorkspaceResolution(dropChildIndex, destination);
    }

    private static (Guid Workspace, int TargetCount, int DropChildIndex) Unpack(
        SessionDropTarget target, int childIndex) => target switch
    {
        SessionDropTarget.WorkspaceRow(var id, var count) => (id, count, childIndex),
        SessionDropTarget.SessionRow(var owner, var index, var count) =>
            (owner, count, childIndex == OnItemIndex ? index + 1 : childIndex),
        _ => throw new ArgumentOutOfRangeException(nameof(target)),
    };

    // MARK: - flagged view (upstream 8088e146)

    /// <summary>A flat or plain flagged-list drop resolved into the arguments of AppStore.MoveFlagged.</summary>
    public readonly record struct FlaggedReorder(IReadOnlyList<Guid> Ids, FlaggedOrderPlacement Placement, Guid Anchor);

    /// <summary>Resolves a drop on the flat or plain flagged list, whose rows are order. A drop ON a row
    /// (onRow) lands after it. A gap drop at childIndex lands before the first undragged row at or below the
    /// gap, else after the last undragged row above it. Null when the order would not change.</summary>
    public static FlaggedReorder? ResolveFlaggedReorder(IReadOnlyList<Guid> order, IReadOnlyList<Guid> dragged,
                                                        Guid? onRow, int childIndex)
    {
        var moving = dragged.ToHashSet();
        var block = order.Where(moving.Contains).ToList();
        if (block.Count == 0) return null;
        FlaggedOrderPlacement placement;
        Guid anchor;
        if (onRow is { } row)
        {
            if (moving.Contains(row) || !order.Contains(row)) return null;
            (placement, anchor) = (FlaggedOrderPlacement.After, row);
        }
        else
        {
            var slot = Math.Clamp(childIndex, 0, order.Count);
            var below = order.Skip(slot).Where(id => !moving.Contains(id)).Select(id => (Guid?)id).FirstOrDefault();
            var above = order.Take(slot).Where(id => !moving.Contains(id)).Select(id => (Guid?)id).LastOrDefault();
            if (below is { } first) (placement, anchor) = (FlaggedOrderPlacement.Before, first);
            else if (above is { } last) (placement, anchor) = (FlaggedOrderPlacement.After, last);
            else return null;
        }
        if (ReorderedFlagged(order, moving, placement, anchor) is null) return null;
        return new FlaggedReorder(block, placement, anchor);
    }

    /// <summary>Maps a gap among a flagged-tree workspace's visible rows to the full workspace's pre-removal
    /// child index ResolveSessions takes. visibleIndices are the flagged rows' full indices, ascending. A gap
    /// above a visible row lands right before it and the gap after the last one right after it, so a hidden
    /// unflagged sibling never crosses the drop. OnItemIndex, a drop ON the workspace row, passes through and
    /// appends after the workspace's last session, flagged or not.</summary>
    public static int FlaggedTreeChildIndex(IReadOnlyList<int> visibleIndices, int slot)
    {
        if (slot == OnItemIndex) return OnItemIndex;
        if (visibleIndices.Count == 0) return 0;
        if (slot >= visibleIndices.Count) return visibleIndices[^1] + 1;
        return visibleIndices[Math.Max(0, slot)];
    }

    /// <summary>Maps a gap among a parent's companions to the workspace's pre-removal child index: they
    /// follow the parent in the session list.</summary>
    public static int CompanionChildIndex(int parentIndex, int slot) => parentIndex + 1 + Math.Max(0, slot);

    /// <summary>The workspace tree as the flagged tree layout sees it: every session, and which are
    /// flagged.</summary>
    public sealed class FlaggedTree(IReadOnlyList<(Guid Id, IReadOnlyList<Guid> Sessions)> workspaces,
                                    IReadOnlySet<Guid> flagged)
    {
        /// <summary>Whether moving dragged as resolution describes changes any workspace's flagged rows or
        /// their order. A move that only shifts hidden unflagged siblings, which the full-tree no-op check in
        /// ResolveSessions cannot see, changes nothing on screen.</summary>
        public bool ChangesView(IReadOnlyList<Guid> dragged, SessionResolution resolution)
        {
            var moving = dragged.ToHashSet();
            var after = workspaces.Select(w => (w.Id, Sessions: w.Sessions.Where(id => !moving.Contains(id)).ToList()))
                .ToList();
            var target = after.FindIndex(w => w.Id == resolution.Workspace);
            if (target < 0) return false;
            var sessions = after[target].Sessions;
            sessions.InsertRange(Math.Clamp(resolution.Destination, 0, sessions.Count), dragged);
            return !after.Zip(workspaces).All(pair =>
                FlaggedRows(pair.First.Sessions).SequenceEqual(FlaggedRows(pair.Second.Sessions)));
        }

        private IEnumerable<Guid> FlaggedRows(IEnumerable<Guid> sessions) => sessions.Where(flagged.Contains);
    }

    // shared with AppStore.MoveFlagged so a drop the sidebar accepts is the move the store applies
    internal static List<Guid>? ReorderedFlagged(IReadOnlyList<Guid> order, IReadOnlySet<Guid> moving,
                                                 FlaggedOrderPlacement placement, Guid anchor)
    {
        var reordered = order.Where(id => !moving.Contains(id)).ToList();
        var anchorIndex = reordered.IndexOf(anchor);
        if (anchorIndex < 0) return null;
        reordered.InsertRange(placement == FlaggedOrderPlacement.Before ? anchorIndex : anchorIndex + 1,
                              order.Where(moving.Contains));
        return reordered.SequenceEqual(order) ? null : reordered;
    }
}
