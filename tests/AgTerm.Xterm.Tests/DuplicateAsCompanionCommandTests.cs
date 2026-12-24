using AgTerm.ControlServer;
using AgTerm.Core.Keymap;
using AgTerm.Core.Model;

namespace AgTerm.Xterm.Tests;

/// <summary>Duplicate as Companion from the row menu and the palette: the copy, or the reason why not.</summary>
public sealed class DuplicateAsCompanionCommandTests : IDisposable
{
    private readonly string _stateDir = Directory.CreateTempSubdirectory("agterm-dup-").FullName;
    private readonly HeadlessHost _host;
    private readonly LiveStoreCoordinator _coordinator;
    private readonly List<LiveFailureNotice> _notices = [];

    public DuplicateAsCompanionCommandTests()
    {
        _host = new HeadlessHost(new HeadlessHostOptions
        {
            StateDir = _stateDir,
            PipeName = "agterm-dup-" + Guid.NewGuid().ToString("N"),
            HomeDirectory = _stateDir,
        });
        _coordinator = new LiveStoreCoordinator(
            _host,
            isUiThread: () => false,
            scheduler: (work, ct) => { ct.ThrowIfCancellationRequested(); work(); return Task.CompletedTask; });
    }

    public void Dispose()
    {
        _coordinator.Dispose();
        _host.Dispose();
        try
        {
            Directory.Delete(_stateDir, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public async Task The_copy_is_selected_and_counts_as_user_activity()
    {
        var source = WithForeground(new PaneForeground(["cmd.exe"], IsIdleShell: true, null, _stateDir));
        Assert.Null(_host.Store.ControlTree().IdleMs);

        await RunAsync(source.Id);

        var copy = _host.Store.ActiveSession!;
        Assert.Equal(source.Id, copy.ParentId);
        Assert.NotNull(_host.Store.ControlTree().IdleMs);
        Assert.Null(source.Hud);
        Assert.Empty(_notices);
    }

    [Fact]
    public async Task A_refusal_is_shown_over_the_session_and_nothing_is_created()
    {
        var source = WithForeground(null);

        await RunAsync(source.Id);

        Assert.Equal([source.Id], _host.Store.Workspaces.SelectMany(w => w.Sessions).Select(s => s.Id));
        Assert.Equal(new HudSpec(
            CommandFailure.Message("Duplicate as Companion",
                "left pane: the pane's foreground program cannot be read; nothing was created"),
            HideAfter: 5), source.Hud);
        Assert.Null(_host.Store.ControlTree().IdleMs);
        Assert.Empty(_notices);
    }

    [Fact]
    public async Task A_refusal_with_no_room_for_the_panel_becomes_a_notice()
    {
        var source = WithForeground(null);
        Assert.True(_host.Store.OpenOverlay(source.Id, "tool.exe"));

        await RunAsync(source.Id);

        var notice = Assert.Single(_notices);
        Assert.Equal("Duplicate as Companion failed", notice.Title);
        Assert.Equal("a program overlay covers the session; nothing was created", notice.Message);
    }

    private Task RunAsync(Guid id) =>
        new DuplicateAsCompanionCommand(_coordinator, _host.Actions, _notices.Add).ExecuteAsync(id);

    private Session WithForeground(PaneForeground? foreground)
    {
        var source = _host.Store.ActiveSession!;
        source.Surface = new FakeSurface { Foreground = foreground };
        return source;
    }
}
