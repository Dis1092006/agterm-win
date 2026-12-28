namespace AgTerm.Core.Model;

/// <summary>The sizes of the command palette, the picker, the session switcher and the title bar menus, scaled
/// by one font size (upstream InterfaceMetrics, 6b74787a). The scale is 1 at the default size, where every
/// value is the one the panels had before the setting existed.</summary>
public readonly record struct InterfaceMetrics
{
    public const double PanelMargin = 16;
    public const double MinimumPanelWidth = 280;
    public const double MinimumPanelHeight = 160;
    private const double MinimumTextSize = 8;

    public InterfaceMetrics(double fontSize) => Base = AppSettings.ClampInterfaceFontSize(fontSize);

    /// <summary>Titles and the search field.</summary>
    public double Base { get; }
    public double Scale => Base / AppSettings.DefaultInterfaceFontSize;
    /// <summary>The second line of a row and the hints.</summary>
    public double Secondary => Text(12);
    /// <summary>The key chord at the end of a row.</summary>
    public double Shortcut => Text(12);
    public double Badge => Text(11);

    /// <summary>A length that grows with the text, in whole pixels.</summary>
    public double Scaled(double length) => Math.Round(length * Scale, MidpointRounding.AwayFromZero);

    private double Text(double size) => Math.Max(MinimumTextSize, Scaled(size));

    /// <summary>The panel width: the scaled ideal, narrowed to the terminal area beside a leading inset, but
    /// never under the minimum and never wider than the window.</summary>
    public double FittedPanelWidth(double ideal, double windowWidth, double leadingInset)
    {
        var margins = 2 * PanelMargin;
        var beside = Math.Max(MinimumPanelWidth, windowWidth - leadingInset - margins);
        return Math.Min(Math.Min(Scaled(ideal), beside), Math.Max(0, windowWidth - margins));
    }

    /// <summary>How far right of the window's middle a panel goes to sit in the middle of the terminal area,
    /// limited so that its right edge stays in the window.</summary>
    public static double PanelOffset(double width, double windowWidth, double leadingInset) =>
        Math.Max(0, Math.Min(leadingInset / 2, (windowWidth - width) / 2));

    /// <summary>The tallest a panel that starts at this fraction of the window can be.</summary>
    public static double FittedPanelHeight(double windowHeight, double topFraction) =>
        Math.Max(MinimumPanelHeight, windowHeight * (1 - topFraction) - PanelMargin);
}
