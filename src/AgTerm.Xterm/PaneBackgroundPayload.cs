using AgTerm.Core.Model;

namespace AgTerm.Xterm;

/// <summary>
/// One pane background as the page draws it (agterm.applyPaneBackgrounds). The fit, position and
/// repeat are already CSS values. <see cref="Color"/> is the fill for a color background and the
/// text color for a text one (null = the pane foreground). <see cref="Image"/> is the address the
/// page loads an image from.
/// </summary>
public sealed record PaneBackgroundPayload(
    string Kind,
    string? Color,
    string? Image,
    string? Text,
    double Opacity,
    string Size,
    string Position,
    string Repeat)
{
    /// <summary>Null when the page has nothing to draw: an image <paramref name="imageAddress"/>
    /// cannot serve. Upstream draws nothing for an image it cannot load too.</summary>
    public static PaneBackgroundPayload? From(BackgroundWatermark spec, Func<string, string?> imageAddress)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(imageAddress);
        string? image = null;
        if (spec.Kind == WatermarkKind.Image)
        {
            image = spec.ImagePath is { Length: > 0 } path ? imageAddress(path) : null;
            if (image is null)
                return null;
        }

        return new PaneBackgroundPayload(
            spec.Kind switch
            {
                WatermarkKind.Color => "color",
                WatermarkKind.Image => "image",
                WatermarkKind.Text => "text",
                _ => throw new ArgumentOutOfRangeException(nameof(spec), spec.Kind, null),
            },
            spec.Kind == WatermarkKind.Image ? null : spec.ColorHex,
            image,
            spec.Kind == WatermarkKind.Text ? spec.Text : null,
            spec.Opacity ?? 1,
            CssSize(spec.Fit ?? WatermarkFit.Contain),
            CssPosition(spec.Position ?? WatermarkPosition.Center),
            spec.Repeats == true ? "repeat" : "no-repeat");
    }

    private static string CssSize(WatermarkFit fit) => fit switch
    {
        WatermarkFit.Contain => "contain",
        WatermarkFit.Cover => "cover",
        WatermarkFit.Stretch => "100% 100%",
        WatermarkFit.None => "auto",
        _ => throw new ArgumentOutOfRangeException(nameof(fit), fit, null),
    };

    private static string CssPosition(WatermarkPosition position) => position switch
    {
        WatermarkPosition.TopLeft => "left top",
        WatermarkPosition.TopCenter => "center top",
        WatermarkPosition.TopRight => "right top",
        WatermarkPosition.CenterLeft => "left center",
        WatermarkPosition.Center => "center center",
        WatermarkPosition.CenterRight => "right center",
        WatermarkPosition.BottomLeft => "left bottom",
        WatermarkPosition.BottomCenter => "center bottom",
        WatermarkPosition.BottomRight => "right bottom",
        _ => throw new ArgumentOutOfRangeException(nameof(position), position, null),
    };
}
