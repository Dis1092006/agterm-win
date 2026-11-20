using AgTerm.ControlServer;
using AgTerm.Core.Model;
using AgTerm.Core.Protocol;
using Xunit;

namespace AgTerm.ControlServer.Tests;

// session.overlay.open --markdown and a clicked markdown path in the headless host (upstream #866,
// ControlServer+MarkdownPage.swift). The host checks the file before the page opens; the page itself
// is rendered by the app.
public sealed class HeadlessMarkdownPageTests : IDisposable
{
    private readonly string _stateDir;
    private readonly HeadlessHost _host;
    private readonly ControlPipeClient _client;

    public HeadlessMarkdownPageTests()
    {
        _stateDir = Path.Combine(Path.GetTempPath(), "agterm-headless-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_stateDir);
        _host = new HeadlessHost(new HeadlessHostOptions
        {
            StateDir = _stateDir,
            ConfigDir = _stateDir,
            PipeName = "agterm-test-" + Guid.NewGuid().ToString("N"),
        });
        _host.Start();
        _client = new ControlPipeClient(_host.PipeName);
    }

    public void Dispose()
    {
        _host.Dispose();
        try
        {
            Directory.Delete(_stateDir, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private Task<ControlResponse> Send(Command cmd, string? target, ControlArgs? args = null) =>
        Task.Factory.StartNew(() => _client.Send(new ControlRequest { Cmd = cmd, Target = target, Args = args }),
            CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private async Task<string> SelectedSession() =>
        (await Send(Command.Tree, null)).Result!.Tree!
            .Workspaces.SelectMany(w => w.Sessions).Single(s => s.Active).Id;

    private Session StoreSession(string id) => _host.Store.SessionWithId(Guid.Parse(id))!;

    private string Document(string name = "doc.md")
    {
        var path = Path.Combine(_stateDir, name);
        File.WriteAllText(path, "# Doc\n");
        return path;
    }

    private Task<ControlResponse> OpenMarkdown(string target, string path) =>
        Send(Command.SessionOverlayOpen, target, new ControlArgs { MarkdownFile = path });

    [Fact]
    public async Task AMarkdownFileOpensAndAnUnreadableOneOpensNothing()
    {
        var id = await SelectedSession();
        var missing = Path.Combine(_stateDir, "missing.md");
        var folder = Directory.CreateDirectory(Path.Combine(_stateDir, "folder.md")).FullName;
        var big = Path.Combine(_stateDir, "big.md");
        using (var stream = File.Create(big))
            stream.SetLength(MarkdownPage.MaxBytes + 1);

        Assert.Equal($"session.overlay.open: unreadable markdown file: {missing}", (await OpenMarkdown(id, missing)).Error);
        Assert.Equal($"session.overlay.open: unreadable markdown file: {folder}", (await OpenMarkdown(id, folder)).Error);
        Assert.Equal($"session.overlay.open: markdown file too large (over 4 MB): {big}", (await OpenMarkdown(id, big)).Error);
        Assert.Null(StoreSession(id).HtmlOverlay);

        var doc = Document();
        var response = await OpenMarkdown(id, doc);

        Assert.True(response.Ok, response.Error);
        var page = StoreSession(id).HtmlOverlay!;
        Assert.Equal(new HtmlSource.Markdown(doc), page.Source);
        Assert.False(page.Navigation);
        Assert.False(page.Javascript);
    }

    [Fact]
    public async Task TheTreeNamesTheDocument()
    {
        var id = await SelectedSession();
        var doc = Document();
        await OpenMarkdown(id, doc);

        var node = (await Send(Command.Tree, null)).Result!.Tree!
            .Workspaces.SelectMany(w => w.Sessions).Single(s => s.Id == id);

        var page = Assert.Single(node.HtmlOverlays!);
        Assert.Equal(doc, page.Markdown);
        Assert.Null(page.File);
        Assert.Null(page.Image);
    }

    [Fact]
    public async Task AHiddenSlotIsNamedBeforeTheFileIsChecked()
    {
        var id = await SelectedSession();
        await Send(Command.SessionOverlayOpen, id, new ControlArgs { Command = "cat" });
        await Send(Command.SessionOverlayHide, id);

        var response = await OpenMarkdown(id, Path.Combine(_stateDir, "missing.md"));

        Assert.Equal(OverlayVisibilityError.Hidden, response.Error);
    }

    [Fact]
    public async Task AClickedMarkdownFileOpensNearlyFullSizeWithoutSelectingItsSession()
    {
        var id = await SelectedSession();
        var other = (await Send(Command.SessionNew, null)).Result!.Id!;
        Assert.Equal(other, await SelectedSession());
        var doc = Document();

        Assert.True(_host.Actions.CanShowLinkOverlay(Guid.Parse(id)));
        Assert.True(_host.Actions.OpenMarkdownLink(Guid.Parse(id), doc));

        var session = StoreSession(id);
        Assert.Equal(new HtmlSource.Markdown(doc), session.HtmlOverlay!.Source);
        Assert.Equal(HeadlessControlActions.MarkdownLinkSizePercent, session.OverlaySizePercent);
        Assert.Equal(95, HeadlessControlActions.MarkdownLinkSizePercent);
        Assert.Equal(other, await SelectedSession());
    }

    [Fact]
    public async Task AClickedMarkdownFileIsRefusedOverAHudAZoomedTerminalOrAnOccupiedSlot()
    {
        var id = await SelectedSession();
        var session = Guid.Parse(id);
        var doc = Document();

        Assert.False(_host.Actions.OpenMarkdownLink(Guid.NewGuid(), doc));

        Assert.True((await Send(Command.SessionHudOpen, id, new ControlArgs { Message = "building" })).Ok);
        Assert.False(_host.Actions.OpenMarkdownLink(session, doc));
        Assert.True(StoreSession(id).HudActive);
        await Send(Command.SessionHudClose, id);

        Assert.True((await Send(Command.SurfaceZoom, null, new ControlArgs { Mode = "show" })).Ok);
        Assert.False(_host.Actions.OpenMarkdownLink(session, doc));
        await Send(Command.SurfaceZoom, null, new ControlArgs { Mode = "hide" });

        await Send(Command.SessionOverlayOpen, id, new ControlArgs { Command = "cat" });
        Assert.False(_host.Actions.OpenMarkdownLink(session, doc));
        await Send(Command.SessionOverlayHide, id);
        Assert.False(_host.Actions.OpenMarkdownLink(session, doc));
        Assert.Null(StoreSession(id).HtmlOverlay);
    }
}
