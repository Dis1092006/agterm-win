using AgTerm.ControlServer;
using AgTerm.Core.Model;
using AgTerm.Core.Protocol;

namespace AgTerm.Xterm.Tests;

/// <summary>What Reload does with the panes of a window whose terminal page died.</summary>
public sealed class LiveReloadTests : IDisposable
{
    private readonly string _stateDir = Directory.CreateTempSubdirectory("agterm-reload-").FullName;
    private readonly List<SurfaceOpenRequest> _requests = [];
    private readonly List<(string? Token, string? Theme)> _attached = [];

    public void Dispose() => Directory.Delete(_stateDir, recursive: true);

    [Fact]
    public async Task Living_main_split_and_scratch_panes_move_to_the_new_page()
    {
        using var host = BuildHost();
        var id = await SelectedAsync(host);
        var main = new LivingSurface("main");
        var split = new LivingSurface("split");
        var scratch = new LivingSurface("scratch");
        await SeedAsync(host, id, session =>
        {
            session.Surface = main;
            session.HasSplit = true;
            session.SplitSurface = split;
            session.ScratchActive = true;
            session.ScratchSurface = scratch;
        });

        await ReloadAsync(host);

        var slots = await host.StoreCoordinator.ReadAsync(store =>
        {
            var session = store.SessionWithId(id)!;
            return (session.Surface, session.SplitSurface, session.ScratchSurface);
        });
        Assert.Same(main, slots.Surface);
        Assert.Same(split, slots.SplitSurface);
        Assert.Same(scratch, slots.ScratchSurface);
        Assert.Equal(["main", "split", "scratch"], _attached.Select(entry => entry.Token));
        Assert.Equal(0, main.TeardownCount + split.TeardownCount + scratch.TeardownCount);
        Assert.Empty(_requests);
    }

    [Fact]
    public async Task A_hidden_scratch_moves_too()
    {
        using var host = BuildHost();
        var id = await SelectedAsync(host);
        var scratch = new LivingSurface("scratch");
        await SeedAsync(host, id, session =>
        {
            session.Surface = new LivingSurface("main");
            session.ScratchSurface = scratch;
        });

        await ReloadAsync(host);

        Assert.Contains(_attached, entry => entry.Token == "scratch");
        Assert.Equal(0, scratch.TeardownCount);
    }

    [Fact]
    public async Task Living_terminal_overlays_stay_open()
    {
        using var host = BuildHost();
        var client = new ControlPipeClient(host.PipeName);
        var id = await SelectedAsync(host);
        AssertOk(client.Send(new ControlRequest
        {
            Cmd = Command.SessionOverlayOpen,
            Args = new ControlArgs { Command = "one-shot-command" },
        }));
        var overlay = new LivingSurface("overlay");
        await SeedAsync(host, id, session =>
        {
            session.Surface = new LivingSurface("main");
            session.OverlaySurface = overlay;
        });

        await ReloadAsync(host);

        Assert.True(await host.StoreCoordinator.ReadAsync(store => store.SessionWithId(id)!.OverlayActive));
        Assert.Equal(["main", "overlay"], _attached.Select(entry => entry.Token));
        Assert.Equal(0, overlay.TeardownCount);
        Assert.Empty(_requests);
    }

    [Fact]
    public async Task The_selected_session_moves_first()
    {
        using var host = BuildHost();
        var client = new ControlPipeClient(host.PipeName);
        var first = await SelectedAsync(host);
        AssertOk(client.Send(new ControlRequest { Cmd = Command.SessionNew, Args = new ControlArgs() }));
        var second = await SelectedAsync(host);
        Assert.NotEqual(first, second);
        await SeedAsync(host, first, session => session.Surface = new LivingSurface("first"));
        await SeedAsync(host, second, session => session.Surface = new LivingSurface("second"));

        await ReloadAsync(host);

        Assert.Equal(["second", "first"], _attached.Select(entry => entry.Token));
    }

