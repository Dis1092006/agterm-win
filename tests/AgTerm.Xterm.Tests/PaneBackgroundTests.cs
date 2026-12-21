using System.Text.Json;
using AgTerm.Core.Model;
using AgTerm.Xterm;

namespace AgTerm.Xterm.Tests;

public sealed class PaneBackgroundAssignerTests
{
    private static readonly BackgroundWatermark Red = new() { Kind = WatermarkKind.Color, ColorHex = "#330000" };
    private static readonly BackgroundWatermark Green = new() { Kind = WatermarkKind.Color, ColorHex = "#003300" };

    private readonly PaneBackgroundAssigner _assigner = new();

    private static PaneBackgroundTable Table(params (string Pane, BackgroundWatermark Spec)[] panes) =>
        new(panes.ToDictionary(p => p.Pane, p => p.Spec, StringComparer.Ordinal));

    [Fact]
    public void A_table_sends_the_panes_with_a_background_and_the_same_table_again_sends_nothing()
    {
        var table = Table(("p1", Red), ("p2", Green));

        Assert.Equal(
            new Dictionary<string, BackgroundWatermark?> { ["p1"] = Red, ["p2"] = Green },
            _assigner.Update(table));
        Assert.Empty(_assigner.Update(table));
    }

    [Fact]
    public void A_pane_that_lost_its_background_is_sent_a_null()
    {
        _assigner.Update(Table(("p1", Red), ("p2", Green)));

        Assert.Equal(
            new Dictionary<string, BackgroundWatermark?> { ["p1"] = null },
            _assigner.Update(Table(("p2", Green))));
    }

    [Fact]
    public void A_changed_background_is_sent_again()
    {
        _assigner.Update(Table(("p1", Red)));

        Assert.Equal(
            new Dictionary<string, BackgroundWatermark?> { ["p1"] = Green },
            _assigner.Update(Table(("p1", Green))));
    }

    [Fact]
    public void A_pane_that_opens_after_its_table_gets_its_background()
    {
        // the table may reach the window before the page has the pane, which ignores an unknown id
        _assigner.Update(Table(("p1", Red)));

        Assert.Equal(new Dictionary<string, BackgroundWatermark?> { ["p1"] = Red }, _assigner.Opened("p1"));
        Assert.Empty(_assigner.Opened("p2"));
    }

    [Fact]
    public void A_closed_pane_is_forgotten()
    {
        _assigner.Update(Table(("p1", Red)));

        _assigner.Closed("p1");

        Assert.Empty(_assigner.Update(Table()));
    }

    [Fact]
    public void A_reset_sends_every_background_again()
    {
        _assigner.Update(Table(("p1", Red)));

        _assigner.Reset();

        Assert.Equal(new Dictionary<string, BackgroundWatermark?> { ["p1"] = Red }, _assigner.Update(Table(("p1", Red))));
    }
}

public sealed class PaneBackgroundPayloadTests
{
    private static string? NoImage(string _) => null;

    [Fact]
    public void A_color_background_carries_its_color()
    {
        var payload = PaneBackgroundPayload.From(
            new BackgroundWatermark { Kind = WatermarkKind.Color, ColorHex = "#3a0d0d" }, NoImage);

        Assert.Equal("color", payload!.Kind);
        Assert.Equal("#3a0d0d", payload.Color);
        Assert.Null(payload.Image);
    }

    [Fact]
    public void An_image_takes_its_address_and_the_upstream_defaults()
    {
        var payload = PaneBackgroundPayload.From(
            new BackgroundWatermark { Kind = WatermarkKind.Image, ImagePath = "C:\\pics\\logo.png" },
            path => path == "C:\\pics\\logo.png" ? "https://host/logo.png" : null);

        Assert.Equal(
            new PaneBackgroundPayload("image", null, "https://host/logo.png", null, 1, "contain", "center center", "no-repeat"),
            payload);
    }

