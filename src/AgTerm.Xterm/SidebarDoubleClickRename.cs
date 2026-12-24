namespace AgTerm.Xterm;

/// <summary>
/// Holds a double-click rename until the mouse button is up. The double tap can arrive on the second press,
/// and the row takes focus on the release: a name box opened before that would lose focus and close.
/// </summary>
public sealed class SidebarDoubleClickRename
{
    private bool _down;
    private Guid? _pending;

    public void Pressed()
    {
        _down = true;
        _pending = null;
    }

    /// <summary>The row to rename now, or null while the button is still down.</summary>
    public Guid? DoubleTapped(Guid row)
    {
        if (!_down) return row;
        _pending = row;
        return null;
    }

    /// <summary>The row to rename now that the button is up, if a double tap asked for one.</summary>
    public Guid? Released()
    {
        var row = _pending;
        Canceled();
        return row;
    }

    public void Canceled()
    {
        _down = false;
        _pending = null;
    }
}
