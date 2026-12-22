namespace AgTerm.Xterm;

public enum SidebarConfirmationKind
{
    CloseSession,
    CloseSessions,
    ClearFlagged,
    DeleteWorkspace,
    DeleteWindow,
}

public sealed record SidebarConfirmationRequest(
    SidebarConfirmationKind Kind,
    string Title,
    string Message,
    string PrimaryButtonText)
{
    /// <summary>The question before a workspace or a window goes with its sessions (upstream
    /// AppActions.swift confirmDelete).</summary>
    public static SidebarConfirmationRequest Delete(
        SidebarConfirmationKind kind, string name, int sessionCount, bool graceUndo)
    {
        var closed = sessionCount == 1 ? "its session" : $"{sessionCount} sessions";
        var suffix = graceUndo
            ? "after a short undo window."
            : "immediately. You can reopen it from File > Open Recent.";
        return new SidebarConfirmationRequest(kind, $"Delete “{name}”?", $"This closes {closed} {suffix}", "Delete");
    }

    /// <summary>Whether the window delete action goes ahead. An empty window goes without a question.</summary>
    public static async Task<bool> ConfirmWindowDeleteAsync(
        string name, int sessionCount, bool graceUndo, Func<SidebarConfirmationRequest, Task<bool>> confirm) =>
        sessionCount == 0
        || await confirm(Delete(SidebarConfirmationKind.DeleteWindow, name, sessionCount, graceUndo));
}

public readonly record struct SidebarCloseOptions(bool Confirm, bool GraceUndo);