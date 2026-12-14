using System.Text;

namespace AgTerm.Core.Model;

/// <summary>A markdown file read for its page (upstream MarkdownProbe, #866): the text, strictly UTF-8
/// and without a byte order mark, and the pictures of its own folder it shows. Pictures are embedded
/// in document order under shared caps on files, bytes and pixels; a picture that fails or would pass a
/// cap is left out, and a later alias of an embedded picture still shows it.</summary>
public sealed record MarkdownProbe(string Markdown, MarkdownPage.Embedded Images)
{
    private static readonly UTF8Encoding Strict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Whether the file at path could be shown, without reading it.</summary>
    public static bool Check(string path, out string? failure)
    {
        failure = BoundedFile.Check(path, MarkdownPage.MaxBytes) is { } reason ? Failure(reason, path) : null;
        return failure is null;
    }

    /// <summary>Reads the file at path and the pictures it shows, or gives why it cannot.</summary>
    public static MarkdownProbe? Load(string path, out string? failure)
    {
        if (BoundedFile.Read(path, MarkdownPage.MaxBytes, out var reason) is not { } bytes)
        {
            failure = Failure(reason!.Value, path);
            return null;
        }
        string text;
        try
        {
            text = Strict.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            failure = $"not a UTF-8 text file: {path}";
            return null;
        }
        if (text.StartsWith('\uFEFF')) text = text[1..];
        failure = null;
        var folder = Path.GetDirectoryName(path);
        return new MarkdownProbe(text, folder is null ? new MarkdownPage.Embedded() : Embed(text, folder));
    }

    private static MarkdownPage.Embedded Embed(string markdown, string folder)
    {
        var embedded = new MarkdownPage.Embedded();
        var read = new Dictionary<string, int?>(StringComparer.OrdinalIgnoreCase);
        long bytes = 0, pixels = 0;
        foreach (var image in MarkdownPage.ImageReferences(markdown, folder))
        {
            if (read.TryGetValue(image.Path, out var known))
            {
                if (known is { } index) embedded.References[image.Reference] = index;
                continue;
            }
            if (read.Count >= MarkdownPage.MaxImages || bytes >= MarkdownPage.MaxImageBytes
                || pixels >= MarkdownPage.MaxImagePixels)
                continue;
            var probe = ImageProbe.Load(image.Path, out _, MarkdownPage.MaxImageBytes - bytes);
            var size = probe is null ? 0 : (long)probe.PixelWidth * probe.PixelHeight;
            if (probe is null || pixels + size > MarkdownPage.MaxImagePixels)
            {
                read[image.Path] = null;
                continue;
            }
            bytes += probe.Bytes.Length;
            pixels += size;
            read[image.Path] = embedded.Files.Count;
            embedded.References[image.Reference] = embedded.Files.Count;
            embedded.Files.Add(new MarkdownPage.EmbeddedImage(probe.MimeType, probe.Bytes));
        }
        return embedded;
    }

    private static string Failure(BoundedFileFailure reason, string path) => reason == BoundedFileFailure.TooLarge
        ? $"markdown file too large (over {MarkdownPage.MaxBytes >> 20} MB): {path}"
        : $"unreadable markdown file: {path}";
}
