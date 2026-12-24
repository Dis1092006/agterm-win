using AgTerm.Core.Model;
using AgTerm.Core.Protocol;
using AgTerm.Core.Tests.TestSupport;

namespace AgTerm.Core.Tests.Ported;

/// <summary>Ported from agtermCore ControlDispatcherCompanionsTests.swift (umputun/agterm ae558e69).</summary>
public class ControlDispatcherCompanionsTests
{
    private static async Task<(ControlResponse? Response, List<MockControlActions.Call> Calls)> Dispatch(
        Command cmd, string? target, ControlArgs? args)
    {
        var actions = new MockControlActions();
        var response = await new ControlDispatcher(actions).Dispatch(
            new ControlRequest { Cmd = cmd, Target = target, Args = args });
        return (response, actions.Calls);
    }

    [Fact]
    public async Task CompanionNewRoutesItsOptions()
    {
        var (response, calls) = await Dispatch(Command.SessionCompanionNew, "p1", new ControlArgs
        {
            Name = "logs", Cwd = "/tmp", Command = "tail -f log", Wait = true, NoSelect = true, Tint = "red", Window = "win",
        });

        Assert.True(response!.Ok, response.Error);
        Assert.Equal(new MockControlActions.Call[]
        {
            new MockControlActions.Call.CompanionNew("p1", new CompanionOptions
            {
                Cwd = "/tmp", Command = "tail -f log", Name = "logs", Wait = true, Select = false,
                Tint = new SidebarTint(TintColor.Red),
            }, "win"),
        }, calls);
    }

    public static TheoryData<ControlArgs> Placements => new()
    {
        new ControlArgs { Workspace = "w" },
        new ControlArgs { WorkspaceName = "api" },
        new ControlArgs { CreateWorkspace = true },
        new ControlArgs { After = "s" },
        new ControlArgs { Before = "s" },
    };

    [Theory]
    [MemberData(nameof(Placements))]
    public async Task CompanionNewRefusesAWorkspaceOrPlacement(ControlArgs args)
    {
        var (response, calls) = await Dispatch(Command.SessionCompanionNew, "p1", args);

        Assert.Equal("a companion takes no workspace or placement: it lands under its parent", response!.Error);
        Assert.Empty(calls);
    }

    [Fact]
    public async Task CompanionNewRefusesWaitWithoutCommandAndABadTint()
    {
        var wait = await Dispatch(Command.SessionCompanionNew, "p1", new ControlArgs { Wait = true });
        var tint = await Dispatch(Command.SessionCompanionNew, "p1", new ControlArgs { Tint = "mauve" });

        Assert.Equal("--wait requires --command", wait.Response!.Error);
        Assert.StartsWith("invalid tint: mauve", tint.Response!.Error);
        Assert.Empty(wait.Calls);
        Assert.Empty(tint.Calls);
    }

    [Fact]
    public async Task CompanionDuplicateRoutesTheWindowAndTheSelection()
    {
        var plain = await Dispatch(Command.SessionCompanionDuplicate, "p1", null);
        var background = await Dispatch(Command.SessionCompanionDuplicate, "p1",
            new ControlArgs { NoSelect = true, Window = "win" });

        Assert.Equal([new MockControlActions.Call.CompanionDuplicate("p1", null, Select: true)], plain.Calls);
        Assert.Equal([new MockControlActions.Call.CompanionDuplicate("p1", "win", Select: false)], background.Calls);
    }

    [Fact]
    public async Task CollapseAndExpandRouteToTheSession()
    {
        var collapse = await Dispatch(Command.SessionCollapse, "p1", new ControlArgs { Window = "win" });
        var expand = await Dispatch(Command.SessionExpand, "active", null);

        Assert.Equal([new MockControlActions.Call.SessionExpansion("p1", "win", Expanded: false)], collapse.Calls);
        Assert.Equal([new MockControlActions.Call.SessionExpansion("active", null, Expanded: true)], expand.Calls);
    }

    [Theory]
    [InlineData("session.companion.new", Command.SessionCompanionNew)]
    [InlineData("session.companion.page", Command.SessionCompanionPage)]
    [InlineData("session.companion.duplicate", Command.SessionCompanionDuplicate)]
    [InlineData("session.collapse", Command.SessionCollapse)]
    [InlineData("session.expand", Command.SessionExpand)]
    public void TheCommandsDecodeFromTheirWireNames(string wire, Command expected) =>
        Assert.Equal(expected, ControlJson.Deserialize<ControlRequest>($$"""{"cmd":"{{wire}}"}""")!.Cmd);

