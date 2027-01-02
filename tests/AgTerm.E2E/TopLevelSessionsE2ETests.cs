using System.Text.Json.Nodes;
using Xunit;

namespace AgTerm.E2E;

/// <summary>The top-level sessions container over the wire (upstream 078c2829,
/// ControlServerWorkspaceCommandsTests): "root" and the root's id address it, workspace-only commands
/// refuse it, and the last named workspace can go.</summary>
public class TopLevelSessionsE2ETests : ControlApiTestCase
{
    private const string Refusal = "top-level sessions are not a workspace";

    private JsonObject[] Workspaces() =>
        Tree()["tree"]!["workspaces"]!.AsArray().Select(node => node!.AsObject()).ToArray();

    private JsonObject RootNode() => Workspaces().Single(node => node["root"]?.GetValue<bool>() == true);

    private JsonObject[] NamedNodes() => Workspaces().Where(node => node["root"] is null).ToArray();

    private string RootId() => RootNode()["id"]!.GetValue<string>();

    private static string Id(JsonObject node) => node["id"]!.GetValue<string>();

    private static string[] SessionIds(JsonObject workspace) =>
        workspace["sessions"]!.AsArray().Select(node => Id(node!.AsObject())).ToArray();

    private string NewSession(string workspace, bool select = false) =>
        Id(SendOk($$$"""{"cmd":"session.new","args":{"workspace":"{{{workspace}}}","noSelect":{{{(select ? "false" : "true")}}}}}"""));

    private string NamedSession() => SessionIds(NamedNodes()[0])[0];

    [Fact]
    public void WorkspaceOnlyCommandsRefuseTheRootByIdPrefixAndActive()
    {
        SendOk("""{"cmd":"workspace.new","args":{"name":"second"}}""");
        var root = RootId();
        NewSession(root, select: true);

        foreach (var target in new[] { root, root[..8], "active", "root" })
        {
            foreach (var request in new[]
            {
                $$$"""{"cmd":"workspace.select","target":"{{{target}}}"}""",
                $$$"""{"cmd":"workspace.rename","target":"{{{target}}}","args":{"name":"x"}}""",
                $$$"""{"cmd":"workspace.delete","target":"{{{target}}}"}""",
                $$$"""{"cmd":"workspace.move","target":"{{{target}}}","args":{"to":"top"}}""",
                $$$"""{"cmd":"workspace.collapse","target":"{{{target}}}"}""",
                $$$"""{"cmd":"workspace.expand","target":"{{{target}}}"}""",
                $$$"""{"cmd":"workspace.tint","target":"{{{target}}}","args":{"mode":"set","tint":"red"}}""",
                $$$"""{"cmd":"workspace.theme","target":"{{{target}}}","args":{"name":"Nord"}}""",
                $$$"""{"cmd":"workspace.icon","target":"{{{target}}}","args":{"name":"MapPin"}}""",
            })
            {
                var response = SendCommand(request);
                Assert.Equal($$$"""{"ok":false,"error":"{{{Refusal}}}"}""", response.ToJsonString());
            }
        }
        var workspaces = Workspaces();
        Assert.Equal(root, Id(workspaces[^1]));
        Assert.Equal("", workspaces[^1]["name"]!.GetValue<string>());
    }

    [Fact]
    public void TheRootTargetCreatesASessionInTheRootOfTheFrontmostWindow()
    {
        var created = NewSession("root");

        Assert.Contains(created, SessionIds(RootNode()));
    }

    [Fact]
    public void SessionMoveByTheRootTargetRelocatesOneAndSeveralSessions()
    {
        var named = Id(NamedNodes()[0]);
        var ids = new[] { NewSession(named), NewSession(named), NewSession(named) };

        var single = SendCommand($$$"""{"cmd":"session.move","target":"{{{ids[0]}}}","args":{"workspace":"root"}}""");
        var batch = SendCommand($$$"""{"cmd":"session.move","args":{"targets":["{{{ids[1]}}}","{{{ids[2]}}}"],"workspace":"root"}}""");

        Assert.True(single["ok"]!.GetValue<bool>(), single.ToJsonString());
        Assert.Equal(2, batch["result"]?["affected"]?.GetValue<int>());
        Assert.Equal(ids, SessionIds(RootNode()));
    }

