using AgTerm.Core.Model;
using AgTerm.Core.Protocol;

namespace AgTerm.Core.Tests.Ported;

/// <summary>Port of SessionRestartTests.swift, with the port's own steps: the surface leaves its slot and
/// the pane's restart waits on the session for the host to open the next one.</summary>
public class SessionRestartTests
{
    [Fact]
    public void RequestAndReceiptRoundTrip()
    {
        var request = new ControlRequest
        {
            Cmd = Command.SessionRestart, Target = "9f3c",
            Args = new ControlArgs { Command = "cld brief.md", Pane = "right", PaneId = "token" },
        };
        Assert.Contains("\"cmd\":\"session.restart\"", ControlJson.Serialize(request));

        Assert.Equal("{\"paneID\":\"token\",\"oldPid\":11,\"newPid\":22}",
            ControlJson.Serialize(new ControlRestartReceipt { PaneId = "token", OldPid = 11, NewPid = 22 }));
        Assert.Equal("{\"paneID\":\"token\",\"oldPid\":11,\"newPid\":22,\"replayedArgv\":[\"sh\",\"a b\",\"\"]}",
            ControlJson.Serialize(new ControlRestartReceipt
            {
                PaneId = "token", OldPid = 11, NewPid = 22, ReplayedArgv = ["sh", "a b", ""],
            }));
        Assert.DoesNotContain("restart", ControlJson.Serialize(new ControlResult { Id = "9f3c" }));
    }

    [Theory]
    [InlineData(StatusPane.Left)]
    [InlineData(StatusPane.Right)]
    public void ARestartClearsOnlyWhatThePaneOwned(StatusPane pane)
    {
        var (store, session) = SplitSession();
        store.OpenPaneOverlay(session.Id, OverlayPane.Left, "revdiff");
        store.OpenPaneOverlay(session.Id, OverlayPane.Right, "htop");
        var (left, right) = (session.PaneIdentity, session.SplitPaneIdentity);
        Assert.True(store.OpenAsk(session.Id, Ask(), pane == StatusPane.Left ? left : right, Guid.NewGuid()));
        store.SetAgentIndicator(new AgentIndicator(AgentStatus.Blocked, StatusPane: pane), session.Id);
        session.SplitRatio = 0.3;

        store.BeginRestart(session.Id, pane, "echo hi", null, 11);

        var (mine, other) = pane == StatusPane.Left ? (OverlayPane.Left, OverlayPane.Right) : (OverlayPane.Right, OverlayPane.Left);
        Assert.Equal(AgentStatus.Idle, session.AgentIndicator.Status);
        Assert.Null(session.AskPending);
        Assert.Null(session.PaneOverlay(mine));
        Assert.NotNull(session.PaneOverlay(other));
        Assert.Equal(left, session.PaneIdentity);
        Assert.Equal(right, session.SplitPaneIdentity);
        Assert.True(session.HasSplit && session.IsSplit);
        Assert.Equal(0.3, session.SplitRatio);
    }

    [Fact]
    public void ARestartLeavesTheOtherPanesStatusAndAsk()
    {
        var (store, session) = SplitSession();
        Assert.True(store.OpenAsk(session.Id, Ask(), session.SplitPaneIdentity, Guid.NewGuid()));
        store.SetAgentIndicator(new AgentIndicator(AgentStatus.Blocked, StatusPane: StatusPane.Right), session.Id);

        store.BeginRestart(session.Id, StatusPane.Left, "echo hi", null, 11);

        Assert.Equal(AgentStatus.Blocked, session.AgentIndicator.Status);
        Assert.NotNull(session.AskPending);
    }

    [Theory]
    [InlineData(StatusPane.Left)]
    [InlineData(StatusPane.Right)]
    public void ARestartEmptiesTheSlotAndForgetsWhatRanThere(StatusPane pane)
    {
        var (store, session) = SplitSession();
        var (left, right) = ((SpySurface)session.Surface!, (SpySurface)session.SplitSurface!);
        var token = Guid.NewGuid().ToString("N");
        var (old, other) = pane == StatusPane.Left ? (left, right) : (right, left);
        old.PaneToken = token;
        session.SearchSurface = old;
        session.SearchActive = true;
        (session.InitialCommand, session.SplitInitialCommand) = ("one", "two");
        (session.CommandWait, session.SplitCommandWait) = (true, true);
        (session.ForegroundCommand, session.SplitForegroundCommand) = (["one"], ["two"]);
        (session.PendingForegroundCommand, session.PendingSplitForegroundCommand) = (["one"], ["two"]);
        (session.OscTitle, session.SplitTitle) = ("one", "two");
        (session.RestoreCommand, session.SplitRestoreCommand) = ("pin one", "pin two");
        (session.PendingRestoreCommand, session.PendingSplitRestoreCommand) = ("one", "two");

        var restart = store.BeginRestart(session.Id, pane, "echo hi", @"C:\work", 11, ["echo", "hi"])!;

        Assert.Equal(1, old.TeardownCount);
        Assert.Equal(0, other.TeardownCount);
        var isLeft = pane == StatusPane.Left;
        Assert.Null(isLeft ? session.Surface : session.SplitSurface);
        Assert.Same(other, isLeft ? session.SplitSurface : session.Surface);
        Assert.False(session.SearchActive);
        Assert.Equal((isLeft ? null : "one", isLeft ? "two" : null), (session.InitialCommand, session.SplitInitialCommand));
        Assert.Equal((!isLeft, isLeft), (session.CommandWait, session.SplitCommandWait));
        Assert.Equal((isLeft, !isLeft), (session.ForegroundCommand is null, session.SplitForegroundCommand is null));
        Assert.Equal((isLeft, !isLeft),
            (session.PendingForegroundCommand is null, session.PendingSplitForegroundCommand is null));
        Assert.Equal((isLeft ? null : "one", isLeft ? "two" : null), (session.OscTitle, session.SplitTitle));
        Assert.Equal((isLeft ? null : "one", isLeft ? "two" : null),
            (session.PendingRestoreCommand, session.PendingSplitRestoreCommand));
        Assert.Equal(("pin one", "pin two"), (session.RestoreCommand, session.SplitRestoreCommand));

        var identity = isLeft ? session.PaneIdentity : session.SplitPaneIdentity!.Value;
        Assert.Same(restart, session.RestartOf(identity));
        Assert.Same(old, restart.OldSurface);
        Assert.Equal((token, "echo hi", @"C:\work", 11), (restart.PaneToken, restart.Line, restart.WorkingDirectory, restart.OldPid));
        Assert.Equal(["echo", "hi"], restart.ReplayedArgv!);
        Assert.Same(restart, session.TakeRestart(identity));
        Assert.Null(session.RestartOf(identity));
    }

    private static (AppStore Store, Session Session) SplitSession()
    {
        var store = AppStoreFixtures.MakeStore();
        var workspace = store.AddWorkspace("work");
        var session = store.AddSession(workspace.Id, cwd: "/a")!;
        session.Surface = new SpySurface();
        store.ToggleSplit(session.Id);
        session.SplitSurface = new SpySurface();
        return (store, session);
    }

    private static PendingAsk Ask() =>
        new(Guid.NewGuid().ToString(), "Continue?", null, [new ControlAskButton { Id = "yes", Label = "Yes" }], null, null,
            ControlAskStyle.Terminal, ControlAskAlignment.Right, null);
}
