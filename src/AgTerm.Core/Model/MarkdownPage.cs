using System.Text;
using System.Text.RegularExpressions;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace AgTerm.Core.Model;

/// <summary>A .md or .markdown file shown rendered with the terminal theme (upstream MarkdownPage,
/// #866). The document carries the source as inert text and the page's own renderer draws it, so no
/// HTML in the file ever runs. Pictures come only from the file's own folder: a reference is resolved
/// lexically and then through every link, and one that leaves the folder is left out.</summary>
public static partial class MarkdownPage
{
    /// <summary>The largest markdown file a page reads.</summary>
    public const int MaxBytes = 4 << 20;

    /// <summary>The bytes all embedded pictures of one page may take together.</summary>
    public const long MaxImageBytes = 32L << 20;

    /// <summary>The pixels all embedded pictures of one page may take together.</summary>
    public const long MaxImagePixels = ImagePage.MaxPixels;

    /// <summary>The distinct picture files one page probes, failed ones included.</summary>
    public const int MaxImages = 256;

    private const int MaxLinkDepth = 32;

    /// <summary>A picture reference as the markdown writes it, decoded, and the real file it names.</summary>
    public sealed record Image(string Reference, string Path);

    /// <summary>The pictures the page embeds: each file once, and every reference by its index.</summary>
    public sealed class Embedded
    {
        public List<EmbeddedImage> Files { get; } = [];
        public Dictionary<string, int> References { get; } = new(StringComparer.Ordinal);
    }

    public sealed record EmbeddedImage(string MimeType, byte[] Bytes);

    /// <summary>The local pictures the markdown shows, each reference once in document order: inline
    /// and reference images, inside headings and links too. A remote, data or escaping one is left out.</summary>
    public static IReadOnlyList<Image> ImageReferences(string markdown, string folder)
    {
        var found = new List<Image>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            foreach (var link in Markdown.Parse(markdown).Descendants<LinkInline>())
            {
                if (!link.IsImage || string.IsNullOrEmpty(link.Url)) continue;
                var reference = Uri.UnescapeDataString(link.Url);
                if (!seen.Add(reference)) continue;
                if (LocalPath(reference, folder) is { } path) found.Add(new Image(reference, path));
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return [];
        }
        return found;
    }

    /// <summary>The real file a picture reference names inside folder, or null when it is remote, a
    /// data URI, a home or network path, a device, or lands outside the folder lexically or through a
    /// link.</summary>
    public static string? LocalPath(string reference, string folder)
    {
        if (reference.Length == 0 || !Path.IsPathFullyQualified(folder)) return null;
        if (reference.StartsWith('~') || reference.StartsWith(@"\\", StringComparison.Ordinal)
            || reference.StartsWith("//", StringComparison.Ordinal) || reference.StartsWith(@"\/", StringComparison.Ordinal)
            || reference.StartsWith(@"/\", StringComparison.Ordinal))
            return null;
        if (Scheme().IsMatch(reference) && !DrivePath().IsMatch(reference)) return null;
        try
        {
            var root = Path.GetFullPath(folder);
            string joined;
            if (DrivePath().IsMatch(reference)) joined = reference;
            else if (reference[0] is '/' or '\\') joined = Path.Combine(Path.GetPathRoot(root)!, reference.TrimStart('/', '\\'));
            else joined = Path.Combine(root, reference);
            var lexical = Path.GetFullPath(joined);
            if (!Plain(lexical) || !Inside(root, lexical)) return null;
            if (Real(root, 0) is not { } realRoot || Real(lexical, 0) is not { } real) return null;
            return Inside(realRoot, real) ? real : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>The page document: the markdown and the picture map as escaped text in a hidden
    /// element, under a policy that runs no script of the file's and loads pictures only from the
    /// page's own host. The references travel in ordinal key order.</summary>
    public static string Html(string markdown, IReadOnlyDictionary<string, int> references, IReadOnlyList<string> uris,
                              string style)
    {
        var json = new StringBuilder("{\"references\":{");
        var first = true;
        foreach (var (key, index) in references.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (!first) json.Append(',');
            first = false;
            AppendJsonString(json, key);
            json.Append(':').Append(index);
        }
        json.Append("},\"uris\":[");
        for (var i = 0; i < uris.Count; i++)
        {
            if (i > 0) json.Append(',');
            AppendJsonString(json, uris[i]);
        }
        json.Append("]}");
        return "<!doctype html><html><head><meta charset=\"utf-8\">"
             + "<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; img-src 'self'; style-src 'unsafe-inline'\">"
             + $"<style>{style}</style></head><body>"
             + $"<pre id=\"agterm-markdown\" hidden data-images=\"{Escaped(json.ToString())}\">{Escaped(markdown)}</pre>"
             + "<main id=\"agterm-page\"></main></body></html>";
    }

    /// <summary>text with every HTML metacharacter escaped, one UTF-16 unit at a time, so a combining
    /// mark after a quote or bracket cannot hide it.</summary>
    internal static string Escaped(string text)
    {
        var result = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            result.Append(c switch
            {
                '&' => "&amp;",
                '<' => "&lt;",
                '>' => "&gt;",
                '"' => "&quot;",
                '\'' => "&#39;",
                _ => c.ToString(),
            });
        }
        return result.ToString();
    }

    private static void AppendJsonString(StringBuilder json, string value)
    {
        json.Append('"');
        foreach (var c in value)
        {
            if (c == '"') json.Append("\\\"");
            else if (c == '\\') json.Append("\\\\");
            else if (c < 0x20 || c is '\u2028' or '\u2029') json.Append($"\\u{(int)c:x4}");
            else json.Append(c);
        }
        json.Append('"');
    }

    // no device name, stream or wildcard in any component after the root
    private static bool Plain(string full)
    {
        var rest = full[(Path.GetPathRoot(full) ?? "").Length..];
        if (rest.IndexOfAny(['<', '>', '"', '|', '?', '*', ':']) >= 0 || rest.Any(char.IsControl)) return false;
        return !rest.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries)
                    .Any(LinkPolicy.IsDeviceName);
    }

    private static bool Inside(string root, string path) =>
        HtmlOverlay.Contains(root, path)
        && !string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)),
                          Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)), StringComparison.OrdinalIgnoreCase);

    // path with every symbolic link and junction along it replaced by its final target; a component
    // that does not exist is kept as written
    private static string? Real(string path, int depth)
    {
        if (depth > MaxLinkDepth) return null;
        try
        {
            var full = Path.GetFullPath(path);
            var current = Path.GetPathRoot(full) ?? "";
            foreach (var part in full[current.Length..].Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
                                                               StringSplitOptions.RemoveEmptyEntries))
            {
                var next = Path.Combine(current, part);
                FileSystemInfo info = new FileInfo(next);
                if ((int)info.Attributes != -1 && info.Attributes.HasFlag(FileAttributes.Directory)) info = new DirectoryInfo(next);
                if ((int)info.Attributes != -1 && info.LinkTarget is not null)
                {
                    var target = info.ResolveLinkTarget(returnFinalTarget: true);
                    if (target is null || Real(target.FullName, depth + 1) is not { } resolved) return null;
                    current = resolved;
                }
                else
                {
                    current = next;
                }
            }
            return current;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9+.-]*:")]
    private static partial Regex Scheme();

    [GeneratedRegex(@"^[A-Za-z]:[\\/]")]
    private static partial Regex DrivePath();
}
