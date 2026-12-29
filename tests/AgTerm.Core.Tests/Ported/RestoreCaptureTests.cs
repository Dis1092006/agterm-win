using AgTerm.Core.Model;

namespace AgTerm.Core.Tests.Ported;

/// <summary>The capture of each pane's running command for the next launch: what fills the slots, what
/// empties them and what a launch leaves on disk (upstream a8b5252 and 22f3c7c9).</summary>
public sealed class RestoreCaptureTests
{
    private readonly AppStore _store = AppStoreFixtures.MakeStore();
    private readonly Session _session;

    public RestoreCaptureTests() => _session = _store.AddSession(_store.AddWorkspace("work").Id, "/a")!;

    [Fact]
    public void EachShownPanesProgramFillsItsSlot()
    {
        _session.Surface = new Pane("ping", "-t");
        _store.ToggleSplit(_session.Id);
        _session.SplitSurface = new Pane("top");

        Assert.Equal(2, _store.CaptureForegroundCommands(keepPending: false));

        Assert.Equal(["ping", "-t"], _session.ForegroundCommand);
        Assert.Equal(["top"], _session.SplitForegroundCommand);
        Assert.Equal(["ping", "-t"], _store.Snapshot().Workspaces[0].Sessions[0].ForegroundCommand);
    }

    [Fact]
    public void AnIdleShellAnUnreadablePaneAndAPaneWithoutATerminalEmptyTheirSlots()
    {
        var idle = Session(new Pane("cmd.exe") { Idle = true });
        var unreadable = Session(new Pane());
        var unrealized = Session(new Pane("ping") { IsRealized = false });
        var unopened = Session(null);

        Assert.Equal(0, _store.CaptureForegroundCommands(keepPending: false));

        Assert.All([idle, unreadable, unrealized, unopened], session => Assert.Null(session.ForegroundCommand));
    }

    [Fact]
    public void AHiddenSplitIsNotCaptured()
    {
        _store.ToggleSplit(_session.Id);
        _session.SplitSurface = new Pane("top");
        _session.SplitForegroundCommand = ["old"];
        _store.ToggleSplit(_session.Id);
        Assert.False(_session.IsSplit);

        Assert.Equal(0, _store.CaptureForegroundCommands(keepPending: true));

        Assert.Null(_session.SplitForegroundCommand);
    }

    [Fact]
    public void OnlyTheExitKeepsTheCommandOfAPaneThatWasNeverOpened()
    {
        _session.PendingForegroundCommand = ["waiting"];
        var running = Session(new Pane("ping"));
        running.PendingForegroundCommand = ["older"];

        Assert.Equal(1, _store.CaptureForegroundCommands(keepPending: false));
        Assert.Null(_session.ForegroundCommand);

        Assert.Equal(2, _store.CaptureForegroundCommands(keepPending: true));
        Assert.Equal(["waiting"], _session.ForegroundCommand);
        Assert.Equal(["ping"], running.ForegroundCommand);
    }

    [Fact]
    public void AllPanesOfOneCaptureReadOneProcessList()
    {
        var first = new Pane("ping");
        var second = new Pane("top");
        _session.Surface = first;
        Session(second);

        _store.CaptureForegroundCommands(keepPending: false);

        Assert.NotNull(first.Processes);
        Assert.Same(first.Processes, second.Processes);
    }

    [Fact]
    public void ClearingDropsTheSavedAndTheArmedCommandsAndKeepsThePins()
    {
        _session.ForegroundCommand = _session.PendingForegroundCommand = ["left"];
        _session.SplitForegroundCommand = _session.PendingSplitForegroundCommand = ["right"];
        _session.RestoreCommand = _session.PendingRestoreCommand = "pin";

        _store.ClearForegroundCommands();

        Assert.Null(_session.ForegroundCommand);
        Assert.Null(_session.PendingForegroundCommand);
        Assert.Null(_session.SplitForegroundCommand);
        Assert.Null(_session.PendingSplitForegroundCommand);
        Assert.Equal(("pin", "pin"), (_session.RestoreCommand, _session.PendingRestoreCommand));
    }

    [Fact]
    public void ClosingTheSplitDropsItsCapture()
    {
        _store.ToggleSplit(_session.Id);
        _session.SplitSurface = new Pane("top");
        _session.SplitForegroundCommand = _session.PendingSplitForegroundCommand = ["top"];

        _store.CloseSplit(_session.Id);

        Assert.Null(_session.SplitForegroundCommand);
        Assert.Null(_session.PendingSplitForegroundCommand);
    }

    [Fact]
    public void ALaunchTakesTheCommandsOffTheDiskBeforeTheyRun()
    {
        var directory = AppStoreFixtures.TempDir();
        var file = new PersistenceStore(directory);
        file.Save(Captured());
        var store = new AppStore(persistence: file);
        store.Restore(file.Load(), launchRestore: true);

        store.SaveArmedLaunch();

        Assert.Null(file.Load().Workspaces[0].Sessions[0].ForegroundCommand);
        Assert.Equal(["ping"], store.Workspaces[0].Sessions[0].PendingForegroundCommand);
    }

    [Fact]
    public void ALaunchThatCannotTakeThemOffTheDiskRunsNone()
    {
        var blocker = Path.Combine(AppStoreFixtures.TempDir(), "file");
        Directory.CreateDirectory(Path.GetDirectoryName(blocker)!);
        File.WriteAllText(blocker, "");
        var store = new AppStore(persistence: new PersistenceStore(Path.Combine(blocker, "nowhere")));
        store.Restore(Captured(), launchRestore: true);
        store.Workspaces[0].Sessions[0].PendingRestoreCommand = "pin";

        store.SaveArmedLaunch();

        Assert.Null(store.Workspaces[0].Sessions[0].PendingForegroundCommand);
        Assert.Equal("pin", store.Workspaces[0].Sessions[0].PendingRestoreCommand);
    }

    private static Snapshot Captured() => new()
    {
        Workspaces =
        [
            new WorkspaceSnapshot
            {
                Id = Guid.NewGuid(), Name = "work",
                Sessions = [new SessionSnapshot { Id = Guid.NewGuid(), Cwd = "/a", ForegroundCommand = ["ping"] }],
            },
        ],
    };

    private Session Session(ITerminalSurface? surface)
    {
        var session = _store.AddSession(_store.Workspaces[0].Id, "/a")!;
        session.Surface = surface;
        return session;
    }

    private sealed class Pane(params string[] argv) : ITerminalSurface, IRealizableSurface, IForegroundSurface
    {
        public bool IsRealized { get; init; } = true;
        public bool Idle { get; init; }
        public ConsoleProcessList? Processes { get; private set; }
        public string? PaneToken { get; set; }

        public PaneForeground? ReadForeground(ConsoleProcessList? processes = null)
        {
            Processes = processes;
            return new PaneForeground(argv.Length == 0 ? null : argv, Idle, null, null);
        }

        public void Teardown() { }
        public void PromoteToPrimaryPane() { }
    }
}
