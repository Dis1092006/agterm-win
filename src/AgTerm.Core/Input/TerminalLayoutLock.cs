namespace AgTerm.Core.Input;

/// <summary>Whose window gets the keys now.</summary>
public enum KeyboardHolder { None, App, Other }

/// <summary>The keyboard layout as the lock sees it. A profile is the value from <see cref="ActiveLayout.Profile"/>.</summary>
public interface ITerminalLayoutSystem
{
    KeyboardHolder Holder();

    /// <summary>The installed profile for a layout id from the setting. Null: not installed.</summary>
    string? Profile(string layoutId);

    string Current();

    /// <summary>Asks for a layout in the window that has the keyboard. <see cref="Current"/> read right after shows
    /// whether a window of the app took it.</summary>
    void Switch(string profile);
}

public interface ILayoutLockTimer
{
    /// <summary>Starts a full interval from now; after it the lock ticks at every interval until <see cref="Stop"/>.</summary>
    void Restart();

    void Stop();
}

/// <summary>
/// Holds one keyboard layout while a terminal has the keyboard (the terminalInputSource setting) and returns the
/// earlier one when the keyboard goes elsewhere.
/// A window that takes the keyboard shows its old layout for a moment and only then takes over the common one, so a
/// layout read or requested right at the focus change is wrong. The lock therefore acts one interval after the last
/// focus event. While it holds a layout it keeps ticking, to see a manual switch, which reports no event.
/// </summary>
public sealed class TerminalLayoutLock(ITerminalLayoutSystem system, Func<bool> terminalFocused, ILayoutLockTimer timer)
{
    private readonly InputSourceLock _lock = new();
    private string? _target;

    /// <summary>The layout id from the setting; null turns the lock off.</summary>
    public void SetTarget(string? layoutId)
    {
        if (layoutId == _target) return;
        _target = layoutId;
        RequestRefresh();
    }

    /// <summary>Call on every change of the keyboard focus.</summary>
    public void RequestRefresh()
    {
        if (_target is null && _lock.Baseline is null) timer.Stop();
        else timer.Restart();
    }

    public void Tick()
    {
        var holder = system.Holder();
        if (holder == KeyboardHolder.None) return;
        var focused = holder == KeyboardHolder.App && terminalFocused();
        var profile = focused && _target is not null ? system.Profile(_target) : null;
        if (_lock.Reconcile(focused, profile, system.Current()) is { } wanted)
        {
            system.Switch(wanted);
            if (profile is not null && system.Current() != profile) _lock.SelectionFailed();
        }
        if (_lock.Baseline is null) timer.Stop();
    }

    /// <summary>For the end of the app: restores the earlier layout at once.</summary>
    public void Stop()
    {
        _target = null;
        timer.Stop();
        if (_lock.Release(system.Current()) is { } earlier) system.Switch(earlier);
    }
}
