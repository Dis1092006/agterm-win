// Ported from agtermCore/Tests/agtermCoreTests/AppStoreRootTests.swift (upstream 078c2829)
using AgTerm.Core.Model;
using AgTerm.Core.Protocol;

namespace AgTerm.Core.Tests.Ported;

public class AppStoreRootTests
{
    private static AppStore MakeStore() => AppStoreFixtures.MakeStore();

    private static AppStore Rooted(params string[] names)
    {
        var store = MakeStore();
        foreach (var name in names) store.AddWorkspace(name, revealNewWorkspace: false);
        store.EnsureRoot();
        return store;
    }

    [Fact]
    public void ADirectlyBuiltStoreHasNoRoot()
    {
        var store = MakeStore();
        store.AddWorkspace("one");
        Assert.Null(store.RootWorkspace);
        Assert.Equal(new[] { "one" }, store.NamedWorkspaces.Select(w => w.Name));
    }

    [Fact]
    public void EnsureRootMintsOneEmptyRootStoredLast()
    {
        var store = MakeStore();
        store.AddWorkspace("one");
        Assert.True(store.EnsureRoot());
        var root = Assert.IsType<Workspace>(store.RootWorkspace);
        Assert.Empty(root.Name);
        Assert.Empty(root.Sessions);
        Assert.Equal(root.Id, store.Workspaces[^1].Id);
        Assert.False(store.EnsureRoot());
        Assert.Single(store.Workspaces, w => w.IsRoot);
    }

    [Fact]
    public void RestoreFoldsASecondRootBeforeRepairingTheSelection()
    {
        var rootId = Guid.NewGuid();
        var first = new SessionSnapshot { Id = Guid.NewGuid(), Cwd = "/a" };
        var second = new SessionSnapshot { Id = Guid.NewGuid(), Cwd = "/b" };
        var snapshot = new Snapshot
        {
            SelectedSessionId = first.Id,
            Workspaces =
            [
                new WorkspaceSnapshot { Id = rootId, Name = "", Sessions = [first], Root = true },
                new WorkspaceSnapshot { Id = Guid.NewGuid(), Name = "one", Sessions = [] },
                new WorkspaceSnapshot { Id = Guid.NewGuid(), Name = "", Sessions = [second], Root = true },
            ],
            FocusedWorkspaceIds = [rootId],
            FocusEnabled = true,
        };
        var store = MakeStore();

        store.Restore(snapshot);
        store.EnsureRoot();

        Assert.Equal(new[] { false, true }, store.Workspaces.Select(w => w.IsRoot));
        Assert.Equal(rootId, store.RootWorkspace?.Id);
        Assert.Equal(new[] { first.Id, second.Id }, store.RootWorkspace!.Sessions.Select(s => s.Id));
        Assert.Equal(first.Id, store.SelectedSessionId);
        Assert.True(store.FocusEnabled);
    }

    [Fact]
    public void NamedAppendsMovesAndReordersKeepTheRootLast()
    {
        var store = Rooted("one");
        var two = store.AddWorkspace("two");
        Assert.Equal(new[] { "one", "two", "" }, store.Workspaces.Select(w => w.Name));
        store.MoveWorkspace(two.Id, 99);
        Assert.True(store.Workspaces[^1].IsRoot);
        store.ReorderWorkspace(store.NamedWorkspaces[0].Id, ReorderDirection.Bottom);
        Assert.Equal(new[] { "two", "one" }, store.NamedWorkspaces.Select(w => w.Name));
        Assert.True(store.Workspaces[^1].IsRoot);
    }

