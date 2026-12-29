using System.Threading;
using System.Threading.Tasks;
using AgTerm.ControlServer;

namespace AgTerm.Xterm;

/// <param name="paneToken">The token the pane will have, when the request already names one.</param>
public sealed class PendingTerminalSurface(string? paneToken = null) : IHeadlessSurface
{
    private readonly CancellationTokenSource _reservationCts = new();
    private readonly TaskCompletionSource<IHeadlessSurface?> _ready =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _torndown;
    private Action? _unopened;

    public string? PaneToken => paneToken;

    public CancellationToken ReservationToken => _reservationCts.Token;

    public Task<IHeadlessSurface?> Ready => _ready.Task;

    public bool Inject(string text) => false;

    public string? ReadScreenText(bool all, int? lines) => null;

    public string? SelectedText => null;

    public bool IsRealized => false;

    public void SelectAll()
    {
    }

    public bool Paste() => false;

    public bool PerformBindingAction(string action) => false;

    public void PromoteToPrimaryPane()
    {
    }

    public void Teardown()
    {
        if (Interlocked.Exchange(ref _torndown, 1) != 0)
        {
            return;
        }

        _reservationCts.Cancel();
        // Do not dispose here: an unscoped operation may be scheduled but not yet have linked this
        // token. CancellationToken.Register fails after its source is disposed.
        _ready.TrySetResult(null);
    }

    /// <summary>Gives back what the request took from the session. Runs once, under the host lock.</summary>
    internal Action? Unopened { init => _unopened = value; }

    internal void ReturnLaunchState() => Interlocked.Exchange(ref _unopened, null)?.Invoke();

    internal void Settle(IHeadlessSurface? surface)
    {
        _ready.TrySetResult(surface);
    }
}