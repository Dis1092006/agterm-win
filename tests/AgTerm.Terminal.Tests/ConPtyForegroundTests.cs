using System.Diagnostics;
using AgTerm.Core.Model;
using AgTerm.Terminal.Tests.Keyboard;

namespace AgTerm.Terminal.Tests;

/// <summary>What <see cref="ConPtySession.ReadForeground"/> sees with real processes.</summary>
public sealed class ConPtyForegroundTests : IDisposable
{
    private static readonly string Cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
    private static readonly string PowerShell =
        Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
    private static readonly string GitBash =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Git\bin\bash.exe");

    private readonly string _dir = Directory.CreateTempSubdirectory("agterm fg-").FullName;
    private readonly List<ConPtySession> _sessions = [];

    private string Tool => Path.Combine(_dir, "tool.exe");

    public ConPtyForegroundTests()
    {
        File.Copy(Path.Combine(Environment.SystemDirectory, "PING.EXE"), Tool);
        Directory.CreateDirectory(Path.Combine(_dir, "sub"));
    }

    public void Dispose()
    {
        foreach (var session in _sessions) session.Dispose();
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    private ConPtySession Start(params string[] argv)
    {
        var session = ConPtySession.Start(new ConPtyStartInfo { Argv = argv, Cwd = _dir });
        _sessions.Add(session);
        return session;
    }

    private static PaneForeground WaitFor(ConPtySession session, Func<PaneForeground, bool> predicate)
    {
        var clock = Stopwatch.StartNew();
        PaneForeground? last = null;
        while (clock.Elapsed < TimeSpan.FromSeconds(20))
        {
            last = session.ReadForeground();
            if (last is not null && predicate(last)) return last;
            Thread.Sleep(50);
        }
        Assert.Fail($"Timed out; last seen: idle={last?.IsIdleShell} argv=[{string.Join("|", last?.Argv ?? [])}] cwd={last?.WorkingDirectory}");
        return null!;
    }

    private static bool Runs(PaneForeground foreground, string name) =>
        !foreground.IsIdleShell && Path.GetFileName(foreground.ExecutablePath) == name;

    [Fact]
    public void An_idle_cmd_reports_the_directory_it_changed_to()
    {
        var session = Start(Cmd, "/Q", "/D");
        session.WriteText("cd sub\r\n");

        var foreground = WaitFor(session, f => f.WorkingDirectory?.EndsWith("sub", StringComparison.Ordinal) == true);

        Assert.True(foreground.IsIdleShell);
        Assert.Equal(Path.Combine(_dir, "sub"), foreground.WorkingDirectory);
    }

    [Fact]
    public void A_program_started_in_a_shell_is_read_with_its_arguments_and_directory()
    {
        var session = Start(Cmd, "/Q", "/D");
        session.WriteText("cd sub\r\n..\\tool.exe -n 30 \"127.0.0.1\"\r\n");

        var foreground = WaitFor(session, f => Runs(f, "tool.exe"));

        Assert.Equal(["-n", "30", "127.0.0.1"], foreground.Argv!.Skip(1));
        Assert.Equal(Tool, foreground.ExecutablePath);
        Assert.Equal(Path.Combine(_dir, "sub"), foreground.WorkingDirectory);
    }

    [Fact]
    public void A_command_pane_reports_its_own_program()
    {
        var foreground = WaitFor(Start(Tool, "-n", "30", "127.0.0.1"), f => Runs(f, "tool.exe"));

        Assert.Equal([Tool, "-n", "30", "127.0.0.1"], foreground.Argv);
        Assert.Equal(_dir, foreground.WorkingDirectory);
    }

    // npm installs its programs this way: a .cmd file that PowerShell starts through cmd.exe
    [Fact]
    public async Task A_cmd_file_started_from_PowerShell_can_be_started_again()
    {
        File.WriteAllText(Path.Combine(_dir, "shim.cmd"), "@\"%~dp0tool.exe\" -n 30 %1\r\n");
        var session = Start(PowerShell, "-NoLogo", "-NoProfile");
        session.WriteText("& '.\\shim.cmd' \"127.0.0.1\"\r\n");
        var foreground = WaitFor(session, f => Runs(f, "cmd.exe"));

        var copy = Start([foreground.ExecutablePath!, .. foreground.Argv!.Skip(1)]);

        Assert.Contains("shim.cmd", foreground.Argv![^1]);
        // a wrong quote makes cmd print an error and exit
        await Task.Delay(TimeSpan.FromSeconds(2));
        Assert.False(copy.Exited.IsCompleted);
    }

    [Fact]
    public async Task A_cmd_command_with_quotes_runs_as_written()
    {
        var session = Start(Cmd, "/d", "/s", "/c", $"\"{Tool}\" -n 1 \"127.0.0.1\"");

        Assert.Equal(0, await session.Exited.WaitAsync(TimeSpan.FromSeconds(20)));
    }

    [SkippableFact]
    public void Git_Bash_finds_a_native_program_and_its_own()
    {
        SkipTestException.If(!File.Exists(GitBash), "Git Bash is not installed");
        var session = Start(GitBash, "--noprofile", "--norc", "-i");
        WaitFor(session, f => f.IsIdleShell);
        Thread.Sleep(3000);
        session.WriteText("./tool.exe -n 30 127.0.0.1\r");
        WaitFor(session, f => Runs(f, "tool.exe"));

        session.WriteText("\u0003");
        WaitFor(session, f => f.IsIdleShell);
        session.WriteText("sleep 30\r");

        Assert.Equal("30", WaitFor(session, f => Runs(f, "sleep.exe")).Argv![1]);
    }

    [Fact]
    public void Panes_that_share_one_process_list_each_find_their_own_program()
    {
        var program = Start(Cmd, "/Q", "/D");
        var idle = Start(Cmd, "/Q", "/D");
        program.WriteText("tool.exe -n 30 127.0.0.1\r\n");
        WaitFor(program, f => Runs(f, "tool.exe"));
        var processes = new ConsoleProcessList();

        Assert.True(idle.ReadForeground(processes)!.IsIdleShell);
        Assert.True(Runs(program.ReadForeground(processes)!, "tool.exe"));

        // the list is read once: a program that starts later is not in it
        idle.WriteText("tool.exe -n 30 127.0.0.1\r\n");
        WaitFor(idle, f => Runs(f, "tool.exe"));
        Assert.True(idle.ReadForeground(processes)!.IsIdleShell);
    }

    [Fact]
    public void A_closed_pane_cannot_be_read()
    {
        var session = Start(Cmd, "/Q", "/D");
        WaitFor(session, f => f.IsIdleShell);
        session.Dispose();

        Assert.Null(session.ReadForeground());
    }
}
