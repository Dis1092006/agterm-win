using AgTerm.Core.Model;
using AgTerm.Core.Protocol;

namespace AgTerm.Core.Tests.Ported;

/// <summary>Ported from agtermCore AppStoreCompanionsTests.swift (remote cases left out: the port
/// has none of them).</summary>
public class AppStoreCompanionsTests
{
    private const double Grace = 60;

    /// <summary>Workspace "work" holding parent, its two companions and an unrelated session.</summary>
    private sealed class CompanionGroup
    {
        public AppStore Store { get; } = AppStoreFixtures.MakeStore();
        public Workspace Work { get; }
        public Workspace Personal { get; }
        public Session Parent { get; }
        public Session First { get; }
        public Session Second { get; }
        public Session After { get; }

        public CompanionGroup()
        {
            Work = Store.AddWorkspace("work");
            Personal = Store.AddWorkspace("personal");
            Parent = Store.AddSession(Work.Id, "/parent")!;
            After = Store.AddSession(Work.Id, "/after")!;
            First = Store.AddCompanion(Parent.Id)!;
            Second = Store.AddCompanion(Parent.Id)!;
        }

        public Guid[] Order => Ids(Work);
    }

    private static Guid[] Ids(Workspace workspace) => [.. workspace.Sessions.Select(s => s.Id)];

