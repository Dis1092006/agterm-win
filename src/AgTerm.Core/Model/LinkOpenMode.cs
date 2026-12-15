namespace AgTerm.Core.Model;

/// <summary>Where a clicked web link in a terminal opens (upstream e597b63e + f60c20db): the system browser,
/// or a session web overlay at full size or at 95, 75 or 50 percent. App-wide; stored raw in
/// AppSettings.linkOpenMode.</summary>
public enum LinkOpenMode
{
    Browser,
    Overlay,
    Overlay95,
    Overlay75,
    Overlay50,
}

public static class LinkOpenModes
{
    public static IReadOnlyList<LinkOpenMode> All { get; } =
        [LinkOpenMode.Browser, LinkOpenMode.Overlay, LinkOpenMode.Overlay95, LinkOpenMode.Overlay75, LinkOpenMode.Overlay50];

    public static string RawValue(this LinkOpenMode mode) => mode switch
    {
        LinkOpenMode.Overlay => "overlay",
        LinkOpenMode.Overlay95 => "overlay95",
        LinkOpenMode.Overlay75 => "overlay75",
        LinkOpenMode.Overlay50 => "overlay50",
        _ => "browser",
    };

    /// <summary>The Settings picker's label for the value.</summary>
    public static string DisplayName(this LinkOpenMode mode) => mode switch
    {
        LinkOpenMode.Overlay => "Session overlay",
        LinkOpenMode.Overlay95 => "Session overlay at 95%",
        LinkOpenMode.Overlay75 => "Session overlay at 75%",
        LinkOpenMode.Overlay50 => "Session overlay at 50%",
        _ => "Browser",
    };

    /// <summary>A known raw value matched exactly, as upstream's enum decode does; anything else is null.</summary>
    public static LinkOpenMode? FromRaw(string? raw) => raw switch
    {
        "browser" => LinkOpenMode.Browser,
        "overlay" => LinkOpenMode.Overlay,
        "overlay95" => LinkOpenMode.Overlay95,
        "overlay75" => LinkOpenMode.Overlay75,
        "overlay50" => LinkOpenMode.Overlay50,
        _ => null,
    };

    /// <summary>The overlay size a link opens at, in percent of the session; null is full size (and the
    /// browser, which opens no overlay).</summary>
    public static int? OverlaySizePercent(this LinkOpenMode mode) => mode switch
    {
        LinkOpenMode.Overlay95 => 95,
        LinkOpenMode.Overlay75 => 75,
        LinkOpenMode.Overlay50 => 50,
        _ => null,
    };

    /// <summary>The size a clicked markdown file opens at: nearly full size when links go to the browser,
    /// else the size the mode names (upstream LinkPolicy.route).</summary>
    public static int? MarkdownSizePercent(this LinkOpenMode mode) =>
        mode == LinkOpenMode.Browser ? 95 : mode.OverlaySizePercent();

    /// <summary>The settings with this mode stored: the browser, the default, as absent (upstream
    /// SettingsModel.setLinkOpenMode).</summary>
    public static AppSettings WriteTo(this LinkOpenMode mode, AppSettings settings) =>
        settings with { LinkOpenMode = mode == LinkOpenMode.Browser ? null : mode.RawValue() };
}
