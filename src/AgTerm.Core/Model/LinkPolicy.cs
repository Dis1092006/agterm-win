namespace AgTerm.Core.Model;

/// <summary>The pinned upstream terminal-link policy, with local Windows drive paths also revealed.
/// Shares the HUD's action types and URL validation; classification never accesses the filesystem.</summary>
public static class LinkPolicy
{
    private static readonly IReadOnlySet<string> LocalHosts = HostNames(["localhost", Environment.MachineName]);

    /// <summary>The picture extensions an image page shows, lowercase and without the dot (upstream
    /// LinkPolicy.imageExtensions, #844).</summary>
    public static readonly IReadOnlySet<string> ImageExtensions =
        new HashSet<string>(["png", "jpg", "jpeg", "gif", "webp"], StringComparer.Ordinal);

    /// <summary>Whether a clicked local path is shown as a picture instead of revealed: its extension is
    /// one of <see cref="ImageExtensions"/>, in any case.</summary>
    public static bool IsImagePath(string path) =>
        ImageExtensions.Contains(Path.GetExtension(path).TrimStart('.').ToLowerInvariant());

    /// <summary>The extensions a markdown page shows, lowercase and without the dot (upstream
    /// LinkPolicy.markdownExtensions, #866).</summary>
    public static readonly IReadOnlySet<string> MarkdownExtensions =
        new HashSet<string>(["md", "markdown"], StringComparer.Ordinal);

    /// <summary>Whether a clicked local path is shown rendered instead of revealed: its extension is
    /// one of <see cref="MarkdownExtensions"/>, in any case.</summary>
    public static bool IsMarkdownPath(string path) =>
        MarkdownExtensions.Contains(Path.GetExtension(path).TrimStart('.').ToLowerInvariant());

    /// <summary>Whether a link has the shape <see cref="RelativePath"/> joins, judged on the text alone: a
    /// first segment before a separator, with no colon, since that is a scheme, a drive or a host and port,
    /// and not starting with a tilde (upstream LinkPolicy.isRelativeSpelling, #874).</summary>
    public static bool IsRelativeSpelling(string raw)
    {
        var separator = raw.IndexOfAny(['\\', '/']);
        if (separator <= 0)
            return false;
        var first = raw.AsSpan(0, separator);
        return !first.Contains(':') && first[0] != '~';
    }

    /// <summary>Joins a relative link to the directory of the pane it was clicked in; null unless the link has
    /// a relative spelling and the directory is a drive path with no control characters (upstream
    /// LinkPolicy.relativePath, #874). The result is not normalized: <see cref="ActionFor"/> folds it.</summary>
    public static string? RelativePath(string raw, string? cwd)
    {
        if (cwd is null || !IsDrivePath(cwd) || cwd.Any(char.IsControl) || !IsRelativeSpelling(raw))
            return null;
        return cwd.TrimEnd('\\', '/') + "\\" + raw;
    }

    /// <summary>Joins a link spelled from the home directory, <c>~\</c> or <c>~/</c>, to the user profile; null for
    /// any other spelling, or when home is not a drive path with no control characters (upstream
    /// LinkPolicy.disposition expands <c>~/</c> against the home directory, #844). The result is not
    /// normalized: <see cref="ActionFor"/> folds it.</summary>
    public static string? HomePath(string raw, string home)
    {
        if (raw.Length < 2 || raw[0] != '~' || raw[1] is not ('\\' or '/') || !IsDrivePath(home) || home.Any(char.IsControl))
            return null;
        return home.TrimEnd('\\', '/') + "\\" + raw[2..];
    }

    public static HudLinkAction? ActionFor(string? target, IEnumerable<string>? localHosts = null)
    {
        if (string.IsNullOrEmpty(target))
            return null;
        if (IsDrivePath(target))
            return LocalPath(target) is { } plainPath ? new HudLinkAction.Reveal(plainPath) : null;
        if (!HudLinkPolicy.IsPrintableAscii(target))
            return null;
        if (!target.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
            return HudLinkPolicy.ActionFor(target);
        if (!ValidEscapes(target))
            return null;
        var urlPath = HudLinkPolicy.LocalFilePath(target, localHosts is null ? LocalHosts : HostNames(localHosts));
        if (urlPath is null || urlPath.Length < 4 || urlPath[0] != '/' || !IsDrivePath(urlPath[1..]))
            return null;
        return LocalPath(urlPath[1..]) is { } path ? new HudLinkAction.Reveal(path) : null;
    }

    private static bool IsDrivePath(string path) =>
        path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '/' or '\\';

    private static string? LocalPath(string path)
    {
        if (path.Length > 32767 || path.Any(char.IsControl) || path.IndexOfAny(['"', '<', '>', '|', '?', '*']) >= 0
            || path.IndexOf(':', 2) >= 0)
            return null;
        var parts = new List<string>();
        foreach (var part in path[3..].Replace('/', '\\').Split('\\', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == ".")
                continue;
            if (part == "..")
            {
                if (parts.Count > 0)
                    parts.RemoveAt(parts.Count - 1);
                continue;
            }
            if (part.EndsWith(' ') || part.EndsWith('.') || IsDeviceName(part))
                return null;
            parts.Add(part);
        }
        return path[..2] + "\\" + string.Join("\\", parts);
    }

    internal static bool IsDeviceName(string part)
    {
        var name = part.Split('.')[0].TrimEnd(' ').ToUpperInvariant();
        return name is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$"
            || (name.Length == 4 && (name.StartsWith("COM", StringComparison.Ordinal) || name.StartsWith("LPT", StringComparison.Ordinal))
                && name[3] is >= '1' and <= '9' or '\u00B9' or '\u00B2' or '\u00B3');
    }

    private static IReadOnlySet<string> HostNames(IEnumerable<string> names)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in names)
        {
            var name = raw.ToLowerInvariant();
            if (name.EndsWith('.'))
                name = name[..^1];
            if (name.Length == 0)
                continue;
            result.Add(name);
            if (name.EndsWith(".local", StringComparison.Ordinal) && name.Length > 6)
                result.Add(name[..^6]);
        }
        return result;
    }

    private static bool ValidEscapes(string target)
    {
        for (var i = 0; i < target.Length; i++)
        {
            if (target[i] != '%')
                continue;
            if (i + 2 >= target.Length || !Uri.IsHexDigit(target[i + 1]) || !Uri.IsHexDigit(target[i + 2]))
                return false;
            i += 2;
        }
        return true;
    }
}
