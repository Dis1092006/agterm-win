using AgTerm.ControlServer;
using AgTerm.Core.Model;
using AgTerm.Core.Protocol;

namespace AgTerm.Xterm.Tests;

/// <summary>session.restart in the application's own host with stub panes: when the new shell opens and what
/// happens when it does not.</summary>
public sealed class LiveRestartTests : IDisposable
{
    private sealed class StubSurface(string token, int pid) : IHeadlessSurface, ILiveShutdownSurface, IShellProcessSurface
    {
        public Task Ended { get; init; } = Task.CompletedTask;
        public string? PaneToken => token;
        public int? ShellProcessId => pid;
        public bool Inject(string text) => false;
        public string? ReadScreenText(bool all, int? lines) => null;
        public string? SelectedText => null;
        public void SelectAll() { }
        public bool Paste() => false;
        public bool PerformBindingAction(string action) => false;
        public void PromoteToPrimaryPane() { }
        public void Teardown() { }
        public void StopOutput() { }
        public Task ShutdownAsync(CancellationToken cancellationToken = default) => Ended.WaitAsync(cancellationToken);
    }

    private readonly string _dir = Directory.CreateTempSubdirectory("agterm-live-restart-").FullName;
    private readonly List<SurfaceOpenRequest> _requests = [];
    private readonly List<LiveFailureNotice> _failures = [];
    private readonly TaskCompletionSource _oldShellEnded = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly LiveApplicationHost _application;
    private readonly LiveControlHost _window;
    private bool _nextOpenFails;

    public LiveRestartTests()
    {
        _application = new LiveApplicationHost(new LiveApplicationHostOptions
        {
            StateDir = _dir, HomeDirectory = _dir, PipeName = "agterm-live-restart-" + Guid.NewGuid().ToString("N"),
        });
        _window = _application.AttachWindow(_application.LaunchWindowIds.Single(), new LiveControlHostOptions
        {
            StateDir = _dir, ConfigDir = _dir, HomeDirectory = _dir,
            RestartEndLimit = TimeSpan.FromMilliseconds(500),
            FailureReported = notice => { lock (_failures) _failures.Add(notice); },
            OpenSurface = (request, _) =>
            {
                int count;
                lock (_requests)
                {
                    _requests.Add(request);
                    count = _requests.Count;
                }
                if (_nextOpenFails) return Task.FromException<IHeadlessSurface>(new InvalidOperationException("no shell"));
                return Task.FromResult<IHeadlessSurface>(new StubSurface(
                    request.Options.PaneToken ?? Guid.NewGuid().ToString(), 100 + count) { Ended = _oldShellEnded.Task });
            },
        });
        _application.Start();
    }

    public void Dispose()
    {
        _oldShellEnded.TrySetResult();
        _application.Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    private Task<ControlResponse> RestartAsync() => Task.Run(() => new ControlPipeClient(_application.PipeName).Send(
        new ControlRequest { Cmd = Command.SessionRestart, Target = "active", Args = new ControlArgs { Pane = "left", Command = "echo hi" } }));

    private T Read<T>(Func<AppStore, T> read)
    {
        T value = default!;
        _window.Host.RunLocked(() => value = read(_window.Store));
        return value;
    }

    [Fact]
    public async Task TheNewShellOpensUnderTheSameTokenOnceTheOldOneEnded()
    {
        var token = Read(store => store.ActiveSession!.Surface!.PaneToken);

        var answer = RestartAsync();
        Assert.True(SpinWait.SpinUntil(() => Read(s => s.ActiveSession!.Surface) is PendingTerminalSurface, 5000));
        Assert.Equal(token, Read(store => store.ActiveSession!.Surface!.PaneToken));
        lock (_requests) Assert.Single(_requests);
        _oldShellEnded.SetResult();
        var response = await answer;

        Assert.True(response.Ok, response.Error);
        Assert.Equal("restarted left pane: shell 101 -> 102", response.Result!.Text);
        Assert.Equal(token, response.Result.Restart!.PaneId);
        Assert.Equal((token, "echo hi\n"), (_requests[1].Options.PaneToken, _requests[1].Options.InitialInput));
    }

    [Fact]
    public async Task AnOldShellThatDoesNotEndGetsNoSuccessor()
    {
        var response = await RestartAsync();

        Assert.Equal("the old shell ended (pid 101) but its program is still running; "
            + "nothing was started and the pane was closed", response.Error);
        Assert.Empty(_failures);
    }

    [Fact]
    public async Task AShellThatDoesNotOpenClosesThePane()
    {
        _oldShellEnded.SetResult();
        var id = Read(store => store.ActiveSession!.Id);
        _nextOpenFails = true;

        var response = await RestartAsync();

        Assert.Equal("the old shell ended (pid 101) and the pane could not be rebuilt; it was closed", response.Error);
        Assert.Null(Read(store => store.SessionWithId(id)));
        // the answer did not wait for a second, plain shell in the same slot
        Assert.Equal(1, _requests.Count(request => request.Options.InitialInput == "echo hi\n"));
    }
}
