using AgTerm.Core.Model;

namespace AgTerm.Xterm;

/// <summary>Where the terminal page draws one pane, in CSS pixels from the page's top-left corner.</summary>
public sealed record PaneRect(string PaneId, double X, double Y, double Width, double Height);

/// <summary>A page shown in a pane slot of the selected session. PaneId is the token of the pane terminal
/// the page covers; Page is a copy, since the store changes its own off the UI thread.</summary>
public sealed record PanePage(OverlayPane Pane, string PaneId, HtmlOverlay Page, string? BackgroundColor);

/// <summary>A pane page and the rect of the pane it covers.</summary>
public sealed record PlacedPanePage(PanePage Page, PaneRect Rect);

/// <summary>Which pane pages the window draws now, and where. A pane page is drawn in its pane's own frame
/// (upstream WindowContentView+Detail paneOverlayPanel), so it shows only where the terminal page draws
/// that pane. The window draws pages natively above the terminal page, so a page is hidden while anything
/// the terminal page draws over the panes is up: the dashboard, a program over the session, the scratch
/// terminal or a full session page.</summary>
public static class HtmlPanePagePlacement
{
    public static IReadOnlyList<PlacedPanePage> For(LiveSelectionSnapshot snapshot, IReadOnlyList<PaneRect> rects)
    {
        if (snapshot.PanePages is not { Count: > 0 } pages || snapshot.DashboardOpen
            || (snapshot.OverlayVisible && !string.IsNullOrWhiteSpace(snapshot.OverlayPaneId))
            || (snapshot.ScratchActive && !string.IsNullOrWhiteSpace(snapshot.ScratchPaneId))
            || (snapshot.OverlayVisible && snapshot.HtmlOverlay is not null && snapshot.OverlaySizePercent is null))
            return [];
        var placed = new List<PlacedPanePage>(pages.Count);
        foreach (var page in pages)
        {
            // the page can still hold the rects from before a zoom
            if (snapshot.ZoomPaneId is { } zoomed && zoomed != page.PaneId) continue;
            if (rects.FirstOrDefault(rect => rect.PaneId == page.PaneId) is { } rect)
                placed.Add(new PlacedPanePage(page, rect));
        }
        return placed;
    }
}
