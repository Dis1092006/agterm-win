using AgTerm.Core.Model;

namespace AgTerm.App;

public static class PaletteLayout
{
    public const double IdealPanelWidth = 520;
    public const double MinimumResultsHeight = 48;

    private const double FullTopMargin = 64;
    private const double CompactTopMargin = 24;
    private const double BottomMargin = 24;
    private const double SearchRowHeight = 48;
    private const double ResultsAtDefaultSize = 320;
    // the line under the search row and the panel border
    private const double PanelLines = 3;

    public static double PanelTopMargin(double availableHeight, InterfaceMetrics metrics)
    {
        Validate(availableHeight);
        var fullPanelHeight = FullTopMargin + BottomMargin + PanelChrome(metrics) + metrics.Scaled(ResultsAtDefaultSize);
        return availableHeight >= fullPanelHeight ? FullTopMargin : CompactTopMargin;
    }

    public static double SearchHeight(InterfaceMetrics metrics) => metrics.Scaled(SearchRowHeight);

    public static double ResultHeight(double availableHeight, InterfaceMetrics metrics)
    {
        Validate(availableHeight);
        var availableResultsHeight = availableHeight
            - PanelTopMargin(availableHeight, metrics)
            - BottomMargin
            - PanelChrome(metrics);
        return Math.Clamp(
            availableResultsHeight,
            MinimumResultsHeight,
            metrics.Scaled(ResultsAtDefaultSize));
    }

    /// <summary>How far the sidebar moves the left edge of the terminal area. A sidebar that slides over the
    /// terminal moves nothing.</summary>
    public static double TerminalAreaInset(bool sidebarOpen, bool sidebarBeside, double sidebarWidth) =>
        sidebarOpen && sidebarBeside ? sidebarWidth : 0;

    /// <summary>The left edge of a panel in the middle of the terminal area.</summary>
    public static double PanelLeft(double width, double windowWidth, double terminalAreaInset) =>
        Math.Max(0, (windowWidth - width) / 2) + InterfaceMetrics.PanelOffset(width, windowWidth, terminalAreaInset);

    private static double PanelChrome(InterfaceMetrics metrics) => SearchHeight(metrics) + PanelLines;

    private static void Validate(double availableHeight)
    {
        if (!double.IsFinite(availableHeight) || availableHeight < 0)
            throw new ArgumentOutOfRangeException(nameof(availableHeight));
    }
}