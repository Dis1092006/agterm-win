using System.Diagnostics;
using System.Text;
using AgTerm.Core.Model;

namespace AgTerm.Terminal.Tests;

public sealed class ConPtyAgentDetectionTests : IDisposable
{
    private static readonly string Cmd =
        Environment.GetEnvironmentVariable("COMSPEC") ?? "cmd.exe";

    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(15);

    private readonly string _dir = Directory.CreateTempSubdirectory("agterm-agent-pty-").FullName;
    private readonly List<ConPtySession> _sessions = [];
    private readonly StringBuilder _output = new();

    public ConPtyAgentDetectionTests()
    {
        // The fake agents must print when they start, as real ones do: output is what makes the monitor look again.
        // A renamed PING.EXE prints nothing, because its texts are in a separate .mui file.
        File.Copy(Cmd, Binary("claude.exe"));
        File.Copy(Cmd, Binary("copilot.exe"));
        File.Copy(Cmd, Binary("codex.exe"));
    }

    private string Binary(string name) => Path.Combine(_dir, name);

    public void Dispose()
    {
        foreach (var session in _sessions)
        {
            session.Dispose();
        }
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private ConPtySession StartShell()
    {
        var session = ConPtySession.Start(new ConPtyStartInfo
        {
            Argv = [Cmd],
            CommandLine = $"\"{Cmd}\" /Q /D /K prompt ready$G",
            Cwd = _dir,
            OnOutput = bytes =>
            {
                lock (_output) _output.Append(Encoding.UTF8.GetString(bytes));
            },
        });
        _sessions.Add(session);
        return session;
    }

    private string Output()
    {
        lock (_output) return _output.ToString();
    }

    // cmd can lose a line that is typed after its child exits and before the next prompt
    private void WaitForPrompt() => WaitUntil(
        () =>
        {
            var output = Output();
            return output.LastIndexOf("ready>", StringComparison.Ordinal)
                > output.LastIndexOf("agent is up", StringComparison.Ordinal);
        },
        "the shell prompt");

    private void WaitUntil(Func<bool> predicate, string description)
    {
        var deadline = Stopwatch.StartNew();
        while (deadline.Elapsed < Budget)
        {
            if (predicate()) return;
            Thread.Sleep(20);
        }
        Assert.Fail($"Timed out waiting for: {description}; output:\n{Output()}");
    }

    [Fact]
    public void Direct_command_agent_is_detected_at_launch_and_cleared_on_exit()
    {
        var session = ConPtySession.Start(new ConPtyStartInfo
        {
            Argv = [Binary("copilot.exe"), "/D", "/K", "echo", "agent is up"],
            Cwd = _dir,
        });
        _sessions.Add(session);

        WaitUntil(() => session.CurrentAgent == SessionAgent.Copilot, "Copilot detected on direct launch");

        session.Kill();
        WaitUntil(() => session.CurrentAgent is null, "Copilot cleared after kill");
    }

    [Fact]
    public void Shell_pane_detects_agent_launch_and_clears_when_agent_exits_or_is_killed()
    {
        var events = new List<SessionAgent?>();
        var gate = new Lock();
        var session = StartShell();
        session.AgentChanged += agent =>
        {
            lock (gate) events.Add(agent);
        };

        Assert.Null(session.CurrentAgent);

        // Short-lived agent exits cleanly on its own without further user input.
        WaitForPrompt();
        var ping = Path.Combine(Environment.SystemDirectory, "PING.EXE");
        Assert.True(session.WriteText($"\"{Binary("codex.exe")}\" /D /C \"echo agent is up& {ping} -n 2 127.0.0.1 >nul\"\r"));
        WaitUntil(() => session.CurrentAgent == SessionAgent.Codex, "Codex detected in shell");
        WaitUntil(() => session.CurrentAgent is null, "Codex cleared after clean exit");

        // Long-lived agent killed externally clears immediately via kernel process wait.
        WaitForPrompt();
        Assert.True(session.WriteText($"\"{Binary("claude.exe")}\" /D /K echo agent is up\r"));
        WaitUntil(() => session.CurrentAgent == SessionAgent.Claude, "Claude detected in shell");

        var claudeProc = Process.GetProcessesByName("claude")
            .FirstOrDefault(p =>
            {
                try { return string.Equals(p.MainModule?.FileName, Binary("claude.exe"), StringComparison.OrdinalIgnoreCase); }
                catch { return false; }
            });
        Assert.NotNull(claudeProc);
        using (claudeProc)
        {
            claudeProc.Kill();
        }

        WaitUntil(() => session.CurrentAgent is null, "Claude cleared after external kill");

        lock (gate)
        {
            Assert.Contains(SessionAgent.Codex, events);
            Assert.Contains(SessionAgent.Claude, events);
            Assert.Null(events[^1]);
        }
    }
}