    [Fact]
    public void ParentAndClosedAreOmittedWhenUnset()
    {
        Assert.Equal("""{"id":"C","parent":"P"}""",
            ControlJson.Serialize(new ControlResult { Id = "C", Parent = "P" }));
        Assert.Equal("""{"closed":["P","C"]}""",
            ControlJson.Serialize(new ControlResult { Closed = ["P", "C"] }));
        Assert.Equal("""{"id":"C"}""", ControlJson.Serialize(new ControlResult { Id = "C" }));
    }

    [Theory]
    [InlineData("invalid request: unknown command: session.companion.new", true)]
    [InlineData("invalid request: Cannot initialize Command from invalid String value session.companion.new", true)]
    [InlineData("no session matching p1", false)]
    [InlineData("invalid request: unknown command: session.nope", false)]
    public void AnUndecodableCommandIsTheOnlyRefusalOfAnUnknownCommand(string error, bool refused) =>
        Assert.Equal(refused, new ControlResponse { Ok = false, Error = error }.RefusesUnknown(Command.SessionCompanionNew));

    [Fact]
    public void ASuccessfulReplyRefusesNothing() =>
        Assert.False(new ControlResponse { Ok = true }.RefusesUnknown(Command.SessionCompanionNew));

    [Fact]
    public async Task CompanionPageRoutesAFullSizePage()
    {
        var (response, calls) = await Dispatch(Command.SessionCompanionPage, "p1", new ControlArgs
        {
            Html = @"C:\tmp\a\page.html", Javascript = true, Follow = true, Color = "#112233", Window = "win",
        });

        Assert.True(response!.Ok, response.Error);
        var call = Assert.IsType<MockControlActions.Call.CompanionPage>(Assert.Single(calls));
        Assert.Equal(("p1", "win"), (call.Target, call.Window));
        Assert.Equal(new HtmlSource.File(@"C:\tmp\a\page.html", null), call.Options.Page);
        Assert.Null(call.Options.Pane);
        Assert.Null(call.Options.SizePercent);
        Assert.True(call.Options.Follow);
        Assert.True(call.Options.Javascript);
        Assert.Equal("#112233", call.Options.BackgroundColor);
    }

    public static TheoryData<ControlArgs, string> RefusedPages => new()
    {
        { new ControlArgs { Html = @"C:\tmp\p.html", Pane = "right" }, CompanionFullSize },
        { new ControlArgs { Html = @"C:\tmp\p.html", SizePercent = 50 }, CompanionFullSize },
        { new ControlArgs { Html = @"C:\tmp\p.html", Width = 300 }, CompanionFullSize },
        { new ControlArgs { Url = "https://example.com", Height = 300 }, CompanionFullSize },
        { new ControlArgs { Command = "top" }, "a page companion needs --html or --url" },
        { new ControlArgs { Html = @"C:\tmp\p.html", Color = "red" }, "invalid color: red (#rrggbb)" },
        { new ControlArgs { Html = @"C:\tmp\p.html", Persistent = true }, OverlayHtmlError.PersistentRequiresUrl },
    };

    private const string CompanionFullSize =
        "a page companion is full size: it takes no --pane, --size-percent, --width or --height";

    [Theory]
    [MemberData(nameof(RefusedPages))]
    public async Task CompanionPageRefusesAProgramOrAnythingButFullSize(ControlArgs args, string error)
    {
        var (response, calls) = await Dispatch(Command.SessionCompanionPage, "p1", args);

        Assert.Equal(error, response!.Error);
        Assert.Empty(calls);
    }

    [Theory]
    [InlineData("picture.png", null)]
    [InlineData(null, "notes.md")]
    public async Task CompanionPageRefusesAPictureOrAMarkdownPage(string? image, string? markdown)
    {
        string? Rooted(string? name) => name is null ? null : Path.Combine(Path.GetTempPath(), name);

        var (response, calls) = await Dispatch(Command.SessionCompanionPage, "p1",
            new ControlArgs { Image = Rooted(image), MarkdownFile = Rooted(markdown) });

        Assert.Equal("a page companion needs --html or --url", response!.Error);
        Assert.Empty(calls);
    }
}
