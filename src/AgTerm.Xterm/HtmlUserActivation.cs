namespace AgTerm.Xterm;

/// <summary>
/// Tells the user's main-frame navigations from the app's. WebView2 counts a navigation started
/// through its API as user initiated, and a redirect keeps the flag of the navigation it continues.
/// Upstream counts only a clicked link (WebKit's linkActivated), so the app's own loads, and their
/// redirects, are not the user's.
/// </summary>
public sealed class HtmlUserActivation
{
    private bool _appStarted;
    private bool _appLoad;

    /// <summary>The app asks the view to load, reload or step its history.</summary>
    public void AppStarts() => _appStarted = true;

    /// <summary>A load that stays within the document starts no navigation; the view reports the
    /// new address instead.</summary>
    public void PageChanged() => _appStarted = false;

    public bool MainFrame(bool userInitiated, bool redirected)
    {
        if (!redirected)
        {
            _appLoad = _appStarted;
            _appStarted = false;
        }
        return userInitiated && !_appLoad;
    }
}
