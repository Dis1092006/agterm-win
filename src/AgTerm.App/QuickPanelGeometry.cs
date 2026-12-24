namespace AgTerm.App;

public readonly record struct QuickPanelFrame(int X, int Y, int Width, int Height);

public static class QuickPanelGeometry
{
    // a size percent replaces both the 90% share and the 1100x700 ceiling, as upstream
    public static QuickPanelFrame Frame(QuickPanelFrame workArea, double scale, bool zoomed, int? sizePercent = null)
    {
        if (zoomed) return workArea;
        var width = (int)Math.Round(sizePercent is { } w ? workArea.Width * w / 100.0 : Math.Min(workArea.Width * 0.9, 1100 * scale));
        var height = (int)Math.Round(sizePercent is { } h ? workArea.Height * h / 100.0 : Math.Min(workArea.Height * 0.9, 700 * scale));
        return new(workArea.X + (workArea.Width - width) / 2,
            workArea.Y + (workArea.Height - height) / 2, width, height);
    }
}
