using System.Text.Json;
using AgTerm.Cli;

namespace AgTerm.Xterm.Tests;

/// <summary>session.restart over real shells: ConPTY, the WebView2 page and agtermctl.</summary>
[Collection("webview2")]
public sealed class LiveRestartE2ETests : IDisposable
{
    private readonly string _stateDir = Directory.CreateTempSubdirectory("agterm-live-restart-e2e-").FullName;
    private readonly LiveControlHost _host;

    public LiveRestartE2ETests(WebView2Fixture webView)
    {
        var page = new Lazy<Task<XtermPage>>(() => webView.CreatePageAsync());
        _host = new LiveControlHost(new LiveControlHostOptions
        {
            StateDir = _stateDir,
            ConfigDir = _stateDir,
            HomeDirectory = _stateDir,
            PipeName = "agterm-live-restart-" + Guid.NewGuid().ToString("N"),
            DefaultShell = Environment.GetEnvironmentVariable("COMSPEC") ?? "cmd.exe",
            OpenSurface = async (request, cancellationToken) =>
            {
                var shared = await page.Value;
                return await webView.RunAsync(async _ =>
                    await XtermPaneSurface.OpenAsync(shared, request.Options, cancellationToken));
            },
        });
        _host.Start();
    }

    public void Dispose()
    {
        _host.Dispose();
        try { Directory.Delete(_stateDir, recursive: true); }
        catch (IOException) { }
    }

    private string Ctl(params string[] argv)
    {
        var (stdout, stderr) = (new StringWriter(), new StringWriter());
        var exit = Agtermctl.Run(argv, new CliEnvironment
        {
            GetEnv = key => key == "AGTERM_CONTROL_SOCKET" ? _host.PipeName : null,
            Out = stdout,
            Error = stderr,
        });
        Assert.True(exit == 0, $"agtermctl {string.Join(' ', argv)} failed ({exit}): {stderr}");
        return stdout.ToString();
    }

    private void WaitForText(string contains, string pane)
    {
        var text = "";
        Assert.True(SpinWait.SpinUntil(() =>
        {
            Thread.Sleep(100);
            text = Ctl("session", "text", "--all", "--pane", pane);
            return text.Contains(contains, StringComparison.Ordinal);
        }, TimeSpan.FromSeconds(30)), $"\"{contains}\" never came; last:\n{text}");
    }

    private JsonElement Restart(params string[] argv)
    {
        var json = Ctl(["session", "restart", "--json", .. argv]);
        return JsonDocument.Parse(json).RootElement.GetProperty("result").GetProperty("restart").Clone();
    }

    private JsonElement Node() => JsonDocument.Parse(Ctl("tree", "--json")).RootElement
        .GetProperty("result").GetProperty("tree").GetProperty("workspaces")[0].GetProperty("sessions")[0].Clone();

    private string? Token(string pane)
    {
        string? token = null;
        _host.Host.RunLocked(() =>
        {
            var session = _host.Host.Store.ActiveSession!;
            token = (pane == "left" ? session.Surface : session.SplitSurface)?.PaneToken;
        });
        return token;
    }

    [Theory]
    [InlineData("left")]
    [InlineData("right")]
    public void ALineRunsInANewShellOfTheSamePane(string pane)
    {
        if (pane == "right") Ctl("session", "split", "on");
        Ctl("session", "type", "--pane", pane, "echo old-%RANDOM%-shell\r");
        WaitForText("-shell", pane);
        var token = Token(pane)!;

        var receipt = Restart("--pane-id", token, "--command", "echo new-%AGTERM_PANE_ID%");

        Assert.NotEqual(receipt.GetProperty("oldPid").GetInt32(), receipt.GetProperty("newPid").GetInt32());
        WaitForText("new-" + token, pane);
        Assert.DoesNotContain("-shell", Ctl("session", "text", "--all", "--pane", pane));
        Assert.Equal(token, Token(pane));
        // the shell stays after the line
        Ctl("session", "type", "--pane", pane, "echo still-%AGTERM_PANE_ID%\r");
        WaitForText("still-" + token, pane);
    }

    [Fact]
    public void WithoutALineTheRunningProgramRunsAgain()
    {
        WaitForText(">", "left");
        Assert.Equal("cmd", Node().GetProperty("foregroundShell").GetString());
        Assert.False(Node().TryGetProperty("foreground", out _));
        Ctl("session", "type", "ping -n 300 127.0.0.1\r");
        WaitForText("TTL", "left");
        Assert.Equal("300", Node().GetProperty("foreground")[2].GetString());
        Assert.False(Node().TryGetProperty("foregroundShell", out _));

        var receipt = Restart("--pane", "left");

        var argv = receipt.GetProperty("replayedArgv").EnumerateArray().Select(item => item.GetString()).ToArray();
        Assert.Equal(["-n", "300", "127.0.0.1"], argv[1..]);
        WaitForText("TTL", "left");
    }
}
