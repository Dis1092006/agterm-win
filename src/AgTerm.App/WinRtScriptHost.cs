using Microsoft.Web.WebView2.Core;

namespace AgTerm.App;

/// <summary>
/// IWebViewScriptHost over the WinRT CoreWebView2 (the WinUI WebView2 control's core) — the
/// app-side twin of the test suite's Win32 adapter (see IWebViewScriptHost for why two exist).
/// </summary>
public sealed class WinRtScriptHost : AgTerm.Xterm.IWebViewScriptHost
{
    private readonly CoreWebView2 _core;

    public WinRtScriptHost(CoreWebView2 core)
    {
        _core = core;
        _core.WebMessageReceived += (_, e) => JsonMessageReceived?.Invoke(e.WebMessageAsJson);
    }

    public event Action<string>? JsonMessageReceived;

    public void MapVirtualHostToFolder(string hostName, string folderPath) =>
        _core.SetVirtualHostNameToFolderMapping(
            hostName, folderPath, CoreWebView2HostResourceAccessKind.Allow);

    public void ServeFiles(string hostName, Func<string, AgTerm.Xterm.ServedFile?> resolve)
    {
        _core.AddWebResourceRequestedFilter($"https://{hostName}/*", CoreWebView2WebResourceContext.All);
        _core.WebResourceRequested += (_, e) =>
        {
            if (!e.Request.Uri.StartsWith($"https://{hostName}/", StringComparison.OrdinalIgnoreCase))
                return;
            e.Response = ServedResponse(resolve(e.Request.Uri));
        };
    }

    private CoreWebView2WebResourceResponse ServedResponse(AgTerm.Xterm.ServedFile? file)
    {
        try
        {
            if (file is not null)
            {
                var stream = new MemoryStream(File.ReadAllBytes(file.Path)).AsRandomAccessStream();
                return _core.Environment.CreateWebResourceResponse(
                    stream, 200, "OK", $"Content-Type: {file.ContentType}");
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }

        return _core.Environment.CreateWebResourceResponse(null, 404, "Not Found", "");
    }

    public void Navigate(string url) => _core.Navigate(url);

    public async Task<string> ExecuteScriptAsync(string script) =>
        await _core.ExecuteScriptAsync(script);

    public void PostJson(string json) => _core.PostWebMessageAsJson(json);
}
