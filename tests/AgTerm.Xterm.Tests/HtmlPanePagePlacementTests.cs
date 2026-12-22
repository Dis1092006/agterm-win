using AgTerm.Core.Model;
using AgTerm.Xterm;

namespace AgTerm.Xterm.Tests;

// upstream WindowContentView+Detail paneOverlayPanel: a pane's page is drawn in that pane's own frame
public sealed class HtmlPanePagePlacementTests
{
    private static readonly PaneRect LeftRect = new("left-token", 0, 0, 600, 800);
    private static readonly PaneRect RightRect = new("right-token", 604, 0, 596, 800);

    private static PanePage Page(OverlayPane pane, string paneId) =>
        new(pane, paneId, new HtmlOverlay(new HtmlSource.Url(new Uri("https://example.com"))), null);

    private static LiveSelectionSnapshot Split(params PanePage[] pages) => new(
        Guid.NewGuid(), "session", null,
        MainPaneId: "left-token",
        SplitPaneId: "right-token",
        IsSplit: true,
        PanePages: pages);

    [Fact]
    public void Each_pane_page_is_placed_over_the_rect_of_its_pane()
    {
        var left = Page(OverlayPane.Left, "left-token");
        var right = Page(OverlayPane.Right, "right-token");

        var placed = HtmlPanePagePlacement.For(Split(left, right), [LeftRect, RightRect]);

        Assert.Equal(new[] { new PlacedPanePage(left, LeftRect), new PlacedPanePage(right, RightRect) }, placed);
    }

    [Fact]
    public void A_page_on_a_pane_the_terminal_view_does_not_draw_is_not_placed()
    {
        var right = Page(OverlayPane.Right, "right-token");

        Assert.Empty(HtmlPanePagePlacement.For(Split(right), [LeftRect]));
    }

    [Fact]
    public void No_page_is_placed_over_the_dashboard()
    {
        var snapshot = Split(Page(OverlayPane.Left, "left-token")) with { DashboardOpen = true };

        Assert.Empty(HtmlPanePagePlacement.For(snapshot, [LeftRect, RightRect]));
    }

    [Fact]
    public void No_page_is_placed_over_a_program_in_the_session_overlay_slot()
    {
        var snapshot = Split(Page(OverlayPane.Left, "left-token")) with { OverlayPaneId = "overlay-token", OverlayVisible = true };

        Assert.Empty(HtmlPanePagePlacement.For(snapshot, [LeftRect, RightRect]));
    }

    [Fact]
    public void No_page_is_placed_over_the_scratch_terminal()
    {
        var snapshot = Split(Page(OverlayPane.Left, "left-token")) with { ScratchPaneId = "scratch-token", ScratchActive = true };

        Assert.Empty(HtmlPanePagePlacement.For(snapshot, [LeftRect, RightRect]));
    }

    [Fact]
    public void A_full_session_page_hides_the_pane_pages_and_a_floating_one_does_not()
    {
        var left = Page(OverlayPane.Left, "left-token");
        var session = new HtmlOverlay(new HtmlSource.Url(new Uri("https://example.org")));
        var full = Split(left) with { HtmlOverlay = session, OverlayVisible = true, OverlayActive = true };

        Assert.Empty(HtmlPanePagePlacement.For(full, [LeftRect, RightRect]));
        Assert.Equal(new[] { new PlacedPanePage(left, LeftRect) },
            HtmlPanePagePlacement.For(full with { OverlaySizePercent = 60 }, [LeftRect, RightRect]));
    }

    [Fact]
    public void A_zoomed_pane_shows_its_own_page_only()
    {
        var left = Page(OverlayPane.Left, "left-token");
        var right = Page(OverlayPane.Right, "right-token");
        var zoomed = Split(left, right) with { ZoomPaneId = "left-token" };

        // rects from before the zoom can still be the latest the page reported
        Assert.Equal(new[] { new PlacedPanePage(left, LeftRect) }, HtmlPanePagePlacement.For(zoomed, [LeftRect, RightRect]));
    }
}