    [Fact]
    public void An_image_the_window_cannot_load_draws_nothing()
    {
        Assert.Null(PaneBackgroundPayload.From(
            new BackgroundWatermark { Kind = WatermarkKind.Image, ImagePath = "C:\\gone.png" }, NoImage));
    }

    [Fact]
    public void A_text_background_carries_its_text_its_color_and_its_layout()
    {
        var payload = PaneBackgroundPayload.From(
            new BackgroundWatermark
            {
                Kind = WatermarkKind.Text,
                Text = "PROD",
                Opacity = 0.15,
                Fit = WatermarkFit.Stretch,
                Position = WatermarkPosition.BottomRight,
                Repeats = true,
            },
            NoImage);

        Assert.Equal(new PaneBackgroundPayload("text", null, null, "PROD", 0.15, "100% 100%", "right bottom", "repeat"), payload);
    }

    [Theory]
    [InlineData(WatermarkFit.Contain, "contain")]
    [InlineData(WatermarkFit.Cover, "cover")]
    [InlineData(WatermarkFit.Stretch, "100% 100%")]
    [InlineData(WatermarkFit.None, "auto")]
    public void Every_fit_has_its_css_size(WatermarkFit fit, string size) =>
        Assert.Equal(size, PaneBackgroundPayload.From(
            new BackgroundWatermark { Kind = WatermarkKind.Text, Text = "x", Fit = fit }, NoImage)!.Size);

    [Theory]
    [InlineData(WatermarkPosition.TopLeft, "left top")]
    [InlineData(WatermarkPosition.TopCenter, "center top")]
    [InlineData(WatermarkPosition.TopRight, "right top")]
    [InlineData(WatermarkPosition.CenterLeft, "left center")]
    [InlineData(WatermarkPosition.Center, "center center")]
    [InlineData(WatermarkPosition.CenterRight, "right center")]
    [InlineData(WatermarkPosition.BottomLeft, "left bottom")]
    [InlineData(WatermarkPosition.BottomCenter, "center bottom")]
    [InlineData(WatermarkPosition.BottomRight, "right bottom")]
    public void Every_position_has_its_css_position(WatermarkPosition position, string css) =>
        Assert.Equal(css, PaneBackgroundPayload.From(
            new BackgroundWatermark { Kind = WatermarkKind.Text, Text = "x", Position = position }, NoImage)!.Position);
}

public sealed class XtermPagePaneBackgroundTests : IDisposable
{
    private readonly FakeScriptHost _host = new();
    private readonly string _dir = Directory.CreateTempSubdirectory("agterm-bg-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); }
        catch (IOException) { }
    }

    private async Task<XtermPage> InitializedAsync()
    {
        var page = new XtermPage(_host);
        var initialize = page.InitializeAsync();
        _host.RaiseMessage("""{"type":"ready"}""");
        await initialize;
        return page;
    }

    [Fact]
    public async Task Backgrounds_serialize_a_payload_per_pane_and_a_null_to_clear()
    {
        var page = await InitializedAsync();

        await page.ApplyPaneBackgroundsAsync(new Dictionary<string, BackgroundWatermark?>
        {
            ["p1"] = new() { Kind = WatermarkKind.Color, ColorHex = "#3a0d0d" },
            ["p2"] = null,
        });

        var script = Assert.Single(_host.Scripts, item => item.Contains("agterm.applyPaneBackgrounds"));
        Assert.Contains(
            "\"p1\":{\"kind\":\"color\",\"color\":\"#3a0d0d\",\"image\":null,\"text\":null,\"opacity\":1," +
            "\"size\":\"contain\",\"position\":\"center center\",\"repeat\":\"no-repeat\"}",
            script);
        Assert.Contains("\"p2\":null", script);
    }

    private string ImageAddressIn(string script)
    {
        var match = System.Text.RegularExpressions.Regex.Match(script, "\"image\":\"([^\"]+)\"");
        Assert.True(match.Success, script);
        return match.Groups[1].Value;
    }

