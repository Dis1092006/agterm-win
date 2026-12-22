using System.Runtime.InteropServices;
using System.Text;
using AgTerm.Core.Model;
using AgTerm.Core.Protocol;

namespace AgTerm.Xterm;

/// <summary>
/// One page in an overlay slot and its web view (upstream HtmlOverlayPage, c63e5158, file and web
/// sources, the picture source of #844 and the markdown source of #866). It loads the page, keeps navigation inside the grant or the web page's origin, and
/// reports load state, address,
/// title and history into the store by the page's id. It keeps its own copy of what it reported,
/// for the strip on the UI thread, which never reads the store.
/// </summary>
public sealed class HtmlOverlayPage
{
    private readonly IHtmlPageStore _store;
    private readonly IHtmlBrowser _browser;
    private HtmlOverlay _overlay;
    private HtmlOverlayTheme _theme;
    private int _appliedRevision;
    private Guid? _prompt;
    private Action? _dismissPrompt;
    // a declined prompt silences the page until real input reaches its view: script can click links
    // in a loop, but it cannot make real mouse or key events
    private bool _promptsSilenced;
    private bool _onScreen = true;
    // a main-frame load in flight, explicit or started by the page; it must end loaded or failed, so
    // a policy cancel of a page's own redirect reports failed rather than leaving the page loading
    private bool _loadPending;
    // a document this web content process still shows
    private bool _committed;
    // the app's own text load is the one data: navigation a page without a grant may make
    private bool _textLoadExpected;
    // the file the last allowed main-frame navigation went to, to name a missing file when it fails
    private string? _navigatedFile;
    // stays set while the session sits in an undoable close, where no slot is found to close, so a
    // restored page closes when it is shown again
    private bool _closeRequested;

    private double _zoom;

    private readonly HtmlBridgeContext _bridge;

    private readonly Func<string, Task<(ImageProbe? Probe, string? Failure)>> _readImage;
    private readonly Func<string, Task<(MarkdownProbe? Probe, string? Failure)>> _readMarkdown;
    // a picture or a markdown file is read off the UI thread; a result is applied only while this still
    // counts the load that started it, so a close or a newer reload drops a slow read's late result
    private int _textLoad;
    // the address of the app's own load of a markdown document, the one navigation to its host allowed
    private string? _servedLoadExpected;

    public HtmlOverlayPage(HtmlOverlay overlay, IHtmlPageStore store, IHtmlPageView view, IHtmlBrowser browser,
                           HtmlOverlayTheme theme, string? backgroundColor, double zoom = 1,
                           Func<string, Task<(ImageProbe? Probe, string? Failure)>>? readImage = null,
                           Func<string, Task<(MarkdownProbe? Probe, string? Failure)>>? readMarkdown = null,
                           HtmlBridgeContext? bridge = null)
    {
        _overlay = overlay;
        _bridge = bridge ?? new HtmlBridgeContext();
        _store = store;
        _browser = browser;
        _theme = theme;
        _zoom = zoom;
        _readImage = readImage ?? ReadImage;
        _readMarkdown = readMarkdown ?? ReadMarkdown;
        _appliedRevision = overlay.ReloadRevision;
        Id = overlay.Id;
        View = view;
        BackgroundColor = backgroundColor;
        view.NavigationStarting += OnNavigationStarting;
        view.ContentLoading += OnContentLoading;
        view.NavigationCompleted += OnNavigationCompleted;
        view.PageChanged += ReportPage;
        view.ProcessFailed += OnProcessFailed;
        view.UserInput += OnUserInput;
        view.CloseRequested += OnCloseRequested;
    }

    public Guid Id { get; }

    public IHtmlPageView View { get; }

    /// <summary>The overlay's own background, which replaces the theme's.</summary>
    public string? BackgroundColor { get; }

    public bool IsClosed { get; private set; }

    public HtmlLoadState LoadState { get; private set; } = HtmlLoadState.Loading;

    public string? LoadError { get; private set; }

    /// <summary>The page shown, its title and its history; null until the first commit.</summary>
    public HtmlPageInfo? Current { get; private set; }

    /// <summary>Raised when LoadState, LoadError or Current change.</summary>
    public event Action? Changed;

