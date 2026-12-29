using System.Diagnostics;

namespace AgTerm.Terminal.Tests;

/// <summary>The line session.restart types into the new shell must give the program its exact arguments.</summary>
public class ShellReplayLineTests
{
    [Theory]
    [InlineData("pwsh.exe", "& 'tool' 'an id' 'it''s' '\"q\"' '$HOME;x' ''", "tool", "an id", "it's", "\"q\"", "$HOME;x", "")]
    [InlineData("pwsh.exe", "& 'tool' 'a‘‘b’’'", "tool", "a‘b’")]
    [InlineData("powershell.exe", "& 'tool' 'an id' '$HOME'", "tool", "an id", "$HOME")]
    [InlineData("cmd.exe", "tool \"an id\"", "tool", "an id")]
    [InlineData(@"C:\Program Files\Git\bin\bash.exe", "'tool' 'an id' '$HOME'", "tool", "an id", "$HOME")]
    [InlineData("nu.exe", "tool \"an id\"", "tool", "an id")]
    // npm, started through cmd: PowerShell leaves the inner quotes of a cmd command alone
    [InlineData("pwsh.exe", "& 'cmd' '/d' '/s' '/c' '\"C:\\n b\\npm.cmd\" run dev'", "cmd", "/d", "/s", "/c", "\"C:\\n b\\npm.cmd\" run dev")]
    [InlineData("powershell.exe", "& 'cmd' '/s' '/c' '\"C:\\n b\\npm.cmd\" run dev'", "cmd", "/s", "/c", "\"C:\\n b\\npm.cmd\" run dev")]
    public void The_line_is_quoted_for_the_shell_that_reads_it(string shell, string line, params string[] argv) =>
        Assert.Equal(line, ShellReplayLine.For(shell, argv));

    [Theory]
    [InlineData("powershell.exe", "tool", "say \"hi\"")]
    [InlineData("powershell.exe", "tool", "")]
    [InlineData("powershell.exe", "tool", @"C:\my dir\")]
    [InlineData("pwsh.exe", "cmd", "/s", "/c", "\"C:\\n b\\npm.cmd\"")]
    [InlineData("pwsh.exe", "cscript", "x.js", "say \"hi\"")]
    [InlineData("cmd.exe", "tool", "%PATH%")]
    [InlineData("cmd.exe", "tool", "a&b")]
    [InlineData("nu.exe", "tool", "$x")]
    [InlineData("bash.exe", "cmd", "/c", "dir")]
    public void Arguments_the_shell_would_change_are_refused(string shell, params string[] argv) =>
        Assert.Null(ShellReplayLine.For(shell, argv));

    [Theory]
    [InlineData("pwsh.exe", "an id", "it's", "say \"hi\"", "$HOME;x", @"C:\my dir\", "a‘b’", "")]
    [InlineData("powershell.exe", "an id", "it's", "$HOME;x", @"C:\dir\", "a|b")]
    [InlineData("cmd.exe", "an id", @"C:\dir\", "a:b")]
    public void The_shell_passes_the_arguments_on_unchanged(string shell, params string[] arguments)
    {
        var directory = Directory.CreateTempSubdirectory("agterm-replay-");
        try
        {
            var echo = Path.Combine(directory.FullName, "echo.ps1");
            File.WriteAllText(echo, "[Console]::OutputEncoding=[Text.UTF8Encoding]::new($false); $args | % { \"<$_>\" }");
            var line = ShellReplayLine.For(shell,
                ["powershell.exe", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", echo, .. arguments])!;
            if (shell == "pwsh.exe") line = line.Replace("'powershell.exe'", "'pwsh.exe'");
            var script = Path.Combine(directory.FullName, shell == "cmd.exe" ? "run.cmd" : "run.ps1");
            File.WriteAllText(script, shell == "cmd.exe" ? "@" + line : line, new System.Text.UTF8Encoding(shell != "cmd.exe"));
            var start = new ProcessStartInfo(shell)
            {
                RedirectStandardOutput = true, StandardOutputEncoding = System.Text.Encoding.UTF8, CreateNoWindow = true,
            };
            foreach (var argument in shell == "cmd.exe"
                ? new[] { "/c", script } : ["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script])
                start.ArgumentList.Add(argument);
            using var process = Process.Start(start)!;
            var output = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            Assert.Equal(arguments.Select(a => $"<{a}>"), output.Split("\r\n", StringSplitOptions.RemoveEmptyEntries));
        }
        finally
        {
            directory.Delete(true);
        }
    }
}