    [Fact]
    public void TheRootRefusesNamedOperations()
    {
        var store = Rooted("one", "two");
        var root = store.RootWorkspace!;
        var before = store.Workspaces.Select(w => w.Id).ToArray();
        store.MoveWorkspace(root.Id, 0);
        store.ReorderWorkspace(root.Id, ReorderDirection.Top);
        store.RenameWorkspace(root.Id, "renamed");
        store.SetWorkspaceExpanded(root.Id, false);
        store.SetWorkspacesExpanded(new HashSet<Guid>());
        store.RemoveWorkspace(root.Id);
        store.SetWorkspaceTheme(root.Id, "Nord");
        store.SetWorkspaceIcon(root.Id, "MapPin");
        Assert.False(store.SoftRemoveWorkspace(root.Id, 60));
        Assert.False(store.SetWorkspaceTint(root.Id, new SidebarTint(TintColor.Red)));
        Assert.False(store.SelectWorkspace(root.Id));
        Assert.Equal(before, store.Workspaces.Select(w => w.Id));
        var after = store.RootWorkspace!;
        Assert.Empty(after.Name);
        Assert.True(after.IsExpanded);
        Assert.Null(after.Tint);
        Assert.Null(after.ThemeName);
        Assert.Null(after.IconName);
    }

    [Fact]
    public void TheCurrentWorkspaceIsTheRootWhileARootSessionIsSelected()
    {
        var store = Rooted("one");
        Assert.False(store.IsCurrentWorkspaceRoot);
        var root = store.RootWorkspace!;
        var top = store.AddSession(root.Id, "/top")!;
        store.SelectSession(top.Id);
        Assert.True(store.IsCurrentWorkspaceRoot);
        Assert.False(MakeStore().IsCurrentWorkspaceRoot);
    }

    [Fact]
    public void WorkspaceCountsReadNamedWorkspacesOnly()
    {
        var store = Rooted("one");
        Assert.Equal("workspace 2", store.DefaultWorkspaceName);
        Assert.True(store.CanRemoveWorkspace);
        Assert.False(Rooted().CanRemoveWorkspace);
    }

    [Fact]
    public void CurrentWorkspaceFallsBackToTheLastNamedThenTheRoot()
    {
        var store = Rooted("one", "two");
        Assert.Equal(store.NamedWorkspaces[^1].Id, store.CurrentWorkspaceId);
        var lone = MakeStore();
        lone.EnsureRoot();
        Assert.Equal(lone.RootWorkspace!.Id, lone.CurrentWorkspaceId);
    }

    [Fact]
    public void ASelectedRootSessionMakesTheRootCurrent()
    {
        var store = Rooted("one");
        var root = store.RootWorkspace!;
        var session = store.AddSession(root.Id, "/top")!;
        store.SelectSession(session.Id);
        Assert.Equal(root.Id, store.CurrentWorkspaceId);
    }

    [Fact]
    public void TheRootReadsAsTopLevelSessionsAndANamedWorkspaceAsItsName()
    {
        Assert.Equal("Top-Level Sessions", new Workspace("", isRoot: true).Label);
        Assert.Equal("dev", new Workspace("dev").Label);
    }

    [Fact]
    public void DisplayOrderPutsTheRootFirst()
    {
        var store = Rooted("one");
        var root = store.RootWorkspace!;
        var one = store.NamedWorkspaces[0];
        var named = store.AddSession(one.Id, "/one")!;
        var top = store.AddSession(root.Id, "/top")!;
        Assert.Equal(new[] { root.Id, one.Id }, store.VisibleWorkspaces.Select(w => w.Id));
        Assert.Equal(new[] { top.Id, named.Id }, store.NavigableSessions.Select(s => s.Id));
    }

    [Fact]
    public void FlaggedOrderAndBatchMovesFollowDisplayOrder()
    {
        var store = Rooted("one", "two");
        var root = store.RootWorkspace!;
        var named = store.AddSession(store.NamedWorkspaces[0].Id, "/one")!;
        var top = store.AddSession(root.Id, "/top")!;
        store.SetFlag(true, named.Id);
        store.SetFlag(true, top.Id);
        Assert.Equal(new[] { top.Id, named.Id }, store.FlaggedSessions.Select(s => s.Id));

        var target = store.NamedWorkspaces[1].Id;
        Assert.Equal(2, store.MoveSessions([named.Id, top.Id], target));
        Assert.Equal(new[] { top.Id, named.Id }, store.NamedWorkspaces[1].Sessions.Select(s => s.Id));
    }

