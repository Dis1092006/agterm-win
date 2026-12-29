using AgTerm.Core.Model;
using AgTerm.Core.Protocol;

namespace AgTerm.ControlServer.Tests;

/// <summary>restore.capture and restore.clear: what they refuse, what they answer and what is on the disk
/// afterwards (upstream ControlServerRestoreCaptureTests).</summary>
public sealed class HeadlessRestoreCaptureTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("agterm-capture-").FullName;
    private HeadlessHost? _host;

    public void Dispose()
    {
        _host?.Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    private Session Start(bool restores = true, params string[] argv)
    {
        _host = new HeadlessHost(new HeadlessHostOptions
        {
            StateDir = _dir, PipeName = "agterm-capture-" + Guid.NewGuid().ToString("N"), HomeDirectory = _dir,
            RestoreRunningCommand = restores,
        });
        var session = _host.Store.AddSession(_host.Store.AddWorkspace("work").Id, _dir)!;
        session.Surface = Running(argv);
        return session;
    }

    private FakeSurface Running(string[] argv) =>
        new() { Foreground = new PaneForeground(argv, argv.Length == 0, null, _dir) };

    private string[]? Saved(Session session) => new PersistenceStore(_dir).Load().Workspaces
        .SelectMany(w => w.Sessions).Single(s => s.Id == session.Id).ForegroundCommand;

    /// <summary>A directory in the place of the state file makes each save fail.</summary>
    private void BreakSaves()
    {
        var file = Path.Combine(_dir, "workspaces.json");
        File.Delete(file);
        Directory.CreateDirectory(Path.Combine(file, "blocker"));
    }

    [Theory]
    [InlineData(new string[0], "captured 0 panes", 0)]
    [InlineData(new[] { "ping", "-t" }, "captured 1 pane", 1)]
    public void TheAnswerCountsTheCapturedPanes(string[] argv, string text, int count)
    {
        var session = Start(argv: argv);

        var response = _host!.Actions.CaptureRestoreCommands();

        Assert.True(response.Ok, response.Error);
        Assert.Equal((text, count), (response.Result?.Text, response.Result?.Count));
        Assert.Equal(count == 0 ? null : argv, Saved(session));
    }

    [Fact]
    public void WithoutTheSettingItRefusesAndLeavesTheCaptureAlone()
    {
        var session = Start(restores: false, "ping");
        session.ForegroundCommand = ["older"];

        var response = _host!.Actions.CaptureRestoreCommands();

        Assert.Equal("restore.capture requires rerun mode; configured restore mode is none", response.Error);
        Assert.Equal(["older"], session.ForegroundCommand);

        _host.Actions.RestoresRunningCommands = () => true;
        Assert.True(_host.Actions.CaptureRestoreCommands().Ok);
        Assert.Equal(["ping"], session.ForegroundCommand);
    }

    [Fact]
    public void AFailedSaveIsAnErrorAndTheCommandsStayInMemory()
    {
        var session = Start(argv: "ping");
        BreakSaves();

        Assert.Equal(
            "captured 1 pane but at least one window's save failed; failed windows keep their argv in memory until they save successfully",
            _host!.Actions.CaptureRestoreCommands().Error);
        Assert.Equal(["ping"], session.ForegroundCommand);

        Assert.Equal(
            "cleared every open pane but at least one window's save failed; those windows keep their captured commands on disk until they save successfully",
            _host.Actions.ClearRestoreCommands().Error);
        Assert.Null(session.ForegroundCommand);
    }

    [Fact]
    public void ClearAlsoDropsACommandThatStillWaitsToRun()
    {
        var session = Start(argv: "ping");
        session.PendingForegroundCommand = ["waiting"];
        Assert.True(_host!.Actions.CaptureRestoreCommands().Ok);

        Assert.True(_host.Actions.ClearRestoreCommands().Ok);

        Assert.Null(session.PendingForegroundCommand);
        Assert.Null(Saved(session));
    }

    [Fact]
    public void ALaunchTakesTheCapturedCommandOffTheDisk()
    {
        var session = Start(argv: "ping");
        Assert.True(_host!.Actions.CaptureRestoreCommands().Ok);
        _host.Dispose();
        Assert.Equal(["ping"], Saved(session));

        _host = new HeadlessHost(new HeadlessHostOptions
        {
            StateDir = _dir, PipeName = "agterm-capture-" + Guid.NewGuid().ToString("N"), HomeDirectory = _dir,
        });
        _host.Bootstrap();

        Assert.Equal(["ping"], _host.Store.SessionWithId(session.Id)!.PendingForegroundCommand);
        Assert.Null(Saved(session));
    }
}
