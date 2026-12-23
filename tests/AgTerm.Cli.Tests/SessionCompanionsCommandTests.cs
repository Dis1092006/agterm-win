using AgTerm.Cli;
using AgTerm.Cli.Tests.TestSupport;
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
}