    /// <summary>The virtual host a page with a grant is served from. Each page has its own, so pages
    /// share no origin; .example never resolves on a network.</summary>
    public static string VirtualHost(Guid id) => $"agterm-page-{id:N}.example";

    /// <summary>The host a picture page's bytes are served from, apart from any folder grant.</summary>
    public static string ImageHost(Guid id) => $"agterm-image-{id:N}.example";

    /// <summary>Reads and checks a picture on the thread pool.</summary>
    public static Task<(ImageProbe? Probe, string? Failure)> ReadImage(string path) =>
        Task.Run(() => (ImageProbe.Load(path, out var failure), failure));

    /// <summary>The host a markdown page's document and pictures are served from.</summary>
    public static string MarkdownHost(Guid id) => $"agterm-markdown-{id:N}.example";

    /// <summary>Reads a markdown file and its pictures on the thread pool.</summary>
    public static Task<(MarkdownProbe? Probe, string? Failure)> ReadMarkdown(string path) =>
        Task.Run(() => (MarkdownProbe.Load(path, out var failure), failure));

    /// <summary>The picture or markdown read in flight, or a done task.</summary>
    public Task FileRead { get; private set; } = Task.CompletedTask;

    /// <summary>The markdown render in flight, or a done task.</summary>
    public Task Rendering { get; private set; } = Task.CompletedTask;

    private HtmlSource.File? FileSource => _overlay.Source as HtmlSource.File;

    private const string BlockedUrl = "about:blank#blocked";

    // a page without a grant, a picture and a markdown file are loaded from text or served: they cannot
    // navigate, so the file they came from is both the current page and what the user is looking at
    private bool TextLoaded => FileSource is { GrantRoot: null } || _overlay.Source is HtmlSource.Image or HtmlSource.Markdown;

    // a web page is styled against its own look: it gets the theme's variables, never its colors
    private bool Themed => FileSource is not null || _overlay.Source is HtmlSource.Markdown;

    // only a page its author wrote drives the control API; a markdown file comes from untrusted output
    private bool Bridged => FileSource is not null;

    /// <summary>Configures the view and loads the page.</summary>
    public async Task StartAsync()
    {
        View.Configure(_overlay.Javascript);
        if (FileSource?.GrantRoot is { } grant) View.MapVirtualHost(VirtualHost(Id), grant);
        await View.SetDocumentScriptAsync(DocumentScript());
        if (IsClosed) return;
        if (Bridged)
        {
            View.BridgeRequested += OnBridgeRequested;
            await View.StartBridgeAsync(HtmlPageBridgeScripts.Adapter,
                                        _overlay.Javascript ? HtmlPageBridgeScripts.Helper : null);
            if (IsClosed) return;
        }
        LoadOriginal();
    }

    // upstream handleBridgeRequest: every request is answered once. The page is found where it sits now,
    // so a request after a move acts from its new place, and a page out of its slot is refused before
    // anything runs.
    private async void OnBridgeRequested(HtmlBridgeMessage message)
    {
        try
        {
            var (result, error) = await AnswerAsync(message);
            message.Reply(result, error);
        }
        catch (Exception e)
        {
            message.Reply(null, e.Message);
        }
    }

    private async Task<(string? Result, string? Error)> AnswerAsync(HtmlBridgeMessage message)
    {
        if (!message.MainFrame) return (null, "requests from frames are refused");
        var slot = IsClosed ? null : await _store.SlotAsync(Id);
        if (slot is not { } place) return (null, "page closed");
        var body = Encoding.UTF8.GetBytes(message.Body);
        if (!IsJsonObject(body)) return (null, "invalid request");
        var built = HtmlBridge.Request(body, new HtmlBridgePage(_bridge.Window, place.Session, place.Pane));
        if (built.Request is not { } request) return (null, built.Error);
        if (_bridge.Dispatch is not { } dispatch) return (null, "control is unavailable");
        var response = await dispatch(request);
        if (!response.Ok) return (null, response.Error ?? "request failed");
        return (response.Result is { } value ? ControlJson.Serialize(value) : "{}", null);
    }

