using AgTerm.Core.Input;
using Microsoft.UI.Dispatching;

namespace AgTerm.App;

/// <summary>Ticks the layout lock on the UI thread. A window that takes the keyboard shows its own layout for about
/// 50 ms before it takes over the common one, so the interval is twice that.</summary>
internal sealed class LayoutLockTimer : ILayoutLockTimer
{
    private readonly DispatcherQueueTimer _timer;

    public LayoutLockTimer(DispatcherQueue queue, Action tick)
    {
        _timer = queue.CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(100);
        _timer.Tick += (_, _) => tick();
    }

    public void Restart()
    {
        _timer.Stop();
        _timer.Start();
    }

    public void Stop() => _timer.Stop();
}