    [Fact]
    public void AnchoredAndStepMovesStayAmongTheTopLevelSessions()
    {
        var root = RootId();
        var first = NewSession(root);
        var second = NewSession(root);
        var named = NamedSession();

        SendOk($$$"""{"cmd":"session.move","target":"{{{named}}}","args":{"after":"{{{first}}}"}}""");
        Assert.Equal([first, named, second], SessionIds(RootNode()));
        SendOk($$$"""{"cmd":"session.move","target":"{{{second}}}","args":{"to":"top"}}""");
        SendOk($$$"""{"cmd":"session.move","target":"{{{first}}}","args":{"to":"down"}}""");
        Assert.Equal([second, named, first], SessionIds(RootNode()));
        SendOk($$$"""{"cmd":"session.move","target":"{{{first}}}","args":{"to":"up"}}""");
        SendOk($$$"""{"cmd":"session.move","target":"{{{second}}}","args":{"to":"bottom"}}""");
        SendOk($$$"""{"cmd":"session.move","target":"{{{named}}}","args":{"before":"{{{first}}}"}}""");

        Assert.Equal([named, first, second], SessionIds(RootNode()));
    }

    [Fact]
    public void WorkspaceFocusAndFlagActOnTheRootByItsTargetAndAsActive()
    {
        var root = RootId();
        var top = NewSession(root, select: true);
        SendOk($$$"""{"cmd":"session.companion.new","target":"{{{top}}}"}""");
        SendOk($$$"""{"cmd":"session.select","target":"{{{top}}}"}""");
        string[] Focused() => Workspaces().Where(node => node["focused"]?.GetValue<bool>() == true).Select(Id).ToArray();
        bool[] RootFlags() => RootNode()["sessions"]!.AsArray().Select(node => node!["flagged"]?.GetValue<bool>() == true).ToArray();

        Assert.Equal(root, Id(SendOk("""{"cmd":"workspace.focus","target":"root","args":{"mode":"on"}}""")));
        Assert.Equal([root], Focused());
        SendOk("""{"cmd":"workspace.focus","target":"root","args":{"mode":"toggle"}}""");
        Assert.Empty(Focused());
        SendOk("""{"cmd":"workspace.focus","target":"active","args":{"mode":"add"}}""");
        Assert.Equal([root], Focused());
        SendOk("""{"cmd":"workspace.focus","target":"root","args":{"mode":"off"}}""");
        Assert.Empty(Focused());

        Assert.Equal(root, Id(SendOk("""{"cmd":"workspace.flag","target":"active","args":{"mode":"on"}}""")));
        Assert.Equal([true, true], RootFlags());
        SendOk("""{"cmd":"workspace.flag","target":"root","args":{"mode":"toggle"}}""");
        Assert.Equal([false, false], RootFlags());
    }

    [Fact]
    public void WorkspaceGoFromATopLevelSessionEntersTheNamedWorkspaces()
    {
        var named = Id(NamedNodes()[0]);
        NewSession("root", select: true);

        var step = SendOk("""{"cmd":"workspace.go","args":{"to":"next"}}""");

        Assert.Equal(named, Id(step));
    }

    [Fact]
    public void ASessionIsCreatedInAndMovedIntoTheRootByItsId()
    {
        var root = RootId();
        var created = NewSession(root);
        Assert.Contains(created, SessionIds(RootNode()));

        var named = NamedSession();
        SendOk($$$"""{"cmd":"session.move","target":"{{{named}}}","args":{"workspace":"{{{root}}}"}}""");

        Assert.Contains(named, SessionIds(RootNode()));
    }
}