    [Fact]
    public async Task An_image_is_served_at_its_own_address_and_nothing_else_is()
    {
        var page = await InitializedAsync();
        var image = Path.Combine(_dir, "my logo.png");
        await File.WriteAllBytesAsync(image, [0x89, 0x50, 0x4E, 0x47]);
        await File.WriteAllBytesAsync(Path.Combine(_dir, "other.png"), [0x89, 0x50, 0x4E, 0x47]);

        await page.ApplyPaneBackgroundsAsync(new Dictionary<string, BackgroundWatermark?>
        {
            ["p1"] = new() { Kind = WatermarkKind.Image, ImagePath = image },
        });

        var address = ImageAddressIn(_host.Scripts[^1]);
        Assert.Matches("^https://agterm-background\\.example/[0-9a-f]{16}/my%20logo\\.png$", address);
        var resolve = _host.Served["agterm-background.example"];
        Assert.Equal(new ServedFile(image, "image/png"), resolve(address));
        Assert.Null(resolve(address.Replace("my%20logo.png", "other.png")));
        Assert.Null(resolve("https://agterm-background.example/0123456789abcdef/my%20logo.png"));
    }

    [Fact]
    public async Task A_replaced_image_gets_a_new_address()
    {
        var page = await InitializedAsync();
        var image = Path.Combine(_dir, "logo.jpg");
        await File.WriteAllBytesAsync(image, [0xFF, 0xD8]);
        var spec = new BackgroundWatermark { Kind = WatermarkKind.Image, ImagePath = image };

        await page.ApplyPaneBackgroundsAsync(new Dictionary<string, BackgroundWatermark?> { ["p1"] = spec });
        var first = ImageAddressIn(_host.Scripts[^1]);
        File.SetLastWriteTimeUtc(image, File.GetLastWriteTimeUtc(image).AddMinutes(1));
        await page.ApplyPaneBackgroundsAsync(new Dictionary<string, BackgroundWatermark?> { ["p1"] = spec });
        var second = ImageAddressIn(_host.Scripts[^1]);

        Assert.NotEqual(first, second);
        Assert.Equal("image/jpeg", _host.Served["agterm-background.example"](second)!.ContentType);
    }

    [Fact]
    public async Task A_missing_image_clears_the_pane()
    {
        var page = await InitializedAsync();

        await page.ApplyPaneBackgroundsAsync(new Dictionary<string, BackgroundWatermark?>
        {
            ["p1"] = new() { Kind = WatermarkKind.Image, ImagePath = Path.Combine(_dir, "gone.png") },
        });

        Assert.Contains("agterm.applyPaneBackgrounds({\"p1\":null})", _host.Scripts);
    }
}

/// <summary>Live WebView2 coverage for the background drawn behind a pane.</summary>
[Collection("webview2")]
public sealed class XtermPagePaneBackgroundLiveTests
{
    private readonly WebView2Fixture _webView;

    public XtermPagePaneBackgroundLiveTests(WebView2Fixture webView)
    {
        _webView = webView;
    }

    private async Task<(XtermPage Page, Microsoft.Web.WebView2.WinForms.WebView2 View)> BootPageAsync(double opacity = 1)
    {
        var view = await _webView.CreateWebViewAsync();
        var page = await _webView.RunAsync(async _ =>
        {
            var p = new XtermPage(new Win32ScriptHost(view.CoreWebView2));
            await p.InitializeAsync();
            await p.ApplyRendererSettingsAsync(RendererSettingsSnapshot.From(
                new AppSettings { BackgroundOpacity = opacity }, TestPaneThemes.Global));
            return p;
        });
        return (page, view);
    }

    private Task<string> EvalAsync(Microsoft.Web.WebView2.WinForms.WebView2 view, string script) =>
        _webView.RunAsync(async _ => await view.CoreWebView2.ExecuteScriptAsync(script));

