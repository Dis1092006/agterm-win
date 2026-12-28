using AgTerm.ControlServer;
using AgTerm.Core.Model;

namespace AgTerm.Xterm.Tests;

/// <summary>The layoutConversionPair setting reaches every pane through its surface options, as a
/// function of the current settings: a reload changes the answer of panes that are already open.</summary>
public sealed class LayoutConversionPairDeliveryTests : IDisposable
{
    private static readonly string[] English = ["00000409", "00000419"];
    private static readonly string[] German = ["00000409", "00000407"];

    private readonly string _stateDir = Directory.CreateTempSubdirectory("agterm-layout-pair-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_stateDir, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    [Fact]
    public async Task Session_panes_follow_the_settings_the_host_holds()
    {
        SeedSplitSession();
        var requests = new List<SurfaceOpenRequest>();
        using var host = BuildHost(requests, new AppSettings { LayoutConversionPair = English });
        await SpinUntilAsync(() => Count(requests) == 2);

        List<Func<IReadOnlyList<string>?>> panes;
        lock (requests)
        {
            panes = requests.Select(r => r.Options.LayoutConversionPair
                ?? throw new Xunit.Sdk.XunitException($"{r.Kind} has no layout pair function")).ToList();
        }

        Assert.All(panes, pane => Assert.Equal(English, pane()));
        host.SetNotificationSettings(new AppSettings { LayoutConversionPair = German });
        Assert.All(panes, pane => Assert.Equal(German, pane()));
        host.SetNotificationSettings(new AppSettings());
        Assert.All(panes, pane => Assert.Null(pane()));
    }

    [Fact]
    public async Task The_locked_layout_follows_the_settings_in_session_panes()
    {
        SeedSplitSession();
        var requests = new List<SurfaceOpenRequest>();
        using var host = BuildHost(requests, new AppSettings { TerminalInputSource = "00000409" });
        await SpinUntilAsync(() => Count(requests) == 2);

        List<Func<string?>?> panes;
        lock (requests) panes = requests.Select(r => r.Options.LockedLayout).ToList();

        Assert.All(panes, pane => Assert.Equal("00000409", Assert.IsType<Func<string?>>(pane)()));
        host.SetNotificationSettings(new AppSettings());
        Assert.All(panes, pane => Assert.Null(pane!()));
    }

    [Fact]
    public async Task A_pair_that_is_not_two_layouts_reaches_the_pane_as_automatic()
    {
        SeedSplitSession();
        var requests = new List<SurfaceOpenRequest>();
        using var host = BuildHost(requests, new AppSettings { LayoutConversionPair = ["00000409"] });
        await SpinUntilAsync(() => Count(requests) == 2);

        lock (requests) Assert.All(requests, r => Assert.Null(r.Options.LayoutConversionPair!()));
    }

    [Fact]
    public async Task The_quick_terminal_follows_the_application_settings()
    {
        using var app = new LiveApplicationHost(new() { StateDir = _stateDir, HomeDirectory = _stateDir });
        await app.Settings.UpdateCurrentAsync(settings => settings with { LayoutConversionPair = English, TerminalInputSource = "00000409" });
        SurfaceOpenRequest? quick = null;
        app.ConfigureQuickTerminal(new()
        {
            OpenSurface = (request, _) =>
            {
                quick = request;
                return Task.FromResult<IHeadlessSurface>(new FakeSurface { PaneToken = "quick" });
            },
        });
        app.Quick.Show();
        await app.EnsureQuickSurfaceAsync().WaitAsync(TimeSpan.FromSeconds(5));

        var pane = Assert.IsType<SurfaceOpenRequest>(quick).Options.LayoutConversionPair;
        Assert.NotNull(pane);
        Assert.Equal(English, pane());
        Assert.Equal("00000409", Assert.IsType<Func<string?>>(quick.Options.LockedLayout)());
        await app.Settings.UpdateCurrentAsync(settings => settings with { LayoutConversionPair = German });
        Assert.Equal(German, pane());
    }

    [Fact]
    public async Task The_quick_terminal_of_a_host_without_an_application_follows_the_host_settings()
    {
        var requests = new List<SurfaceOpenRequest>();
        using var host = BuildHost(requests, new AppSettings { LayoutConversionPair = English });
        host.Start();
        var shown = await Task.Run(() => AgTerm.Cli.Agtermctl.Run(["quick", "show"], new AgTerm.Cli.CliEnvironment
        {
            GetEnv = key => key == "AGTERM_CONTROL_SOCKET" ? host.PipeName : null,
            Out = new StringWriter(),
            Error = new StringWriter(),
        }));
        Assert.Equal(0, shown);
        await SpinUntilAsync(() => { lock (requests) return requests.Any(r => r.Kind == LiveSurfaceKind.Quick); });

        Func<IReadOnlyList<string>?> pane;
        lock (requests) pane = requests.First(r => r.Kind == LiveSurfaceKind.Quick).Options.LayoutConversionPair!;
        Assert.Equal(English, pane());
        host.SetNotificationSettings(new AppSettings { LayoutConversionPair = German });
        Assert.Equal(German, pane());
    }

    private void SeedSplitSession()
    {
        var sessionId = Guid.NewGuid();
        new PersistenceStore(_stateDir).Save(new Snapshot
        {
            SelectedSessionId = sessionId,
            Workspaces =
            [
                new WorkspaceSnapshot
                {
                    Id = Guid.NewGuid(),
                    Name = "w",
                    Sessions = [new SessionSnapshot { Id = sessionId, Cwd = _stateDir, IsSplit = true }],
                },
            ],
        });
    }

    private LiveControlHost BuildHost(List<SurfaceOpenRequest> requests, AppSettings settings) =>
        new(new LiveControlHostOptions
        {
            StateDir = _stateDir,
            ConfigDir = _stateDir,
            PipeName = "agterm-layout-pair-" + Guid.NewGuid().ToString("N"),
            DefaultShell = "test-shell.exe",
            HomeDirectory = _stateDir,
            NotificationSettings = settings,
            OpenSurface = (request, _) =>
            {
                lock (requests) requests.Add(request);
                return Task.FromResult<IHeadlessSurface>(new FakeSurface { PaneToken = Guid.NewGuid().ToString("N") });
            },
        });

    private static int Count(List<SurfaceOpenRequest> requests)
    {
        lock (requests) return requests.Count;
    }

    private static async Task SpinUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (!condition())
        {
            if (DateTime.UtcNow >= deadline)
                throw new TimeoutException("Condition was not met within the test budget.");
            await Task.Delay(10);
        }
    }
}
