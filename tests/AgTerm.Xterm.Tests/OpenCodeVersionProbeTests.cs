using System.Diagnostics;

namespace AgTerm.Xterm.Tests;

[Collection("process-environment")]
public sealed class OpenCodeVersionProbeTests : IDisposable
{
    private readonly string _root = Path.Join(Path.GetTempPath(), $"agterm opencode probe {Guid.NewGuid():N}");

    public OpenCodeVersionProbeTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Command(string lines)
    {
        var path = Path.Join(_root, "opencode.cmd");
        File.WriteAllText(path, $"@echo off\r\n{lines}\r\n");
        return path;
    }

    [Fact]
    public void The_output_of_the_version_command_is_returned() =>
        Assert.Equal("1.20.3 --version", OpenCodeVersionProbe.Run(Command("echo 1.20.3 %*"))?.Trim());

    [Fact]
    public void A_command_that_fails_or_is_missing_gives_no_version()
    {
        Assert.Null(OpenCodeVersionProbe.Run(Command("echo 1.20.3\r\nexit /b 1")));
        Assert.Null(OpenCodeVersionProbe.Run(Path.Join(_root, "missing.cmd")));
    }

    [Fact]
    public void The_command_does_not_see_the_session_of_this_app()
    {
        var previous = Environment.GetEnvironmentVariable("AGTERM_SESSION_ID");
        try
        {
            Environment.SetEnvironmentVariable("AGTERM_SESSION_ID", "outer");
            Assert.Equal("[]", OpenCodeVersionProbe.Run(Command("echo [%AGTERM_SESSION_ID%]"))?.Trim());
        }
        finally { Environment.SetEnvironmentVariable("AGTERM_SESSION_ID", previous); }
    }

    [Fact]
    public void A_command_that_hangs_is_stopped_with_its_children()
    {
        var pidFile = Path.Join(_root, "pid.txt");
        var hang = Command($"powershell -NoProfile -Command \"Set-Content -LiteralPath '{pidFile}' $PID; Start-Sleep 60\"");

        // Long enough for the child to start and write its id.
        Assert.Null(OpenCodeVersionProbe.Run(hang, TimeSpan.FromSeconds(8)));

        var pid = int.Parse(File.ReadAllText(pidFile));
        // Windows ends a killed process a moment later. A child that was not killed sleeps for 60 seconds.
        using var child = Process.GetProcesses().FirstOrDefault(process => process.Id == pid);
        Assert.True(child is null || child.WaitForExit(TimeSpan.FromSeconds(10)), "The child is still running.");
    }
}
