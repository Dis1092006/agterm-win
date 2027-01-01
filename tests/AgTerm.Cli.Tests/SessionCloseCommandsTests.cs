using AgTerm.Cli.Tests.TestSupport;
using AgTerm.Core.Protocol;
using Xunit;
using WireCommand = AgTerm.Core.Protocol.Command;

namespace AgTerm.Cli.Tests;

/// <summary>session close --expect-companions. Ported from agtermctlKit SessionCloseCommandsTests.swift
/// (umputun/agterm 1ac04762); the port has no --terminate and no catalog operation options.</summary>
public class SessionCloseCommandsTests
{
    private const string Id = "11111111-AAAA-4BBB-8CCC-000000000001";
    private const string Window = "22222222-AAAA-4BBB-8CCC-000000000002";
    private const string Child = "33333333-AAAA-4BBB-8CCC-000000000003";
    private const string Page = "44444444-AAAA-4BBB-8CCC-000000000004";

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

    private static string[] Checked(string list, params string[] extra) =>
        ["session", "close", "--target", Id, "--window", Window, "--expect-companions", list, .. extra];

    private static ControlRequest CheckedRequest(params string[] companions) => new()
    {
        Cmd = WireCommand.SessionCloseChecked, Target = Id,
        Args = new ControlArgs { Window = Window, ExpectCompanions = companions },
    };

    [Theory]
    [InlineData("active")]
    [InlineData("4ad2")]
    public void OrdinaryCloseStillAcceptsRelativeWindowSelectors(string window) => CanonicalJson.AssertEqual(
        new ControlRequest
        {
            Cmd = WireCommand.SessionClose, Target = "x", Args = new ControlArgs { Window = window },
        },
        Request("session", "close", "--target", "x", "--window", window));

    [Fact]
    public void CheckedCloseUsesItsOwnCommandAndKeepsAnEmptyExpectation()
    {
        CanonicalJson.AssertEqual(CheckedRequest(), Request(Checked("")));
        CanonicalJson.AssertEqual(CheckedRequest(Child, Page), Request(Checked($"{Child.ToLowerInvariant()}, {Page}")));
    }

    private static string Refusal(params string[] argv)
    {
        var error = Record.Exception(() => Agtermctl.ParseAsRoot(argv));
        Assert.NotNull(error);
        return Agtermctl.Message(error);
    }

    [Fact]
    public void CheckedCloseNeedsOneFullTargetAndAFullWindow()
    {
        const string oneTarget = "--expect-companions requires one --target with a full session UUID";
        const string fullWindow = "--expect-companions requires a full UUID for --window";
        string[] command = ["session", "close", "--expect-companions", ""];

        Assert.Contains(oneTarget, Refusal(command));
        Assert.Contains(oneTarget, Refusal([.. command, "--target", Id[..8], "--window", Window]));
        Assert.Contains(oneTarget, Refusal(Checked("", "--target", Id)));
        Assert.Contains(fullWindow, Refusal([.. command, "--target", Id]));
        Assert.Contains(fullWindow, Refusal([.. command, "--target", Id, "--window", "active"]));
    }

    [Fact]
    public void CheckedCloseRefusesAnUndoableClose() => Assert.Contains(
        "--expect-companions cannot be combined with --undoable or --terminate",
        Refusal(Checked("", "--undoable")));

    [Theory]
    [InlineData("active")]
    [InlineData("11111111")]
    [InlineData(Id + ",")]
    [InlineData("," + Id)]
    [InlineData(Id + ",," + Id)]
    public void CheckedCloseRefusesABadList(string list) => Assert.Contains(
        "--expect-companions takes full companion UUIDs separated by commas", Refusal(Checked(list)));

    [Fact]
    public void CheckedClosePrintsTheGroupSize()
    {
        var reply = new ControlResponse
        {
            Ok = true, Result = new ControlResult { Id = Id, Affected = 2, Closed = [Id, Child] },
        };

        var run = Run(reply, Checked(Child));

        Assert.Equal((0, "2 sessions"), (run.Exit, run.Out.Trim()));
    }

    [Fact]
    public void CheckedCloseOfALoneSessionPrintsOkNotTheId()
    {
        var reply = new ControlResponse { Ok = true, Result = new ControlResult { Id = Id, Closed = [Id] } };

        var run = Run(reply, Checked(""));

        Assert.Equal((0, "ok"), (run.Exit, run.Out.Trim()));
    }

    [Fact]
    public void AnAppWithoutCheckedCloseIsNamedTooOld()
    {
        var reply = new ControlResponse
        {
            Ok = false, Error = "invalid request: unknown command: session.close.checked",
        };

        var plain = Run(reply, Checked(""));
        var json = Run(reply, Checked("", "--json"));

        Assert.Equal(1, plain.Exit);
        Assert.Equal("error: the running app is too old for checked close", plain.Error.Trim());
        Assert.Equal(1, json.Exit);
        Assert.Contains("unknown command", json.Out);
    }
}