    [Fact]
    public void ABatchMoveIntoTheRootKeepsItsResidentsInPlace()
    {
        var store = Rooted("one");
        var root = store.RootWorkspace!;
        var resident = store.AddSession(root.Id, "/a")!;
        var other = store.AddSession(root.Id, "/b")!;
        var named = store.AddSession(store.NamedWorkspaces[0].Id, "/c")!;

        Assert.Equal(1, store.MoveSessions([resident.Id, named.Id], root.Id));
        Assert.Equal(new[] { resident.Id, other.Id, named.Id }, store.RootWorkspace!.Sessions.Select(s => s.Id));
    }

    [Fact]
    public void ClosingAWorkspacesLastSessionReselectsInDisplayOrder()
    {
        var store = Rooted("one", "two");
        var root = store.RootWorkspace!;
        var closing = store.AddSession(store.NamedWorkspaces[0].Id, "/one")!;
        _ = store.AddSession(store.NamedWorkspaces[1].Id, "/two")!;
        var top = store.AddSession(root.Id, "/top")!;
        var location = store.LocationOfSession(closing.Id)!.Value;
        store.Workspaces[location.WorkspaceIndex].Sessions.RemoveAt(location.SessionIndex);

        Assert.Equal(top.Id, store.ReselectionTarget(location));
    }

    [Fact]
    public void ClosingTheLastTopLevelSessionUnderAFocusFilterSelectsTheNextOneInDisplayOrder()
    {
        var store = Rooted("one", "two");
        var root = store.RootWorkspace!;
        var first = store.AddSession(store.NamedWorkspaces[0].Id, "/one", select: false)!;
        _ = store.AddSession(store.NamedWorkspaces[1].Id, "/two", select: false)!;
        var top = store.AddSession(root.Id, "/top")!;
        foreach (var workspace in store.Workspaces) store.SetFocusMembership(workspace.Id, member: true);
        store.SetFocusEnabled(true);
        Assert.True(store.FocusEnabled);
        Assert.Equal(new[] { top.Id }, store.SessionRecency.Items);

        store.CloseSession(top.Id);

        Assert.Equal(first.Id, store.SelectedSessionId);
        Assert.True(store.FocusEnabled);
    }

    // upstream selects a remote session; the port has none, so a page companion stands in: neither is persisted
    [Fact]
    public void ADroppedSelectionPersistsTheFirstSessionInDisplayOrder()
    {
        var store = Rooted("one");
        var root = store.RootWorkspace!;
        var named = store.AddSession(store.NamedWorkspaces[0].Id, "/one", select: false)!;
        var top = store.AddSession(root.Id, "/top", select: false)!;
        var page = store.AddPageCompanion(top.Id, new HtmlOverlay(new HtmlSource.File("/tmp/p.html", null)), select: false)!;
        foreach (var id in new[] { named.Id, top.Id, page.Id }) store.SessionRecency.Remove(id);
        store.SelectedSessionId = page.Id;

        Assert.Equal(top.Id, store.Snapshot().SelectedSessionId);
    }

    [Fact]
    public void TheFocusFilterHidesRootSessionsUnlessTheRootIsAMember()
    {
        var store = Rooted("one", "two");
        var root = store.RootWorkspace!;
        var one = store.NamedWorkspaces[0];
        store.SetFocusMembership(one.Id, true);
        store.SetFocusEnabled(true);
        Assert.Equal(new[] { one.Id }, store.VisibleWorkspaces.Select(w => w.Id));
        store.SetFocusMembership(root.Id, true);
        Assert.Equal(new[] { root.Id, one.Id }, store.VisibleWorkspaces.Select(w => w.Id));
        store.SetFocusMembership(one.Id, false);
        Assert.Equal(new[] { root.Id }, store.VisibleWorkspaces.Select(w => w.Id));
    }

