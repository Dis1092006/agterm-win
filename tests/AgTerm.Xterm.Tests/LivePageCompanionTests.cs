using AgTerm.ControlServer;
using AgTerm.Core.Model;
using AgTerm.Core.Protocol;

namespace AgTerm.Xterm.Tests;

// A page companion in the live host: a session row whose whole content is its page, so no terminal is
// ever opened for it.
public sealed class LivePageCompanionTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("agterm-live-page-row-").FullName;
    private int _opened;
    private LiveControlHost _host;

    public LivePageCompanionTests() => _host = Start();

    public void Dispose()
    {
        _host.Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    private LiveControlHost Start() => new(new LiveControlHostOptions
    {
        StateDir = _dir,
        ConfigDir = _dir,
        PipeName = "agterm-live-page-row-" + Guid.NewGuid().ToString("N"),
        OpenSurface = (_, _) =>
        {
            Interlocked.Increment(ref _opened);
            return Task.FromResult<IHeadlessSurface>(new FakeSurface());
        },
    });

    private Guid OpenPageCompanion()
    {
        ControlResponse? response = null;
        _host.Host.RunLocked(() => response = _host.Host.Actions.CreatePageCompanion("active", null,
            new ControlSessionOverlayOpenOptions("", null, false, null, null, Follow: true,
                Page: new HtmlSource.File(Path.Combine(_dir, "r.html"), null))));
        Assert.True(response!.Ok, response.Error);
        return Guid.Parse(response.Result!.Id!);
    }

    [Fact]
    public async Task APageRowOpensNoTerminal()
    {
        var seen = new TaskCompletionSource<LiveSelectionSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        _host.StoreCoordinator.SelectionSnapshotChanged += snapshot =>
        {
            if (snapshot is { IsPage: true, HtmlOverlay: not null }) seen.TrySetResult(snapshot);
        };

        var id = OpenPageCompanion();
        var snapshot = await seen.Task.WaitAsync(TimeSpan.FromSeconds(10));
        // a pass over every session, which reserves a terminal for each one that lacks it
        await _host.StoreCoordinator.MutateAsync(store => store.SelectSession(id));

        Assert.Equal(id, snapshot.SessionId);
        Assert.Null(snapshot.MainPaneId);
        Assert.IsType<TerminalLayout.Empty>(snapshot.ToTerminalLayout(1));
        _host.Host.RunLocked(() => Assert.Null(_host.Host.Store.SessionWithId(id)!.Surface));
        Assert.Equal(1, Volatile.Read(ref _opened));
    }

    [Fact]
    public async Task AnOrdinarySessionsSnapshotIsNotAPage()
    {
        LiveSelectionSnapshot? last = null;
        _host.StoreCoordinator.SelectionSnapshotChanged += snapshot => last = snapshot;

        await _host.StoreCoordinator.MutateAsync(store => store.AddSession(store.Workspaces[0].Id, _dir));

        Assert.True(SpinWait.SpinUntil(() => last is not null, TimeSpan.FromSeconds(10)));
        Assert.False(last!.IsPage);
    }

    [Fact]
    public void APageRowDoesNotSurviveARestart()
    {
        var id = OpenPageCompanion();
        _host.Dispose();

        _host = Start();

        _host.Host.RunLocked(() =>
        {
            Assert.Null(_host.Host.Store.SessionWithId(id));
            Assert.Single(_host.Host.Store.Workspaces.SelectMany(w => w.Sessions));
            Assert.NotNull(_host.Host.Store.ActiveSession);
        });
    }
}
