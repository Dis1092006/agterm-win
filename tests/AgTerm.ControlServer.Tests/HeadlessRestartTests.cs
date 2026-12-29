using AgTerm.Core.Model;
using AgTerm.Core.Protocol;

namespace AgTerm.ControlServer.Tests;

/// <summary>session.restart without a real terminal: what it refuses, what it plans, and the answer the
/// host gives after it tried to open the new shell (upstream ControlServerRestartTests).</summary>
public sealed class HeadlessRestartTests : IDisposable
{
    private const string LeftToken = "11111111-1111-1111-1111-111111111111";
    private const string RightToken = "22222222-2222-2222-2222-222222222222";

    private readonly string _dir = Directory.CreateTempSubdirectory("agterm-restart-").FullName;
    private readonly HeadlessHost _host;
    private readonly Session _session;
    private readonly FakeSurface _left;
    private readonly FakeSurface _right;

    public HeadlessRestartTests()
    {
        _host = new HeadlessHost(new HeadlessHostOptions
        {
            StateDir = _dir, PipeName = "agterm-restart-" + Guid.NewGuid().ToString("N"), HomeDirectory = _dir,
        });
        var store = _host.Store;
        _session = store.AddSession(store.AddWorkspace("work").Id, _dir)!;
        _left = Surface(LeftToken, 11);
        _right = Surface(RightToken, 12);
        _session.Surface = _left;
        store.ToggleSplit(_session.Id);
        _session.SplitSurface = _right;
    }

    public void Dispose()
    {
        _host.Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    private FakeSurface Surface(string token, int? pid) => new()
    {
        PaneToken = token, ShellProcessId = pid, Foreground = new PaneForeground(["tool", "an id"], false, null, _dir),
    };

    private ControlResponse Restart(string? command = null, StatusPane? pane = null, string? token = null) =>
        _host.Actions.RestartSession(_session.Id.ToString(), null, new ControlSessionRestartOptions(command, pane, token));

    [Fact]
    public void AGivenLineRunsInThePanesOwnDirectoryAndTheAnswerNamesBothShells()
    {
        var response = Restart("echo hi", StatusPane.Right);

        Assert.True(response.Ok, response.Error);
        Assert.Null(_session.SplitSurface);
        Assert.Same(_left, _session.Surface);
        var restart = _session.RestartOf(_session.SplitPaneIdentity!.Value)!;
        Assert.Equal(("echo hi", _dir, 12), (restart.Line, restart.WorkingDirectory, restart.OldPid));

        _session.SplitSurface = Surface(RightToken, 22);
        var answer = _host.Actions.FinishRestart(response);

        Assert.Equal(_session.Id.ToString().ToUpperInvariant(), answer.Result!.Id);
        Assert.Equal("restarted right pane: shell 12 -> 22", answer.Result.Text);
        Assert.Equal("right", answer.Result.Pane);
        Assert.Equal(new ControlRestartReceipt { PaneId = RightToken, OldPid = 12, NewPid = 22 }, answer.Result.Restart);
        Assert.Null(_session.RestartOf(_session.SplitPaneIdentity!.Value));
    }

    [Fact]
    public void WithoutALineTheForegroundProgramRunsAgain()
    {
        _host.Actions.ShellReplayLine = argv => "& " + argv[0];

        var response = Restart(token: LeftToken);

        Assert.True(response.Ok, response.Error);
        Assert.Equal("& tool", _session.RestartOf(_session.PaneIdentity)!.Line);
        _session.Surface = Surface(LeftToken, 21);
        var answer = _host.Actions.FinishRestart(response);
        Assert.Equal("restarted left pane: shell 11 -> 21; replay requested: 'tool' 'an id'", answer.Result!.Text);
        Assert.Equal(["tool", "an id"], answer.Result.Restart!.ReplayedArgv!);
    }

    [Fact]
    public void ARefusalLeavesThePaneAsItWas()
    {
        const string wayOut = "; pass --command to name the line. nothing was changed";
        _session.ScratchSurface = Surface("33333333-3333-3333-3333-333333333333", 13);
        Refused("unknown pane id: gone", "x", StatusPane.Left, "gone");
        Refused("session.restart does not address the scratch pane", "x", null, "33333333-3333-3333-3333-333333333333");
        _host.Actions.ShellReplayLine = _ => null;
        Refused("the foreground program's arguments cannot be replayed" + wayOut, null, StatusPane.Left);
        _host.Actions.RestoreDenylist = RestoreDenylist.Parse("tool");
        Refused("tool is on the restore denylist" + wayOut, null, StatusPane.Left);
        _left.Foreground = null;
        Refused("the pane's foreground program cannot be read" + wayOut, null, StatusPane.Left);
        _left.ShellProcessId = null;
        Refused("the pane's shell is not running", "x", StatusPane.Left);
        _left.Realized = false;
        Refused("session not realized", "x", StatusPane.Left);
        Assert.Equal((0, 0), (_left.TeardownCount, _right.TeardownCount));
        _host.Store.CloseSplit(_session.Id);
        Refused("session has no split pane", "x", StatusPane.Right);

        void Refused(string error, string? command, StatusPane? pane, string? token = null)
        {
            var response = Restart(command, pane, token);
            Assert.Equal((false, error), (response.Ok, response.Error));
        }
    }

    [Theory]
    [InlineData(false, "the old shell ended (pid 11) and the pane could not be rebuilt; it was closed")]
    [InlineData(true, "the old shell ended (pid 11) but its program is still running; nothing was started and the pane was closed")]
    public void APaneThatGotNoShellIsClosed(bool stillRunning, string error)
    {
        var response = Restart("x", StatusPane.Left);
        _session.RestartOf(_session.PaneIdentity)!.StillRunning = stillRunning;

        var answer = _host.Actions.FinishRestart(response);

        Assert.Equal((false, error), (answer.Ok, answer.Error));
        Assert.Same(_right, _session.Surface);
        Assert.False(_session.HasSplit);
    }

    // the other pane closed meanwhile, so the restarted one holds the other slot now
    [Fact]
    public void TheAnswerFollowsThePaneToItsNewSlot()
    {
        var response = Restart("x", StatusPane.Right);
        _session.SplitSurface = Surface(RightToken, 22);
        _host.Store.ClosePrimaryPane(_session.Id);

        Assert.Equal("restarted left pane: shell 12 -> 22", _host.Actions.FinishRestart(response).Result?.Text);
    }

    [Fact]
    public void APaneOrAShellGoneMeanwhileIsNotReportedAsStarted()
    {
        const string error = "the old shell ended (pid 12) and no new one was observed";
        var response = Restart("x", StatusPane.Right);
        _session.SplitSurface = Surface(RightToken, null);
        Assert.Equal(error, _host.Actions.FinishRestart(response).Error);

        _session.SplitSurface = Surface(RightToken, 12);
        response = Restart("x", StatusPane.Right);
        _host.Store.CloseSession(_session.Id);
        Assert.Equal(error, _host.Actions.FinishRestart(response).Error);
    }
}
