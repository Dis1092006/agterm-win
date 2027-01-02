using AgTerm.Core.Model;
using Xunit;

namespace AgTerm.Core.Tests.Ported;

// Ported from agtermCore/Tests/agtermCoreTests/AppStoreCurrentWorkspaceTests.swift (upstream 0106275a),
// adapted to the pin's single focused workspace.
public class AppStoreCurrentWorkspaceTests
{
    private static (AppStore Store, Workspace Work, Session Session) StoreWithSelection()
    {
        var store = AppStoreFixtures.MakeStore();
        var work = store.AddWorkspace("work");
        var session = store.AddSession(work.Id, "/a")!;
        store.SelectSession(session.Id);
        return (store, work, session);
    }

    [Fact]
    public void ForegroundCreateBecomesCurrentOverTheSelectedSessionsWorkspace()
    {
        var (store, work, _) = StoreWithSelection();
        Assert.Equal(work.Id, store.CurrentWorkspaceId);
        var fresh = store.AddWorkspace("fresh");
        Assert.Equal(fresh.Id, store.CurrentWorkspaceId);
    }

    // Ported from AppStoreCurrentWorkspaceTests.swift (upstream 078c2829)
    [Fact]
    public void ASoleFocusedContainerTakesNewSessionsWhileTheSelectionIsHidden()
    {
        var store = AppStoreFixtures.MakeStore();
        var work = store.AddWorkspace("work");
        var empty = store.AddWorkspace("empty");
        var session = store.AddSession(work.Id, "/a")!;
        store.SelectSession(session.Id);
        store.SetFocusedWorkspace(empty.Id);

        Assert.Equal(session.Id, store.SelectedSessionId);
        Assert.Equal(empty.Id, store.CurrentWorkspaceId);
    }

    [Fact]
    public void ASoleFocusedContainerTakesNewSessionsWithNoSelection()
    {
        var store = AppStoreFixtures.MakeStore();
        var first = store.AddWorkspace("first");
        var work = store.AddWorkspace("work");
        Assert.NotNull(store.AddSession(work.Id, "/a"));
        store.SelectSession(null);
        store.SetFocusMembership(first.Id, true);
        store.SetFocusEnabled(true);

        Assert.Equal(first.Id, store.CurrentWorkspaceId);
    }

    [Fact]
    public void ASoleFocusedRootTakesNewSessionsWhileTheSelectionIsHidden()
    {
        var store = AppStoreFixtures.MakeStore();
        var work = store.AddWorkspace("work");
        var session = store.AddSession(work.Id, "/a")!;
        store.EnsureRoot();
        var root = store.RootWorkspace!;
        store.SelectSession(session.Id);
        store.SetFocusedWorkspace(root.Id);

        Assert.Equal(root.Id, store.CurrentWorkspaceId);
    }

    [Fact]
    public void TheFocusedContainerRungIsDormantInTheFlaggedView()
    {
        var store = AppStoreFixtures.MakeStore();
        var work = store.AddWorkspace("work");
        var empty = store.AddWorkspace("empty");
        var session = store.AddSession(work.Id, "/a")!;
        store.SelectSession(session.Id);
        store.SetFocusedWorkspace(empty.Id);
        store.SetSidebarMode(SidebarMode.Flagged);

        Assert.Equal(work.Id, store.CurrentWorkspaceId);
    }

    [Fact]
    public void AFilterOfSeveralContainersLeavesTheSelectedSessionsContainerCurrent()
    {
        var store = AppStoreFixtures.MakeStore();
        var work = store.AddWorkspace("work");
        var one = store.AddWorkspace("one");
        var two = store.AddWorkspace("two");
        var session = store.AddSession(work.Id, "/a")!;
        store.SelectSession(session.Id);
        store.SetFocusMembership(one.Id, true);
        store.SetFocusMembership(two.Id, true);
        store.SetFocusEnabled(true);

        Assert.Equal(work.Id, store.CurrentWorkspaceId);
    }

    [Fact]
    public void ReselectingTheActiveSessionKeepsTheFreshWorkspaceCurrent()
    {
        var (store, _, session) = StoreWithSelection();
        var fresh = store.AddWorkspace("fresh");
        store.SelectSession(session.Id);
        Assert.Equal(fresh.Id, store.CurrentWorkspaceId);
    }

