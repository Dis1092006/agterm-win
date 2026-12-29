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

    private LiveControlHostOptions Options(string shell, bool restores = false) => new()
    {
        StateDir = _dir, ConfigDir = _dir, HomeDirectory = _dir,
        PipeName = "agterm-capture-" + Guid.NewGuid().ToString("N"),
        DefaultShell = shell,
        RestoreRunningCommand = restores,
        OpenSurface = (request, _) =>
        {
            lock (_opened) _opened.Add(request);
            return Task.FromResult<IHeadlessSurface>(new Pane());
        },
    };

    private async Task<LiveControlHost> StartAsync(string shell, bool restores)
    {
        var host = new LiveControlHost(Options(shell, restores));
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
