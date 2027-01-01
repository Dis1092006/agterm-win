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
    public void WorkspaceCountsReadNamedWorkspacesOnly()
    {
        var store = Rooted("one");
        Assert.Equal("workspace 2", store.DefaultWorkspaceName);
        Assert.True(store.CanRemoveWorkspace);
        Assert.False(Rooted().CanRemoveWorkspace);
    }

    [Fact]
    public void TheRootReadsAsTopLevelSessionsAndANamedWorkspaceAsItsName()
    {
        Assert.Equal("Top-Level Sessions", new Workspace("", isRoot: true).Label);
        Assert.Equal("dev", new Workspace("dev").Label);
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