    // upstream also checks canCloseWorkspace, which the port does not have
    [Fact]
    public void TheLastNamedWorkspaceIsRemovedAndARootSessionTakesTheSelection()
    {
        var store = Rooted("one");
        var root = store.RootWorkspace!;
        var top = store.AddSession(root.Id, "/top")!;
        var inner = store.AddSession(store.NamedWorkspaces[0].Id, "/one")!;
        store.SelectSession(inner.Id);
        Assert.True(store.CanRemoveWorkspace);

        store.RemoveWorkspace(store.NamedWorkspaces[0].Id);

        Assert.Empty(store.NamedWorkspaces);
        Assert.Equal(top.Id, store.SelectedSessionId);
        Assert.False(store.CanRemoveWorkspace);
    }

    [Fact]
    public void TheLastNamedWorkspaceSoftClosesIntoAnEmptyWindow()
    {
        var store = Rooted("one");
        var inner = store.AddSession(store.NamedWorkspaces[0].Id, "/one")!;
        store.SelectSession(inner.Id);

        try
        {
            Assert.True(store.SoftRemoveWorkspace(store.NamedWorkspaces[0].Id));

            Assert.Empty(store.NamedWorkspaces);
            Assert.Null(store.SelectedSessionId);
        }
        finally
        {
            store.FinalizeAllPendingCloses();
        }
    }

    // not in upstream: with nothing navigable, the removal fallback picks the first session in display order
    [Fact]
    public void RemovingTheActiveWorkspaceWithNothingNavigableFallsBackInDisplayOrder()
    {
        var store = Rooted("one", "two", "three");
        var root = store.RootWorkspace!;
        _ = store.AddSession(store.NamedWorkspaces[0].Id, "/one")!;
        var top = store.AddSession(root.Id, "/top")!;
        var inner = store.AddSession(store.NamedWorkspaces[1].Id, "/two")!;
        store.SelectSession(inner.Id);
        store.SetSidebarMode(SidebarMode.Flagged);
        Assert.Empty(store.NavigableSessions);

        store.RemoveWorkspace(store.NamedWorkspaces[1].Id);

        Assert.Equal(top.Id, store.SelectedSessionId);
    }

    [Fact]
    public void TheRootTargetNamesTheRootAndOtherTargetsResolveAsBefore()
    {
        var store = Rooted("one");
        var root = store.RootWorkspace!;

        Assert.Equal(TargetResolution.Resolved(root.Id), store.ResolveWorkspaceTarget("root"));
        Assert.Equal(TargetResolution.Resolved(store.NamedWorkspaces[0].Id), store.ResolveWorkspaceTarget("active"));
        Assert.Equal(TargetResolution.Resolved(root.Id),
            store.ResolveWorkspaceTarget(root.Id.ToString("D").ToUpperInvariant()));
        Assert.Equal(TargetResolution.NotFound(), MakeStore().ResolveWorkspaceTarget("root"));
    }

    [Fact]
    public void TheRootJoinsTheFocusSetAndSurvivesRestorePruning()
    {
        var store = Rooted("one");
        var root = store.RootWorkspace!;
        store.SetFocusedWorkspace(root.Id);
        Assert.Equal(new[] { root.Id }, store.FocusedWorkspaceIds);
        Assert.True(store.FocusEnabled);

        store.RestoreFocus(new Snapshot { Workspaces = [], FocusedWorkspaceIds = [root.Id, Guid.NewGuid()], FocusEnabled = true });
        Assert.Equal(new[] { root.Id }, store.FocusedWorkspaceIds);
        Assert.True(store.FocusEnabled);

        store.SetFocusMembership(root.Id, false);
        Assert.Empty(store.FocusedWorkspaceIds);
        Assert.False(store.FocusEnabled);
    }

    [Fact]
    public void SelectingANamedSessionOutsideAFocusedRootTurnsTheFilterOff()
    {
        var store = Rooted("one");
        var root = store.RootWorkspace!;
        var top = store.AddSession(root.Id, "/top")!;
        var inner = store.AddSession(store.NamedWorkspaces[0].Id, "/one")!;
        store.SelectSession(top.Id);
        store.SetFocusedWorkspace(root.Id);

        store.SelectSession(inner.Id);

        Assert.False(store.FocusEnabled);
        Assert.Equal(new[] { root.Id }, store.FocusedWorkspaceIds);
    }

