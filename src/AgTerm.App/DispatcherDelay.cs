using Microsoft.UI.Dispatching;

namespace AgTerm.App;

internal static class DispatcherDelay
{
    private static readonly TimeSpan Delay = TimeSpan.FromMilliseconds(100);

    /// <summary>Runs the action once on the queue's thread after a short delay, unless the window is closed by then.</summary>
    public static void RunLater(DispatcherQueue queue, Func<bool> closed, Action action)
    {
        var timer = queue.CreateTimer();
        timer.Interval = Delay;
        timer.IsRepeating = false;
        timer.Tick += (_, _) =>
        {
            if (!closed())
                action();
        };
        timer.Start();
    }
}
