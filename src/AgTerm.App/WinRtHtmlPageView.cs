using AgTerm.Core.Model;
using AgTerm.Xterm;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.Web.WebView2.Core;

namespace AgTerm.App;

/// <summary>
/// IHtmlPageView over the WinUI WebView2 control, the app-side twin of the test suite's Win32 adapter.
/// Each page runs in its own InPrivate profile, so pages share no cookies or storage with each other
/// or with the terminal page (upstream gives a file page a nonpersistent data store).
/// </summary>
public sealed class WinRtHtmlPageView : IHtmlPageView
{
    private readonly WebView2 _control;
    private readonly CoreWebView2 _core;
    private string? _scriptId;
    private readonly HtmlUserActivation _activation = new();

    private WinRtHtmlPageView(WebView2 control)
    {
        _control = control;
        _core = control.CoreWebView2;
        _core.NavigationStarting += (_, e) => e.Cancel = Starting(
            e.Uri, HtmlNavigationTarget.MainFrame, _activation.MainFrame(e.IsUserInitiated, e.IsRedirected));
        _core.FrameNavigationStarting += (_, e) => e.Cancel = Starting(e.Uri, HtmlNavigationTarget.Subframe, e.IsUserInitiated);
        _core.NewWindowRequested += (_, e) =>
        {
            e.Handled = true;
            Starting(e.Uri, HtmlNavigationTarget.NewWindow, e.IsUserInitiated);
        };
        _core.ContentLoading += (_, _) => ContentLoading?.Invoke();
        _core.NavigationCompleted += (_, e) => NavigationCompleted?.Invoke(new HtmlPageNavigationCompleted(
            e.IsSuccess, e.WebErrorStatus == CoreWebView2WebErrorStatus.OperationCanceled, e.WebErrorStatus.ToString()));
        _core.SourceChanged += (_, _) =>
        {
            _activation.PageChanged();
            PageChanged?.Invoke();
        };
        _core.DocumentTitleChanged += (_, _) => PageChanged?.Invoke();
        _core.HistoryChanged += (_, _) => PageChanged?.Invoke();
        _core.ProcessFailed += (_, e) =>
        {
            if (WebViewProcessFailure.Notice(e.ProcessFailedKind.ToString()) is not null) ProcessFailed?.Invoke();
        };
        _core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
        _core.DownloadStarting += (_, e) => e.Cancel = true;
        _core.WindowCloseRequested += (_, _) => CloseRequested?.Invoke();
        // the control marks its pointer events handled once it passes them to the page; script cannot
        // raise these. The page's keys go to the browser process: the window's keyboard hook reports them.
        control.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, _) => UserInput?.Invoke()), true);
    }

    /// <summary>Makes the control's web view in the profile HtmlPageProfile picks; the control must be
    /// in the tree.</summary>
    public static async Task<WinRtHtmlPageView> CreateAsync(WebView2 control, CoreWebView2Environment environment,
                                                            HtmlPageProfile profile)
    {
        var options = environment.CreateCoreWebView2ControllerOptions();
        options.IsInPrivateModeEnabled = profile.InPrivate;
        options.ProfileName = profile.Name;
        await control.EnsureCoreWebView2Async(environment, options);
        return new WinRtHtmlPageView(control);
    }

    public event Action<HtmlPageNavigationStarting>? NavigationStarting;
    public event Action? ContentLoading;
    public event Action<HtmlPageNavigationCompleted>? NavigationCompleted;
    public event Action? PageChanged;
    public event Action? ProcessFailed;
    public event Action? UserInput;
    public event Action? CloseRequested;
    public event Action<HtmlBridgeMessage>? BridgeRequested;

    private HtmlProtocolBridge? _bridge;

    public Task StartBridgeAsync(string adapter, string? helper)
    {
        _bridge = new HtmlProtocolBridge(
            (method, parameters) => _core.CallDevToolsProtocolMethodAsync(method, parameters).AsTask(),
            (name, handler) => EventSubscription.Hook(_core.GetDevToolsProtocolEventReceiver(name), handler));
        _bridge.Requested += message => BridgeRequested?.Invoke(message);
        return _bridge.StartAsync(adapter, helper);
    }

    // holds the receiver: a collected receiver frees the native one while its event is hooked
    private sealed class EventSubscription : IDisposable
    {
        private readonly CoreWebView2DevToolsProtocolEventReceiver _receiver;
        private readonly Windows.Foundation.TypedEventHandler<CoreWebView2,
            CoreWebView2DevToolsProtocolEventReceivedEventArgs> _handler;

        private EventSubscription(CoreWebView2DevToolsProtocolEventReceiver receiver, Action<string> handler)
        {
            _receiver = receiver;
            _handler = (_, e) => handler(e.ParameterObjectAsJson);
            _receiver.DevToolsProtocolEventReceived += _handler;
        }

        public static IDisposable Hook(CoreWebView2DevToolsProtocolEventReceiver receiver, Action<string> handler) =>
            new EventSubscription(receiver, handler);

        public void Dispose() => _receiver.DevToolsProtocolEventReceived -= _handler;
    }

    /// <summary>A key the user typed into the page, seen by the window's keyboard hook.</summary>
    public void NoteKeyInput() => UserInput?.Invoke();

    public bool CanGoBack => _core.CanGoBack;

    public bool CanGoForward => _core.CanGoForward;

    public string? Source => _core.Source;

    public string? DocumentTitle => _core.DocumentTitle;

    public void Configure(bool javascript)
    {
        var settings = _core.Settings;
        settings.IsScriptEnabled = javascript;
        settings.AreDefaultScriptDialogsEnabled = false;
        settings.AreDevToolsEnabled = false;
        settings.AreHostObjectsAllowed = false;
        settings.IsWebMessageEnabled = false;
        settings.IsGeneralAutofillEnabled = false;
        settings.IsPasswordAutosaveEnabled = false;
        settings.IsStatusBarEnabled = false;
    }

    public void MapVirtualHost(string host, string folder) =>
        _core.SetVirtualHostNameToFolderMapping(host, folder, CoreWebView2HostResourceAccessKind.Allow);

    private (string Host, IReadOnlyDictionary<string, HtmlServedFile> Files)? _served;
    private readonly HashSet<string> _servedHosts = new(StringComparer.OrdinalIgnoreCase);

    public void Serve(string host, IReadOnlyDictionary<string, HtmlServedFile> files)
    {
        if (_served is null)
        {
            _core.WebResourceRequested += (_, e) =>
            {
                if (_served is not { } served) return;
                var file = HtmlServedFile.Find(e.Request.Uri, served.Host, served.Files, out var onHost);
                if (!onHost) return;
                e.Response = file is null
                    ? _core.Environment.CreateWebResourceResponse(null, 404, "Not Found", "Cache-Control: no-store")
                    : _core.Environment.CreateWebResourceResponse(
                        new MemoryStream(file.Bytes, writable: false).AsRandomAccessStream(),
                        200, "OK", $"Content-Type: {file.MimeType}\r\nCache-Control: no-store");
            };
        }
        if (_servedHosts.Add(host))
            _core.AddWebResourceRequestedFilter($"https://{host}/*", CoreWebView2WebResourceContext.All);
        _served = (host, files);
    }

    public async Task SetDocumentScriptAsync(string script)
    {
        if (_scriptId is not null) _core.RemoveScriptToExecuteOnDocumentCreated(_scriptId);
        _scriptId = await _core.AddScriptToExecuteOnDocumentCreatedAsync(script);
    }

    // ExecuteScriptAsync would count as a user gesture; the protocol call gives none
    public Task EvaluateAsync(string script) =>
        _core.CallDevToolsProtocolMethodAsync("Runtime.evaluate",
            System.Text.Json.JsonSerializer.Serialize(new { expression = script, userGesture = false })).AsTask();

    public void Navigate(string url)
    {
        _activation.AppStarts();
        _core.Navigate(url);
    }

    public void NavigateToString(string html)
    {
        _activation.AppStarts();
        _core.NavigateToString(html);
    }

    public void Reload()
    {
        _activation.AppStarts();
        _core.Reload();
    }

    public void GoBack()
    {
        _activation.AppStarts();
        _core.GoBack();
    }

    public void GoForward()
    {
        _activation.AppStarts();
        _core.GoForward();
    }

    public void Stop() => _core.Stop();

    public void Close()
    {
        _bridge?.Close();
        (_control.Parent as Panel)?.Children.Remove(_control);
        _control.Close();
    }

    private bool Starting(string url, HtmlNavigationTarget target, bool user)
    {
        var args = new HtmlPageNavigationStarting(url, target, user);
        NavigationStarting?.Invoke(args);
        return args.Cancel;
    }
}
