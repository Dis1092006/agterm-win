namespace AgTerm.Xterm.Tests;

public sealed class DeleteConfirmationTests
{
    [Theory]
    [InlineData(1, true, "This closes its session after a short undo window.")]
    [InlineData(1, false, "This closes its session immediately. You can reopen it from File > Open Recent.")]
    [InlineData(3, true, "This closes 3 sessions after a short undo window.")]
    [InlineData(3, false, "This closes 3 sessions immediately. You can reopen it from File > Open Recent.")]
    public async Task Deleting_a_window_with_sessions_asks_as_deleting_a_workspace_does(
        int sessions, bool graceUndo, string message)
    {
        SidebarConfirmationRequest? asked = null;

        await SidebarConfirmationRequest.ConfirmWindowDeleteAsync("build", sessions, graceUndo, request =>
        {
            asked = request;
            return Task.FromResult(true);
        });

        Assert.Equal(
            new SidebarConfirmationRequest(SidebarConfirmationKind.DeleteWindow, "Delete “build”?", message, "Delete"),
            asked);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_answer_decides_whether_a_window_with_sessions_is_deleted(bool answer)
    {
        Assert.Equal(answer, await SidebarConfirmationRequest.ConfirmWindowDeleteAsync(
            "build", 2, graceUndo: true, _ => Task.FromResult(answer)));
    }

    // upstream deleteActiveWindow: an empty window deletes without a prompt
    [Fact]
    public async Task A_window_without_sessions_is_deleted_without_a_question()
    {
        var asked = false;

        var delete = await SidebarConfirmationRequest.ConfirmWindowDeleteAsync("build", 0, graceUndo: true, _ =>
        {
            asked = true;
            return Task.FromResult(false);
        });

        Assert.True(delete);
        Assert.False(asked);
    }
}
