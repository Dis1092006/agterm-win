using System.Diagnostics;
using AgTerm.Core.Model;

namespace AgTerm.Xterm;

public sealed class TerminalLinkOpener
{
    private const int DrivePrefixLength = 3;
    private const int HomePrefixLength = 2;

    private readonly Action<ProcessStartInfo> _start;
    private readonly Func<string, bool> _exists;
    private readonly string _home;

    public TerminalLinkOpener(Action<ProcessStartInfo>? start = null, Func<string, bool>? exists = null, string? home = null)
    {
        _start = start ?? (info => Process.Start(info)?.Dispose());
        _exists = exists ?? (path => File.Exists(path) || Directory.Exists(path));
        _home = home ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    }

    public LiveFailureNotice? Open(string target, bool allowPathFallback = false, string? cwd = null) =>
        OpenAsync(target, allowPathFallback, cwd: cwd).GetAwaiter().GetResult();

    /// <summary>Opens a terminal link. A picture path that exists goes to showImage first, and a markdown
    /// path to showMarkdown; either is revealed only when it says false (upstream LinkOpener.image, #844,
    /// and LinkOpener.markdown, #866). An http or https link goes to showUrl first, and opens in the browser
    /// only when it says false (upstream LinkOpener.overlay, #708). A relative path is joined to cwd, the
    /// clicked pane's directory, and opens nothing when no file is there (upstream LinkOpener.follow, #874).
    /// A path that starts with ~\ or ~/ is joined to the user profile and then opens as a drive path
    /// (upstream LinkPolicy.disposition, #844).</summary>
    public async Task<LiveFailureNotice?> OpenAsync(
        string target, bool allowPathFallback = false, Func<string, Task<bool>>? showImage = null,
        Func<string, Task<bool>>? showMarkdown = null, Func<string, Task<bool>>? showUrl = null, string? cwd = null)
    {
        if (LinkPolicy.IsRelativeSpelling(target))
        {
            var shortest = target.IndexOfAny(['\\', '/']) + 2;
            await OpenLocalAsync(target, allowPathFallback, shortest,
                prefix => LinkPolicy.RelativePath(prefix, cwd), showImage, showMarkdown).ConfigureAwait(false);
            return null;
        }

        if (LinkPolicy.HomePath(target, _home) is not null)
        {
            var homeOutcome = await OpenLocalAsync(target, allowPathFallback, HomePrefixLength,
                prefix => LinkPolicy.HomePath(prefix, _home), showImage, showMarkdown).ConfigureAwait(false);
            return homeOutcome == LocalOutcome.Missing ? PathNotFound(target) : null;
        }

        if (LinkPolicy.ActionFor(target) is HudLinkAction.Open open)
        {
            if (showUrl is not null && HtmlSource.WebUrl(open.Url) is not null
                && await showUrl(open.Url).ConfigureAwait(false))
                return null;
            _start(new ProcessStartInfo(open.Url) { UseShellExecute = true });
            return null;
        }

        var tryPrefixes = allowPathFallback && target.Length >= DrivePrefixLength
            && char.IsAsciiLetter(target[0]) && target[1] == ':' && target[2] is '/' or '\\';
        var outcome = await OpenLocalAsync(target, tryPrefixes, DrivePrefixLength, prefix => prefix,
            showImage, showMarkdown).ConfigureAwait(false);
        return outcome == LocalOutcome.Missing ? PathNotFound(target) : null;
    }

    private static LiveFailureNotice PathNotFound(string target) => new("Path not found", $"Path not found: {target}");

    private enum LocalOutcome { Opened, Missing, Rejected }

    /// <summary>Tries text, then with tryPrefixes each shorter prefix that ends before a space, never
    /// shorter than shortest; pathFor maps a prefix to the path to validate, or null.</summary>
    private async Task<LocalOutcome> OpenLocalAsync(
        string text, bool tryPrefixes, int shortest, Func<string, string?> pathFor,
        Func<string, Task<bool>>? showImage, Func<string, Task<bool>>? showMarkdown)
    {
        var outcome = LocalOutcome.Rejected;
        var end = tryPrefixes ? TrimFallbackEnd(text, text.Length, shortest) : text.Length;
        while (end >= shortest)
        {
            if (pathFor(text[..end]) is { } candidate && LinkPolicy.ActionFor(candidate) is HudLinkAction.Reveal reveal)
            {
                outcome = LocalOutcome.Missing;
                if (_exists(reveal.Path))
                {
                    await ShowOrRevealAsync(reveal.Path, showImage, showMarkdown).ConfigureAwait(false);
                    return LocalOutcome.Opened;
                }
            }
            if (!tryPrefixes)
                break;
            end--;
            while (end >= shortest && !char.IsWhiteSpace(text[end]))
                end--;
            while (end >= shortest && char.IsWhiteSpace(text[end - 1]))
                end--;
            end = TrimFallbackEnd(text, end, shortest);
        }
        return outcome;
    }

    private async Task ShowOrRevealAsync(
        string path, Func<string, Task<bool>>? showImage, Func<string, Task<bool>>? showMarkdown)
    {
        if (showImage is not null && LinkPolicy.IsImagePath(path) && await showImage(path).ConfigureAwait(false))
            return;
        if (showMarkdown is not null && LinkPolicy.IsMarkdownPath(path) && await showMarkdown(path).ConfigureAwait(false))
            return;
        _start(WindowsExplorer.StartInfo(HudLinkPolicy.ExplorerSelectArguments(path)));
    }

    private static int TrimFallbackEnd(string target, int end, int shortest)
    {
        int openParens = 0, closeParens = 0, openBrackets = 0, closeBrackets = 0;
        for (var i = 0; i < end; i++)
        {
            switch (target[i])
            {
                case '(': openParens++; break;
                case ')': closeParens++; break;
                case '[': openBrackets++; break;
                case ']': closeBrackets++; break;
            }
        }
        while (end > shortest)
        {
            var last = target[end - 1];
            if (char.IsWhiteSpace(last) || last is ',' or '.' or ';' or '!' or '?')
            {
                end--;
            }
            else if (last == ')' && closeParens > openParens)
            {
                closeParens--;
                end--;
            }
            else if (last == ']' && closeBrackets > openBrackets)
            {
                closeBrackets--;
                end--;
            }
            else
            {
                break;
            }
        }
        return end;
    }
}
