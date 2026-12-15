using AgTerm.Core.Model;
using AgTerm.Core.Protocol;

namespace AgTerm.Xterm;

/// <summary>
/// The WebView2 profile a page's web view runs in. A page gets an InPrivate profile of its own, so it
/// shares no cookies or storage with another page and keeps none after it closes. A --persistent URL
/// page instead runs in the one saved profile the persistent browser store names (upstream
/// WKWebsiteDataStore(forIdentifier:), 8bf81a57), shared by every such page.
/// </summary>
public sealed record HtmlPageProfile(string Name, bool InPrivate)
{
    /// <summary>The saved profile's name for a store id; the clearer empties the same one.</summary>
    public static string PersistentName(Guid store) => $"agterm-browser-{store:N}";

    /// <summary>Throws when a persistent page has no store: it never falls back to memory, so a login
    /// the user expects to keep is not silently lost.</summary>
    public static HtmlPageProfile For(HtmlOverlay overlay, Guid? persistentStore)
    {
        if (!overlay.Persistent || overlay.Source is not HtmlSource.Url)
            return new HtmlPageProfile($"agterm-page-{overlay.Id:N}", InPrivate: true);
        return persistentStore is { } store
            ? new HtmlPageProfile(PersistentName(store), InPrivate: false)
            : throw new InvalidOperationException(OverlayHtmlError.PersistentUnavailable);
    }
}
