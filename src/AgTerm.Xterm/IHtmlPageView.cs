using AgTerm.Core.Model;

namespace AgTerm.Xterm;

/// <summary>A response a page's own host serves: the bytes and their content type.</summary>
public sealed record HtmlServedFile(byte[] Bytes, string MimeType)
{
    /// <summary>The file at the path of url on host, or null when url is elsewhere.</summary>
    public static HtmlServedFile? Find(string url, string host, IReadOnlyDictionary<string, HtmlServedFile> files,
                                       out bool onHost)
    {
        onHost = Uri.TryCreate(url, UriKind.Absolute, out var parsed)
                 && string.Equals(parsed.Host, host, StringComparison.OrdinalIgnoreCase);
        return onHost && files.TryGetValue(parsed!.AbsolutePath, out var file) ? file : null;
    }
}

/// <summary>A navigation the web view is about to make. Setting Cancel stops it; a new window
/// never opens whatever Cancel says. Url is the raw string: the data: URL of a text load carries
/// the whole page, longer than System.Uri takes.</summary>
public sealed class HtmlPageNavigationStarting(string url, HtmlNavigationTarget target, bool userInitiated)
{
    public string Url { get; } = url;

    public HtmlNavigationTarget Target { get; } = target;

    /// <summary>Whether the user's input started it. WebView2 counts a host Navigate and
    /// script the host runs as the user's.</summary>
    public bool UserInitiated { get; } = userInitiated;

    public bool Cancel { get; set; }
}

/// <summary>How a main-frame navigation ended. Canceled is a navigation stopped by the policy or
/// superseded by the next one; Error names the failure otherwise.</summary>
public sealed record HtmlPageNavigationCompleted(bool IsSuccess, bool Canceled, string? Error);

/// <summary>
/// The web view of one page in the overlay slot. Two adapters exist for the same reason as
/// IWebViewScriptHost: the WinRT and Win32 CoreWebView2 types differ. All members are
/// thread-affine to the web view's UI thread.
/// </summary>
public interface IHtmlPageView
{
    /// <summary>Applies the page's settings before its first load: page scripts on only with
    /// javascript; script dialogs, dev tools, host objects, web messages, autofill and the status
    /// bar off; permission requests denied and downloads cancelled.</summary>
    void Configure(bool javascript);

    /// <summary>Serves folder as https://host/ for this web view only.</summary>
    void MapVirtualHost(string host, string folder);

    /// <summary>Answers every request to https://host/ for this web view from files, keyed by the URL's
    /// path; any other path gets 404. A later call replaces the files.</summary>
    void Serve(string host, IReadOnlyDictionary<string, HtmlServedFile> files);

    /// <summary>Replaces the script that runs at the creation of every later document, before
    /// the page's own scripts and whether or not page scripts are on.</summary>
    Task SetDocumentScriptAsync(string script);

    /// <summary>Runs script in the document shown, as the dev tools do: with no user activation, and
    /// whether or not page scripts are on.</summary>
    Task EvaluateAsync(string script);

    void Navigate(string url);

    void NavigateToString(string html);

    void Reload();

    void GoBack();

    void GoForward();

    void Stop();

    /// <summary>Releases the web view for good.</summary>
    void Close();

    bool CanGoBack { get; }

    bool CanGoForward { get; }

    /// <summary>The address shown; about:blank for a page loaded from text.</summary>
    string? Source { get; }

    string? DocumentTitle { get; }

    /// <summary>Main frame, subframe and new-window navigations, before they start.</summary>
    event Action<HtmlPageNavigationStarting>? NavigationStarting;

    /// <summary>A main-frame navigation committed its document.</summary>
    event Action? ContentLoading;

    event Action<HtmlPageNavigationCompleted>? NavigationCompleted;

    /// <summary>The source, the title or the history changed.</summary>
    event Action? PageChanged;

    /// <summary>The process showing the page went away.</summary>
    event Action? ProcessFailed;

    /// <summary>Real keyboard or mouse input reached the page; script cannot raise it.</summary>
    event Action? UserInput;

    /// <summary>The page's script asked to close its window, and the web view accepted the call.</summary>
    event Action? CloseRequested;

    /// <summary>Installs the bridge for every later document: the adapter in a world of its own, and the
    /// helper, when given, in the page's world (see HtmlProtocolBridge).</summary>
    Task StartBridgeAsync(string adapter, string? helper);

    /// <summary>A bridged page sent a request.</summary>
    event Action<HtmlBridgeMessage>? BridgeRequested;
}

/// <summary>Hands a page's URLs to the user's web browser or the clipboard and its files to Explorer
/// (upstream HtmlBrowser and HtmlSharing).</summary>
public interface IHtmlBrowser
{
    /// <summary>Puts a nonblocking prompt up, calls done once with the answer, and returns what
    /// dismisses it, or null when it could show nothing.</summary>
    Action? Confirm(Uri url, Action<bool> done);

    /// <summary>Opens url in the default web browser, whatever its type; false when there is none.</summary>
    bool Open(Uri url);

    /// <summary>Shows the file in Explorer.</summary>
    void Reveal(string path);

    /// <summary>Puts text on the clipboard.</summary>
    void Copy(string text);
}
