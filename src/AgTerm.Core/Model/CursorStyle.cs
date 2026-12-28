namespace AgTerm.Core.Model;

/// <summary>The terminal cursor's default shape (upstream 46a5386a). A program can still set its own with
/// DECSCUSR. Stored raw in AppSettings.cursorStyle.</summary>
public enum CursorStyle
{
    Block,
    Bar,
    Underline,
}

public static class CursorStyles
{
    public static IReadOnlyList<CursorStyle> All { get; } = [CursorStyle.Block, CursorStyle.Bar, CursorStyle.Underline];

    public static string RawValue(this CursorStyle style) => style switch
    {
        CursorStyle.Bar => "bar",
        CursorStyle.Underline => "underline",
        _ => "block",
    };

    /// <summary>The Settings picker's label for the value.</summary>
    public static string DisplayName(this CursorStyle style) => style switch
    {
        CursorStyle.Bar => "Bar",
        CursorStyle.Underline => "Underline",
        _ => "Block",
    };

    /// <summary>A known raw value matched exactly, as upstream's enum decode does; anything else is null.</summary>
    public static CursorStyle? FromRaw(string? raw) => raw switch
    {
        "block" => CursorStyle.Block,
        "bar" => CursorStyle.Bar,
        "underline" => CursorStyle.Underline,
        _ => null,
    };
}
