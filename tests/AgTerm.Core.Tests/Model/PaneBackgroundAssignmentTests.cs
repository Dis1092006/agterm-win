using AgTerm.Core.Model;
using AgTerm.Core.Tests.Ported;

namespace AgTerm.Core.Tests.Model;

public class PaneBackgroundAssignmentTests
{
    private static readonly BackgroundWatermark Red = new() { Kind = WatermarkKind.Color, ColorHex = "#330000" };
    private readonly AppStore _store = AppStoreFixtures.MakeStore();

    [Fact]
    public void The_main_split_and_scratch_panes_take_the_session_background()
    {
        var workspace = _store.AddWorkspace("w");
        var session = _store.AddSession(workspace.Id, "C:\\")!;
        session.Surface = new SpySurface("main");
        session.SplitSurface = new SpySurface("split");
        session.ScratchSurface = new SpySurface("scratch");
        session.OverlaySurface = new SpySurface("overlay");
        session.SearchSurface = new SpySurface("search");
        _store.SetBackgroundWatermark(Red, session.Id);

        var table = PaneBackgroundAssignment.For(_store);

        Assert.Equal(
            new Dictionary<string, BackgroundWatermark> { ["main"] = Red, ["split"] = Red, ["scratch"] = Red },
            table.Panes);
    }

    // upstream WindowContentView+Detail: a pane overlay's wash is its own color, never the session's
    [Fact]
    public void A_pane_overlay_draws_its_own_color_and_never_the_session_background()
    {
        var workspace = _store.AddWorkspace("w");
        var session = _store.AddSession(workspace.Id, "C:\\")!;
        session.Surface = new SpySurface("main");
        session.SetPaneOverlay(new PaneOverlay("top") { BackgroundColor = "#123456" }, OverlayPane.Left);
        session.SetPaneOverlaySurface(new SpySurface("left-overlay"), OverlayPane.Left);
        session.SetPaneOverlay(new PaneOverlay("htop"), OverlayPane.Right);
        session.SetPaneOverlaySurface(new SpySurface("right-overlay"), OverlayPane.Right);
        _store.SetBackgroundWatermark(Red, session.Id);

        var table = PaneBackgroundAssignment.For(_store);

        Assert.Equal(
            new Dictionary<string, BackgroundWatermark>
            {
                ["main"] = Red,
                ["left-overlay"] = new() { Kind = WatermarkKind.Color, ColorHex = "#123456" },
            },
            table.Panes);
    }

    [Fact]
    public void A_pane_override_wins_over_the_session_background_for_its_pane_only()
    {
        var workspace = _store.AddWorkspace("w");
        var session = _store.AddSession(workspace.Id, "C:\\")!;
        session.Surface = new SpySurface("main");
        session.SplitSurface = new SpySurface("split");
        session.ScratchSurface = new SpySurface("scratch");
        _store.SetBackgroundWatermark(Red, session.Id);
        var peer = new BackgroundWatermark { Kind = WatermarkKind.Text, Text = "PEER" };
        var note = new BackgroundWatermark { Kind = WatermarkKind.Text, Text = "NOTE" };
        session.PaneBackgrounds = new PaneBackgrounds { Right = peer, Scratch = note };

        var table = PaneBackgroundAssignment.For(_store);

        Assert.Equal(
            new Dictionary<string, BackgroundWatermark> { ["main"] = Red, ["split"] = peer, ["scratch"] = note },
            table.Panes);
    }

    [Fact]
    public void A_pane_override_shows_without_a_session_background()
    {
        var workspace = _store.AddWorkspace("w");
        var session = _store.AddSession(workspace.Id, "C:\\")!;
        session.Surface = new SpySurface("main");
        session.SplitSurface = new SpySurface("split");
        session.PaneBackgrounds = new PaneBackgrounds { Left = Red };

        Assert.Equal(
            new Dictionary<string, BackgroundWatermark> { ["main"] = Red },
            PaneBackgroundAssignment.For(_store).Panes);
    }

    [Fact]
    public void A_session_without_a_background_lists_no_panes()
    {
        var workspace = _store.AddWorkspace("w");
        var session = _store.AddSession(workspace.Id, "C:\\")!;
        session.Surface = new SpySurface("main");

        Assert.Empty(PaneBackgroundAssignment.For(_store).Panes);
    }

    [Fact]
    public void Two_tables_built_from_the_same_tree_are_equal()
    {
        var workspace = _store.AddWorkspace("w");
        var session = _store.AddSession(workspace.Id, "C:\\")!;
        session.Surface = new SpySurface("main");
        _store.SetBackgroundWatermark(Red, session.Id);

        var first = PaneBackgroundAssignment.For(_store);
        var second = PaneBackgroundAssignment.For(_store);

        Assert.NotSame(first, second);
        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
    }

    [Fact]
    public void A_background_change_makes_the_tables_differ()
    {
        var workspace = _store.AddWorkspace("w");
        var session = _store.AddSession(workspace.Id, "C:\\")!;
        session.Surface = new SpySurface("main");
        _store.SetBackgroundWatermark(Red, session.Id);
        var before = PaneBackgroundAssignment.For(_store);

        _store.SetBackgroundWatermark(Red with { ColorHex = "#003300" }, session.Id);

        Assert.NotEqual(before, PaneBackgroundAssignment.For(_store));
    }
}
