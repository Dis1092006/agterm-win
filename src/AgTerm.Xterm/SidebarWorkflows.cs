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
        string name, int sessionCount, Func<SidebarConfirmationRequest, Task<bool>> confirm) =>
        sessionCount == 0
        || await confirm(DeleteWindow(name, sessionCount));

    // upstream reuses the workspace wording, but a deleted window keeps no undo and no Open Recent entry
    private static SidebarConfirmationRequest DeleteWindow(string name, int sessionCount)
    {
        var closed = sessionCount == 1 ? "its session" : $"{sessionCount} sessions";
        return new SidebarConfirmationRequest(
            SidebarConfirmationKind.DeleteWindow, $"Delete “{name}”?", $"This closes {closed}. It cannot be undone.", "Delete");
    }
}

public readonly record struct SidebarCloseOptions(bool Confirm, bool GraceUndo);