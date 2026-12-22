using System.Text.Json;
using AgTerm.Core.Model;
using AgTerm.Xterm;

namespace AgTerm.Xterm.Tests;

/// <summary>Live WebView2 coverage for the wash over a pane that is not in use (upstream paneDim and
/// backdropWash).</summary>
[Collection("webview2")]
public sealed class XtermPagePaneMuteLiveTests(WebView2Fixture webView)
{
    private const string ThemeWash = "rgb(16, 16, 16) 0.8";

    private readonly WebView2Fixture _webView = webView;
    private Microsoft.Web.WebView2.WinForms.WebView2 _view = null!;
    private XtermPage _page = null!;

    private async Task BootAsync(int strength = 10)
    {
        _view = await _webView.CreateWebViewAsync();
        _page = await _webView.RunAsync(async _ =>
        {
            var page = new XtermPage(new Win32ScriptHost(_view.CoreWebView2));
            await page.InitializeAsync();
            await page.ApplyRendererSettingsAsync(Settings(strength));
            foreach (var pane in new[] { "left", "right", "layer" }) await page.OpenTerminalAsync(pane);
            return page;
        });
    }

    private static RendererSettingsSnapshot Settings(int strength) => RendererSettingsSnapshot.From(
        new AppSettings { InactivePaneMuteStrength = strength }, TestPaneThemes.Global);

    private async Task ApplyAsync(TerminalLayout layout) =>
        Assert.True(await _webView.RunAsync(_ => _page.ApplyLayoutAsync(layout)));

    private static TerminalLayout.Split Split(long generation, string focused) =>
        new(generation, "left", "right", 0.5, focused);

    /// <summary>The wash as "color opacity", or null when the pane has none on screen.</summary>
    private async Task<string?> WashAsync(string paneId)
    {
        var raw = await _webView.RunAsync(async _ => await _view.CoreWebView2.ExecuteScriptAsync($$"""
            (() => {
              const wash = document.querySelector('[data-pane-id="{{paneId}}"] > .pane-wash');
              if (!wash || wash.getBoundingClientRect().width === 0) return null;
              const style = getComputedStyle(wash);
              return `${style.backgroundColor} ${style.opacity}`;
            })()
            """));
        return JsonSerializer.Deserialize<string?>(raw);
    }

    private async Task AssertWashesAsync(string? left, string? right, string? layer = null)
    {
        Assert.Equal(left, await WashAsync("left"));
        Assert.Equal(right, await WashAsync("right"));
        Assert.Equal(layer, await WashAsync("layer"));
    }

    private Task<string> EvalAsync(string script) =>
        _webView.RunAsync(async _ => await _view.CoreWebView2.ExecuteScriptAsync(script));

    [Fact]
    public async Task The_unfocused_pane_of_a_split_is_washed_and_the_wash_follows_the_focus()
    {
        await BootAsync();
        await ApplyAsync(Split(1, "left"));
        await AssertWashesAsync(null, ThemeWash);

        await ApplyAsync(Split(2, "right"));
        await AssertWashesAsync(ThemeWash, null);

        await ApplyAsync(new TerminalLayout.Single(3, "left", "session"));
        await AssertWashesAsync(null, null);
    }

    [Fact]
    public async Task A_click_goes_through_the_wash_and_moves_it()
    {
        await BootAsync();
        await ApplyAsync(Split(1, "left"));

        var hit = await EvalAsync("""
            (() => {
              const pane = document.querySelector('[data-pane-id="right"]');
              const r = pane.getBoundingClientRect();
              const target = document.elementFromPoint(r.left + r.width / 2, r.top + r.height / 2);
              target.dispatchEvent(new MouseEvent('mousedown', { bubbles: true, cancelable: true, button: 0,
                clientX: r.left + r.width / 2, clientY: r.top + r.height / 2 }));
              // the test window has no OS focus, so focus() raises no event here
              pane.querySelector('textarea').dispatchEvent(new FocusEvent('focusin', { bubbles: true }));
              return target.className !== 'pane-wash' && pane.contains(target);
            })()
            """);

        Assert.Equal("true", hit);
        await AssertWashesAsync(ThemeWash, null);
    }

    [Fact]
    public async Task The_strength_applies_live_and_zero_draws_no_wash()
    {
        await BootAsync(strength: 0);
        await ApplyAsync(Split(1, "left"));
        await AssertWashesAsync(null, null);

        await _webView.RunAsync(_ => _page.ApplyRendererSettingsAsync(Settings(5)));
        await AssertWashesAsync(null, "rgb(16, 16, 16) 0.4");
    }

    // the wash fades text only, so it blends toward the background the pane really draws
    [Fact]
    public async Task The_wash_takes_the_panes_own_background_color()
    {
        await BootAsync();
        await ApplyAsync(Split(1, "left"));

        await _webView.RunAsync(_ => _page.ApplyPaneBackgroundsAsync(new Dictionary<string, BackgroundWatermark?>
        {
            ["right"] = new() { Kind = WatermarkKind.Color, ColorHex = "#3a0d0d" },
        }));
        await AssertWashesAsync(null, "rgb(58, 13, 13) 0.8");

        await _webView.RunAsync(_ => _page.ApplyPaneBackgroundsAsync(
            new Dictionary<string, BackgroundWatermark?> { ["right"] = null }));
        await _webView.RunAsync(_ => _page.ApplyPaneThemesAsync(
            new Dictionary<string, TerminalTheme?> { ["right"] = TestPaneThemes.Nord }));
        await AssertWashesAsync(null, "rgb(46, 52, 64) 0.8");
    }

    [Fact]
    public async Task A_floating_program_washes_both_panes_and_a_full_one_washes_none()
    {
        await BootAsync();
        await ApplyAsync(new TerminalLayout.Layered(1, Split(1, "left"), new TerminalLayer("layer", 60)));
        await AssertWashesAsync(ThemeWash, ThemeWash);

        await ApplyAsync(new TerminalLayout.Layered(2, Split(2, "left"), new TerminalLayer("layer")));
        await AssertWashesAsync(null, null);

        await ApplyAsync(Split(3, "left"));
        await AssertWashesAsync(null, ThemeWash);
    }

    [Fact]
    public async Task A_zoomed_pane_is_not_washed()
    {
        await BootAsync();
        await ApplyAsync(Split(1, "left"));
        await ApplyAsync(new TerminalLayout.Zoomed(2, "right", "session"));
        await AssertWashesAsync(null, null);
    }

    // the window draws a floating session page itself, so it tells the terminal page to mute
    [Fact]
    public async Task The_session_backdrop_washes_everything_under_a_native_panel()
    {
        await BootAsync();
        await ApplyAsync(Split(1, "left"));
        await _webView.RunAsync(_ => _page.SetSessionBackdropAsync(true));
        await AssertWashesAsync(ThemeWash, ThemeWash);

        await ApplyAsync(new TerminalLayout.Single(2, "left", "session"));
        await AssertWashesAsync(ThemeWash, null);

        // the scratch terminal is a full layer, and here it is what the panel floats over
        await ApplyAsync(new TerminalLayout.Layered(3, Split(3, "left"), new TerminalLayer("layer")));
        await AssertWashesAsync(null, null, ThemeWash);

        await ApplyAsync(Split(4, "left"));
        await _webView.RunAsync(_ => _page.SetSessionBackdropAsync(false));
        await AssertWashesAsync(null, ThemeWash);
    }
}
