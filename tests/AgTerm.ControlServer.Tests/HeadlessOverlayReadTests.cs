using AgTerm.ControlServer;
using AgTerm.Core.Model;
using AgTerm.Core.Protocol;
using Xunit;

namespace AgTerm.ControlServer.Tests;

// session.overlay.copy and session.overlay.text (upstream 85a07bbf, ControlServerOverlayReadTests.swift).
// The port has only the session-wide slot, so a pane overlay is never there to read.
public sealed class HeadlessOverlayReadTests : IDisposable
{
    private readonly string _stateDir;
    private readonly HeadlessHost _host;
    private readonly ControlPipeClient _client;

    public HeadlessOverlayReadTests()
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

    private async Task<(string Id, FakeSurface Pane, FakeSurface Overlay)> SessionWithOverlay()
    {
        var id = await SelectedSession();
        var pane = new FakeSurface { ScreenText = "pane screen", Selection = "pane pick" };
        var overlay = new FakeSurface { ScreenText = "one\ntwo\nthree", Selection = "overlay pick" };
        _host.RunLocked(() => StoreSession(id).Surface = pane);
        Assert.True((await Send(Command.SessionOverlayOpen, id, new ControlArgs { Command = "cat" })).Ok);
        _host.RunLocked(() => StoreSession(id).OverlaySurface = overlay);
        return (id, pane, overlay);
    }

    [Fact]
    public async Task CopyAndTextReadTheOverlayNotThePaneUnderIt()
    {
        var (id, _, _) = await SessionWithOverlay();

        var copy = await Send(Command.SessionOverlayCopy, id);
        var text = await Send(Command.SessionOverlayText, id);
        var tail = await Send(Command.SessionOverlayText, id, new ControlArgs { Lines = 2 });

        Assert.Equal("""{"ok":true,"result":{"text":"overlay pick"}}""", ControlJson.Serialize(copy));
        Assert.Equal("""{"ok":true,"result":{"text":"one\ntwo\nthree"}}""", ControlJson.Serialize(text));
        Assert.Equal("two\nthree", tail.Result?.Text);
    }

    [Fact]
    public async Task CopyWithoutASelectionAndTextOfABlankScreen()
    {
        var (id, _, overlay) = await SessionWithOverlay();
        overlay.Selection = "";
        overlay.ScreenText = "";

        Assert.Equal("no selection", (await Send(Command.SessionOverlayCopy, id)).Error);
        var text = await Send(Command.SessionOverlayText, id);
        Assert.True(text.Ok, text.Error);
        Assert.Equal("", text.Result?.Text);
    }

    [Fact]
    public async Task AnUnrealizedOverlayIsNamedAsTheOverlay()
    {
        var (id, _, overlay) = await SessionWithOverlay();
        overlay.Realized = false;

        Assert.Equal("overlay not realized", (await Send(Command.SessionOverlayCopy, id)).Error);
        Assert.Equal("overlay not realized", (await Send(Command.SessionOverlayText, id)).Error);
    }

    [Fact]
    public async Task AFilledSlotWithoutASurfaceIsNotRealized()
    {
        var id = await SelectedSession();
        Assert.True((await Send(Command.SessionOverlayOpen, id, new ControlArgs { Command = "cat" })).Ok);

        Assert.Equal("overlay not realized", (await Send(Command.SessionOverlayText, id)).Error);
    }

    [Fact]
    public async Task AnEmptySlotHasNoOverlay()
    {
        var id = await SelectedSession();
        _host.RunLocked(() => StoreSession(id).Surface = new FakeSurface { Selection = "pane pick" });

        Assert.Equal("no overlay", (await Send(Command.SessionOverlayCopy, id)).Error);
        Assert.Equal("no overlay", (await Send(Command.SessionOverlayText, id)).Error);
    }

    [Fact]
    public async Task APaneOverlayIsNeverThereToRead()
    {
        var (id, _, _) = await SessionWithOverlay();

        Assert.Equal("no overlay", (await Send(Command.SessionOverlayCopy, id, new ControlArgs { Pane = "left" })).Error);
        Assert.Equal("no overlay", (await Send(Command.SessionOverlayText, id, new ControlArgs { Pane = "right" })).Error);
    }

    [Fact]
    public async Task AHudIsRefusedAndStaysUp()
    {
        var id = await SelectedSession();
        Assert.True((await Send(Command.SessionHudOpen, id, new ControlArgs { Message = "working" })).Ok);

        Assert.Equal(HudErrors.NoRead, (await Send(Command.SessionOverlayCopy, id)).Error);
        Assert.Equal(HudErrors.NoRead, (await Send(Command.SessionOverlayText, id)).Error);
        Assert.True(StoreSession(id).HudActive);
        Assert.Equal("no overlay", (await Send(Command.SessionOverlayText, id, new ControlArgs { Pane = "left" })).Error);

        Assert.True((await Send(Command.SessionHudClose, id)).Ok);
        Assert.Equal("no overlay", (await Send(Command.SessionOverlayText, id)).Error);
    }

    [Fact]
    public async Task AnHtmlPageIsRefused()
    {
        var id = await SelectedSession();
        var page = Path.Combine(_stateDir, "r.html");
        File.WriteAllText(page, "<p>hi</p>");
        Assert.True((await Send(Command.SessionOverlayOpen, id, new ControlArgs { Html = page, Cwd = _stateDir })).Ok);

        Assert.Equal(OverlayHtmlError.NoRead, (await Send(Command.SessionOverlayCopy, id)).Error);
        Assert.Equal(OverlayHtmlError.NoRead, (await Send(Command.SessionOverlayText, id)).Error);
    }

    [Fact]
    public async Task AnUnknownSessionIsReported()
    {
        var target = Guid.NewGuid().ToString();

        Assert.False((await Send(Command.SessionOverlayCopy, target)).Ok);
        Assert.False((await Send(Command.SessionOverlayText, target)).Ok);
    }
}