    private static bool IsJsonObject(byte[] json)
    {
        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(json);
            return document.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object;
        }
        catch (System.Text.Json.JsonException)
        {
            return false;
        }
    }

    // the theme, then the zoom, which at actual size adds nothing
    private string DocumentScript() =>
        _zoom == 1 ? _theme.Script(Themed) : _theme.Script(Themed) + "\n" + HtmlZoom.Script(_zoom);

    /// <summary>Takes the model's latest value and reloads when its revision moved.</summary>
    public void Apply(HtmlOverlay overlay)
    {
        _overlay = overlay;
        CloseIfRequested();
        if (IsClosed || overlay.ReloadRevision == _appliedRevision) return;
        _appliedRevision = overlay.ReloadRevision;
        // the store reset its own copy when it took the reload
        Mirror(HtmlLoadState.Loading, null, overlay.ReloadTarget == HtmlReloadTarget.Current ? Current : null);
        if (overlay.ReloadTarget == HtmlReloadTarget.Current) ReloadShown();
        else LoadOriginal();
    }

    public string? Navigate(HtmlNavigation navigation)
    {
        switch (navigation)
        {
            case HtmlNavigation.Back:
                if (!View.CanGoBack) return OverlayHtmlError.NoHistory(HtmlNavigation.Back);
                View.GoBack();
                break;
            case HtmlNavigation.Forward:
                if (!View.CanGoForward) return OverlayHtmlError.NoHistory(HtmlNavigation.Forward);
                View.GoForward();
                break;
            case HtmlNavigation.Browser:
                if (_overlay.Source is HtmlSource.Markdown) return OverlayHtmlError.MarkdownInOverlay;
                if (!_browser.Open(BrowserUrl())) return OverlayHtmlError.NoBrowser;
                break;
            case HtmlNavigation.Finder:
                if (FileSource is null) return OverlayHtmlError.FinderRequiresFile;
                _browser.Reveal(PageAddress());
                break;
        }
        return null;
    }

    /// <summary>Puts the address Open in Browser takes on the clipboard: a web address as the view or
    /// the user wrote it, a file as its file URL.</summary>
    public void CopyLink()
    {
        var url = BrowserUrl();
        _browser.Copy(url.IsFile ? url.AbsoluteUri : url.OriginalString);
    }

    /// <summary>Takes whether the page is shown; a page out of sight asks nothing, and its pending
    /// prompt goes with it.</summary>
    public void SetOnScreen(bool onScreen)
    {
        _onScreen = onScreen;
        if (!onScreen) EndPrompt();
        else CloseIfRequested();
    }

    // upstream #704: a page whose window.close() the web view accepted closes its overlay, as the close
    // button does
    private void OnCloseRequested()
    {
        _closeRequested = true;
        CloseIfRequested();
    }

    private void CloseIfRequested()
    {
        if (_closeRequested && !IsClosed) _store.Close(Id);
    }

    /// <summary>Gives later loads a changed theme and reloads what a file page shows; a web page keeps
    /// its state and takes the new variables at its next load. Nothing runs in the live document:
    /// script the app runs there counts as the user's input.</summary>
    public async Task ApplyThemeAsync(HtmlOverlayTheme theme)
    {
        if (IsClosed || theme.Equals(_theme)) return;
        _theme = theme;
        await View.SetDocumentScriptAsync(DocumentScript());
        if (IsClosed || !Themed) return;
        ReloadShown();
    }

    /// <summary>Gives later loads the page zoom and sets it on the document shown, keeping its state.
    /// The script runs through the dev tools protocol, which gives the page no user activation.</summary>
    public async Task ApplyZoomAsync(double zoom)
    {
        if (IsClosed || zoom == _zoom) return;
        _zoom = zoom;
        await View.SetDocumentScriptAsync(DocumentScript());
        if (IsClosed) return;
        await View.EvaluateAsync(HtmlZoom.Script(zoom));
    }

    public void Close()
    {
        if (IsClosed) return;
        IsClosed = true;
        _textLoad += 1;
        EndPrompt();
        View.NavigationStarting -= OnNavigationStarting;
        View.ContentLoading -= OnContentLoading;
        View.NavigationCompleted -= OnNavigationCompleted;
        View.PageChanged -= ReportPage;
        View.ProcessFailed -= OnProcessFailed;
        View.UserInput -= OnUserInput;
        View.CloseRequested -= OnCloseRequested;
        View.BridgeRequested -= OnBridgeRequested;
        View.Stop();
        View.Close();
    }

    private void ReloadShown()
    {
        // before a first commit the web view has nothing to reload, so the source is loaded again
        if (!TextLoaded && _committed)
        {
            _loadPending = true;
            View.Reload();
        }
        else
        {
            LoadOriginal();
        }
    }

    private void LoadOriginal()
    {
        _loadPending = true;
        _servedLoadExpected = null;
        if (_overlay.Source is HtmlSource.Url web)
        {
            _textLoadExpected = false;
            View.Navigate(web.Address.AbsoluteUri);
            return;
        }
        if (_overlay.Source is HtmlSource.Image image)
        {
            _textLoadExpected = false;
            FileRead = LoadImageAsync(image.Path);
            return;
        }
        if (_overlay.Source is HtmlSource.Markdown markdown)
        {
            _textLoadExpected = false;
            FileRead = LoadMarkdownAsync(markdown.Path);
            return;
        }
        var source = FileSource!;
        var path = source.Path;
        if (ReadFailure(path) is { } failure)
        {
            Fail(failure);
            return;
        }
        if (source.GrantRoot is { } grant)
        {
            _textLoadExpected = false;
            View.Navigate(PageUrl(grant, path));
            return;
        }
        try
        {
            var html = File.ReadAllText(path, Encoding.UTF8);
            _textLoadExpected = true;
            View.NavigateToString(html);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or COMException)
        {
            _textLoadExpected = false;
            Fail(e.Message);
        }
    }

    // the bytes are served from the page's own host rather than written into it as a data: URL, since
    // a web view takes at most 2 MB of text; each load asks a new address, so no cached copy is shown
    private async Task LoadImageAsync(string path)
    {
        var load = ++_textLoad;
        var (probe, failure) = await _readImage(path);
        if (IsClosed || load != _textLoad) return;
        if (probe is null)
        {
            Fail(failure ?? "unreadable image: " + path);
            return;
        }
        View.Serve(ImageHost(Id), new Dictionary<string, HtmlServedFile> { ["/image"] = new(probe.Bytes, probe.MimeType) });
        _textLoadExpected = true;
        View.NavigateToString(ImagePage.Html($"https://{ImageHost(Id)}/image?{load}"));
    }

    // upstream writes the document and its pictures as data: URIs into a text load; a web view takes at
    // most 2 MB of text, so here the document and each picture are served from the page's own host, and
    // the document's policy loads pictures from there alone
    private async Task LoadMarkdownAsync(string path)
    {
        var load = ++_textLoad;
        var (probe, failure) = await _readMarkdown(path);
        if (IsClosed || load != _textLoad) return;
        if (probe is null)
        {
            Fail(failure ?? "unreadable markdown file: " + path);
            return;
        }
        var uris = probe.Images.Files.Select((_, index) => $"/image/{index}").ToList();
        var html = MarkdownPage.Html(probe.Markdown, probe.Images.References, uris, MarkdownAssets.Style);
        var files = new Dictionary<string, HtmlServedFile> { ["/"] = new(Encoding.UTF8.GetBytes(html), "text/html; charset=utf-8") };
        for (var i = 0; i < uris.Count; i++)
            files[uris[i]] = new(probe.Images.Files[i].Bytes, probe.Images.Files[i].MimeType);
        View.Serve(MarkdownHost(Id), files);
        _servedLoadExpected = $"https://{MarkdownHost(Id)}/?{load}";
        View.Navigate(_servedLoadExpected);
    }

    // the renderer runs after the document loads, as upstream's end-of-document script does; the load
    // ends only once the page is drawn
    private async Task RenderMarkdownAsync()
    {
        var load = _textLoad;
        try
        {
            await View.EvaluateAsync(MarkdownAssets.Script);
        }
        catch (Exception e) when (e is COMException or InvalidOperationException)
        {
            if (!IsClosed && load == _textLoad) Fail("page load failed: " + e.Message);
            return;
        }
        if (IsClosed || load != _textLoad) return;
        _loadPending = false;
        SetLoadState(HtmlLoadState.Loaded, null);
        ReportPage();
    }

    private static string? ReadFailure(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return e.Message;
        }
    }

    private string PageUrl(string grant, string path)
    {
        var relative = Path.GetRelativePath(grant, path)
                           .Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar])
                           .Select(Uri.EscapeDataString);
        return $"https://{VirtualHost(Id)}/{string.Join('/', relative)}";
    }

    /// <summary>The file a URL on this page's host names, or null for any other URL.</summary>
    private string? FileOnHost(Uri url)
    {
        if (FileSource?.GrantRoot is not { } grant || !url.IsAbsoluteUri || url.Scheme != Uri.UriSchemeHttps
            || !string.Equals(url.Host, VirtualHost(Id), StringComparison.OrdinalIgnoreCase))
            return null;
        var relative = Uri.UnescapeDataString(url.AbsolutePath.TrimStart('/'))
                          .Replace('/', Path.DirectorySeparatorChar);
        return Path.GetFullPath(Path.Combine(grant, relative));
    }

    private void OnNavigationStarting(HtmlPageNavigationStarting args)
    {
        var decision = Decide(args, out var shown, out var file);
        if (decision == HtmlNavigationDecision.OpenExternal) AskToOpen(new Uri(args.Url));
        if (decision == HtmlNavigationDecision.Cancel && args.Target == HtmlNavigationTarget.MainFrame
            && !args.UserInitiated && _loadPending)
            Fail("navigation blocked: " + shown);
        args.Cancel = decision != HtmlNavigationDecision.Allow;
        if (args.Cancel || args.Target != HtmlNavigationTarget.MainFrame) return;
        _loadPending = true;
        _navigatedFile = file;
        SetLoadState(HtmlLoadState.Loading, null);
    }

    // the policy judges a URL on the page's host as the file it serves; a raw file: URL would leave
    // that host and is refused, and the app's own text load is the one data: page allowed
    private HtmlNavigationDecision Decide(HtmlPageNavigationStarting args, out string shown, out string? file)
    {
        shown = args.Url;
        file = null;
        if (args.Target == HtmlNavigationTarget.MainFrame && _textLoadExpected
            && args.Url.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            _textLoadExpected = false;
            file = FileSource?.Path;
            return HtmlNavigationDecision.Allow;
        }
        if (args.Target == HtmlNavigationTarget.MainFrame && _servedLoadExpected is not null && args.Url == _servedLoadExpected)
        {
            _servedLoadExpected = null;
            return HtmlNavigationDecision.Allow;
        }
        // a URL System.Uri cannot hold (a long data: page) is nothing the policy would allow
        if (!Uri.TryCreate(args.Url, UriKind.Absolute, out var url)) return HtmlNavigationDecision.Cancel;
        shown = url.AbsoluteUri;
        // the page's own host serves only the app's loads
        if (string.Equals(url.Host, MarkdownHost(Id), StringComparison.OrdinalIgnoreCase)
            || string.Equals(url.Host, ImageHost(Id), StringComparison.OrdinalIgnoreCase))
            return HtmlNavigationDecision.Cancel;
        // Chromium sends a link it cannot resolve, like a relative one on a page without a base, here;
        // upstream's about: rule would show it as an empty page
        if (url.AbsoluteUri == BlockedUrl) return HtmlNavigationDecision.Cancel;
        if (args.Target != HtmlNavigationTarget.NewWindow && url.Scheme == Uri.UriSchemeFile)
            return HtmlNavigationDecision.Cancel;
        if (args.Target != HtmlNavigationTarget.NewWindow && FileOnHost(url) is { } path)
        {
            file = path;
            url = new Uri(path);
            shown = url.AbsoluteUri;
        }
        return HtmlNavigationPolicy.Decide(new HtmlNavigationAction(url, args.Target, args.UserInitiated), _overlay);
    }

    private void OnContentLoading()
    {
        _committed = true;
        ReportPage();
    }

    private void OnNavigationCompleted(HtmlPageNavigationCompleted completed)
    {
        if (completed.IsSuccess)
        {
            if (_overlay.Source is HtmlSource.Markdown)
            {
                Rendering = RenderMarkdownAsync();
                return;
            }
            _loadPending = false;
            SetLoadState(HtmlLoadState.Loaded, null);
            ReportPage();
            return;
        }
        // a navigation the policy cancelled, or one superseded by the next, is not a failed page: the
        // policy reports its own cancel of a pending load, and the next load has its own outcome
        if (completed.Canceled) return;
        Fail(_navigatedFile is { } file && ReadFailure(file) is { } missing
            ? missing
            : "page load failed: " + (completed.Error ?? "unknown"));
    }

    private void OnProcessFailed()
    {
        _committed = false;
        Fail("web content process terminated");
    }

    private void OnUserInput() => _promptsSilenced = false;

    private void Fail(string message)
    {
        _loadPending = false;
        SetLoadState(HtmlLoadState.Failed, message);
    }

    // the page shown: a file by its path, a web page by the address the view reports
    private string PageAddress()
    {
        if (_overlay.Source is HtmlSource.Url web)
        {
            return Shown() is { } shown && shown.Scheme != "about" ? View.Source! : web.Address.OriginalString;
        }
        if (_overlay.Source is HtmlSource.Image image) return image.Path;
        if (_overlay.Source is HtmlSource.Markdown markdown) return markdown.Path;
        var path = FileSource!.Path;
        if (TextLoaded) return path;
        return Shown() is { } url && FileOnHost(url) is { } file ? file : path;
    }

    private Uri? Shown() => View.Source is { } source && Uri.TryCreate(source, UriKind.Absolute, out var url) ? url : null;

    // a file page opens its own file, never one it navigated to; a web page opens the web address shown
    private Uri BrowserUrl() => _overlay.Source switch
    {
        HtmlSource.Url web => Shown() is { } url && (url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps)
            ? url
            : web.Address,
        HtmlSource.Image image => new Uri(image.Path),
        HtmlSource.Markdown markdown => new Uri(markdown.Path),
        _ => new Uri(FileSource!.Path),
    };

    private void ReportPage()
    {
        if (IsClosed || View.Source is not { } source) return;
        var info = new HtmlPageInfo(PageAddress(),  Title(View.DocumentTitle, source), View.CanGoBack, View.CanGoForward);
        _store.SetPage(Id, info);
        Mirror(LoadState, LoadError, info);
    }

    private void SetLoadState(HtmlLoadState state, string? error)
    {
        _store.SetLoadState(Id, state, error);
        Mirror(state, error, Current);
    }

    private void Mirror(HtmlLoadState state, string? error, HtmlPageInfo? current)
    {
        if (state == LoadState && error == LoadError && Equals(current, Current)) return;
        LoadState = state;
        LoadError = error;
        Current = current;
        Changed?.Invoke();
    }

    // WebView2 names a page without a title by its address less the scheme; upstream reports none
    private static string? Title(string? title, string source)
    {
        if (string.IsNullOrEmpty(title)) return null;
        var scheme = source.IndexOf("://", StringComparison.Ordinal);
        return scheme >= 0 && title == source[(scheme + 3)..] ? null : title;
    }

    // a page's own hand-off asks first, one prompt at a time; a request while one is up is dropped
    private void AskToOpen(Uri url)
    {
        if (!_onScreen || _prompt is not null || _promptsSilenced) return;
        var token = Guid.NewGuid();
        _prompt = token;
        var dismiss = _browser.Confirm(url, approved => Answer(token, url, approved));
        if (_prompt != token) return;
        if (dismiss is null)
        {
            _prompt = null;
            return;
        }
        _dismissPrompt = dismiss;
    }

    private void Answer(Guid token, Uri url, bool approved)
    {
        if (_prompt != token) return;
        _prompt = null;
        _dismissPrompt = null;
        if (approved) _browser.Open(url);
        else _promptsSilenced = true;
    }

    private void EndPrompt()
    {
        var dismiss = _dismissPrompt;
        _prompt = null;
        _dismissPrompt = null;
        dismiss?.Invoke();
    }
}
