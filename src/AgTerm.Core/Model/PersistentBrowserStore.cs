using AgTerm.Core.Protocol;

namespace AgTerm.Core.Model;

/// <summary>
/// The one saved browser store every --persistent URL page of the app shares (the store side of
/// upstream HtmlOverlayRegistry, 8bf81a57). It says whether a page can open on it and empties it for
/// browser.clear. Thread-safe: every window's control thread asks it.
/// </summary>
public sealed class PersistentBrowserStore(BrowserProfile? profile, Func<Guid, Task> clearData)
{
    private readonly Lock _gate = new();
    private Guid? _identifier;
    // a page opened while the store is being emptied would write its login into it
    private bool _clearing;

    /// <summary>Counts the persistent pages open in every window, soft-closed sessions included. The
    /// owner sets it; it is called outside this store's lock.</summary>
    public Func<int> OpenPages { get; set; } = () => 0;

    /// <summary>The profile id once an open has used the store; the page view names its browser
    /// profile with it.</summary>
    public Guid? Identifier
    {
        get { lock (_gate) return _identifier; }
    }

    /// <summary>Creates the profile on first use and says why the store cannot be used; null when it
    /// can. A page is refused before it is accepted, so the caller hears the reason.</summary>
    public string? Failure()
    {
        lock (_gate)
        {
            if (_clearing) return BrowserClearError.Clearing;
            if (_identifier is not null) return null;
            if (profile is null) return OverlayHtmlError.PersistentUnavailable;
            try
            {
                _identifier = profile.Identifier();
                return null;
            }
            catch (Exception ex) when (ex is BrowserProfile.Failure or IOException or UnauthorizedAccessException)
            {
                return ex.Message;
            }
        }
    }

    /// <summary>
    /// Removes everything the store holds and says why it could not; null when it did. A profile never
    /// created has nothing to remove and is not created. An open persistent page refuses it, a
    /// soft-closed one included: its login lives in memory and would be written back.
    /// </summary>
    public async Task<string?> ClearAsync()
    {
        lock (_gate)
        {
            if (_clearing) return BrowserClearError.Clearing;
            _clearing = true;
        }
        try
        {
            var open = OpenPages();
            if (open > 0) return BrowserClearError.PagesOpen(open);
            if (profile is null) return OverlayHtmlError.PersistentUnavailable;
            Guid? id;
            try
            {
                id = profile.ExistingIdentifier();
            }
            catch (BrowserProfile.Failure failure)
            {
                return failure.Message;
            }
            if (id is null) return null;
            lock (_gate) _identifier = id;
            await clearData(id.Value);
            return null;
        }
        finally
        {
            lock (_gate) _clearing = false;
        }
    }
}
