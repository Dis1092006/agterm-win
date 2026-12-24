using AgTerm.Cli;
using AgTerm.Cli.Tests.TestSupport;
using AgTerm.Core.Model;
using AgTerm.Core.Protocol;
using Xunit;
using WireCommand = AgTerm.Core.Protocol.Command;

namespace AgTerm.Cli.Tests;

/// <summary>Companion commands. Ported from agtermctlKit SessionCompanionsCommandsTests.swift (ae558e69).</summary>
public class SessionCompanionsCommandTests
{
    private static ControlRequest Request(params string[] argv) => Agtermctl.ParseAsRoot(argv).MakeRequest();

    private static (int Exit, string Out, string Error) Run(ControlResponse reply, params string[] argv)
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var exit = Agtermctl.Run(argv, new CliEnvironment
        {
            GetEnv = _ => null, Out = stdout, Error = stderr, Send = TestReply.Replying((_, _) => reply),
        });
        return (exit, stdout.ToString(), stderr.ToString());
    }

    private static ControlEvent Event(ControlEventKind kind, string? parent) => new()
    {
        Seq = 1, Ts = 0, Kind = kind, Session = "C", Payload = new ControlEventPayload { Name = "logs", Parent = parent },
    };

    [Fact]
    public void NewWithAParentSendsTheCompanionCommand() => CanonicalJson.AssertEqual(
        new ControlRequest
        {
            Cmd = WireCommand.SessionCompanionNew, Target = "p1",
            Args = new ControlArgs
            {
                Name = "logs", Cwd = "/tmp", NoSelect = true, Command = "top", Wait = true, Window = "win", Tint = "red",
            },
        },
        Request("session", "new", "--parent", "p1", "--cwd", "/tmp", "--name", "logs", "--command", "top",
            "--wait", "--no-select", "--tint", "red", "--window", "win"));

    [Theory]
    [InlineData("--workspace", "w")]
    [InlineData("--workspace-name", "w")]
    [InlineData("--after", "a")]
    [InlineData("--before", "b")]
    [InlineData("--workspace-name", "w", "--create-workspace")]
    public void NewWithAParentRefusesAPlacement(params string[] extra)
    {
        var error = Record.Exception(() => Agtermctl.ParseAsRoot(["session", "new", "--parent", "p1", .. extra]));

        Assert.NotNull(error);
        Assert.Contains("--parent takes no --workspace, --workspace-name, --create-workspace, --after or --before",
            Agtermctl.Message(error));
    }

    [Fact]
    public void CollapseAndExpandTargetAParent()
    {
        CanonicalJson.AssertEqual(
            new ControlRequest { Cmd = WireCommand.SessionCollapse, Target = "active" },
            Request("session", "collapse"));
        CanonicalJson.AssertEqual(
            new ControlRequest
            {
                Cmd = WireCommand.SessionExpand, Target = "9f3c", Args = new ControlArgs { Window = "win" },
            },
            Request("session", "expand", "--target", "9f3c", "--window", "win"));
    }

    [Fact]
    public void NewWithAParentPrintsTheCompanionId()
    {
        var run = Run(new ControlResponse { Ok = true, Result = new ControlResult { Id = "C", Parent = "P" } },
            "session", "new", "--parent", "p1");

        Assert.Equal((0, "C"), (run.Exit, run.Out.Trim()));
    }

    [Fact]
    public void AnAppWithoutTheCommandIsNamedTooOld()
    {
        var reply = new ControlResponse
        {
            Ok = false, Error = "invalid request: unknown command: session.companion.new",
        };

        var plain = Run(reply, "session", "new", "--parent", "p1");
        var json = Run(reply, "session", "new", "--parent", "p1", "--json");

        Assert.Equal(1, plain.Exit);
        Assert.Equal("error: the running app is too old for companions", plain.Error.Trim());
        Assert.Equal(1, json.Exit);
        Assert.Contains("unknown command", json.Out);
    }

    [Fact]
    public void DuplicateWithCompanionSendsTheCompanionCommand()
    {
        CanonicalJson.AssertEqual(
            new ControlRequest { Cmd = WireCommand.SessionCompanionDuplicate, Target = "active" },
            Request("session", "duplicate", "--companion"));
        CanonicalJson.AssertEqual(
            new ControlRequest
            {
                Cmd = WireCommand.SessionCompanionDuplicate, Target = "p1",
                Args = new ControlArgs { NoSelect = true, Window = "win" },
            },
            Request("session", "duplicate", "--target", "p1", "--companion", "--no-select", "--window", "win"));

        var error = Record.Exception(() => Agtermctl.ParseAsRoot(["session", "duplicate", "--no-select"]));
        Assert.NotNull(error);
        Assert.Contains("--no-select needs --companion", Agtermctl.Message(error));
    }

    [Fact]
    public void ADuplicateIsNamedTooOldOnlyWithCompanion()
    {
        var reply = new ControlResponse
        {
            Ok = false, Error = "invalid request: unknown command: session.companion.duplicate",
        };

        Assert.Equal("error: the running app is too old for companions",
            Run(reply, "session", "duplicate", "--companion").Error.Trim());
        Assert.Contains("unknown command", Run(reply, "session", "duplicate").Error);
    }

    [Fact]
    public void AnyOtherRefusalIsPrintedAsIs()
    {
        var run = Run(new ControlResponse { Ok = false, Error = "no session matching p1" },
            "session", "new", "--parent", "p1");

        Assert.Equal(1, run.Exit);
        Assert.Contains("no session matching p1", run.Error);
    }

    [Theory]
    [InlineData(ControlEventKind.SessionCreated, "session.created")]
    [InlineData(ControlEventKind.SessionClosed, "session.closed")]
    public void AnEventLineNamesTheParent(ControlEventKind kind, string wire)
    {
        Assert.Equal($"00:00:00 {wire} logs parent=P", EventFormatter.Human(Event(kind, "P"), TimeZoneInfo.Utc));
        Assert.Equal($"00:00:00 {wire} logs", EventFormatter.Human(Event(kind, null), TimeZoneInfo.Utc));
    }

    private static string[] OpenPage(params string[] extra) =>
        ["session", "overlay", "open", "--html", "p.html", "--companion", .. extra];

    [Fact]
    public void OverlayOpenWithACompanionSendsThePageCompanionCommand() => CanonicalJson.AssertEqual(
        new ControlRequest
        {
            Cmd = WireCommand.SessionCompanionPage, Target = "p1",
            Args = new ControlArgs { Html = Path.GetFullPath("p.html"), Follow = true, Window = "win" },
        },
        Request(OpenPage("--follow", "--target", "p1", "--window", "win")));

    [Fact]
    public void AnHtmlCompanionMayBlockAndAUrlOneMayNot()
    {
        Assert.Equal(WireCommand.SessionCompanionPage, Request(OpenPage("--block")).Cmd);
        Assert.Contains("a --url page no --block",
            Refusal("session", "overlay", "open", "--url", "http://localhost:1", "--companion", "--block"));
    }

    [Theory]
    [InlineData("--pane", "left")]
    [InlineData("--size-percent", "50")]
    [InlineData("--width", "300")]
    [InlineData("--height", "300")]
    public void APageCompanionIsFullSize(params string[] extra) => Assert.Contains(
        "--companion is full size: it takes no --pane, --size-percent, --width or --height", Refusal(OpenPage(extra)));

    [Theory]
    [InlineData("top")]
    [InlineData("--image", "p.png")]
    [InlineData("--markdown", "p.md")]
    public void ACompanionPageNeedsHtmlOrAUrl(params string[] content) => Assert.Contains(
        "--companion requires --html or --url", Refusal(["session", "overlay", "open", .. content, "--companion"]));

    [Fact]
    public void APageCompanionPrintsItsId()
    {
        var run = Run(new ControlResponse { Ok = true, Result = new ControlResult { Id = "C", PageId = "G", Parent = "P" } },
            OpenPage());

        Assert.Equal((0, "C"), (run.Exit, run.Out.Trim()));
    }

    [Theory]
    [InlineData]
    [InlineData("--block")]
    public void AnAppWithoutPageCompanionsIsNamedTooOld(params string[] extra)
    {
        var reply = new ControlResponse
        {
            Ok = false, Error = "invalid request: unknown command: session.companion.page",
        };

        var plain = Run(reply, OpenPage(extra));
        var json = Run(reply, OpenPage([.. extra, "--json"]));

        Assert.Equal((1, "error: the running app is too old for companions"), (plain.Exit, plain.Error.Trim()));
        Assert.Equal(1, json.Exit);
        Assert.Contains("unknown command", json.Out);
    }

    [Fact]
    public void ABlockingCompanionPrintsItsPagesOutcome()
    {
        var sent = new List<ControlRequest>();
        var stdout = new StringWriter();
        var exit = Agtermctl.Run(OpenPage("--block"), new CliEnvironment
        {
            GetEnv = _ => null, Out = stdout, Error = TextWriter.Null,
            Send = TestReply.Replying((_, request) =>
            {
                sent.Add(request);
                return new ControlResponse
                {
                    Ok = true,
                    Result = request.Cmd == WireCommand.SessionCompanionPage
                        ? new ControlResult { Id = "C", PageId = "G" }
                        : new ControlResult { PageOutcome = new ControlHtmlPageOutcome("G", HtmlPageOutcomeState.Dismissed) },
                };
            }),
        });

        Assert.Equal(2, exit);
        Assert.Contains("dismissed", stdout.ToString());
        Assert.Equal("G", sent[^1].Args?.Page);
    }

    private static string Refusal(params string[] argv)
    {
        var error = Record.Exception(() => Agtermctl.ParseAsRoot(argv));
        Assert.NotNull(error);
        return Agtermctl.Message(error);
    }
}