    [Fact]
    public void WorkspaceNavigationFromARootSessionEntersTheNamedWorkspaces()
    {
        var store = Rooted("one", "two");
        var root = store.RootWorkspace!;
        var top = store.AddSession(root.Id, "/top")!;
        store.SelectSession(top.Id);
        Assert.Equal(store.NamedWorkspaces[0].Id, store.NavigateWorkspace(WorkspaceNavigation.Next));

        store.SelectSession(top.Id);
        Assert.Equal(store.NamedWorkspaces[1].Id, store.NavigateWorkspace(WorkspaceNavigation.Previous));
    }

    [Fact]
    public void WorkspaceNavigationGoesNowhereWithNoVisibleNamedWorkspace()
    {
        var store = Rooted("one");
        var root = store.RootWorkspace!;
        var top = store.AddSession(root.Id, "/top")!;
        store.SelectSession(top.Id);
        store.SetFocusedWorkspace(root.Id);

        Assert.False(store.CanStepWorkspaces);
        Assert.Null(store.NavigateWorkspace(WorkspaceNavigation.Next));
    }

    [Fact]
    public void WorkspaceNavigationStepsNamedWorkspacesOnly()
    {
        var store = Rooted("one", "two");
        var root = store.RootWorkspace!;
        _ = store.AddSession(root.Id, "/top")!;
        var one = store.AddSession(store.NamedWorkspaces[0].Id, "/one")!;
        var two = store.AddSession(store.NamedWorkspaces[1].Id, "/two")!;
        store.SelectSession(two.Id);
        Assert.Equal(store.NamedWorkspaces[0].Id, store.NavigateWorkspace(WorkspaceNavigation.Next));
        Assert.Equal(one.Id, store.SelectedSessionId);
        Assert.Equal(store.NamedWorkspaces[1].Id, store.NavigateWorkspace(WorkspaceNavigation.Previous));
    }

    [Fact]
    public void TheTreeMarksTheRootInStoredOrderWithItsFocusAndActiveState()
    {
        var store = Rooted("one");
        var root = store.RootWorkspace!;
        var top = store.AddSession(root.Id, "/top")!;
        store.SelectSession(top.Id);
        store.SetFocusMembership(root.Id, true);

        var nodes = store.ControlTree().Workspaces;

        Assert.Equal(new bool?[] { null, true }, nodes.Select(n => n.Root));
        var node = nodes[^1];
        Assert.Equal(root.Id.ToString("D").ToUpperInvariant(), node.Id);
        Assert.Empty(node.Name);
        Assert.True(node.Active);
        Assert.True(node.Focused);
        Assert.Equal(new[] { top.Id.ToString("D").ToUpperInvariant() }, node.Sessions.Select(s => s.Id));
        Assert.DoesNotContain("\"root\"", ControlJson.Serialize(nodes[0]));
    }

    [Fact]
    public void ReopeningAClosedWorkspacePlacesItBeforeTheRoot()
    {
        var (store, recentClosed, _) = AppStoreFixtures.MakeStoreWithRecentClosed();
        store.AddWorkspace("one");
        var two = store.AddWorkspace("two");
        store.EnsureRoot();
        store.RemoveWorkspace(two.Id);
        var item = recentClosed.Load().First(i => i.Workspace?.Snapshot.Id == two.Id);
        Assert.True(store.RestoreRecentClosed(item));
        Assert.Equal(new[] { "one", "two", "" }, store.Workspaces.Select(w => w.Name));
    }

    [Fact]
    public void UndoingAWorkspaceRemovalPlacesItBeforeTheRoot()
    {
        var store = Rooted("one", "two");
        var two = store.NamedWorkspaces[1];
        Assert.True(store.SoftRemoveWorkspace(two.Id, 60));
        try
        {
            Assert.True(store.UndoPendingClose());
            Assert.Equal(new[] { "one", "two", "" }, store.Workspaces.Select(w => w.Name));
        }
        finally
        {
            store.FinalizeAllPendingCloses();
        }
    }
}