    [Fact]
    public async Task A_pane_moves_with_the_theme_of_its_workspace()
    {
        using var host = BuildHost();
        var id = await SelectedAsync(host);
        await SeedAsync(host, id, session => session.Surface = new LivingSurface("main"));
        await host.StoreCoordinator.MutateAsync(store => store.WorkspaceForSession(id)!.ThemeName = "Dracula");

        await ReloadAsync(host);

        Assert.Equal([("main", "Dracula")], _attached);
    }

    [Fact]
    public async Task A_kept_pane_keeps_its_mail()
    {
        using var host = BuildHost();
        var client = new ControlPipeClient(host.PipeName);
        var id = await SelectedAsync(host);
        var pane = Guid.NewGuid();
        await SeedAsync(host, id, session => session.Surface = new LivingSurface(pane.ToString("N")));
        AssertOk(client.Send(new ControlRequest
        {
            Cmd = Command.MsgSend,
            Args = new ControlArgs { Body = "hi", Recipients = [MessageAddress.Canonical(id, pane)] },
        }));

        await ReloadAsync(host);

        Assert.Equal(1, MessageBus.Shared.Pending(pane));
    }

    [Fact]
    public async Task One_pane_that_fails_to_move_keeps_its_process_and_the_others_still_move()
    {
        using var host = BuildHost();
        var id = await SelectedAsync(host);
        var main = new LivingSurface("main");
        var split = new LivingSurface("split");
        await SeedAsync(host, id, session =>
        {
            session.Surface = main;
            session.HasSplit = true;
            session.SplitSurface = split;
        });

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => host.ReloadSurfacesAsync(
            (surface, theme) => surface.PaneToken == "main"
                ? Task.FromException(new InvalidOperationException("page died again"))
                : AttachAsync(surface, theme)));

