namespace AgTerm.App;

/// <summary>Decides when a window shows its title bar. The WinUI TitleBar control reads the width of the caption
/// buttons when its template is applied, in its first layout, and throws on a minimized window: a window minimized
/// right after it opened ended the app. So the title bar starts collapsed, and <paramref name="setVisible"/> and
/// <paramref name="firstLayout"/> run in one call, once it is loaded and the window is not minimized.</summary>
internal sealed class TitleBarReveal(Func<bool> isMinimized, Action<bool> setVisible, Action firstLayout)
{
    private bool _loaded;
    private bool _fullscreen;
    private bool _laidOut;

    public void Loaded()
    {
        _loaded = true;
        Update();
    }

    public void WindowChanged()
    {
        if (!_laidOut)
            Update();
    }

    public void SetFullscreen(bool fullscreen)
    {
        _fullscreen = fullscreen;
        if (fullscreen)
            setVisible(false);
        else
            Update();
    }

    private void Update()
    {
        if (_fullscreen || (!_laidOut && (!_loaded || isMinimized())))
            return;
        setVisible(true);
        if (_laidOut)
            return;
        _laidOut = true;
        firstLayout();
    }
}
