namespace AgTerm.Xterm;

/// <summary>The renderer a markdown page runs and the stylesheet it wears (upstream MarkdownAssets,
/// #866), read once from the assembly's markdown resources. A missing file reads as empty, which leaves
/// the page blank rather than failing.</summary>
public static class MarkdownAssets
{
    private static readonly Lazy<string> LazyScript = new(() =>
        string.Join(";\n", new[] { "markdown-it-14.1.0.min.js", "highlight-11.11.1.min.js", "render.js" }.Select(Read)));

    private static readonly Lazy<string> LazyStyle = new(() => Read("page.css"));

    /// <summary>markdown-it, highlight.js and the page's own render.js, in the order they depend on each other.</summary>
    public static string Script => LazyScript.Value;

    public static string Style => LazyStyle.Value;

    private static string Read(string name)
    {
        using var stream = typeof(MarkdownAssets).Assembly.GetManifestResourceStream("markdown/" + name);
        if (stream is null) return "";
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
