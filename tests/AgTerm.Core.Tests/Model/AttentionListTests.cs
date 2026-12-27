using AgTerm.Core.Model;
using AgTerm.Core.Protocol;
using AgTerm.Core.Tests.Ported;

namespace AgTerm.Core.Tests.Model;

/// <summary>The attention list over all open windows (upstream #596 attentionAcrossWindows).</summary>
public sealed class AttentionListTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private static (AppStore Store, Guid Workspace) Window(string workspace)
    {
        var store = AppStoreFixtures.MakeStore();
        return (store, store.AddWorkspace(workspace).Id);
    }

    private static Session Add(
        (AppStore Store, Guid Workspace) window, string name, AgentStatus status, DateTimeOffset? changedAt)
    {
        var session = window.Store.AddSession(window.Workspace, @"C:\work", select: false)!;
        session.CustomName = name;
        window.Store.SetAgentIndicator(new AgentIndicator(status), session.Id);
        session.StatusChangedAt = changedAt;
        return session;
    }

    private static AttentionWindowRows Rows((AppStore Store, Guid Workspace) window, string name) =>
        new(Guid.NewGuid(), name, window.Store.AttentionRows());

    [Fact]
    public void Status_ranks_before_the_window_order()
    {
        var first = Window("one");
        var second = Window("two");
        Add(first, "done", AgentStatus.Completed, Now);
        Add(first, "busy", AgentStatus.Active, Now);
        Add(second, "waits", AgentStatus.Blocked, Now.AddHours(-1));

        var entries = AttentionList.Across([Rows(first, "A"), Rows(second, "B")]);

        Assert.Equal(["waits", "busy", "done"], entries.Select(entry => entry.Title));
    }

    [Fact]
    public void One_rank_goes_newest_first_over_the_windows_and_an_unstamped_session_goes_last()
    {
        var first = Window("one");
        var second = Window("two");
        Add(first, "older", AgentStatus.Blocked, Now.AddMinutes(-5));
        Add(first, "unstamped", AgentStatus.Blocked, null);
        Add(second, "newer", AgentStatus.Blocked, Now);
        Add(second, "oldest", AgentStatus.Blocked, Now.AddMinutes(-9));

        var entries = AttentionList.Across([Rows(first, "A"), Rows(second, "B")]);

        Assert.Equal(["newer", "older", "oldest", "unstamped"], entries.Select(entry => entry.Title));
    }

    [Fact]
    public void An_equal_stamp_keeps_the_library_order()
    {
        var first = Window("one");
        var second = Window("two");
        Add(second, "b", AgentStatus.Active, Now);
        Add(first, "a", AgentStatus.Active, Now);

        Assert.Equal(["a", "b"], AttentionList.Across([Rows(first, "A"), Rows(second, "B")]).Select(entry => entry.Title));
    }

    [Fact]
    public void One_window_gives_the_list_of_its_store()
    {
        var window = Window("one");
        Add(window, "done", AgentStatus.Completed, Now);
        Add(window, "waits", AgentStatus.Blocked, Now.AddMinutes(-5));
        Add(window, "idle", AgentStatus.Idle, Now);

        Assert.Equal(
            window.Store.AttentionSessions.Select(session => session.Id),
            AttentionList.Across([Rows(window, "A")]).Select(entry => entry.SessionId));
    }

    [Fact]
    public void The_subtitle_names_the_window_only_when_several_are_open()
    {
        var first = Window("work");
        var second = Window("home");
        Add(first, "api", AgentStatus.Active, Now);

        Assert.Equal(@"work · C:\work", Assert.Single(AttentionList.Across([Rows(first, "Main")])).Subtitle);
        // the second window has nothing to list, it is still open
        Assert.Equal(@"Main · work · C:\work",
            Assert.Single(AttentionList.Across([Rows(first, "Main"), Rows(second, "Side")])).Subtitle);
    }

    [Fact]
    public void An_entry_carries_its_window_and_its_indicator()
    {
        var window = Window("work");
        var session = Add(window, "api", AgentStatus.Active, Now);
        window.Store.SetAgentIndicator(new AgentIndicator(AgentStatus.Blocked, Color: "#123456"), session.Id);
        var rows = Rows(window, "Main");

        var entry = Assert.Single(AttentionList.Across([rows]));

        Assert.Equal(rows.WindowId, entry.WindowId);
        Assert.Equal(session.Id, entry.SessionId);
        Assert.Equal(AgentStatus.Blocked, entry.Indicator.Status);
        Assert.Equal("#123456", entry.Indicator.Color);
    }

    [Fact]
    public void A_companion_is_named_after_its_parent()
    {
        var window = Window("work");
        var api = window.Store.AddSession(window.Workspace, @"C:\work", select: false)!;
        api.CustomName = "api";
        var logs = window.Store.AddCompanion(api.Id, new CompanionOptions { Name = "logs", Select = false })!;
        window.Store.SetAgentIndicator(new AgentIndicator(AgentStatus.Active), logs.Id);

        Assert.Equal("api › logs", Assert.Single(AttentionList.Across([Rows(window, "Main")])).Title);
    }
}