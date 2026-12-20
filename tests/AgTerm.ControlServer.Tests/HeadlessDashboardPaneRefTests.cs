using AgTerm.ControlServer;
using AgTerm.Core.Model;
using AgTerm.Core.Protocol;
using Xunit;

namespace AgTerm.ControlServer.Tests;

// Dashboard pane refs (upstream c63c4bf0, #334): <id>:left / <id>:right in the dashboard ids, and
// DashboardController.promoteSplitMember (DashboardControllerTests.swift).
public sealed class HeadlessDashboardPaneRefTests : IDisposable
{
    private readonly string _stateDir;
    private readonly HeadlessHost _host;
    private readonly ControlPipeClient _client;

    public HeadlessDashboardPaneRefTests()
    {
        _stateDir = Path.Combine(Path.GetTempPath(), "agterm-headless-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_stateDir);
        _host = new HeadlessHost(new HeadlessHostOptions
        {
            StateDir = _stateDir,
            ConfigDir = _stateDir,
            PipeName = "agterm-test-" + Guid.NewGuid().ToString("N"),
        });
        _host.Start();
        _client = new ControlPipeClient(_host.PipeName);
    }

    public void Dispose()
    {
        _host.Dispose();
        try
        {
            Directory.Delete(_stateDir, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private ControlResponse Dashboard(params string[] targets) =>
        _client.Send(new ControlRequest { Cmd = Command.Dashboard, Args = new ControlArgs { Targets = targets } });

    private (Guid A, Guid B) TwoSessions(bool splitA, bool splitB)
    {
        Guid a = default, b = default;
        _host.RunLocked(() =>
        {
            var ws = _host.Store.Workspaces[0];
            var first = ws.Sessions[0];
            var second = _host.Store.AddSession(ws.Id, "/b", select: false)!;
            first.HasSplit = splitA;
            second.HasSplit = splitB;
            a = first.Id;
            b = second.Id;
        });
        return (a, b);
    }

    private string[] MemberRefs()
    {
        string[] refs = [];
        _host.RunLocked(() => refs = _host.Actions.Dashboard.Members.Select(m => m.ControlRef).ToArray());
        return refs;
    }

    private static string Ref(Guid id, string pane) => $"{id.ToString("D").ToUpperInvariant()}:{pane}";

    private static string Id(Guid id) => id.ToString("D");

    [Fact]
    public void Mixed_pane_refs_place_one_pane_per_ref_in_request_order()
    {
        var (a, b) = TwoSessions(splitA: true, splitB: true);

        var response = Dashboard($"{Id(a)}:left", $"{Id(b)}:right");

        Assert.True(response.Ok, response.Error);
        Assert.Null(response.Result);
        Assert.Equal([Ref(a, "left"), Ref(b, "right")], MemberRefs());
    }

    [Fact]
    public void Active_and_a_prefix_carry_a_pane_suffix()
    {
        var (a, b) = TwoSessions(splitA: true, splitB: false);

        var response = Dashboard("active:right", $"{Id(b)[..8]}:left");

        Assert.True(response.Ok, response.Error);
        Assert.Equal([Ref(a, "right"), Ref(b, "left")], MemberRefs());
    }

    [Fact]
    public void A_bare_id_and_a_pane_ref_for_one_session_collapse()
    {
        var (a, _) = TwoSessions(splitA: true, splitB: false);

        var response = Dashboard(Id(a), $"{Id(a)}:right");

        Assert.True(response.Ok, response.Error);
        Assert.Null(response.Result);
        Assert.Equal([Ref(a, "left"), Ref(a, "right")], MemberRefs());
    }

    [Fact]
    public void A_right_ref_to_an_unsplit_session_is_an_unresolved_note()
    {
        var (a, b) = TwoSessions(splitA: false, splitB: false);

        var response = Dashboard($"{Id(a)}:right", Id(b));

        Assert.True(response.Ok, response.Error);
        Assert.Equal($"unresolved: {Id(a)}:right", response.Result?.Text);
        Assert.Equal([Ref(b, "left")], MemberRefs());
    }

    [Fact]
    public void A_missing_pane_that_expands_to_nothing_fails_and_leaves_the_open_grid_alone()
    {
        var (a, b) = TwoSessions(splitA: false, splitB: false);
        Assert.True(Dashboard(Id(b)).Ok);

        var response = Dashboard($"{Id(a)}:right");

        Assert.False(response.Ok);
        Assert.Equal("no dashboard sessions resolved", response.Error);
        Assert.Equal([Ref(b, "left")], MemberRefs());
    }

    [Fact]
    public void Malformed_grammar_fails_the_command_before_the_host()
    {
        var (a, _) = TwoSessions(splitA: true, splitB: false);

        var response = Dashboard($"{Id(a)}:lft");

        Assert.False(response.Ok);
        Assert.Equal($"dashboard: invalid session id '{Id(a)}:lft' — use <id>, <id>:left, or <id>:right",
            response.Error);
        Assert.Empty(MemberRefs());
    }

    // DashboardControllerTests.swift: promoteSplitMember.

    private static DashboardMember Primary(Guid id) => new(id, TerminalZoomSurface.Primary);

    private static DashboardMember Split(Guid id) => new(id, TerminalZoomSurface.Split);

    [Fact]
    public void Promote_rewrites_a_lone_split_member_to_primary()
    {
        var dashboard = new HeadlessDashboard();
        var a = Guid.NewGuid();
        dashboard.Open([Split(a)], new DashboardFontMode.Untouched());

        Assert.True(dashboard.PromoteSplitMember(a));

        Assert.Equal([Primary(a)], dashboard.Members);
        Assert.Equal(Primary(a), dashboard.Highlighted);
        Assert.True(dashboard.IsOpen);
    }

    [Fact]
    public void Promote_collapses_into_an_existing_primary_member()
    {
        var dashboard = new HeadlessDashboard();
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        dashboard.Open([Primary(a), Split(a), Primary(b)], new DashboardFontMode.Untouched());

        Assert.True(dashboard.PromoteSplitMember(a));

        Assert.Equal([Primary(a), Primary(b)], dashboard.Members);
    }

    [Fact]
    public void Promote_moves_the_highlight_off_the_rewritten_cell()
    {
        var dashboard = new HeadlessDashboard();
        var a = Guid.NewGuid();
        dashboard.Open([Primary(a), Split(a)], new DashboardFontMode.Untouched());
        Assert.True(dashboard.Highlight(Split(a)));

        dashboard.PromoteSplitMember(a);

        Assert.Equal([Primary(a)], dashboard.Members);
        Assert.Equal(Primary(a), dashboard.Highlighted);
    }

    [Fact]
    public void Promote_leaves_an_unhighlighted_sibling_highlight_alone()
    {
        var dashboard = new HeadlessDashboard();
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        dashboard.Open([Split(a), Primary(b)], new DashboardFontMode.Untouched());
        Assert.True(dashboard.Highlight(Primary(b)));

        dashboard.PromoteSplitMember(a);

        Assert.Equal([Primary(a), Primary(b)], dashboard.Members);
        Assert.Equal(Primary(b), dashboard.Highlighted);
    }

    [Fact]
    public void Promote_is_a_no_op_without_a_split_member()
    {
        var dashboard = new HeadlessDashboard();
        var a = Guid.NewGuid();
        dashboard.Open([Primary(a)], new DashboardFontMode.Untouched());

        Assert.False(dashboard.PromoteSplitMember(a));

        Assert.Equal([Primary(a)], dashboard.Members);
    }

    // Like Reconcile, a member change drops the tiles' chord sizes.
    [Fact]
    public void Promote_drops_tile_font_sizes_like_reconcile()
    {
        var dashboard = new HeadlessDashboard();
        var a = Guid.NewGuid();
        dashboard.Open([Primary(a), Split(a)], new DashboardFontMode.Fixed(12));
        dashboard.AppliedFontSize = 12;
        Assert.True(dashboard.AdjustCellFontSize(Split(a), "increase_font_size:3"));

        dashboard.PromoteSplitMember(a);

        Assert.Empty(dashboard.CellFontSizes);
    }
}