        Assert.Equal("page died again", failure.Message);
        Assert.Equal(["split"], _attached.Select(entry => entry.Token));
        Assert.Equal(0, main.TeardownCount);
        Assert.Same(main, await host.StoreCoordinator.ReadAsync(store => store.SessionWithId(id)!.Surface));
    }

    [Theory]
    [InlineData("copilot --resume 1", true, "copilot --resume 1\n")]
    [InlineData("copilot --resume 1", false, null)]
    [InlineData("", true, null)]
    public async Task A_main_pane_without_a_process_starts_as_on_launch_with_the_pin_ahead_of_its_command(
        string pin, bool restoreRunningCommand, string? typed)
    {
        using var host = BuildHost(restoreRunningCommand);
        var id = await SelectedAsync(host);
        await SeedAsync(host, id, session =>
        {
            session.InitialCommand = "copilot -i brief";
            session.RestoreCommand = pin;
            session.Surface = new LivingSurface("ended") { CanReattach = false };
        });

        await ReloadAsync(host);

        var request = Assert.Single(_requests, request => request.Kind == LiveSurfaceKind.Main);
        Assert.Equal("test-shell.exe", request.Options.Argv[0]);
        Assert.Equal(typed, request.Options.InitialInput);
        Assert.Empty(_attached);
    }

    [Fact]
    public async Task A_main_pane_without_a_process_and_without_a_pin_runs_its_command()
    {
        using var host = BuildHost(restoreRunningCommand: true);
        var id = await SelectedAsync(host);
        await SeedAsync(host, id, session =>
        {
            session.InitialCommand = "copilot -i brief";
            session.Surface = null;
        });

        await ReloadAsync(host);

        var request = Assert.Single(_requests, request => request.Kind == LiveSurfaceKind.Main);
        Assert.Equal(["copilot", "-i", "brief"], request.Options.Argv);
    }

    [Fact]
    public async Task A_split_pane_without_a_process_runs_its_own_pin()
    {
        using var host = BuildHost(restoreRunningCommand: true);
        var id = await SelectedAsync(host);
        await SeedAsync(host, id, session =>
        {
            session.Surface = new LivingSurface("main");
            session.RestoreCommand = "main-pin";
            session.HasSplit = true;
            session.SplitInitialCommand = "split-command";
            session.SplitRestoreCommand = "split-pin";
            session.SplitSurface = new LivingSurface("ended") { CanReattach = false };
        });

        await ReloadAsync(host);

        var request = Assert.Single(_requests);
        Assert.Equal(LiveSurfaceKind.Split, request.Kind);
        Assert.Equal("split-pin\n", request.Options.InitialInput);
        // the pin of the pane that kept its process must not fire later, in a pane that opens in its slot
        Assert.Null(await host.StoreCoordinator.ReadAsync(store => store.SessionWithId(id)!.PendingRestoreCommand));
    }

    private Task AttachAsync(IReattachableSurface surface, string? theme)
    {
        _attached.Add((surface.PaneToken, theme));
        return Task.CompletedTask;
    }

    private static Task<Guid> SelectedAsync(LiveControlHost host) =>
        host.StoreCoordinator.ReadAsync(store => store.SelectedSessionId!.Value);

    /// <summary>Reloads and waits for the panes it opens: the host only reserves their slots before it
    /// returns.</summary>
    private async Task ReloadAsync(LiveControlHost host)
    {
        await host.ReloadSurfacesAsync(AttachAsync);
        await OpenedAsync(host);
    }

    private static async Task OpenedAsync(LiveControlHost host)
    {
        var pending = await host.StoreCoordinator.ReadAsync(store => store.Workspaces
            .SelectMany(workspace => workspace.Sessions)
            .SelectMany(session => new[]
            {
                session.Surface, session.SplitSurface, session.ScratchSurface, session.OverlaySurface,
            })
            .OfType<PendingTerminalSurface>()
            .Select(surface => surface.Ready)
            .ToArray());
        await Task.WhenAll(pending).WaitAsync(TimeSpan.FromSeconds(30));
    }

    /// <summary>Puts surfaces into the slots directly and forgets what the host opened before.</summary>
    private async Task SeedAsync(LiveControlHost host, Guid id, Action<Session> seed)
    {
        await OpenedAsync(host);
        await host.StoreCoordinator.ReadAsync(store =>
        {
            seed(store.SessionWithId(id)!);
            return true;
        });
        lock (_requests) _requests.Clear();
    }

    private LiveControlHost BuildHost(bool restoreRunningCommand = false)
    {
        var host = new LiveControlHost(new LiveControlHostOptions
        {
            StateDir = _stateDir,
            ConfigDir = _stateDir,
            PipeName = "agterm-reload-" + Guid.NewGuid().ToString("N"),
            DefaultShell = "test-shell.exe",
            HomeDirectory = _stateDir,
            RestoreRunningCommand = restoreRunningCommand,
            OpenSurface = (request, _) =>
            {
                lock (_requests) _requests.Add(request);
                return Task.FromResult<IHeadlessSurface>(new LivingSurface(Guid.NewGuid().ToString("N")));
            },
        });
        host.Start();
        return host;
    }

    private static void AssertOk(ControlResponse response) => Assert.True(response.Ok, response.Error);

    private sealed class LivingSurface(string token) : IHeadlessSurface, IReattachableSurface
    {
        public string? PaneToken => token;
        public bool CanReattach { get; init; } = true;
        public int TeardownCount { get; private set; }
        public Task ReattachAsync(XtermPage page, TerminalTheme? theme) => Task.CompletedTask;
        public bool Inject(string text) => true;
        public string? ReadScreenText(bool all, int? lines) => "";
        public string? SelectedText => null;
        public void SelectAll() { }
        public bool Paste() => true;
        public bool PerformBindingAction(string action) => true;
        public void PromoteToPrimaryPane() { }
        public void Teardown() => TeardownCount++;
    }
}
