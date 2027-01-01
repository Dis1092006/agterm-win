using AgTerm.Core.Protocol;

namespace AgTerm.Core.Model;

/// <summary>
/// A user-named group of sessions (e.g. "work", "personal") with a stable UUID identity; its
/// Sessions list holds live Session references.
/// </summary>
public sealed class Workspace
{
    public Workspace(Guid id, string name, List<Session>? sessions = null, bool isExpanded = true, bool isRoot = false)
    {
        Id = id;
        Name = name;
        Sessions = sessions ?? new List<Session>();
        IsExpanded = isExpanded;
        IsRoot = isRoot;
    }

    public Workspace(string name, List<Session>? sessions = null, bool isExpanded = true, bool isRoot = false)
        : this(Guid.NewGuid(), name, sessions, isExpanded, isRoot)
    {
    }

    public Guid Id { get; }

    public string Name { get; set; }

    /// <summary>Whether this is the window's implicit container of top-level sessions rather than a
    /// named workspace. It has an empty name and refuses every workspace-only operation.</summary>
    public bool IsRoot { get; }

    /// <summary>The name a user reads for this container: ControlWorkspaceNode.RootLabel for the root,
    /// else Name.</summary>
    public string Label => IsRoot ? ControlWorkspaceNode.RootLabel : Name;

    public List<Session> Sessions { get; }

    /// <summary>Whether the sidebar row is expanded (its session rows shown). Defaults true so a
    /// freshly created workspace opens; persisted per workspace.</summary>
    public bool IsExpanded { get; set; }

    /// <summary>The workspace's own terminal theme, or null for the global theme. Windows-only:
    /// upstream has no theme per workspace. A name the catalog lacks is kept, so a theme that
    /// comes back with a later theme pack works again.</summary>
    public string? ThemeName { get; set; }

    /// <summary>The Segoe icon name shown on the workspace's sidebar row, or null for the default
    /// icon. Windows-only: upstream has no icon per workspace. The name is stored as given, so one
    /// the catalog lacks is kept.</summary>
    public string? IconName { get; set; }

    /// <summary>The workspace row's own sidebar tint (workspace.tint), or null for none. It colors
    /// only this row; the sessions keep their own tints. A workspace row has no flag, so the flag
    /// part is dropped however the tint arrives.</summary>
    public SidebarTint? Tint
    {
        get => _tint;
        set => _tint = SidebarTint.ForWorkspace(value);
    }

    private SidebarTint? _tint;

    /// <summary>Total unseen-notification count across this workspace's sessions, for the badge on a
    /// collapsed workspace row.</summary>
    public int UnseenCount => Sessions.Sum(s => s.UnseenCount);

    /// <summary>Captures the persisted value of this workspace. Only a collapsed workspace writes the
    /// flag; an expanded one omits it, so an all-expanded tree serializes identically to a legacy
    /// snapshot.</summary>
    public WorkspaceSnapshot ToSnapshot() => new()
    {
        Id = Id,
        Name = Name,
        Sessions = Sessions.Where(s => s.IsPersistable).Select(s => s.ToSnapshot()).ToArray(),
        Collapsed = IsExpanded ? null : true,
        Tint = Tint,
        Root = IsRoot ? true : null,
        Theme = ThemeName,
        Icon = IconName,
    };
}