    private Task ApplyAsync(XtermPage page, string paneId, BackgroundWatermark? spec) =>
        _webView.RunAsync(_ => page.ApplyPaneBackgroundsAsync(
            new Dictionary<string, BackgroundWatermark?> { [paneId] = spec }));

    private async Task<JsonElement> LayerAsync(Microsoft.Web.WebView2.WinForms.WebView2 view, string paneId)
    {
        var raw = await EvalAsync(view, $$"""
            (() => {
              const layer = document.querySelector('[data-pane-id="{{paneId}}"] > .pane-watermark');
              if (!layer) return null;
              const image = layer.querySelector('.pane-watermark-image');
              const style = getComputedStyle(layer);
              const imageStyle = image ? getComputedStyle(image) : null;
              return {
                first: layer.parentElement.firstElementChild === layer,
                color: style.backgroundColor,
                image: image ? image.style.backgroundImage : null,
                size: imageStyle ? imageStyle.backgroundSize : null,
                position: imageStyle ? imageStyle.backgroundPosition : null,
                repeat: imageStyle ? imageStyle.backgroundRepeat : null,
                opacity: imageStyle ? imageStyle.opacity : null,
                terminal: agterm.getRendererSettings('{{paneId}}').backgroundColor,
              };
            })()
            """);
        using var doc = JsonDocument.Parse(raw);
        return doc.RootElement.Clone();
    }

    [Fact]
    public async Task A_color_fills_the_pane_and_the_terminal_shows_it_through()
    {
        var (page, view) = await BootPageAsync();
        await _webView.RunAsync(_ => page.OpenTerminalAsync("bg-a"));

        await ApplyAsync(page, "bg-a", new BackgroundWatermark { Kind = WatermarkKind.Color, ColorHex = "#3a0d0d" });

        var layer = await LayerAsync(view, "bg-a");
        Assert.True(layer.GetProperty("first").GetBoolean());
        Assert.Equal("rgb(58, 13, 13)", layer.GetProperty("color").GetString());
        Assert.Equal(JsonValueKind.Null, layer.GetProperty("image").ValueKind);
        // the terminal keeps the color's rgb, so inverse text still shows it
        Assert.Equal("rgba(58, 13, 13, 0)", layer.GetProperty("terminal").GetString());
    }

    [Fact]
    public async Task A_color_on_a_translucent_window_keeps_the_window_opacity()
    {
        var (page, view) = await BootPageAsync(opacity: 0.5);
        await _webView.RunAsync(_ => page.OpenTerminalAsync("bg-b"));

        await ApplyAsync(page, "bg-b", new BackgroundWatermark { Kind = WatermarkKind.Color, ColorHex = "#3a0d0d" });

        Assert.Equal("rgba(58, 13, 13, 0.5)", (await LayerAsync(view, "bg-b")).GetProperty("color").GetString());
    }

