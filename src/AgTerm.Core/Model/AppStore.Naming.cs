namespace AgTerm.Core.Model;

// Naming (port of AppStore+Naming.swift)

public sealed partial class AppStore
{
    /// <summary>Sets a session's custom name, with a blank value restoring its automatic display name.</summary>
    public void RenameSession(Guid sessionId, string to)
    {
        if (SessionWithId(sessionId) is not { } session) return;
        var renamed = Session.TrimmedOrNull(TerminalText.Sanitized(to));
        if (session.CustomName == renamed) return;
        session.CustomName = renamed;
        ScheduleTreeChanged();
        Save();
    }

    /// <summary>Sets or clears (null) what a session is about. Returns whether anything changed; an
    /// unknown session or an unchanged value is a no-op with no save and no event. The caller has
    /// already validated the text (Session.ValidateContext).</summary>
    public bool SetContext(string? context, Guid sessionId)
    {
        if (SessionWithId(sessionId) is not { } session || session.Context == context) return false;
        session.Context = context;
        ScheduleTreeChanged();
        Save();
        return true;
    }

    /// <summary>Renames a workspace. Blank and same-value names are structural no-ops.</summary>
    public void RenameWorkspace(Guid workspaceId, string to)
    {
        if (Session.TrimmedOrNull(TerminalText.Sanitized(to)) is not { } trimmed) return;
        var index = Workspaces.FindIndex(w => w.Id == workspaceId);
        if (index < 0 || Workspaces[index].Name == trimmed) return;
        Workspaces[index].Name = trimmed;
        ScheduleTreeChanged();
        Save();
    }

    /// <summary>A session's name in a list that drops the tree: "parent › child" for a companion. The
    /// sidebar tree and a rename keep the bare DisplayName.</summary>
    public string ListLabel(Session session) =>
        ParentOf(session) is { } parent ? $"{parent.DisplayName} › {session.DisplayName}" : session.DisplayName;

    /// <summary>Sorts sessions A-Z by label for a flat list, each parent followed by its companions in input
    /// order, wherever they sit in the input. A companion listed without its parent sorts on its own
    /// label.</summary>
    public IReadOnlyList<Session> ListOrdered(IReadOnlyList<Session> sessions)
    {
        var listed = sessions.Select(s => s.Id).ToHashSet();
        var members = sessions.Where(HasListedParent).ToLookup(s => s.ParentId!.Value);
        return
        [
            .. sessions.Where(s => !HasListedParent(s))
                .OrderBy(ListLabel, StringComparer.CurrentCultureIgnoreCase)
                .SelectMany(s => members[s.Id].Prepend(s)),
        ];

        bool HasListedParent(Session session) => session.ParentId is { } parent && listed.Contains(parent);
    }
}
