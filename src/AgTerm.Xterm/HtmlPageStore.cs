using AgTerm.Core.Model;

namespace AgTerm.Xterm;

/// <summary>Where a page's web view reports its load state and the page it shows.</summary>
public interface IHtmlPageStore
{
    void SetLoadState(Guid id, HtmlLoadState state, string? error);

    void SetPage(Guid id, HtmlPageInfo? info);

    /// <summary>Closes the overlay showing the page, as its close button does; nothing when no slot shows it.</summary>
    void Close(Guid id);

    /// <summary>The session and the pane (null for the session-wide slot) whose slot shows the page now, or
    /// null when none does.</summary>
    Task<(Guid Session, OverlayPane? Pane)?> SlotAsync(Guid id);
}

/// <summary>Writes into a store the caller already holds.</summary>
public sealed class DirectHtmlPageStore(AppStore store) : IHtmlPageStore
{
    public void SetLoadState(Guid id, HtmlLoadState state, string? error) => store.SetHtmlLoadState(id, state, error);

    public void SetPage(Guid id, HtmlPageInfo? info) => store.SetHtmlPage(id, info);

    public void Close(Guid id) => store.CloseHtmlOverlay(id);

    public Task<(Guid Session, OverlayPane? Pane)?> SlotAsync(Guid id) => Task.FromResult(Slot(store, id));

    internal static (Guid Session, OverlayPane? Pane)? Slot(AppStore store, Guid id) =>
        store.HtmlOverlaySlot(id) is { } slot ? (slot.Session.Id, slot.Pane) : null;
}

/// <summary>
/// Writes into the live store through its coordinator, off the UI thread. Each mutation of the
/// coordinator runs as its own task, so the writes are chained here to land in the order the page
/// made them: a page that loads and then fails must not end up loaded.
/// </summary>
public sealed class LiveHtmlPageStore(ILiveStoreCoordinator coordinator, Action<string>? log = null) : IHtmlPageStore
{
    private readonly Lock _gate = new();
    private Task _tail = Task.CompletedTask;

    /// <summary>Completes once every write made so far has landed or failed.</summary>
    internal Task Flushed
    {
        get
        {
            lock (_gate) return _tail;
        }
    }

    public void SetLoadState(Guid id, HtmlLoadState state, string? error) =>
        Enqueue(store => store.SetHtmlLoadState(id, state, error));

    public void SetPage(Guid id, HtmlPageInfo? info) => Enqueue(store => store.SetHtmlPage(id, info));

    public void Close(Guid id) => Enqueue(store => store.CloseHtmlOverlay(id));

    // after the writes made so far, so a page that just moved is read where it went
    public async Task<(Guid Session, OverlayPane? Pane)?> SlotAsync(Guid id)
    {
        await Flushed.ConfigureAwait(false);
        return await coordinator.ReadAsync(store => DirectHtmlPageStore.Slot(store, id)).ConfigureAwait(false);
    }

    private void Enqueue(Action<AppStore> mutate)
    {
        lock (_gate)
        {
            _tail = _tail.ContinueWith(_ => Write(mutate), CancellationToken.None,
                                       TaskContinuationOptions.None, TaskScheduler.Default).Unwrap();
        }
    }

    private async Task Write(Action<AppStore> mutate)
    {
        try
        {
            await coordinator.MutateAsync(mutate).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            log?.Invoke("html page report failed: " + e.Message);
        }
    }
}
