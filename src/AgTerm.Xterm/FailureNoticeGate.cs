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

    // failures of terminals not started yet, oldest first; the banner shows the last one. Empty while
    // the banner shows anything else.
    private readonly List<LiveFailureNotice> _unstarted = [];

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
        {
            _unstarted.RemoveAll(n => n.Terminal == terminal);
            _unstarted.Add(notice);
        }
        else
        {
            _unstarted.Clear();
        }
        return true;
    }

    /// <summary>A terminal started. True when the banner shows this terminal's failure: the caller then
    /// shows <paramref name="remaining"/>, the newest failure of a terminal still not started, or closes
    /// the banner when it is null.</summary>
    public bool Started(LiveTerminalKey terminal, out LiveFailureNotice? remaining) =>
        Drop(n => n.Terminal == terminal, out remaining);

    /// <summary>The window's sessions now. Failures of the other sessions, closed or moved away, are
    /// dropped; true and <paramref name="remaining"/> as for <see cref="Started"/> when the banner showed
    /// one of them.</summary>
    public bool KeepSessions(IReadOnlyCollection<Guid> sessions, out LiveFailureNotice? remaining)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        return Drop(n => !sessions.Contains(n.Terminal!.Value.SessionId), out remaining);
    }

    private bool Drop(Predicate<LiveFailureNotice> match, out LiveFailureNotice? remaining)
    {
        remaining = null;
        if (_unstarted.Count == 0) return false;
        var shown = _unstarted[^1];
        if (_unstarted.RemoveAll(match) == 0 || (_unstarted.Count > 0 && ReferenceEquals(_unstarted[^1], shown)))
            return false;
        remaining = _unstarted.Count > 0 ? _unstarted[^1] : null;
        return true;
    }

    /// <summary>The banner closed, by the user or by the window.</summary>
    public void Dismissed() => _unstarted.Clear();
}
