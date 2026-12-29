using System.Text.Json.Nodes;
using AgTerm.Cli;
using AgTerm.ControlServer;
using AgTerm.Core.Model;
using AgTerm.Core.Protocol;

namespace AgTerm.Xterm.Tests;

/// <summary>The running commands of the panes across an exit of the live host: saved when a window goes
/// away or on restore.capture, typed into the shells of the next launch.</summary>
public sealed class LiveRestoreCaptureTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("agterm-live-capture-").FullName;
    private readonly List<SurfaceOpenRequest> _opened = [];
    private int _slowOpens;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Theory]
    [InlineData("powershell.exe", "& 'tool' 'an id' 'a&b'\n")]
    [InlineData("test-shell.exe", null)]
    public async Task ACommandThatRunsAtTheExitIsTypedIntoTheNextShellWithItsQuotes(string shell, string? typed)
    {
        Guid id;
        using (var host = await StartAsync(shell, restores: true))
        {
            id = host.Store.ActiveSession!.Id;
            Run(host.Store, "tool", "an id", "a&b");
            await host.ShutdownAsync();
        }
        Assert.Equal(["tool", "an id", "a&b"], Saved(id));

        _opened.Clear();
        using var next = await StartAsync(shell, restores: true);

        Assert.Equal(typed, Assert.Single(_opened).Options.InitialInput);
        Assert.Null(Saved(id));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("tool pinned", "tool pinned\n")]
    public async Task AProgramOnTheDenylistComesBackAsAPlainShellUnlessItIsPinned(string? pin, string? typed)
    {
        Guid id;
        using (var host = await StartAsync("powershell.exe", restores: true))
        {
            var session = host.Store.ActiveSession!;
            id = session.Id;
            session.InitialCommand = "created with";
            session.RestoreCommand = pin;
            Run(host.Store, @"C:\bin\TOOL.exe", "-t");
            await host.ShutdownAsync();
        }
        Assert.Equal([@"C:\bin\TOOL.exe", "-t"], Saved(id));

        _opened.Clear();
        using var next = await StartAsync("powershell.exe", restores: true, RestoreDenylist.Parse("tool"));

        var options = Assert.Single(_opened).Options;
        Assert.Equal(typed, options.InitialInput);
        Assert.DoesNotContain("created", options.Argv);
    }

    [Fact]
    public async Task TheDenylistOfTheConfigDirectoryIsReadAtTheLaunchForEachWindow()
    {
        var config = Path.Combine(_dir, "config");
        var file = Path.Combine(config, "restore-denylist.conf");
        Guid[] ids;
        using (var application = NewApplication(out ids))
        {
            await application.Settings.UpdateCurrentAsync(
                settings => settings with { RestoreRunningCommand = true, ConfigDirectory = config }, SettingsApplyKind.Edit);
            using var first = application.AttachWindow(ids[0], Options("powershell.exe", restores: true));
            using var second = application.AttachWindow(ids[1], Options("powershell.exe", restores: true));
            application.Start();
            Run(first.Store, "tmux", "attach");
            Run(second.Store, "tool");
            application.BeginQuit();
            await application.CloseWindowAsync(ids[0]);
            await application.CloseWindowAsync(ids[1]);
        }
        Assert.False(File.Exists(file));

        _opened.Clear();
        using var next = new LiveApplicationHost(new LiveApplicationHostOptions
        {
            StateDir = _dir, HomeDirectory = _dir, PipeName = "agterm-capture-" + Guid.NewGuid().ToString("N"),
        });
        Assert.True(File.Exists(file));
        using var restored = next.AttachWindow(ids[0], Options("powershell.exe", restores: true));
        using var other = next.AttachWindow(ids[1], Options("powershell.exe", restores: true));
        next.Start();
        foreach (var host in new[] { restored, other })
        {
            if (await host.StoreCoordinator.ReadAsync(store => store.ActiveSession!.Surface) is PendingTerminalSurface pending)
                await pending.Ready;
        }

        Assert.Equal([null, "& 'tool'\n"], _opened.Select(request => request.Options.InitialInput).Order());
        Assert.NotNull(restored.Actions.RestoreDenylist.EntryFor("tmux"));
    }

    [Fact]
    public async Task WithoutTheSettingTheExitSavesNoCommand()
    {
        using var host = await StartAsync("test-shell.exe", restores: false);
        var session = host.Store.ActiveSession!;
        session.ForegroundCommand = ["older"];
        Run(host.Store, "tool");

        await host.ShutdownAsync();

        Assert.Null(Saved(session.Id));
    }

    [Fact]
    public async Task CaptureAndClearCoverEachOpenWindowAndFollowTheSettingAsItIsNow()
    {
        using var application = NewApplication(out var ids);
        using var first = application.AttachWindow(ids[0], Options("test-shell.exe"));
        using var second = application.AttachWindow(ids[1], Options("test-shell.exe"));
        application.Start();
        Run(first.Store, "one");
        Run(second.Store, "two");
        var client = new ControlPipeClient(application.PipeName);
        ControlResponse Send(Command command) => client.Send(new ControlRequest { Cmd = command });

        Assert.Equal("restore.capture requires rerun mode; configured restore mode is none",
            Send(Command.RestoreCapture).Error);

        await application.Settings.UpdateCurrentAsync(
            settings => settings with { RestoreRunningCommand = true }, SettingsApplyKind.Edit);
        var captured = Send(Command.RestoreCapture);
        Assert.True(captured.Ok, captured.Error);
        Assert.Equal(("captured 2 panes", 2), (captured.Result?.Text, captured.Result?.Count));

        // the first window cannot save; the second one still does
        var file = WindowFile(ids[0]);
        File.Delete(file);
        Directory.CreateDirectory(Path.Combine(file, "blocker"));
        Run(second.Store, "three");
        var failed = Send(Command.RestoreCapture);
        Assert.StartsWith("captured 2 panes but at least one window's save failed;", failed.Error);
        Assert.Null(failed.Result);
        Assert.Contains("three", File.ReadAllText(WindowFile(ids[1])));

        Assert.StartsWith("cleared every open pane but", Send(Command.RestoreClear).Error);
        Assert.DoesNotContain("foregroundCommand", File.ReadAllText(WindowFile(ids[1])));
        Directory.Delete(file, recursive: true);

        // the exit reads the setting as it is now too, not as it was when the window opened
        await application.CloseWindowAsync(ids[1]);
        Assert.Contains("three", File.ReadAllText(WindowFile(ids[1])));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACommandSurvivesTheEndOfTheAppAndRunsInTheWindowsOfTheNextLaunch(bool quit)
    {
        string pipe;
        Guid[] ids;
        using (var application = NewApplication(out ids))
        {
            pipe = application.PipeName;
            await application.Settings.UpdateCurrentAsync(
                settings => settings with { RestoreRunningCommand = true }, SettingsApplyKind.Edit);
            await application.CloseWindowAsync(ids[1]);
            var host = application.AttachWindow(ids[0], Options("powershell.exe", restores: true));
            application.Start();
            Run(host.Store, "tool", "-t");
            if (quit) application.BeginQuit();
            await application.CloseWindowAsync(ids[0]);
        }
        Assert.Contains("foregroundCommand", File.ReadAllText(WindowFile(ids[0])));

        _opened.Clear();
        using var next = new LiveApplicationHost(new LiveApplicationHostOptions
        {
            StateDir = _dir, HomeDirectory = _dir, PipeName = pipe,
        });
        Assert.Equal([ids[0]], next.LaunchWindowIds);
        using var restored = next.AttachWindow(ids[0], Options("powershell.exe", restores: true));
        next.Start();
        if (await restored.StoreCoordinator.ReadAsync(store => store.ActiveSession!.Surface) is PendingTerminalSurface pending)
            await pending.Ready;

        Assert.Equal("& 'tool' '-t'\n", Assert.Single(_opened).Options.InitialInput);
    }

    [Theory]
    [InlineData(null, "& 'tool' '-t'\n")]
    [InlineData("pinned", "pinned\n")]
    public async Task APaneThatCouldNotOpenInTimeStillGetsItsCommandAndOutput(string? pin, string typed)
    {
        Guid id;
        using (var host = await StartAsync("powershell.exe", restores: true))
        {
            var session = host.Store.ActiveSession!;
            id = session.Id;
            session.RestoreCommand = pin;
            Run(host.Store, "tool", "-t");
            await host.ShutdownAsync();
        }
        ScrollbackStorage.Write(id, StatusPane.Left, "old output", _dir);

        _opened.Clear();
        _slowOpens = 1;
        using var next = await StartAsync("powershell.exe", restores: true);
        await next.ReloadSurfacesAsync();
        if (await next.StoreCoordinator.ReadAsync(store => store.ActiveSession!.Surface) is PendingTerminalSurface pending)
            await pending.Ready;

        Assert.Equal(2, _opened.Count);
        Assert.Equal((typed, "old output"), (_opened[1].Options.InitialInput, _opened[1].Options.RestoredOutput));
    }

    [Fact]
    public async Task AnExitBeforeThePaneOpenedKeepsItsCommandForTheNextLaunch()
    {
        Guid id;
        using (var host = await StartAsync("powershell.exe", restores: true))
        {
            id = host.Store.ActiveSession!.Id;
            Run(host.Store, "tool", "-t");
            await host.ShutdownAsync();
        }

        _slowOpens = 1;
        using var next = await StartAsync("powershell.exe", restores: true);
        await next.ShutdownAsync();

        Assert.Equal(["tool", "-t"], Saved(id));
    }

    private string WindowFile(Guid id) => Path.Combine(_dir, "windows", $"{id:D}.json");

    private LiveApplicationHost NewApplication(out Guid[] ids)
    {
        ids = [Guid.NewGuid(), Guid.NewGuid()];
        foreach (var id in ids)
        {
            var session = Guid.NewGuid();
            new PersistenceStore(Path.Combine(_dir, "windows"), $"{id:D}.json").Save(new Snapshot
            {
                SelectedSessionId = session,
                Workspaces =
                [
                    new WorkspaceSnapshot
                    {
                        Id = Guid.NewGuid(), Name = "work",
                        Sessions = [new SessionSnapshot { Id = session, Cwd = _dir }],
                    },
                ],
            });
        }
        File.WriteAllText(Path.Combine(_dir, "windows.json"), new JsonObject
        {
            ["version"] = 1,
            ["frontmost"] = ids[0].ToString("D").ToUpperInvariant(),
            ["windows"] = new JsonArray([.. ids.Select(id => (JsonNode)new JsonObject
            {
                ["id"] = id.ToString("D").ToUpperInvariant(), ["name"] = "w", ["isOpen"] = true,
            })]),
        }.ToJsonString());
        return new LiveApplicationHost(new LiveApplicationHostOptions
        {
            StateDir = _dir, HomeDirectory = _dir, PipeName = "agterm-capture-" + Guid.NewGuid().ToString("N"),
        });
    }

    private LiveControlHostOptions Options(string shell, bool restores = false, RestoreDenylist? denylist = null) => new()
    {
        StateDir = _dir, ConfigDir = _dir, HomeDirectory = _dir,
        PipeName = "agterm-capture-" + Guid.NewGuid().ToString("N"),
        DefaultShell = shell,
        RestoreRunningCommand = restores,
        RestoreDenylist = denylist ?? RestoreDenylist.Empty,
        RealizeBudget = TimeSpan.FromSeconds(_slowOpens > 0 ? 0.3 : 15),
        OpenSurface = async (request, cancellationToken) =>
        {
            lock (_opened) _opened.Add(request);
            if (Interlocked.Decrement(ref _slowOpens) >= 0) await Task.Delay(Timeout.Infinite, cancellationToken);
            return new Pane();
        },
    };

    private async Task<LiveControlHost> StartAsync(string shell, bool restores, RestoreDenylist? denylist = null)
    {
        var host = new LiveControlHost(Options(shell, restores, denylist));
        host.Start();
        if (await host.StoreCoordinator.ReadAsync(store => store.ActiveSession!.Surface) is PendingTerminalSurface pending)
            await pending.Ready;
        return host;
    }

    private void Run(AppStore store, params string[] argv) =>
        store.ActiveSession!.Surface = new Pane { Argv = argv };

    private string[]? Saved(Guid id) => new PersistenceStore(_dir).Load().Workspaces
        .SelectMany(workspace => workspace.Sessions).Single(session => session.Id == id).ForegroundCommand;

    private sealed class Pane : IHeadlessSurface, IForegroundSurface
    {
        public string[] Argv { get; init; } = [];
        public PaneForeground? ReadForeground(ConsoleProcessList? processes = null) =>
            new(Argv, Argv.Length == 0, null, null);
        public string? PaneToken { get; } = Guid.NewGuid().ToString("D");
        public bool Inject(string text) => true;
        public string? ReadScreenText(bool all, int? lines) => "";
        public string? SelectedText => null;
        public void SelectAll() { }
        public bool Paste() => true;
        public bool PerformBindingAction(string action) => true;
        public void PromoteToPrimaryPane() { }
        public void Teardown() { }
    }
}