    [Fact]
    public void Checked_close_includes_folded_and_page_companions_and_ignores_list_order()
    {
        var g = new CompanionGroup();
        var page = g.Store.AddPageCompanion(g.Parent.Id, Page(), select: false)!;
        Assert.True(g.Store.SetSessionExpanded(g.Parent.Id, false));

        var result = g.Store.CloseSessionChecked(g.Parent.Id, Expect(page.Id, g.Second.Id, g.First.Id));

        Assert.Null(result.Refusal);
        Assert.Equal([g.Parent.Id, g.First.Id, g.Second.Id, page.Id], result.Closed);
        Assert.Equal([g.After.Id], g.Order);
        Assert.Equal([g.After.Id], g.Store.CloseSessionChecked(g.After.Id, Expect()).Closed);
        Assert.Empty(g.Order);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Checked_close_refuses_missing_or_replaced_companions(bool replace)
    {
        var g = new CompanionGroup();
        g.Store.CloseSession(g.First.Id);
        if (replace) Assert.NotNull(g.Store.AddCompanion(g.Parent.Id));
        var before = g.Order;

        var result = g.Store.CloseSessionChecked(g.Parent.Id, Expect(g.First.Id, g.Second.Id));

        Assert.Equal(CheckedCloseRefusal.CompanionsChanged, result.Refusal);
        Assert.Empty(result.Closed);
        Assert.Equal(before, g.Order);
    }

    [Fact]
    public void Checked_close_refuses_an_unknown_session()
    {
        var g = new CompanionGroup();

        Assert.Equal(CheckedCloseRefusal.MissingSession,
            g.Store.CloseSessionChecked(Guid.NewGuid(), Expect()).Refusal);
    }

    [Fact]
    public void Checked_close_refuses_a_duplicated_companion_id()
    {
        var g = new CompanionGroup();
        g.Work.Sessions.Insert(0, new Session("/tmp", g.First.Id));
        var before = g.Order;

        var result = g.Store.CloseSessionChecked(g.Parent.Id, Expect(g.First.Id, g.Second.Id));

        Assert.Equal(CheckedCloseRefusal.AmbiguousSession, result.Refusal);
        Assert.Equal(before, g.Order);
    }

    [Fact]
    public void Checked_close_calls_a_parent_listed_twice_ambiguous_when_the_first_copy_has_no_companions()
    {
        var g = new CompanionGroup();
        g.Work.Sessions.Insert(0, new Session("/copy", g.Parent.Id));
        var before = g.Order;

        var result = g.Store.CloseSessionChecked(g.Parent.Id, Expect(g.First.Id, g.Second.Id));

        Assert.Equal(CheckedCloseRefusal.AmbiguousSession, result.Refusal);
        Assert.Equal(before, g.Order);
    }

    [Fact]
    public void Checked_close_refuses_a_companion_stored_apart_from_its_parent()
    {
        var g = new CompanionGroup();
        g.Work.Sessions.Remove(g.Second);
        g.Personal.Sessions.Add(g.Second);
        var before = g.Order;

        var result = g.Store.CloseSessionChecked(g.Parent.Id, Expect(g.First.Id, g.Second.Id));

        Assert.Equal(CheckedCloseRefusal.AmbiguousSession, result.Refusal);
        Assert.Empty(result.Closed);
        Assert.Equal(before, g.Order);
        Assert.Equal([g.Second.Id], Ids(g.Personal));
    }

    // upstream checkedCloseUsesParentIDsAfterPartiallyReopeningAWorkspace keeps the reopened companion linked to
    // its parent in another workspace; the port's reopen regroups and drops that link, so no group spans two workspaces
    [Fact]
    public void Checked_close_after_partially_reopening_a_workspace_sees_the_companion_as_its_own_session()
    {
        var store = AppStoreFixtures.MakeStore();
        var home = store.AddWorkspace("home");
        var parent = store.AddSession(home.Id, "/parent")!;
        var neighbor = new SessionSnapshot { Id = Guid.NewGuid(), Cwd = "/neighbor" };
        var companion = new SessionSnapshot { Id = Guid.NewGuid(), Cwd = "/companion", ParentId = parent.Id };
        var workspace = new WorkspaceSnapshot
        {
            Id = Guid.NewGuid(), Name = "reopened", Sessions = [neighbor, store.SessionSnapshot(parent), companion],
        };
        Assert.True(store.RestoreRecentClosed(new RecentClosedItem
        {
            Id = Guid.NewGuid(), Kind = RecentClosedKind.Workspace, Title = workspace.Name,
            Workspace = new RecentClosedWorkspace { Snapshot = workspace },
        }));

        Assert.Null(store.SessionWithId(companion.Id)!.ParentId);
        Assert.Equal(CheckedCloseRefusal.CompanionsChanged,
            store.CloseSessionChecked(parent.Id, Expect(companion.Id)).Refusal);
        Assert.Equal([parent.Id], store.CloseSessionChecked(parent.Id, Expect()).Closed);
        Assert.NotNull(store.SessionWithId(companion.Id));
    }

    [Fact]
    public void Checked_close_leaves_a_companion_pending_undo_parked()
    {
        var g = new CompanionGroup();
        Assert.True(g.Store.SoftCloseSession(g.First.Id, Grace));

        var result = g.Store.CloseSessionChecked(g.Parent.Id, Expect(g.Second.Id));

        Assert.Equal(CheckedCloseRefusal.ParkedCompanions, result.Refusal);
        Assert.Equal([g.Parent.Id, g.Second.Id, g.After.Id], g.Order);
        Assert.Same(g.First, g.Store.PendingCloseSession(g.First.Id));
        Assert.True(g.Store.UndoPendingClose());
    }

    [Fact]
    public void Checked_close_answers_the_recent_closed_entry_of_the_group()
    {
        var (store, recentClosed, _) = AppStoreFixtures.MakeStoreWithRecentClosed();
        var work = store.AddWorkspace("work");
        var parent = store.AddSession(work.Id, "/parent")!;
        var companion = store.AddCompanion(parent.Id)!;

        var result = store.CloseSessionChecked(parent.Id, Expect(companion.Id));

        var entry = Assert.Single(recentClosed.Load());
        Assert.Equal(entry.Id, result.Recent);
        Assert.Equal(companion.Id, Assert.Single(entry.Session!.Companions!).Id);
    }

    private static HashSet<Guid> Expect(params Guid[] ids) => [.. ids];

    [Fact]
    public void A_companion_lands_after_the_parents_last_companion()
    {
        var g = new CompanionGroup();

        Assert.Equal([g.Parent.Id, g.First.Id, g.Second.Id, g.After.Id], g.Order);
        Assert.Equal(g.Parent.Id, g.First.ParentId);
        Assert.Equal([g.First.Id, g.Second.Id], g.Store.Companions(g.Parent.Id).Select(s => s.Id));
        Assert.Empty(g.Store.Companions(g.First.Id));
        Assert.Same(g.Parent, g.Store.ParentOf(g.First));
        Assert.Null(g.Store.ParentOf(g.Parent));
    }

    [Fact]
    public void A_companion_takes_its_creation_tint()
    {
        var g = new CompanionGroup();
        var tint = new SidebarTint(TintColor.Blue);

        var tinted = g.Store.AddCompanion(g.Parent.Id, new CompanionOptions { Tint = tint })!;

        Assert.Equal(tint, tinted.Tint);
    }

    [Fact]
    public void A_companion_of_a_companion_becomes_a_sibling()
    {
        var g = new CompanionGroup();

        var third = g.Store.AddCompanion(g.First.Id)!;

        Assert.Equal(g.Parent.Id, third.ParentId);
        Assert.Equal([g.Parent.Id, g.First.Id, g.Second.Id, third.Id, g.After.Id], g.Order);
    }

    [Fact]
    public void A_companion_starts_in_the_parents_cwd_unless_given_one()
    {
        var store = AppStoreFixtures.MakeStore();
        var parent = store.AddSession(store.AddWorkspace("work").Id, "/parent/dir")!;

        var companion = store.AddCompanion(parent.Id, new CompanionOptions { Command = "lazygit", Name = "git", Wait = true })!;

        Assert.Equal("/parent/dir", companion.InitialCwd);
        Assert.Equal("lazygit", companion.InitialCommand);
        Assert.Equal("git", companion.CustomName);
        Assert.True(companion.CommandWait);
        Assert.Equal(companion.Id, store.SelectedSessionId);
        Assert.Equal("/given", store.AddCompanion(parent.Id, new CompanionOptions { Cwd = "/given" })!.InitialCwd);
    }

    [Fact]
    public void A_background_companion_keeps_the_selection()
    {
        var store = AppStoreFixtures.MakeStore();
        var parent = store.AddSession(store.AddWorkspace("work").Id, "/parent")!;

        store.AddCompanion(parent.Id, new CompanionOptions { Select = false });

        Assert.Equal(parent.Id, store.SelectedSessionId);
    }

    [Fact]
    public void An_unknown_parent_is_refused()
    {
        var store = AppStoreFixtures.MakeStore();
        var workspace = store.AddWorkspace("work");

        Assert.Null(store.AddCompanion(Guid.NewGuid()));
        Assert.Empty(workspace.Sessions);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void A_top_level_session_inserted_inside_a_group_lands_after_it(int index)
    {
        var g = new CompanionGroup();

        var inserted = g.Store.AddSession(g.Work.Id, "/new", at: index)!;

        Assert.Equal([g.Parent.Id, g.First.Id, g.Second.Id, inserted.Id, g.After.Id], g.Order);
    }

    [Fact]
    public void Insertion_before_the_parent_stays_before_the_group()
    {
        var g = new CompanionGroup();

        var inserted = g.Store.AddSession(g.Work.Id, "/new", at: 0)!;

        Assert.Equal([inserted.Id, g.Parent.Id, g.First.Id, g.Second.Id, g.After.Id], g.Order);
    }

    [Fact]
    public void A_plain_duplicate_of_a_parent_lands_after_its_group()
    {
        var g = new CompanionGroup();

        var duplicate = g.Store.DuplicateSession(g.Parent.Id)!;

        Assert.Null(duplicate.ParentId);
        Assert.Equal([g.Parent.Id, g.First.Id, g.Second.Id, duplicate.Id, g.After.Id], g.Order);
    }

    [Fact]
    public void An_undone_close_of_a_top_level_session_lands_outside_a_group_that_grew_into_its_slot()
    {
        var g = new CompanionGroup();
        Assert.True(g.Store.SoftCloseSession(g.After.Id, Grace));
        var third = g.Store.AddCompanion(g.Parent.Id)!;

        Assert.True(g.Store.UndoPendingClose());

        Assert.Equal([g.Parent.Id, g.First.Id, g.Second.Id, third.Id, g.After.Id], g.Order);
    }

    [Fact]
    public void Closing_a_parent_closes_its_companions_and_records_one_group_entry()
    {
        var (store, recent, _) = AppStoreFixtures.MakeStoreWithRecentClosed();
        var workspace = store.AddWorkspace("work");
        var parent = store.AddSession(workspace.Id, "/parent")!;
        var other = store.AddSession(workspace.Id, "/other")!;
        var first = store.AddCompanion(parent.Id)!;
        var second = store.AddCompanion(parent.Id)!;
        store.SelectSession(second.Id);

        store.CloseSession(parent.Id);

        Assert.Equal([other.Id], Ids(workspace));
        Assert.Equal(other.Id, store.SelectedSessionId);
        var item = Assert.Single(recent.Load());
        Assert.Equal(parent.Id, item.Session!.Snapshot.Id);
        Assert.Equal([first.Id, second.Id], item.Session.Companions!.Select(s => s.Id));
    }

    [Fact]
    public void Closing_a_companion_closes_only_it()
    {
        var g = new CompanionGroup();

        g.Store.CloseSession(g.First.Id);

        Assert.Equal([g.Parent.Id, g.Second.Id, g.After.Id], g.Order);
    }

    [Fact]
    public void Soft_closing_a_parent_is_one_undo_for_the_whole_group()
    {
        var (store, recent, _) = AppStoreFixtures.MakeStoreWithRecentClosed();
        var workspace = store.AddWorkspace("work");
        var parent = store.AddSession(workspace.Id, "/parent")!;
        var after = store.AddSession(workspace.Id, "/after")!;
        var first = store.AddCompanion(parent.Id)!;
        var second = store.AddCompanion(parent.Id)!;

        Assert.True(store.SoftCloseSession(parent.Id, Grace));
        Assert.Equal([after.Id], Ids(workspace));
        Assert.Equal([first.Id, second.Id], Assert.Single(recent.Load()).Session!.Companions!.Select(s => s.Id));

        Assert.True(store.UndoPendingClose());
        Assert.Equal([parent.Id, first.Id, second.Id, after.Id], Ids(workspace));
        Assert.Equal(parent.Id, first.ParentId);
        Assert.Equal(parent.Id, second.ParentId);
        Assert.Empty(recent.Load());
    }

    [Fact]
    public void A_batch_close_naming_a_parent_takes_its_companions()
    {
        var g = new CompanionGroup();

        Assert.True(g.Store.SoftCloseSessions([g.Parent.Id, g.After.Id], Grace));
        Assert.Empty(g.Order);

        Assert.True(g.Store.UndoPendingClose());
        Assert.Equal([g.Parent.Id, g.First.Id, g.Second.Id, g.After.Id], g.Order);
    }

    [Fact]
    public void Only_a_parent_with_companions_folds()
    {
        var g = new CompanionGroup();

        Assert.True(g.Store.SetSessionExpanded(g.Parent.Id, false));
        Assert.False(g.Parent.IsExpanded);
        Assert.False(g.Store.SetSessionExpanded(g.After.Id, false));
        Assert.True(g.After.IsExpanded);
        Assert.False(g.Store.SetSessionExpanded(g.First.Id, false));
        Assert.True(g.First.IsExpanded);
    }

    [Fact]
    public void Blocked_completed_and_unread_companions_need_attention()
    {
        var g = new CompanionGroup();
        var third = g.Store.AddCompanion(g.Parent.Id)!;
        var fourth = g.Store.AddCompanion(g.Parent.Id)!;
        g.Store.SetAgentIndicator(new AgentIndicator { Status = AgentStatus.Blocked }, g.First.Id);
        g.Store.SetAgentIndicator(new AgentIndicator { Status = AgentStatus.Active }, g.Second.Id);
        g.Store.SetAgentIndicator(new AgentIndicator { Status = AgentStatus.Completed }, third.Id);
        fourth.UnseenCount = 2;
        g.Store.SetAgentIndicator(new AgentIndicator { Status = AgentStatus.Blocked }, g.Parent.Id);

        Assert.Equal([g.First.Id, third.Id, fourth.Id],
            g.Store.CompanionsNeedingAttention(g.Parent.Id).Select(s => s.Id));
        Assert.Empty(g.Store.CompanionsNeedingAttention(g.After.Id));
    }

    [Fact]
    public void Only_a_move_inside_its_group_is_offered_for_a_companion()
    {
        var g = new CompanionGroup();

        Assert.True(g.Store.CanMoveSessions([g.Second.Id], g.Work.Id, 1));
        Assert.True(g.Store.CanMoveSessions([g.Second.Id], g.Work.Id));
        Assert.False(g.Store.CanMoveSessions([g.Second.Id], g.Work.Id, 0));
        Assert.False(g.Store.CanMoveSessions([g.Second.Id], g.Work.Id, 3));
        Assert.False(g.Store.CanMoveSessions([g.Second.Id], g.Personal.Id, 0));
        Assert.True(g.Store.CanMoveSessions([g.Parent.Id], g.Personal.Id));
    }

    [Fact]
    public void A_parent_moves_with_its_companions()
    {
        var g = new CompanionGroup();

        Assert.True(g.Store.MoveSession(g.Parent.Id, g.Personal.Id));

        Assert.Equal([g.After.Id], g.Order);
        Assert.Equal([g.Parent.Id, g.First.Id, g.Second.Id], Ids(g.Personal));
    }

    [Fact]
    public void A_companion_moves_only_among_its_siblings()
    {
        var g = new CompanionGroup();

        Assert.False(g.Store.MoveSession(g.First.Id, g.Personal.Id));
        Assert.False(g.Store.MoveSession(g.First.Id, g.Work.Id, 0));
        Assert.Equal([g.Parent.Id, g.First.Id, g.Second.Id, g.After.Id], g.Order);

        Assert.True(g.Store.MoveSession(g.First.Id, g.Work.Id));
        Assert.Equal([g.Parent.Id, g.Second.Id, g.First.Id, g.After.Id], g.Order);
    }

    [Fact]
    public void A_top_level_move_never_lands_inside_a_group()
    {
        var g = new CompanionGroup();
        var last = g.Store.AddSession(g.Work.Id, "/last")!;

        Assert.True(g.Store.MoveSession(last.Id, g.Work.Id, 1));

        Assert.Equal([g.Parent.Id, g.First.Id, g.Second.Id, last.Id, g.After.Id], g.Order);
    }

    [Fact]
    public void Reordering_steps_over_whole_groups_and_a_companion_inside_its_own()
    {
        var g = new CompanionGroup();

        g.Store.ReorderSession(g.Parent.Id, ReorderDirection.Down);
        Assert.Equal([g.After.Id, g.Parent.Id, g.First.Id, g.Second.Id], g.Order);
        g.Store.ReorderSession(g.After.Id, ReorderDirection.Down);
        Assert.Equal([g.Parent.Id, g.First.Id, g.Second.Id, g.After.Id], g.Order);
        g.Store.ReorderSession(g.After.Id, ReorderDirection.Up);
        Assert.Equal([g.After.Id, g.Parent.Id, g.First.Id, g.Second.Id], g.Order);
        g.Store.ReorderSession(g.After.Id, ReorderDirection.Bottom);
        Assert.Equal([g.Parent.Id, g.First.Id, g.Second.Id, g.After.Id], g.Order);

        g.Store.ReorderSession(g.Second.Id, ReorderDirection.Up);
        Assert.Equal([g.Parent.Id, g.Second.Id, g.First.Id, g.After.Id], g.Order);
        g.Store.ReorderSession(g.Second.Id, ReorderDirection.Up);
        Assert.Equal([g.Parent.Id, g.Second.Id, g.First.Id, g.After.Id], g.Order);
        g.Store.ReorderSession(g.Second.Id, ReorderDirection.Bottom);
        Assert.Equal([g.Parent.Id, g.First.Id, g.Second.Id, g.After.Id], g.Order);
    }

    [Fact]
    public void A_batch_move_carries_groups_and_drops_companions_named_beside_a_parent()
    {
        var g = new CompanionGroup();

        Assert.Equal(4, g.Store.MoveSessions([g.After.Id, g.Second.Id, g.Parent.Id], g.Personal.Id));

        Assert.Empty(g.Order);
        Assert.Equal([g.Parent.Id, g.First.Id, g.Second.Id, g.After.Id], Ids(g.Personal));
    }

    [Fact]
    public void A_companion_batched_with_a_session_already_there_is_not_offered_that_workspace()
    {
        var g = new CompanionGroup();
        var resident = g.Store.AddSession(g.Personal.Id, "/q")!;

        Assert.False(g.Store.CanMoveSessions([g.First.Id, resident.Id], g.Personal.Id));
        Assert.Equal(0, g.Store.MoveSessions([g.First.Id, resident.Id], g.Personal.Id));
    }

    [Fact]
    public void An_undone_companion_close_follows_a_parent_that_moved_away()
    {
        var store = AppStoreFixtures.MakeStore();
        var home = store.AddWorkspace("home");
        var away = store.AddWorkspace("away");
        var parent = store.AddSession(home.Id, "/parent")!;
        var companion = store.AddCompanion(parent.Id)!;
        Assert.True(store.SoftCloseSession(companion.Id, Grace));
        Assert.True(store.MoveSession(parent.Id, away.Id));

        Assert.True(store.UndoPendingClose());

        Assert.Equal(parent.Id, companion.ParentId);
        Assert.Equal([parent.Id, companion.Id], Ids(away));
        Assert.Empty(home.Sessions);
    }

    // a companion parked by a soft close would come back top level after its parent closed for good
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_parents_hard_removal_ends_the_undo_of_its_parked_companions(bool byWorkspace)
    {
        var store = AppStoreFixtures.MakeStore();
        var doomed = store.AddWorkspace("doomed");
        var kept = store.AddWorkspace("kept");
        var parent = store.AddSession(doomed.Id, "/parent")!;
        var other = store.AddSession(kept.Id, "/other")!;
        var parked = store.AddCompanion(parent.Id)!;
        var mate = store.AddCompanion(other.Id)!;
        Assert.True(store.SoftCloseSessions([parked.Id, mate.Id], Grace));

        if (byWorkspace) store.RemoveWorkspace(doomed.Id);
        else store.CloseSession(parent.Id);

        Assert.Null(store.PendingCloseSession(parked.Id));
        Assert.True(store.UndoPendingClose());
        Assert.Null(store.SessionWithId(parked.Id));
        Assert.Equal(other.Id, mate.ParentId);
        Assert.NotNull(store.SessionWithId(mate.Id));
    }

    [Fact]
    public void Finalizing_a_parked_parent_ends_the_undo_of_its_parked_companions()
    {
        var store = AppStoreFixtures.MakeStore();
        var workspace = store.AddWorkspace("work");
        var parent = store.AddSession(workspace.Id, "/parent")!;
        var companion = store.AddCompanion(parent.Id)!;
        var other = store.AddSession(workspace.Id, "/other")!;
        Assert.True(store.SoftCloseSessions([parent.Id, companion.Id, other.Id], Grace));

        Assert.True(store.FinalizePendingCloseOfSession(parent.Id));

        Assert.Null(store.PendingCloseSession(companion.Id));
        Assert.True(store.UndoPendingClose());
        Assert.Null(store.SessionWithId(companion.Id));
        Assert.NotNull(store.SessionWithId(other.Id));
    }

    [Fact]
    public void A_parents_last_pane_exit_starts_a_fresh_shell_in_its_last_cwd()
    {
        var store = AppStoreFixtures.MakeStore();
        var parent = store.AddSession(store.AddWorkspace("work").Id, "/start", command: "lazygit", wait: true)!;
        store.AddCompanion(parent.Id);
        var surface = new SpySurface();
        parent.Surface = surface;
        parent.CurrentCwd = "/moved";
        parent.PendingRestoreCommand = "htop";
        parent.ForegroundCommand = ["htop"];
        parent.PendingForegroundCommand = ["htop"];
        parent.OscTitle = "lazygit";
        store.SetAgentIndicator(new AgentIndicator { Status = AgentStatus.Blocked }, parent.Id);
        var identity = parent.PaneIdentity;

        Assert.Equal(PrimaryPaneExit.Respawned, store.ClosePrimaryPane(parent.Id));

        Assert.NotNull(store.SessionWithId(parent.Id));
        Assert.Equal(1, surface.TeardownCount);
        Assert.Null(parent.Surface);
        Assert.Equal(identity, parent.PaneIdentity);
        Assert.Equal("/moved", parent.InitialCwd);
        Assert.Null(parent.InitialCommand);
        Assert.False(parent.CommandWait);
        Assert.Null(parent.PendingRestoreCommand);
        Assert.Null(parent.ForegroundCommand);
        Assert.Null(parent.PendingForegroundCommand);
        Assert.Null(parent.OscTitle);
        Assert.Equal(AgentStatus.Idle, parent.AgentIndicator.Status);
        Assert.Equal(1, parent.PrimaryRespawns);
    }

    // a shell exiting as soon as it started would respawn forever, saving the store on every turn
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_respawned_shell_that_exits_at_once_closes_the_group(bool throughSplitSlot)
    {
        var store = AppStoreFixtures.MakeStore();
        var parent = store.AddSession(store.AddWorkspace("work").Id, "/start")!;
        var companion = store.AddCompanion(parent.Id)!;
        var start = DateTimeOffset.FromUnixTimeSeconds(1_000);

        parent.Surface = new SpySurface();
        Assert.Equal(PrimaryPaneExit.Respawned, store.ClosePrimaryPane(parent.Id, start));
        parent.Surface = new SpySurface();
        var exit = throughSplitSlot
            ? store.CloseSplitPane(parent.Id, start.AddSeconds(1))
            : store.ClosePrimaryPane(parent.Id, start.AddSeconds(1));

        Assert.Equal(PrimaryPaneExit.Closed, exit);
        Assert.Null(store.SessionWithId(parent.Id));
        Assert.Null(store.SessionWithId(companion.Id));
    }

    [Fact]
    public void A_respawned_shell_that_ran_a_while_respawns_again()
    {
        var store = AppStoreFixtures.MakeStore();
        var parent = store.AddSession(store.AddWorkspace("work").Id, "/start")!;
        store.AddCompanion(parent.Id);
        var start = DateTimeOffset.FromUnixTimeSeconds(1_000);

        parent.Surface = new SpySurface();
        Assert.Equal(PrimaryPaneExit.Respawned, store.ClosePrimaryPane(parent.Id, start));
        parent.Surface = new SpySurface();
        Assert.Equal(PrimaryPaneExit.Respawned, store.ClosePrimaryPane(parent.Id, start.AddSeconds(60)));
        Assert.Equal(2, parent.PrimaryRespawns);
    }

    [Fact]
    public void A_primary_exit_promotes_a_live_split_before_any_respawn()
    {
        var store = AppStoreFixtures.MakeStore();
        var parent = store.AddSession(store.AddWorkspace("work").Id, "/start")!;
        store.AddCompanion(parent.Id);
        store.ToggleSplit(parent.Id);
        parent.Surface = new SpySurface();
        parent.SplitSurface = new SpySurface();

        Assert.Equal(PrimaryPaneExit.Promoted, store.ClosePrimaryPane(parent.Id));
        Assert.Equal(0, parent.PrimaryRespawns);

        Assert.Equal(PrimaryPaneExit.Respawned, store.ClosePrimaryPane(parent.Id));
        Assert.NotNull(store.SessionWithId(parent.Id));
        Assert.Equal(1, parent.PrimaryRespawns);
    }

    [Fact]
    public void A_session_without_companions_still_closes_on_its_last_pane_exit()
    {
        var store = AppStoreFixtures.MakeStore();
        var session = store.AddSession(store.AddWorkspace("work").Id, "/start")!;
        session.Surface = new SpySurface();

        Assert.Equal(PrimaryPaneExit.Closed, store.ClosePrimaryPane(session.Id));
        Assert.Null(store.SessionWithId(session.Id));
    }

    [Fact]
    public void Regrouping_drops_links_without_a_top_level_parent_and_rebuilds_order()
    {
        var parent = new Session("/p");
        var companion = new Session("/c") { ParentId = parent.Id };
        var orphan = new Session("/o") { ParentId = Guid.NewGuid() };
        var chained = new Session("/x") { ParentId = companion.Id };
        var other = new Session("/other");

        var regrouped = AppStore.RegroupedCompanions([companion, other, orphan, parent, chained]);

        Assert.Equal([other.Id, orphan.Id, parent.Id, companion.Id, chained.Id], regrouped.Select(s => s.Id));
        Assert.Null(orphan.ParentId);
        Assert.Null(chained.ParentId);
        Assert.Equal(parent.Id, companion.ParentId);
    }

    [Fact]
    public void Links_and_the_fold_survive_a_relaunch()
    {
        var (store, _, persistence) = AppStoreFixtures.MakeStoreWithRecentClosed();
        var workspace = store.AddWorkspace("work");
        var parent = store.AddSession(workspace.Id, "/parent")!;
        var companion = store.AddCompanion(parent.Id)!;
        store.SetSessionExpanded(parent.Id, false);

        var saved = persistence.Load().Workspaces[0].Sessions;
        Assert.Equal(parent.Id, saved[1].ParentId);
        Assert.True(saved[0].Collapsed);
        Assert.Null(saved[1].Collapsed);

        var relaunched = AppStoreFixtures.MakeStore();
        relaunched.Restore(persistence.Load());

        Assert.False(relaunched.SessionWithId(parent.Id)!.IsExpanded);
        Assert.Equal([companion.Id], relaunched.Companions(parent.Id).Select(s => s.Id));
    }

    [Fact]
    public void Reopening_a_closed_parent_rebuilds_its_group()
    {
        var (store, recent, _) = AppStoreFixtures.MakeStoreWithRecentClosed();
        var workspace = store.AddWorkspace("work");
        var parent = store.AddSession(workspace.Id, "/parent")!;
        var after = store.AddSession(workspace.Id, "/after")!;
        var first = store.AddCompanion(parent.Id)!;
        var second = store.AddCompanion(parent.Id)!;
        store.CloseSession(parent.Id);

        Assert.True(store.RestoreRecentClosed(recent.Load()[0]));

        Assert.Equal([parent.Id, first.Id, second.Id, after.Id], Ids(workspace));
        Assert.Equal([first.Id, second.Id], store.Companions(parent.Id).Select(s => s.Id));
        Assert.Equal(parent.Id, store.SelectedSessionId);
    }

    [Fact]
    public void Reopening_a_lone_companion_needs_its_parent_and_lands_under_it()
    {
        var (store, recent, _) = AppStoreFixtures.MakeStoreWithRecentClosed();
        var home = store.AddWorkspace("home");
        var away = store.AddWorkspace("away");
        var parent = store.AddSession(home.Id, "/parent")!;
        var companion = store.AddCompanion(parent.Id)!;
        store.CloseSession(companion.Id);
        var item = recent.Load()[0];
        store.MoveSession(parent.Id, away.Id);

        Assert.True(store.RestoreRecentClosed(item));
        Assert.Equal([parent.Id, companion.Id], Ids(away));

        store.CloseSession(parent.Id);
        Assert.False(store.RestoreRecentClosed(item));
    }

    // MARK: - page companions

    private static PendingAsk Ask => new("ask-1", "t", null, [], null, null, ControlAskStyle.Terminal,
        ControlAskAlignment.Right, null);

    private static HtmlOverlay Page(string path = "/tmp/p.html") => new(new HtmlSource.File(path, null));

    [Fact]
    public void A_page_companion_shows_its_page_full_size_under_the_parent()
    {
        var g = new CompanionGroup();
        var overlay = Page("/tmp/a/page.html");

        var page = g.Store.AddPageCompanion(g.First.Id, overlay, name: "docs")!;

        Assert.Equal(SessionContent.Page, page.Content);
        Assert.Equal(g.Parent.Id, page.ParentId);
        Assert.Equal("docs", page.DisplayName);
        Assert.Equal([g.Parent.Id, g.First.Id, g.Second.Id, page.Id, g.After.Id], g.Order);
        Assert.Same(overlay, page.HtmlOverlay);
        Assert.Null(page.OverlaySizePercent);
        Assert.Empty(page.HideableOverlaySlots(null));
        Assert.Equal(page.Id, g.Store.SelectedSessionId);
    }

    [Fact]
    public void A_background_page_companion_keeps_the_selection_and_its_color()
    {
        var g = new CompanionGroup();
        var selected = g.Store.SelectedSessionId;

        var page = g.Store.AddPageCompanion(g.Parent.Id, Page(), select: false, backgroundColor: "#102030")!;

        Assert.Equal(selected, g.Store.SelectedSessionId);
        Assert.Equal("#102030", page.OverlayBackgroundColor);
        Assert.Null(g.Store.AddPageCompanion(Guid.NewGuid(), Page()));
    }

    [Fact]
    public void A_page_companion_is_named_for_its_page_and_reports_its_parents_cwd()
    {
        var g = new CompanionGroup();
        var page = g.Store.AddPageCompanion(g.Parent.Id, Page("/tmp/a/report.html"))!;

        Assert.Equal("report.html", page.DisplayName);
        g.Store.RenameSession(page.Id, "notes");
        Assert.Equal("notes", page.DisplayName);

        g.Parent.CurrentCwd = "/parent/moved";
        var nodes = g.Store.ControlTree().Workspaces.SelectMany(w => w.Sessions).ToList();
        Assert.Equal("/parent/moved", nodes.Single(n => n.Id == page.Id.ToString("D").ToUpperInvariant()).Cwd);
    }

    [Fact]
    public void The_tree_marks_a_page_companion_and_leaves_a_terminal_out()
    {
        var g = new CompanionGroup();
        var page = g.Store.AddPageCompanion(g.Parent.Id, Page())!;

        var nodes = g.Store.ControlTree().Workspaces.SelectMany(w => w.Sessions).ToList();

        Assert.Equal("page", nodes.Single(n => n.Id == page.Id.ToString("D").ToUpperInvariant()).Content);
        Assert.Null(nodes.Single(n => n.Id == g.Parent.Id.ToString("D").ToUpperInvariant()).Content);
    }

    [Fact]
    public void A_page_companion_refuses_everything_that_would_cover_float_or_hide_its_page()
    {
        var g = new CompanionGroup();
        var page = g.Store.AddPageCompanion(g.Parent.Id, Page())!;

        Assert.False(g.Store.OpenOverlay(page.Id, "top"));
        Assert.NotNull(g.Store.OpenPaneOverlay(page.Id, OverlayPane.Left, "top"));
        Assert.False(g.Store.ResizeOverlay(page.Id, 50));
        Assert.True(g.Store.ResizeOverlay(page.Id, null));
        Assert.NotNull(g.Store.ResizeOverlayInPoints(page.Id, 50, new OverlayPointSize(300, null)));
        Assert.Null(page.OverlaySizePercent);
        Assert.NotNull(g.Store.ApplyOverlayVisibility(page.Id, null, OverlayVisibilityMode.Hide));
        Assert.NotNull(g.Store.ApplyOverlayVisibility(page.Id, null, OverlayVisibilityMode.Toggle));
        Assert.Null(g.Store.ApplyOverlayVisibility(page.Id, null, OverlayVisibilityMode.Show));
        Assert.False(page.OverlayHiddenOf(null));
        Assert.False(g.Store.OpenAsk(page.Id, Ask, null, Guid.NewGuid()));
        Assert.NotNull(page.HtmlOverlay);
    }

    [Fact]
    public void A_page_companion_is_never_persisted_or_archived()
    {
        var (store, recent, _) = AppStoreFixtures.MakeStoreWithRecentClosed();
        var workspace = store.AddWorkspace("work");
        var parent = store.AddSession(workspace.Id, "/parent")!;
        var page = store.AddPageCompanion(parent.Id, Page())!;

        Assert.DoesNotContain(store.Snapshot().Workspaces.SelectMany(w => w.Sessions), s => s.Id == page.Id);
        Assert.DoesNotContain(workspace.ToSnapshot().Sessions, s => s.Id == page.Id);
        store.CloseSession(page.Id);
        Assert.Empty(recent.Load());

        store.AddPageCompanion(parent.Id, Page());
        store.CloseSession(parent.Id);
        Assert.Null(Assert.Single(recent.Load()).Session!.Companions);
    }

    // naming the page would restore a window with no session selected
    [Fact]
    public void A_snapshot_never_names_a_page_companion()
    {
        var g = new CompanionGroup();
        var page = g.Store.AddPageCompanion(g.Parent.Id, Page(), select: false)!;
        g.Store.SetFlag(true, page.Id);
        g.Store.SetFlag(true, g.First.Id);
        g.Store.SelectSession(g.After.Id);
        g.Store.SelectSession(g.Second.Id);
        g.Store.SelectSession(page.Id);
        g.Store.SessionRecency.Push(page.Id);

        var snapshot = g.Store.Snapshot();

        Assert.Equal(snapshot.SessionRecency![0], snapshot.SelectedSessionId);
        Assert.NotEqual(page.Id, snapshot.SelectedSessionId);
        Assert.DoesNotContain(page.Id, snapshot.SessionRecency!);
        Assert.Equal([g.First.Id], snapshot.FlaggedOrder!);
    }

    [Fact]
    public void A_snapshot_without_recency_names_the_first_saved_session()
    {
        var g = new CompanionGroup();
        g.Store.AddPageCompanion(g.Parent.Id, Page());
        foreach (var id in g.Order) g.Store.SessionRecency.Remove(id);

        Assert.Equal(g.Store.Workspaces[0].Sessions[0].Id, g.Store.Snapshot().SelectedSessionId);
    }

    [Fact]
    public void A_closed_workspace_records_only_what_reopen_restores()
    {
        var (store, recent, _) = AppStoreFixtures.MakeStoreWithRecentClosed();
        store.AddWorkspace("kept");
        var workspace = store.AddWorkspace("work");
        var parent = store.AddSession(workspace.Id, "/parent")!;
        var page = store.AddPageCompanion(parent.Id, Page())!;
        Assert.Equal(page.Id, store.SelectedSessionId);

        store.RemoveWorkspace(workspace.Id);

        var item = Assert.Single(recent.Load());
        Assert.Equal("1 session", item.Subtitle);
        Assert.Null(item.Workspace!.SelectedSessionId);
    }

    [Fact]
    public void Closing_the_page_closes_its_companion_and_releases_the_page_once()
    {
        var g = new CompanionGroup();
        var released = new List<Guid>();
        g.Store.HtmlOverlayReleased = released.Add;
        var overlay = Page();
        var page = g.Store.AddPageCompanion(g.Parent.Id, overlay)!;

        Assert.True(g.Store.CloseOverlay(page.Id));

        Assert.Null(g.Store.SessionWithId(page.Id));
        Assert.NotNull(g.Store.SessionWithId(g.Parent.Id));
        Assert.Equal([overlay.Id], released);
    }

    [Fact]
    public void A_page_companion_has_no_dashboard_cell_and_no_terminal()
    {
        var g = new CompanionGroup();
        var realized = new List<Guid>();
        g.Store.EagerSurfaceRealization = true;
        g.Store.SurfaceRealizer = session =>
        {
            realized.Add(session.Id);
            return null;
        };
        var page = g.Store.AddPageCompanion(g.Parent.Id, Page())!;
        g.Store.SelectSession(g.Parent.Id);
        g.Store.SelectSession(page.Id);
        g.Store.RealizeAllSessions();

        Assert.DoesNotContain(page.Id, realized);
        Assert.Equal([g.Parent.Id], g.Store.DashboardPaneCells([page.Id, g.Parent.Id]).Select(m => m.Session));
    }

    private static DuplicateReplay.Plan ShellIn(string directory) => new(null, directory);

    [Fact]
    public void Duplicate_as_companion_copies_the_layout_and_runs_each_program_as_its_command()
    {
        var g = new CompanionGroup();

        var copy = g.Store.DuplicateAsCompanion(g.First.Id, new(["htop", "-d", "5"], "/srv"), ShellIn("/var/log"),
            SplitAxis.TopBottom, 0.3)!;

        Assert.Equal(g.Parent.Id, copy.ParentId);
        Assert.Equal([g.Parent.Id, g.First.Id, g.Second.Id, copy.Id, g.After.Id], g.Order);
        Assert.Equal("/srv", copy.InitialCwd);
        Assert.Equal("'htop' '-d' '5'", copy.InitialCommand);
        Assert.False(copy.CommandWait);
        Assert.True(copy.IsSplit);
        Assert.Equal(SplitAxis.TopBottom, copy.SplitAxis);
        Assert.Equal(0.3, copy.SplitRatio);
        Assert.Equal("/var/log", copy.InitialSplitCwd);
        Assert.Null(copy.SplitInitialCommand);
        Assert.Equal(copy.Id, g.Store.SelectedSessionId);
    }

    [Fact]
    public void Duplicate_as_companion_focuses_the_left_pane_of_the_copied_split()
    {
        var g = new CompanionGroup();
        g.Store.SetSplitVisibility(g.First.Id, true);
        Assert.True(g.First.SplitFocused);

        var copy = g.Store.DuplicateAsCompanion(g.First.Id, ShellIn("/srv"), ShellIn("/var/log"))!;

        Assert.True(copy.HasSplit);
        Assert.False(copy.SplitFocused);
    }

    // a copied codex kept its parent's session id in argv and sent its replies into the parent's pane
    [Fact]
    public void Duplicate_as_companion_rebinds_the_sources_identities_in_both_panes()
    {
        var g = new CompanionGroup();
        g.Store.SetSplitVisibility(g.First.Id, true);
        g.First.Surface = new SpySurface { PaneToken = "aaaa1111" };
        g.First.SplitSurface = new SpySurface { PaneToken = "bbbb2222" };
        var source = Upper(g.First.Id);
        var unrelated = Upper(Guid.NewGuid());
        var mixed = source[..8].ToLowerInvariant() + source[8..];

        var copy = g.Store.DuplicateAsCompanion(g.First.Id,
            new(["codex", "-c", $"set.AGTERM_SESSION_ID=\"{source}\"", "--peer", "bbbb2222", "--window", unrelated], "/srv"),
            new(["tool", "--pane=aaaa1111", $"--session={mixed}", source.ToLowerInvariant()], "/var/log"))!;

        var left = copy.TakeInitialPaneToken(StatusPane.Left)!;
        var right = copy.TakeInitialPaneToken(StatusPane.Right)!;
        Assert.NotEqual(left, right);
        Assert.Equal(CommandRestore.QuotedLine(
            ["codex", "-c", $"set.AGTERM_SESSION_ID=\"{Upper(copy.Id)}\"", "--peer", right, "--window", unrelated]),
            copy.InitialCommand);
        Assert.Equal(CommandRestore.QuotedLine(
            ["tool", $"--pane={left}", $"--session={Upper(copy.Id)}", Upper(copy.Id).ToLowerInvariant()]),
            copy.SplitInitialCommand);
        // a pane token names one spawned pane, so a pane that starts again gets a new one
        Assert.Null(copy.TakeInitialPaneToken(StatusPane.Left));
    }

    [Fact]
    public void Panes_swapped_before_they_start_take_their_tokens_along()
    {
        var g = new CompanionGroup();
        g.Store.SetSplitVisibility(g.First.Id, true);
        g.First.Surface = new SpySurface("aaaa1111");
        g.First.SplitSurface = new SpySurface("bbbb2222");
        var copy = g.Store.DuplicateAsCompanion(g.First.Id,
            new(["tool", "aaaa1111"], "/srv"), new(["tool", "bbbb2222"], "/var/log"))!;
        copy.Surface = new SpySurface();
        copy.SplitSurface = new SpySurface();

        Assert.Null(g.Store.SwapPanes(copy.Id));

        Assert.Equal(CommandRestore.QuotedLine(["tool", copy.TakeInitialPaneToken(StatusPane.Left)!]), copy.InitialCommand);
        Assert.Equal(CommandRestore.QuotedLine(["tool", copy.TakeInitialPaneToken(StatusPane.Right)!]), copy.SplitInitialCommand);
    }

    [Fact]
    public void Duplicate_as_companion_saves_the_rebound_command()
    {
        var g = new CompanionGroup();

        var copy = g.Store.DuplicateAsCompanion(g.Parent.Id, new(["codex", "--session", Upper(g.Parent.Id)], "/srv"), null,
            select: false)!;

        var saved = g.Store.Snapshot().Workspaces.SelectMany(w => w.Sessions).Single(s => s.Id == copy.Id);
        Assert.Equal(CommandRestore.QuotedLine(["codex", "--session", Upper(copy.Id)]), saved.InitialCommand);
        Assert.NotEqual(copy.Id, g.Store.SelectedSessionId);
    }

    [Fact]
    public void Duplicate_as_companion_of_a_single_pane_makes_no_split()
    {
        var g = new CompanionGroup();

        var copy = g.Store.DuplicateAsCompanion(g.Parent.Id, ShellIn("/srv"), null)!;

        Assert.Null(copy.InitialCommand);
        Assert.False(copy.HasSplit);
        Assert.Null(g.Store.DuplicateAsCompanion(Guid.NewGuid(), ShellIn("/srv"), null));
    }

    private static string Upper(Guid id) => id.ToString("D").ToUpperInvariant();
}