    [Fact]
    public void ChangingTheSelectionDropsTheFreshWorkspace()
    {
        var (store, work, _) = StoreWithSelection();
        var second = store.AddSession(work.Id, "/b", select: false)!;
        store.AddWorkspace("fresh");
        store.SelectSession(second.Id);
        Assert.Equal(work.Id, store.CurrentWorkspaceId);
    }

    [Fact]
    public void BackgroundCreateDoesNotBecomeCurrent()
    {
        var (store, work, _) = StoreWithSelection();
        store.AddWorkspace("background", revealNewWorkspace: false);
        Assert.Equal(work.Id, store.CurrentWorkspaceId);
    }

    [Fact]
    public void CollapsedCreateDoesNotBecomeCurrent()
    {
        var (store, work, _) = StoreWithSelection();
        store.AddWorkspace("parked", collapsed: true, holdsTarget: false);
        Assert.Equal(work.Id, store.CurrentWorkspaceId);
    }

    [Fact]
    public void SelectingAWorkspaceDropsTheFreshWorkspaceAsCurrent()
    {
        var (store, work, session) = StoreWithSelection();
        store.AddWorkspace("fresh");
        Assert.True(store.SelectWorkspace(work.Id));
        Assert.Equal(session.Id, store.SelectedSessionId);
        Assert.Equal(work.Id, store.CurrentWorkspaceId);
    }

    [Fact]
    public void SelectingAnEmptyWorkspaceStillMakesItCurrent()
    {
        var (store, _, session) = StoreWithSelection();
        var empty = store.AddWorkspace("empty", revealNewWorkspace: false);
        Assert.True(store.SelectWorkspace(empty.Id));
        Assert.Equal(session.Id, store.SelectedSessionId);
        Assert.Equal(empty.Id, store.CurrentWorkspaceId);
    }

    [Fact]
    public void SelectingAnEmptyWorkspaceHiddenByTheFocusFilterRevealsIt()
    {
        var (store, work, _) = StoreWithSelection();
        var empty = store.AddWorkspace("empty", revealNewWorkspace: false);
        store.SetFocusedWorkspace(work.Id);
        Assert.True(store.SelectWorkspace(empty.Id));
        Assert.Null(store.SoleFocusedWorkspaceId);
        Assert.Equal(empty.Id, store.CurrentWorkspaceId);
    }

    [Fact]
    public void SelectingAnUnknownWorkspaceFails()
    {
        var (store, _, _) = StoreWithSelection();
        Assert.False(store.SelectWorkspace(Guid.NewGuid()));
    }

    [Fact]
    public void RemovingTheFreshWorkspaceFallsBackToSelection()
    {
        var (store, work, _) = StoreWithSelection();
        var fresh = store.AddWorkspace("fresh");
        store.RemoveWorkspace(fresh.Id);
        Assert.Equal(work.Id, store.CurrentWorkspaceId);
    }

    [Fact]
    public void UndoingAFreshWorkspaceCloseDoesNotReviveItAsCurrent()
    {
        var (store, work, _) = StoreWithSelection();
        var fresh = store.AddWorkspace("fresh");
        Assert.True(store.SoftRemoveWorkspace(fresh.Id, 60));
        store.UndoPendingClose();
        Assert.Contains(store.Workspaces, w => w.Id == fresh.Id);
        Assert.Equal(work.Id, store.CurrentWorkspaceId);
    }

    [Fact]
    public void FilteringOutTheFreshWorkspaceDropsItForGood()
    {
        var (store, work, _) = StoreWithSelection();
        store.AddWorkspace("fresh");
        store.SetFocusedWorkspace(work.Id);
        store.ClearFocus();
        Assert.Equal(work.Id, store.CurrentWorkspaceId);
    }

    [Fact]
    public void RestoringASnapshotDropsTheFreshWorkspaceAsCurrent()
    {
        var (store, _, _) = StoreWithSelection();
        var fresh = store.AddWorkspace("fresh");
        var snapshot = store.Snapshot();
        store.Restore(snapshot);
        Assert.NotEqual(fresh.Id, store.CurrentWorkspaceId);
        Assert.Equal(store.WorkspaceForSession(store.SelectedSessionId!.Value)!.Id, store.CurrentWorkspaceId);
    }
}
