namespace AgTerm.Xterm;

/// <summary>
/// Path data for a XAML <c>Path</c> bound with x:Bind. x:Bind parses the string into a Geometry even while
/// the Path is collapsed, and a null or empty string fails XAML with E_INVALIDARG when the rows are torn
/// down, which ends the process.
/// </summary>
public static class PathMarkup
{
    public const string Empty = "M0,0";

    public static string OrEmpty(string? data) => string.IsNullOrWhiteSpace(data) ? Empty : data;
}
