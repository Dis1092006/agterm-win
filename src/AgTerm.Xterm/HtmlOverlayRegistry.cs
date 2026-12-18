using AgTerm.Core.Model;

namespace AgTerm.Xterm;

/// <summary>
/// Owns the web view of every page open in one store's slots, keyed by the page's id, so a page
/// survives session switches and the undoable close (upstream HtmlOverlayRegistry). It drops a page
/// only when the store releases it: the owner wires the store's release to Release. All members run on
/// the UI thread.
/// </summary>
public sealed class HtmlOverlayRegistry
{
    private readonly IHtmlPageStore _pageStore;
    private readonly IHtmlBrowser _browser;
    private readonly Func<string?, HtmlOverlayTheme> _theme;
    // a page is here from the moment it is asked for, while its web view is still being made
    private readonly Dictionary<Guid, Task<HtmlOverlayPage>> _realizing = [];
    private readonly Dictionary<Guid, HtmlOverlayPage> _pages = [];

    /// <param name="theme">The terminal theme as a page's default style, given the overlay's own
    /// background color.</param>
    /// <param name="readImage">Reads a picture off the UI thread; HtmlOverlayPage.ReadImage without one.</param>
    /// <param name="readMarkdown">Reads a markdown file off the UI thread; HtmlOverlayPage.ReadMarkdown without one.</param>
    public HtmlOverlayRegistry(IHtmlPageStore pageStore, IHtmlBrowser browser, Func<string?, HtmlOverlayTheme> theme,
                               Func<string, Task<(ImageProbe? Probe, string? Failure)>>? readImage = null,
                               Func<string, Task<(MarkdownProbe? Probe, string? Failure)>>? readMarkdown = null)
    {
        _pageStore = pageStore;
        _browser = browser;
        _theme = theme;
        _readImage = readImage ?? HtmlOverlayPage.ReadImage;
        _readMarkdown = readMarkdown ?? HtmlOverlayPage.ReadMarkdown;
    }

    private readonly Func<string, Task<(ImageProbe? Probe, string? Failure)>> _readImage;
    private readonly Func<string, Task<(MarkdownProbe? Probe, string? Failure)>> _readMarkdown;

    /// <summary>The window and the dispatch the pages' requests run through; the owner sets them.</summary>
    public HtmlBridgeContext Bridge { get; } = new();

    /// <summary>The live page for overlay, making its web view and loading it on first use. A page
    /// released before its web view arrives comes back closed.</summary>
    public Task<HtmlOverlayPage> RealizeAsync(HtmlOverlay overlay, Func<Task<IHtmlPageView>> createView,
                                              string? backgroundColor = null)
    {
        if (_realizing.TryGetValue(overlay.Id, out var known)) return known;
        var done = new TaskCompletionSource<HtmlOverlayPage>();
        _realizing[overlay.Id] = done.Task;
        _ = CreateAsync(overlay, createView, backgroundColor, done);
        return done.Task;
    }

    private async Task CreateAsync(HtmlOverlay overlay, Func<Task<IHtmlPageView>> createView, string? backgroundColor,
                                   TaskCompletionSource<HtmlOverlayPage> done)
    {
        try
        {
            var view = await createView();
            var page = new HtmlOverlayPage(overlay, _pageStore, view, _browser, _theme(backgroundColor), backgroundColor,
                                           Zoom, _readImage, _readMarkdown, Bridge);
            if (!_realizing.TryGetValue(overlay.Id, out var current) || current != done.Task)
            {
                page.Close();
                done.SetResult(page);
                return;
            }
            _pages[overlay.Id] = page;
            await page.StartAsync();
            done.SetResult(page);
        }
        catch (Exception e)
        {
            if (_realizing.TryGetValue(overlay.Id, out var current) && current == done.Task)
            {
                _realizing.Remove(overlay.Id);
                _pages.Remove(overlay.Id);
            }
            done.SetException(e);
        }
    }

    public HtmlOverlayPage? Existing(Guid id) => _pages.GetValueOrDefault(id);

    public void Release(Guid id)
    {
        _realizing.Remove(id);
        if (_pages.Remove(id, out var page)) page.Close();
    }

    /// <summary>Runs a history or hand-off action for the control API and the toolbar.</summary>
    public string? Navigate(Guid id, HtmlNavigation navigation) =>
        _pages.TryGetValue(id, out var page) ? page.Navigate(navigation) : Core.Protocol.OverlayHtmlError.NotRealized;

    /// <summary>The strip's Copy Link; it has no control command, as upstream: the socket never writes
    /// the clipboard, and a script reads the page from the tree.</summary>
    public void CopyLink(Guid id)
    {
        if (_pages.TryGetValue(id, out var page)) page.CopyLink();
    }

    /// <summary>Asks the store for a reload of the session's page, then reloads a page already shown
    /// at once, even with no host to push the new revision.</summary>
    public HtmlOverlayCommandFailure? Reload(AppStore store, Guid sessionId, HtmlReloadTarget target)
    {
        if (store.ReloadHtmlOverlay(sessionId, pane: null, target) is { } failure) return failure;
        if (store.SessionWithId(sessionId)?.HtmlOverlay is { } overlay) Apply(overlay);
        return null;
    }

    /// <summary>Gives a live page the model's latest value; it reloads when the revision moved. The
    /// live app passes a copy, since the store changes its own off the UI thread.</summary>
    public void Apply(HtmlOverlay overlay) => Existing(overlay.Id)?.Apply(overlay);

    /// <summary>The page zoom every page shows (upstream #670); 1 is actual size.</summary>
    public double Zoom { get; private set; } = 1;

    /// <summary>Takes a new page zoom and gives it to every page, which keeps its state.</summary>
    public async Task SetZoomAsync(double zoom)
    {
        if (zoom == Zoom) return;
        Zoom = zoom;
        foreach (var page in _pages.Values.ToList())
            await page.ApplyZoomAsync(zoom);
    }

    /// <summary>Gives every page the current theme.</summary>
    public async Task RefreshThemesAsync()
    {
        foreach (var page in _pages.Values.ToList())
            await page.ApplyThemeAsync(_theme(page.BackgroundColor));
    }
}
