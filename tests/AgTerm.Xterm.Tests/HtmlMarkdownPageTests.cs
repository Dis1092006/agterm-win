using System.Buffers.Binary;
using System.Text;
using AgTerm.Core.Model;
using AgTerm.Core.Protocol;

namespace AgTerm.Xterm.Tests;

// The page engine of a markdown file in the overlay slot (upstream HtmlOverlayRegistry markdown source,
// #866), driven through a scripted web view.
public sealed class HtmlMarkdownPageTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("agterm-markdown-page-").FullName;
    private readonly AppStore _store;
    private readonly Session _session;
    private readonly FakeHtmlBrowser _browser = new();
    private readonly HtmlOverlayTheme _theme = new("#101010", "#e0e0e0", dark: true);
    private Func<string, Task<(MarkdownProbe? Probe, string? Failure)>>? _read;
    private readonly HtmlOverlayRegistry _registry;

    public HtmlMarkdownPageTests()
    {
        _store = new AppStore(persistence: new PersistenceStore(Path.Combine(_dir, "state")),
                              stateDirectory: Path.Combine(_dir, "state"));
        _session = _store.AddSession(_store.AddWorkspace("work").Id, _dir)!;
        _registry = new HtmlOverlayRegistry(new DirectHtmlPageStore(_store), _browser, _ => _theme,
                                            readMarkdown: path => _read?.Invoke(path) ?? HtmlOverlayPage.ReadMarkdown(path));
        _store.HtmlOverlayReleased = _registry.Release;
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static byte[] Png(int width, int height)
    {
        var bytes = new byte[33];
        new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }.CopyTo(bytes, 0);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(8), 13);
        "IHDR"u8.CopyTo(bytes.AsSpan(12));
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(16), width);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(20), height);
        return bytes;
    }

    private string Write(string name, string text)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, text);
        return path;
    }

    private HtmlOverlay Open(string path)
    {
        var overlay = new HtmlOverlay(new HtmlSource.Markdown(path)) { Navigation = true };
        Assert.Null(_store.OpenHtmlOverlay(_session.Id, overlay, sizePercent: null));
        return overlay;
    }

    private async Task<(HtmlOverlayPage Page, FakeHtmlPageView View)> Realize(HtmlOverlay overlay, FakeHtmlPageView? view = null)
    {
        view ??= new FakeHtmlPageView();
        var page = await _registry.RealizeAsync(overlay, () => Task.FromResult<IHtmlPageView>(view));
        await page.FileRead;
        return (page, view);
    }

    private static string Address(HtmlOverlay overlay, int load) =>
        $"https://{HtmlOverlayPage.MarkdownHost(overlay.Id)}/?{load}";

    [Fact]
    public async Task TheDocumentAndItsPicturesAreServedFromTheirOwnHostAndRenderedBeforeTheLoadEnds()
    {
        var picture = Png(4, 2);
        File.WriteAllBytes(Path.Combine(_dir, "dot.png"), picture);
        const string markdown = "# Notes\n\n![dot](dot.png)\n";
        var path = Write("notes.md", markdown);
        var overlay = Open(path);
        var (page, view) = await Realize(overlay);

        Assert.False(view.Javascript);
        Assert.Empty(view.Mapped);
        var served = Assert.Single(view.Served);
        Assert.Equal(HtmlOverlayPage.MarkdownHost(overlay.Id), served.Host);
        Assert.Equal(["/", "/image/0"], served.Files.Keys.Order(StringComparer.Ordinal));
        var references = new Dictionary<string, int> { ["dot.png"] = 0 };
        Assert.Equal(MarkdownPage.Html(markdown, references, ["/image/0"], MarkdownAssets.Style),
                     Encoding.UTF8.GetString(served.Files["/"].Bytes));
        Assert.Equal("text/html; charset=utf-8", served.Files["/"].MimeType);
        Assert.Equal(picture, served.Files["/image/0"].Bytes);
        Assert.Equal("image/png", served.Files["/image/0"].MimeType);
        Assert.Equal(["navigate " + Address(overlay, 1)], view.Calls);
        Assert.Contains("--agterm-background", view.DocumentScripts[^1], StringComparison.Ordinal);
        Assert.Contains("color-scheme: dark", view.DocumentScripts[^1], StringComparison.Ordinal);

        var rendering = new TaskCompletionSource();
        view.Evaluation = rendering.Task;
        Assert.False(view.Start(Address(overlay, 1)));
        view.Commit(Address(overlay, 1), null);
        view.Complete();
        Assert.Equal([MarkdownAssets.Script], view.Evaluated);
        Assert.Equal(HtmlLoadState.Loading, overlay.LoadState);

        rendering.SetResult();
        await page.Rendering;
        Assert.Equal(HtmlLoadState.Loaded, overlay.LoadState);
        Assert.Equal(new HtmlPageInfo(path, null, false, false), overlay.Current);
    }

    [Fact]
    public async Task OnlyTheAppsOwnLoadOfTheDocumentIsAllowedAndAWebLinkIsOffered()
    {
        var overlay = Open(Write("notes.md", "[site](https://example.com/)"));
        var (_, view) = await Realize(overlay);
        view.Load(Address(overlay, 1), Address(overlay, 1), null);

        Assert.True(view.Start(Address(overlay, 1)), "the app's own load is allowed once");
        Assert.True(view.Start(Address(overlay, 1), user: true));
        Assert.True(view.Start("data:text/html,x"));
        Assert.True(view.Start("https://example.com/"));
        Assert.Empty(_browser.Prompts);

        Assert.True(view.Start("https://example.com/", user: true));
        Assert.Equal([new Uri("https://example.com/")], _browser.Prompts);
        Assert.Equal(HtmlLoadState.Loaded, overlay.LoadState);
    }

    [Fact]
    public async Task AFileThatIsNotUtf8FailsTheLoad()
    {
        var path = Path.Combine(_dir, "notes.md");
        File.WriteAllBytes(path, [0x23, 0x20, 0xFF, 0xFE]);
        var overlay = Open(path);

        var (_, view) = await Realize(overlay);

        Assert.Equal(HtmlLoadState.Failed, overlay.LoadState);
        Assert.Equal($"not a UTF-8 text file: {path}", overlay.LoadError);
        Assert.Empty(view.Served);
        Assert.Empty(view.Calls);
    }

    [Fact]
    public async Task AReloadReadsTheFileAgain()
    {
        var path = Write("notes.md", "# One");
        var overlay = Open(path);
        var (page, view) = await Realize(overlay);
        File.WriteAllText(path, "# Two");

        Assert.Null(_registry.Reload(_store, _session.Id, HtmlReloadTarget.Current));
        await page.FileRead;

        Assert.Equal(MarkdownPage.Html("# Two", new Dictionary<string, int>(), [], MarkdownAssets.Style),
                     Encoding.UTF8.GetString(view.Served[^1].Files["/"].Bytes));
        Assert.Equal("navigate " + Address(overlay, 2), view.Calls[^1]);
    }

    [Fact]
    public async Task AThemeChangeLoadsTheDocumentAgain()
    {
        var overlay = Open(Write("notes.md", "# One"));
        var (page, view) = await Realize(overlay);
        view.Load(Address(overlay, 1), Address(overlay, 1), null);

        await page.ApplyThemeAsync(new HtmlOverlayTheme("#ffffff", "#000000", dark: false));
        await page.FileRead;

        Assert.Contains("color-scheme: light", view.DocumentScripts[^1], StringComparison.Ordinal);
        Assert.Equal("navigate " + Address(overlay, 2), view.Calls[^1]);
    }

    [Fact]
    public async Task AReadOrARenderThatEndsAfterTheCloseOrANewerLoadIsDropped()
    {
        var path = Write("notes.md", "# One");
        var overlay = Open(path);
        var reads = new List<TaskCompletionSource<(MarkdownProbe?, string?)>>();
        _read = _ =>
        {
            reads.Add(new TaskCompletionSource<(MarkdownProbe?, string?)>());
            return reads[^1].Task;
        };
        var view = new FakeHtmlPageView();
        var page = await _registry.RealizeAsync(overlay, () => Task.FromResult<IHtmlPageView>(view));
        Assert.Null(_registry.Reload(_store, _session.Id, HtmlReloadTarget.Original));
        var probe = MarkdownProbe.Load(path, out _);

        reads[0].SetResult((probe, null));
        Assert.Empty(view.Served);
        reads[1].SetResult((probe, null));
        Assert.Single(view.Served);

        var rendering = new TaskCompletionSource();
        view.Evaluation = rendering.Task;
        view.Load(Address(overlay, 2), Address(overlay, 2), null);
        Assert.Null(_registry.Reload(_store, _session.Id, HtmlReloadTarget.Original));
        rendering.SetResult();
        await page.Rendering;
        Assert.Equal(HtmlLoadState.Loading, overlay.LoadState);

        Assert.True(_store.CloseOverlay(_session.Id));
        reads[2].SetResult((null, "unreadable markdown file: " + path));
        Assert.Single(view.Served);
        Assert.NotEqual(HtmlLoadState.Failed, page.LoadState);
    }

    [Fact]
    public async Task AMarkdownPageStaysInItsOverlayAndHasNoExplorerOrLinkButtons()
    {
        var path = Write("notes.md", "# One");
        var overlay = Open(path);
        var (page, _) = await Realize(overlay);

        Assert.Equal(OverlayHtmlError.MarkdownInOverlay, page.Navigate(HtmlNavigation.Browser));
        Assert.Empty(_browser.Opened);
        Assert.Equal(OverlayHtmlError.FinderRequiresFile, page.Navigate(HtmlNavigation.Finder));

        var strip = HtmlOverlayStrip.From(overlay, HtmlLoadState.Loaded, null, null);
        Assert.False(strip.Explorer);
        Assert.False(strip.CopyLink);
        Assert.Equal("notes.md", strip.Identity);
        Assert.Equal(path, strip.IdentityTip);
    }

    [Fact]
    public void TheAssetsCarryTheRendererInDependencyOrderAndTheStylesheet()
    {
        var library = MarkdownAssets.Script.IndexOf("markdown-it 14.1.0", StringComparison.Ordinal);
        var highlight = MarkdownAssets.Script.IndexOf("Highlight.js v11.11.1", StringComparison.Ordinal);
        var render = MarkdownAssets.Script.IndexOf("getElementById('agterm-markdown')", StringComparison.Ordinal);

        Assert.True(library >= 0 && library < highlight && highlight < render, $"{library} {highlight} {render}");
        Assert.Contains("--agterm-foreground", MarkdownAssets.Style, StringComparison.Ordinal);
    }
}
