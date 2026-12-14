using AgTerm.ControlServer;
using AgTerm.Core.Model;
using AgTerm.Core.Protocol;
using Xunit;

namespace AgTerm.ControlServer.Tests;

// session.overlay.open --persistent and browser.clear in the headless host (upstream 8bf81a57,
// ControlServerTests and ControlServerSessionActionsTests). The headless host has no web view, so its
// store holds no data and a clear only runs the checks.
public sealed class HeadlessPersistentBrowserTests : IDisposable
{
    private readonly string _stateDir = Path.Combine(Path.GetTempPath(), "agterm-persistent-" + Guid.NewGuid().ToString("N"));
    private HeadlessHost? _host;
    private ControlPipeClient? _client;

    public HeadlessPersistentBrowserTests() => Directory.CreateDirectory(_stateDir);

    public void Dispose()
    {
        _host?.Dispose();
        try { Directory.Delete(_stateDir, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private string ProfileFile => Path.Combine(_stateDir, BrowserProfile.FileName);

    private void StartHost()
    {
        _host = new HeadlessHost(new HeadlessHostOptions
        {
            StateDir = _stateDir,
            ConfigDir = _stateDir,
            PipeName = "agterm-test-" + Guid.NewGuid().ToString("N"),
        });
        _host.Start();
        _client = new ControlPipeClient(_host.PipeName);
    }

    private Task<ControlResponse> Send(Command cmd, string? target = null, ControlArgs? args = null) =>
        Task.Factory.StartNew(() => _client!.Send(new ControlRequest { Cmd = cmd, Target = target, Args = args }),
            CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private async Task<string> SelectedSession() =>
        (await Send(Command.Tree)).Result!.Tree!.Workspaces.SelectMany(w => w.Sessions).Single(s => s.Active).Id;

    private Task<ControlResponse> OpenPersistent(string target) =>
        Send(Command.SessionOverlayOpen, target, new ControlArgs { Url = "https://example.com/", Persistent = true });

    [Fact]
    public async Task APersistentPageCreatesTheProfileAndShowsInTheTree()
    {
        StartHost();
        var id = await SelectedSession();

        var response = await OpenPersistent(id);

        Assert.True(response.Ok, response.Error);
        Assert.True(_host!.Store.SessionWithId(Guid.Parse(id))!.HtmlOverlay!.Persistent);
        Assert.True(File.Exists(ProfileFile));
        var node = (await Send(Command.Tree)).Result!.Tree!.Workspaces.SelectMany(w => w.Sessions).Single(s => s.Id == id);
        Assert.True(Assert.Single(node.HtmlOverlays!).Persistent);
    }

    [Fact]
    public async Task AnInMemoryPageLeavesTheProfileAlone()
    {
        StartHost();
        var id = await SelectedSession();

        var response = await Send(Command.SessionOverlayOpen, id, new ControlArgs { Url = "https://example.com/" });

        Assert.True(response.Ok, response.Error);
        Assert.False(_host!.Store.SessionWithId(Guid.Parse(id))!.HtmlOverlay!.Persistent);
        Assert.False(File.Exists(ProfileFile));
    }

    [Fact]
    public async Task AMalformedProfileRefusesTheOpenAndLeavesTheSlotEmpty()
    {
        File.WriteAllText(ProfileFile, "nope");
        StartHost();
        var id = await SelectedSession();

        var response = await OpenPersistent(id);

        Assert.Equal($"session.overlay.open: browser profile is not a UUID: {ProfileFile}", response.Error);
        Assert.Null(_host!.Store.SessionWithId(Guid.Parse(id))!.HtmlOverlay);
    }

    [Fact]
    public async Task ClearWithNothingSavedIsOkAndCreatesNoProfile()
    {
        StartHost();

        var response = await Send(Command.BrowserClear);

        Assert.True(response.Ok, response.Error);
        Assert.False(File.Exists(ProfileFile));
    }

    [Fact]
    public async Task AnOpenPersistentPageRefusesTheClearUntilItsSessionIsGone()
    {
        StartHost();
        var id = await SelectedSession();
        Assert.True((await OpenPersistent(id)).Ok);

        Assert.Equal("browser.clear: 1 persistent page still open", (await Send(Command.BrowserClear)).Error);

        Assert.True((await Send(Command.SessionOverlayClose, id)).Ok);
        var cleared = await Send(Command.BrowserClear);
        Assert.True(cleared.Ok, cleared.Error);
    }

    [Fact]
    public async Task ClearTakesNoTarget()
    {
        StartHost();
        var id = await SelectedSession();

        Assert.Equal("browser.clear takes no target or --window", (await Send(Command.BrowserClear, id)).Error);
    }
}
