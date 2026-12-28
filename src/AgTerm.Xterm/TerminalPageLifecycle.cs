namespace AgTerm.Xterm;

/// <summary>Bounds page readiness and replaces a failed attempt only when Reload is requested. A page that
/// becomes ready after its budget still becomes the current one, unless a reload replaced it.</summary>
public sealed class TerminalPageLifecycle<T>
{
    private readonly Func<Task<T>> _boot;
    private readonly TimeSpan _readyBudget;
    private readonly Action<Exception> _failed;
    private readonly Action? _recovered;
    private Task<T> _current;
    private int _attempt;

    public TerminalPageLifecycle(
        Func<Task<T>> boot, TimeSpan readyBudget, Action<Exception> failed, Action? recovered = null)
    {
        _boot = boot ?? throw new ArgumentNullException(nameof(boot));
        _failed = failed ?? throw new ArgumentNullException(nameof(failed));
        _recovered = recovered;
        if (readyBudget <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(readyBudget));
        _readyBudget = readyBudget;
        _current = RunAsync(++_attempt);
    }

    public Task<T> Current => _current;

    public Task<T> ReloadAsync()
    {
        _current = RunAsync(++_attempt);
        return _current;
    }

    private async Task<T> RunAsync(int attempt)
    {
        Task<T>? boot = null;
        try
        {
            boot = _boot();
            return await boot.WaitAsync(_readyBudget);
        }
        catch (Exception ex)
        {
            if (attempt == _attempt)
                _failed(ex);
            if (ex is TimeoutException && boot is not null)
                _ = AdoptLatePageAsync(boot, attempt);
            throw;
        }
    }

    private async Task AdoptLatePageAsync(Task<T> boot, int attempt)
    {
        try
        {
            await boot;
        }
        catch (Exception)
        {
            // the timeout is already on screen, with the Reload button this failure needs too
            return;
        }

        if (attempt != _attempt)
            return;
        _current = boot;
        _recovered?.Invoke();
    }
}