    [Fact]
    public async Task An_image_draws_over_the_solid_theme_background_with_its_layout()
    {
        var (page, view) = await BootPageAsync(opacity: 0.5);
        await _webView.RunAsync(_ => page.OpenTerminalAsync("bg-c"));
        var image = Path.Combine(Directory.CreateTempSubdirectory("agterm-bg-live-").FullName, "dot.png");
        await File.WriteAllBytesAsync(image, Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg=="));

        await ApplyAsync(page, "bg-c", new BackgroundWatermark
        {
            Kind = WatermarkKind.Image, ImagePath = image, Opacity = 0.25, Fit = WatermarkFit.Cover,
            Position = WatermarkPosition.TopRight, Repeats = true,
        });

        var layer = await LayerAsync(view, "bg-c");
        // upstream draws an image on an opaque background, whatever the window opacity
        Assert.Equal("rgb(16, 16, 16)", layer.GetProperty("color").GetString());
        Assert.StartsWith("url(\"https://agterm-background.example/", layer.GetProperty("image").GetString());
        Assert.Equal("cover", layer.GetProperty("size").GetString());
        Assert.Equal("100% 0%", layer.GetProperty("position").GetString());
        Assert.Equal("repeat", layer.GetProperty("repeat").GetString());
        Assert.Equal("0.25", layer.GetProperty("opacity").GetString());
        Assert.Equal("rgba(16, 16, 16, 0)", layer.GetProperty("terminal").GetString());
        await EvalAsync(view, """
            (() => {
              window.bgLoaded = null;
              const img = new Image();
              img.onload = () => { window.bgLoaded = img.naturalWidth; };
              img.onerror = () => { window.bgLoaded = -1; };
              img.src = document.querySelector('[data-pane-id="bg-c"] .pane-watermark-image').style.backgroundImage.slice(5, -2);
            })()
            """);
        var loaded = "null";
        for (var attempt = 0; attempt < 50 && loaded == "null"; attempt++)
        {
            await Task.Delay(100);
            loaded = await EvalAsync(view, "window.bgLoaded");
        }

        Assert.Equal("1", loaded);
    }

    [Fact]
    public async Task Text_is_drawn_into_an_image_in_the_pane_foreground_by_default()
    {
        var (page, view) = await BootPageAsync();
        await _webView.RunAsync(_ => page.OpenTerminalAsync("bg-d"));

        await ApplyAsync(page, "bg-d", new BackgroundWatermark { Kind = WatermarkKind.Text, Text = "PROD" });

        var layer = await LayerAsync(view, "bg-d");
        Assert.StartsWith("url(\"data:image/png;base64,", layer.GetProperty("image").GetString());
        Assert.Equal("contain", layer.GetProperty("size").GetString());
        Assert.Equal("50% 50%", layer.GetProperty("position").GetString());
        Assert.Equal("no-repeat", layer.GetProperty("repeat").GetString());
    }

    [Fact]
    public async Task A_null_removes_the_background_and_the_terminal_gets_its_theme_back()
    {
        var (page, view) = await BootPageAsync();
        await _webView.RunAsync(_ => page.OpenTerminalAsync("bg-e"));
        await ApplyAsync(page, "bg-e", new BackgroundWatermark { Kind = WatermarkKind.Color, ColorHex = "#3a0d0d" });

        await ApplyAsync(page, "bg-e", null);

        Assert.Equal(JsonValueKind.Null, (await LayerAsync(view, "bg-e")).ValueKind);
        Assert.Equal("\"#101010\"", await EvalAsync(view, "agterm.getRendererSettings('bg-e').backgroundColor"));
    }

    [Fact]
    public async Task The_background_survives_new_global_settings()
    {
        var (page, view) = await BootPageAsync();
        await _webView.RunAsync(_ => page.OpenTerminalAsync("bg-f"));
        await ApplyAsync(page, "bg-f", new BackgroundWatermark { Kind = WatermarkKind.Color, ColorHex = "#3a0d0d" });

        await _webView.RunAsync(_ => page.ApplyRendererSettingsAsync(RendererSettingsSnapshot.From(
            new AppSettings { FontSize = 20 }, TestPaneThemes.Global)));

        var layer = await LayerAsync(view, "bg-f");
        Assert.Equal("rgb(58, 13, 13)", layer.GetProperty("color").GetString());
        Assert.Equal("rgba(58, 13, 13, 0)", layer.GetProperty("terminal").GetString());
    }

    [Fact]
    public async Task An_unknown_pane_id_is_ignored()
    {
        var (page, view) = await BootPageAsync();
        await _webView.RunAsync(_ => page.OpenTerminalAsync("bg-g"));

        var applied = await EvalAsync(view, "agterm.applyPaneBackgrounds({ 'nope': null, 'bg-g': null })");

        Assert.Equal("1", applied);
    }
}
