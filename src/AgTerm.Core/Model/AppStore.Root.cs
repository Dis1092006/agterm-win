using AgTerm.Core.Protocol;

namespace AgTerm.Core.Model;

// A window's top-level sessions live in one implicit root Workspace (upstream 078c2829). It is stored
// LAST, so every named index (workspace.move, Recent Closed placement) keeps its meaning, and shown
// FIRST. Only a store that owns its tree has one: the load boundary calls EnsureRoot, while a store
// built directly has none.

public sealed partial class AppStore
{
    public const string RootRefusalError = "top-level sessions are not a workspace";

    /// <summary>The root container; null for a store that has not been given one.</summary>
    public Workspace? RootWorkspace => Workspaces.FirstOrDefault(w => w.IsRoot);

    /// <summary>Every workspace but the root.</summary>
    public List<Workspace> NamedWorkspaces => Workspaces.Where(w => !w.IsRoot).ToList();

    /// <summary>The sidebar's order: the root, then the named workspaces.</summary>
    public List<Workspace> DisplayWorkspaces =>
        RootWorkspace is { } root ? [root, .. NamedWorkspaces] : Workspaces;

    internal int? NamedWorkspaceIndex(Guid id)
    {
        var index = Workspaces.FindIndex(w => w.Id == id && !w.IsRoot);
        return index < 0 ? null : index;
    }

    /// <summary>Where a named workspace is inserted to land after every other one.</summary>
    internal int NamedEndIndex
    {
        get
        {
            var index = Workspaces.FindIndex(w => w.IsRoot);
            return index < 0 ? Workspaces.Count : index;
        }
    }

    /// <summary>Whether new sessions land in the root.</summary>
    public bool IsCurrentWorkspaceRoot =>
        CurrentWorkspaceId is { } current && current == RootWorkspace?.Id;

    /// <summary>The refusal a workspace-only command answers when it resolved to the root; null for a
    /// named workspace.</summary>
    public string? RootRefusal(Guid workspaceId) =>
        RootWorkspace?.Id == workspaceId ? RootRefusalError : null;

    /// <summary>Resolves a workspace target in this store: "root" names the root, anything else is an
    /// id, a unique prefix or "active" (CurrentWorkspaceId).</summary>
    public TargetResolution ResolveWorkspaceTarget(string target)
    {
        if (target != ControlWorkspaceNode.RootTarget)
            return ControlResolve.Resolve(target, Workspaces.Select(w => w.Id).ToList(), CurrentWorkspaceId);
        return RootWorkspace is { } root ? TargetResolution.Resolved(root.Id) : TargetResolution.NotFound();
    }

    /// <summary>Mints an empty root when there is none and stores it last. Returns whether the tree
    /// changed, so the load boundary knows to persist a minted id. A second root in a snapshot is
    /// folded by Restore.</summary>
    public bool EnsureRoot()
    {
        var index = Workspaces.FindIndex(w => w.IsRoot);
        if (index < 0)
        {
            Workspaces.Add(new Workspace("", isRoot: true));
            return true;
        }
        if (index == Workspaces.Count - 1) return false;
        var root = Workspaces[index];
        Workspaces.RemoveAt(index);
        Workspaces.Add(root);
        return true;
    }
}
