namespace AgTerm.Xterm;

/// <summary>The clicked items still running, per menu. A dismissed menu leaves the focus to an item of
/// its own that is still running, since the item focuses its target when it is done.</summary>
public sealed class MenuItemRuns<TMenu> where TMenu : notnull
{
    private readonly Dictionary<TMenu, int> _running = [];

    public bool AnyRunning(TMenu menu) => _running.ContainsKey(menu);

    public async Task RunAsync(TMenu menu, Func<Task> item)
    {
        _running[menu] = _running.GetValueOrDefault(menu) + 1;
        try
        {
            await item();
        }
        finally
        {
            if (--_running[menu] == 0)
                _running.Remove(menu);
        }
    }
}
