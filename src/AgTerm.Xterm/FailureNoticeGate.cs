namespace AgTerm.Xterm;

/// <summary>
/// Decides which failure notices reach the window's single error banner, and when the banner is no
/// longer true.
///
/// The banner holds one notice, so the newest replaces the last. That is right for unrelated
/// failures, and wrong right after the renderer dies: every session then fails to spawn and the
/// last of them would bury the one notice that explains why. Once a fatal notice is shown, later
/// notices are dropped.
///
/// On a slow start a terminal can time out and start on a later try. A banner that shows only
/// failures of terminals closes once each of them has started.
///
/// UI-thread confined, like the banner it guards (ShowFailure runs on the dispatcher).
/// </summary>
public sealed class FailureNoticeGate
{
    private bool _fatalShown;

    // the terminals whose failures the banner shows; empty while it shows anything else
    private readonly HashSet<LiveTerminalKey> _unstarted = [];

    public void Reset()
    {
        _fatalShown = false;
        _unstarted.Clear();
    }

    /// <summary>
    /// Whether to put this notice on the banner. Pass fatal: true for a notice that leaves the
    /// window unusable — it claims the banner and nothing displaces it.
    /// </summary>
    public bool ShouldShow(LiveFailureNotice notice, bool fatal = false)
    {
        ArgumentNullException.ThrowIfNull(notice);

        // Already explaining a dead window. Every later notice is a consequence of it, including a
        // repeat of the fatal notice itself: WebView2 can raise ProcessFailed more than once.
        if (_fatalShown) return false;

        _fatalShown = fatal;
        if (notice.Terminal is { } terminal && !fatal)
            _unstarted.Add(terminal);
        else
            _unstarted.Clear();
        return true;
    }

    /// <summary>A terminal started. True when the banner showed only failures of terminals and this
    /// was the last of them to start: the caller closes the banner.</summary>
    public bool Started(LiveTerminalKey terminal) => _unstarted.Remove(terminal) && _unstarted.Count == 0;

    /// <summary>The banner closed, by the user or by the window.</summary>
    public void Dismissed() => _unstarted.Clear();
}
