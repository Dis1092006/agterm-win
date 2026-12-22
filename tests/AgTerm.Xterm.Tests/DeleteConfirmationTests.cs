namespace AgTerm.Xterm.Tests;

public sealed class DeleteConfirmationTests
{
    // a deleted window keeps no undo and no Open Recent entry, so the question does not offer either
    [Theory]
    [InlineData(1, "This closes its session. It cannot be undone.")]
    [InlineData(3, "This closes 3 sessions. It cannot be undone.")]
    public async Task Deleting_a_window_with_sessions_asks_and_says_it_cannot_be_undone(int sessions, string message)
    {
        SidebarConfirmationRequest? asked = null;

        await SidebarConfirmationRequest.DeleteWindowAsync("build", sessions, request =>
        {
            asked = request;
            return Task.FromResult(true);
        }, () => Task.CompletedTask);

        Assert.Equal(
            new SidebarConfirmationRequest(SidebarConfirmationKind.DeleteWindow, "Delete “build”?", message, "Delete"),
            asked);
    }

    [Theory]
    [InlineData(1, true, "This closes its session after a short undo window.")]
    [InlineData(3, false, "This closes 3 sessions immediately. You can reopen it from File > Open Recent.")]
    public void Deleting_a_workspace_keeps_its_undo_and_reopen_wording(int sessions, bool graceUndo, string message)
    {
        Assert.Equal(
            message,
            SidebarConfirmationRequest.Delete(SidebarConfirmationKind.DeleteWorkspace, "build", sessions, graceUndo).Message);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public async Task The_answer_decides_whether_a_window_with_sessions_is_deleted(bool answer, int deletes)
    {
        var deleted = 0;

        await SidebarConfirmationRequest.DeleteWindowAsync("build", 2, _ => Task.FromResult(answer), () =>
        {
            deleted++;
            return Task.CompletedTask;
        });

        Assert.Equal(deletes, deleted);
    }

    // upstream deleteActiveWindow: an empty window deletes without a prompt
    [Fact]
    public async Task A_window_without_sessions_is_deleted_without_a_question()
    {
        var asked = false;
        var deleted = 0;

        await SidebarConfirmationRequest.DeleteWindowAsync("build", 0, _ =>
        {
            asked = true;
            return Task.FromResult(false);
        }, () =>
        {
            deleted++;
            return Task.CompletedTask;
        });

        Assert.Equal(1, deleted);
        Assert.False(asked);
    }
}
