using AgTerm.Core.Model;
using Xunit;

namespace AgTerm.Core.Tests.Ported;

// Ported from agtermCore/Tests/agtermCoreTests/AppStoreNameSanitizeTests.swift (upstream 97d4e6af).
public class AppStoreNameSanitizeTests
{
    [Fact]
    public void AddSessionStripsInteriorControlCharactersFromNameAndCwd()
    {
        var store = AppStoreFixtures.MakeStore();
        var ws = store.AddWorkspace("work");
        var session = store.AddSession(ws.Id, cwd: "/work\ntouch /tmp/pwned", name: "demo\ntouch /tmp/pwned")!;
        Assert.Equal("demotouch /tmp/pwned", session.CustomName);
        Assert.Equal("/worktouch /tmp/pwned", session.InitialCwd);
        Assert.Equal("/worktouch /tmp/pwned", session.EffectiveCwd);
    }

    [Fact]
    public void RenameSessionStripsInteriorControlCharacters()
    {
        var store = AppStoreFixtures.MakeStore();
        var ws = store.AddWorkspace("work");
        var session = store.AddSession(ws.Id, "/a")!;
        store.RenameSession(session.Id, "  demo\ntouch /tmp/pwned  ");
        Assert.Equal("demotouch /tmp/pwned", session.CustomName);
    }

    [Fact]
    public void AddWorkspaceStripsInteriorControlCharacters()
    {
        var store = AppStoreFixtures.MakeStore();
        var ws = store.AddWorkspace("prod\ntouch /tmp/pwned");
        Assert.Equal("prodtouch /tmp/pwned", ws.Name);
    }

    [Fact]
    public void RenameWorkspaceStripsInteriorControlCharacters()
    {
        var store = AppStoreFixtures.MakeStore();
        var ws = store.AddWorkspace("work");
        store.RenameWorkspace(ws.Id, "prod\ntouch /tmp/pwned");
        Assert.Equal("prodtouch /tmp/pwned", ws.Name);
    }

    [Fact]
    public void WorkspaceNamedSanitizesTheNeedle()
    {
        var store = AppStoreFixtures.MakeStore();
        var ws = store.AddWorkspace("prod\ntouch /tmp/pwned");
        Assert.Equal(ws.Id, store.WorkspaceNamed("prod\ntouch /tmp/pwned")?.Id);
    }

    [Fact]
    public void EnsureWorkspaceWithControlCharacterNameStaysIdempotent()
    {
        var store = AppStoreFixtures.MakeStore();
        var first = store.EnsureWorkspace("prod\ntouch /tmp/pwned")!;
        Assert.Equal(first.Id, store.EnsureWorkspace("prod\ntouch /tmp/pwned")?.Id);
        Assert.Single(store.Workspaces, w => w.Name == "prodtouch /tmp/pwned");
        Assert.Null(store.EnsureWorkspace("\u0007"));
    }

    [Fact]
    public void ListLabelNamesACompanionAfterItsParent()
    {
        var store = AppStoreFixtures.MakeStore();
        var parent = store.AddSession(store.AddWorkspace("work").Id, "/a", name: "api")!;
        var companion = store.AddCompanion(parent.Id, new CompanionOptions { Name = "logs" })!;

        Assert.Equal("api", store.ListLabel(parent));
        Assert.Equal("api › logs", store.ListLabel(companion));

        store.RenameSession(parent.Id, "web");
        Assert.Equal("web › logs", store.ListLabel(companion));
    }

    [Fact]
    public void ListOrderKeepsEachGroupTogetherUnderIdenticallyNamedParents()
    {
        var store = AppStoreFixtures.MakeStore();
        var workspace = store.AddWorkspace("work").Id;
        var zeta = store.AddSession(workspace, "/z", name: "zeta")!;
        var first = store.AddSession(workspace, "/1", name: "api")!;
        var second = store.AddSession(workspace, "/2", name: "API")!;
        var firstChild = store.AddCompanion(first.Id, new CompanionOptions { Name = "zz" })!;
        var secondChild = store.AddCompanion(second.Id, new CompanionOptions { Name = "aa" })!;

        Assert.Equal([first.Id, firstChild.Id, second.Id, secondChild.Id, zeta.Id],
            store.ListOrdered(store.Workspaces[0].Sessions).Select(s => s.Id));
        Assert.Equal([first.Id, firstChild.Id, second.Id, secondChild.Id],
            store.ListOrdered([firstChild, first, second, secondChild]).Select(s => s.Id));
    }

    [Fact]
    public void ACompanionListedWithoutItsParentSortsOnItsOwnLabel()
    {
        var store = AppStoreFixtures.MakeStore();
        var workspace = store.AddWorkspace("work").Id;
        var parent = store.AddSession(workspace, "/m", name: "m")!;
        var after = store.AddSession(workspace, "/a", name: "a")!;
        var companion = store.AddCompanion(parent.Id, new CompanionOptions { Name = "c" })!;

        Assert.Equal([after.Id, companion.Id], store.ListOrdered([companion, after]).Select(s => s.Id));
    }
}
