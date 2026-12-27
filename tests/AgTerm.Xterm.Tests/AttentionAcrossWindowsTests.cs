using AgTerm.ControlServer;
using AgTerm.Core.Model;
using AgTerm.Core.Protocol;

namespace AgTerm.Xterm.Tests;

/// <summary>The attention list, the bell and a pick over every open window (upstream #596).</summary>
public sealed class AttentionAcrossWindowsTests : IAsyncLifetime
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    private readonly string _stateDir = Directory.CreateTempSubdirectory("agterm-attention-").FullName;
    private readonly RaisingController _controller = new();
    private LiveApplicationHost _application = null!;
    private Guid _firstId;
    private Guid _secondId;
    private LiveWindowHost _first = null!;
    private LiveWindowHost _second = null!;

    public async Task InitializeAsync()
    {
        _application = new LiveApplicationHost(new LiveApplicationHostOptions
        {
            StateDir = _stateDir,
            HomeDirectory = _stateDir,
            PipeName = "agterm-attention-" + Guid.NewGuid().ToString("N"),
            WindowController = _controller,
        });
        _firstId = Assert.Single(_application.Windows).Id;
        _first = _application.GetOpenWindow(_firstId);
        var created = await _application.CreateWindowAsync("other");
        Assert.True(created.Ok, created.Error);
        _secondId = Guid.Parse(created.Result!.Id!);
        _second = _application.GetOpenWindow(_secondId);
        _controller.Raised.Clear();
    }

    public Task DisposeAsync()
    {
        _application.Dispose();
        try { Directory.Delete(_stateDir, recursive: true); }
        catch (IOException) { }
        return Task.CompletedTask;
    }

    private static void SetStatus(LiveWindowHost window, Guid sessionId, AgentStatus status, StatusPane? pane = null) =>
        window.RunLocked(() => window.Store.SetAgentIndicator(new AgentIndicator(status, StatusPane: pane), sessionId));

    private static Session AddSession(LiveWindowHost window, Action<Session>? configure = null)
    {
        Session session = null!;
        window.RunLocked(() =>
        {
            session = window.Store.AddSession(window.Store.Workspaces[0].Id, @"C:\work", select: false)!;
            configure?.Invoke(session);
        });
        return session;
    }

    [Fact]
    public async Task The_list_spans_the_open_windows_and_names_them()
    {
        var active = _first.Store.ActiveSession!.Id;
        var blocked = _second.Store.ActiveSession!.Id;
        SetStatus(_first, active, AgentStatus.Active);
        SetStatus(_second, blocked, AgentStatus.Blocked);

        var snapshot = await _application.ReadAttentionAsync();

        Assert.Equal([(_secondId, blocked), (_firstId, active)], snapshot.Entries.Select(entry => (entry.WindowId, entry.SessionId)));
        Assert.StartsWith("other · ", snapshot.Entries[0].Subtitle, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_bell_is_blocked_when_a_session_in_any_window_is()
    {
        Assert.Equal(TitleBarAttention.None, (await _application.ReadAttentionAsync()).Bell);

        SetStatus(_second, _second.Store.ActiveSession!.Id, AgentStatus.Active);
        Assert.Equal(TitleBarAttention.Attention, (await _application.ReadAttentionAsync()).Bell);

        SetStatus(_second, AddSession(_second).Id, AgentStatus.Blocked);
        Assert.Equal(TitleBarAttention.Blocked, (await _application.ReadAttentionAsync()).Bell);
    }

    [Fact]
    public async Task A_closed_window_leaves_the_list_and_its_name_leaves_the_subtitle()
    {
        SetStatus(_first, _first.Store.ActiveSession!.Id, AgentStatus.Active);
        SetStatus(_second, _second.Store.ActiveSession!.Id, AgentStatus.Blocked);
        var name = _application.Windows.First(window => window.Id == _firstId).Name;

        await _application.CloseWindowAsync(_secondId);
        var snapshot = await _application.ReadAttentionAsync();

        var entry = Assert.Single(snapshot.Entries);
        Assert.Equal(_firstId, entry.WindowId);
        Assert.False(entry.Subtitle.StartsWith(name + " · ", StringComparison.Ordinal), entry.Subtitle);
    }

    public static TheoryData<string> Covers => new() { "zoom", "dashboard", "pick" };

    private void Cover(LiveWindowHost window, string cover)
    {
        var session = window.Store.ActiveSession!.Id;
        if (cover == "pick")
        {
            Assert.True(window.Pick.Open(new PendingPick("pick-1", [new ControlPickItem { Id = "one", Label = "One" }], null, null, false, null)));
            return;
        }
        window.RunLocked(() =>
        {
            if (cover == "zoom")
                window.Actions.Zoom.Set(ControlToggleMode.On, new TerminalZoomTarget.Session(session, TerminalZoomSurface.Primary));
            else
                window.Actions.Dashboard.Open([new DashboardMember(session, TerminalZoomSurface.Primary)], new DashboardFontMode.Untouched());
        });
    }

    [Theory]
    [MemberData(nameof(Covers))]
    public async Task A_covered_window_keeps_its_rows_but_they_cannot_be_selected(string cover)
    {
        var target = AddSession(_second).Id;
        SetStatus(_second, target, AgentStatus.Blocked);
        Assert.Contains(target, (await _application.ReadAttentionAsync()).Selectable);
        var selected = _second.Store.SelectedSessionId;

        Cover(_second, cover);
        var snapshot = await _application.ReadAttentionAsync();

        Assert.Equal(target, Assert.Single(snapshot.Entries).SessionId);
        Assert.DoesNotContain(target, snapshot.Selectable);
        Assert.Contains(_first.Store.ActiveSession!.Id, snapshot.Selectable);
        Assert.Null(await _application.SelectAttentionAsync(_firstId, _secondId, target));
        Assert.Empty(_controller.Raised);
        Assert.Equal(selected, _second.Store.SelectedSessionId);
    }

    [Fact]
    public async Task A_pick_raises_the_owning_window_and_selects_there()
    {
        var target = AddSession(_second).Id;
        var firstSelected = _first.Store.SelectedSessionId;
        SetStatus(_second, target, AgentStatus.Active);

        Assert.Equal((_secondId, target), await _application.SelectAttentionAsync(_firstId, _secondId, target));

        Assert.Equal([_secondId], _controller.Raised);
        Assert.Equal(target, _second.Store.SelectedSessionId);
        Assert.Equal(firstSelected, _first.Store.SelectedSessionId);
    }

    [Fact]
    public async Task A_pick_in_its_own_window_raises_nothing()
    {
        var target = AddSession(_first).Id;
        SetStatus(_first, target, AgentStatus.Active);

        Assert.Equal((_firstId, target), await _application.SelectAttentionAsync(_firstId, _firstId, target));

        Assert.Empty(_controller.Raised);
        Assert.Equal(target, _first.Store.SelectedSessionId);
    }

    [Theory]
    [InlineData(AgentStatus.Blocked, true)]
    [InlineData(AgentStatus.Completed, true)]
    // an active row leaves the panes as the user had them
    [InlineData(AgentStatus.Active, false)]
    public async Task A_pick_reveals_the_pane_that_needs_attention(AgentStatus status, bool revealed)
    {
        var target = AddSession(_second, session =>
        {
            session.HasSplit = true;
            session.SplitSurface = new FakeSurface("split");
        });
        SetStatus(_second, target.Id, status, StatusPane.Right);

        await _application.SelectAttentionAsync(_firstId, _secondId, target.Id);

        Assert.Equal(revealed, target.SplitFocused);
    }

    [Fact]
    public async Task A_window_that_cannot_be_raised_drops_the_pick()
    {
        var target = AddSession(_second).Id;
        SetStatus(_second, target, AgentStatus.Blocked);
        var selected = _second.Store.SelectedSessionId;
        _controller.RaiseError = new InvalidOperationException("no window");

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _application.SelectAttentionAsync(_firstId, _secondId, target));

        Assert.Equal(selected, _second.Store.SelectedSessionId);
    }

    [Fact]
    public async Task A_closed_window_drops_the_pick_and_stays_closed()
    {
        var target = _second.Store.ActiveSession!.Id;
        SetStatus(_second, target, AgentStatus.Blocked);
        await _application.CloseWindowAsync(_secondId);

        Assert.Null(await _application.SelectAttentionAsync(_firstId, _secondId, target));

        Assert.False(_application.Windows.First(window => window.Id == _secondId).IsOpen);
    }

    [Fact]
    public async Task Every_change_that_can_move_the_list_raises_the_event()
    {
        var raised = 0;
        _application.AttentionChanged += () => Interlocked.Increment(ref raised);
        void Expect(string what)
        {
            Assert.True(Interlocked.Exchange(ref raised, 0) > 0, what);
        }

        SetStatus(_second, _second.Store.ActiveSession!.Id, AgentStatus.Blocked);
        Expect("status");
        foreach (var cover in new[] { "zoom", "dashboard", "pick" })
        {
            Cover(_second, cover);
            Expect(cover);
        }
        Assert.True(_application.RenameWindow(_secondId, "renamed").Ok);
        Expect("rename");
        await _application.CloseWindowAsync(_secondId);
        Expect("close");
        Assert.True((await _application.SelectWindowAsync(_secondId)).Ok);
        Expect("reopen");
        Assert.True((await _application.CreateWindowAsync("third")).Ok);
        Expect("new window");
        SetStatus(_application.GetOpenWindow(_secondId), _application.GetOpenWindow(_secondId).Store.Workspaces[0].Sessions[0].Id, AgentStatus.Active);
        Expect("status in the reopened window");
    }

    [Fact]
    public async Task The_event_of_a_closing_window_comes_after_it_left_the_list()
    {
        SetStatus(_second, _second.Store.ActiveSession!.Id, AgentStatus.Blocked);
        var emptied = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var feed = new AttentionFeed(_application, action => action(), snapshot =>
        {
            if (snapshot.Entries.Count == 0) emptied.TrySetResult();
        });

        await _application.CloseWindowAsync(_secondId);

        await emptied.Task.WaitAsync(Wait);
    }

    [Fact]
    public async Task The_feed_reads_once_at_the_start_and_ends_on_the_last_state()
    {
        var session = _second.Store.ActiveSession!.Id;
        SetStatus(_second, session, AgentStatus.Active);
        var first = new TaskCompletionSource<AttentionSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        var blocked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        AttentionSnapshot? last = null;
        using var feed = new AttentionFeed(_application, action => action(), snapshot =>
        {
            last = snapshot;
            first.TrySetResult(snapshot);
            if (snapshot.Entries is [{ Indicator.Status: AgentStatus.Blocked }]) blocked.TrySetResult();
        });
        Assert.Equal(AgentStatus.Active, Assert.Single((await first.Task.WaitAsync(Wait)).Entries).Indicator.Status);

        for (var i = 0; i < 50; i++)
            SetStatus(_second, session, i % 2 == 0 ? AgentStatus.Active : AgentStatus.Completed);
        SetStatus(_second, session, AgentStatus.Blocked);

        await blocked.Task.WaitAsync(Wait);
        Assert.Equal(AgentStatus.Blocked, Assert.Single(last!.Entries).Indicator.Status);
    }

    [Fact]
    public async Task A_disposed_feed_applies_nothing()
    {
        var applied = 0;
        var posted = new TaskCompletionSource<Action>(TaskCreationOptions.RunContinuationsAsynchronously);
        var feed = new AttentionFeed(_application, action => posted.TrySetResult(action), _ => applied++);
        var late = await posted.Task.WaitAsync(Wait);

        feed.Dispose();
        late();

        Assert.Equal(0, applied);
    }

    private sealed class FakeSurface(string paneToken) : IHeadlessSurface
    {
        public string? PaneToken => paneToken;
        public bool Inject(string text) => true;
        public string? ReadScreenText(bool all, int? lines) => string.Empty;
        public string? SelectedText => null;
        public void SelectAll() { }
        public bool Paste() => true;
        public bool PerformBindingAction(string action) => true;
        public void PromoteToPrimaryPane() { }
        public void Teardown() { }
    }

    private sealed class RaisingController : ILiveWindowController
    {
        public List<Guid> Raised { get; } = [];
        public Exception? RaiseError { get; set; }

        public Task OpenWindowAsync(Guid windowId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task ActivateWindowAsync(Guid windowId, CancellationToken cancellationToken)
        {
            if (RaiseError is { } error) return Task.FromException(error);
            Raised.Add(windowId);
            return Task.CompletedTask;
        }
        public Task CloseWindowAsync(Guid windowId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<LiveWindowPresentation?> CaptureWindowAsync(
            Guid windowId, CancellationToken cancellationToken) => Task.FromResult<LiveWindowPresentation?>(null);
        public Task<int> GetDisplayCountAsync(CancellationToken cancellationToken) => Task.FromResult(1);
        public Task<LiveWindowSize?> ResizeWindowAsync(
            Guid windowId, int width, int height, CancellationToken cancellationToken) => Task.FromResult<LiveWindowSize?>(null);
        public Task<LiveWindowMoveResult> MoveWindowAsync(
            Guid windowId, int x, int y, int? display, CancellationToken cancellationToken) =>
            Task.FromResult(new LiveWindowMoveResult(true, 1));
        public Task ToggleZoomAsync(Guid windowId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task ToggleFullscreenAsync(Guid windowId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<LiveWindowMinimizeResult> MinimizeWindowAsync(Guid windowId, ControlToggleMode mode, CancellationToken cancellationToken) =>
            Task.FromResult(new LiveWindowMinimizeResult(LiveWindowMinimizeStatus.Applied, mode == ControlToggleMode.On));
    }
}