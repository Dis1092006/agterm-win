using AgTerm.Terminal;

namespace AgTerm.Terminal.Tests;

/// <summary>
/// Argv -> CreateProcessW command line. The section 6 session.new --command contract is argv semantics
/// (engine execs argv[0] directly, no shell interpretation); on Windows CreateProcess takes one
/// string, so the quoting must be the exact inverse of CommandLineToArgvW / MSVCRT parsing rules -
/// otherwise arguments with spaces/quotes/backslashes would not survive the trip into the child.
/// </summary>
public class WindowsCommandLineTests
{
    [Theory]
    // plain args need no quoting
    [InlineData(new[] { "cmd", "/c", "echo" }, "cmd /c echo")]
    // whitespace forces quotes
    [InlineData(new[] { "C:\\Program Files\\pwsh.exe", "-NoLogo" }, "\"C:\\Program Files\\pwsh.exe\" -NoLogo")]
    // an empty argument must survive as ""
    [InlineData(new[] { "app", "" }, "app \"\"")]
    // embedded quote is backslash-escaped
    [InlineData(new[] { "app", "say \"hi\"" }, "app \"say \\\"hi\\\"\"")]
    // backslashes before an embedded quote double, lone backslashes do not
    [InlineData(new[] { "app", "dir\\sub" }, "app dir\\sub")]
    [InlineData(new[] { "app", "back\\\"slash" }, "app \"back\\\\\\\"slash\"")]
    // trailing backslash inside a quoted arg doubles before the closing quote
    [InlineData(new[] { "app", "trail space\\" }, "app \"trail space\\\\\"")]
    public void FromArgv_quotes_like_CommandLineToArgvW_inverse(string[] argv, string expected)
    {
        Assert.Equal(expected, WindowsCommandLine.FromArgv(argv));
    }

    [Fact]
    public void FromArgv_rejects_empty_argv()
    {
        Assert.Throws<ArgumentException>(() => WindowsCommandLine.FromArgv(Array.Empty<string>()));
    }

    // cmd.exe does not read \" as a quote, so ForCmdShell leaves the command as it is and only
    // adds the outer quotes that /s strips.
    [Theory]
    [InlineData("cmd.exe", "echo hi", "cmd.exe /s /c \"echo hi\"")]
    [InlineData("cmd.exe", "\"C:\\a b\\t.cmd\" \"x y\" & echo \"q\"",
        "cmd.exe /s /c \"\"C:\\a b\\t.cmd\" \"x y\" & echo \"q\"\"")]
    [InlineData("C:\\Win Dir\\cmd.exe", "dir", "\"C:\\Win Dir\\cmd.exe\" /s /c \"dir\"")]
    [InlineData("cmd.exe", "", "cmd.exe /s /c \"\"")]
    public void ForCmdShell_passes_the_command_to_cmd_unchanged(string comspec, string command, string expected)
    {
        Assert.Equal(expected, WindowsCommandLine.ForCmdShell(comspec, command));
    }

    [Fact]
    public void CmdShellArgv_describes_the_child_ForCmdShell_starts()
    {
        Assert.Equal(["cmd.exe", "/s", "/c", "echo \"a b\""],
            WindowsCommandLine.CmdShellArgv("cmd.exe", "echo \"a b\""));
    }

    [Theory]
    [InlineData(new[] { "captured-tool", "--resume" }, true)]
    [InlineData(new[] { "ls", "C:\\dir with space\\x" }, true)]
    [InlineData(new[] { "echo", "na\u00EFve_1.0+2~x:y/z" }, true)]
    [InlineData(new[] { "echo", "a&calc" }, false)]
    [InlineData(new[] { "echo", "a;calc" }, false)]
    [InlineData(new[] { "echo", "$(calc)" }, false)]
    [InlineData(new[] { "echo", "a|b" }, false)]
    [InlineData(new[] { "echo", "%PATH%" }, false)]
    [InlineData(new[] { "echo", "a`calc" }, false)]
    [InlineData(new[] { "echo", "say \"hi\"" }, false)]
    [InlineData(new[] { "echo", "a>b" }, false)]
    [InlineData(new[] { "echo", "a^b" }, false)]
    [InlineData(new[] { "echo", "a!b" }, false)]
    [InlineData(new[] { "echo", "*.txt" }, false)]
    [InlineData(new[] { "calc&" }, false)]
    [InlineData(new[] { "echo", "na\u00EFve" }, true)]
    [InlineData(new[] { "echo", "x y\u201D;calc;\u201Cz" }, false)]
    [InlineData(new[] { "echo", "a\u2018b" }, false)]
    [InlineData(new[] { "echo", "a\u2019b" }, false)]
    [InlineData(new[] { "echo", "a\u201Ab" }, false)]
    [InlineData(new[] { "echo", "a\u201Bb" }, false)]
    [InlineData(new[] { "echo", "a\u201Cb" }, false)]
    [InlineData(new[] { "echo", "a\u201Db" }, false)]
    [InlineData(new[] { "echo", "a\u201Eb" }, false)]
    [InlineData(new[] { "echo", "a\u2013b" }, false)]
    [InlineData(new[] { "echo", "a\u2014b" }, false)]
    [InlineData(new[] { "echo", "a\u0085b" }, false)]
    [InlineData(new[] { "echo", "a\u00A0b" }, false)]
    [InlineData(new[] { "tool", "--opt=value" }, false)]
    [InlineData(new[] { "tool", "a,b" }, false)]
    public void IsInertForShells_accepts_only_text_neither_pwsh_nor_cmd_acts_on(string[] argv, bool expected)
    {
        Assert.Equal(expected, WindowsCommandLine.IsInertForShells(argv));
    }

    // cmd takes the text after /c raw: \" is not a quote to it
    [Theory]
    [InlineData(new[] { @"C:\Windows\System32\cmd.exe", "/s", "/c", "\"C:\\a b\\t.cmd\" \"x\"" },
        "C:\\Windows\\System32\\cmd.exe /s /c \"\"C:\\a b\\t.cmd\" \"x\"\"")]
    [InlineData(new[] { "cmd", "/d", "/s", "/k", "echo \"hi\"" }, "cmd /d /s /k \"echo \"hi\"\"")]
    [InlineData(new[] { "cmd", "/c", "echo \"hi\"" }, "cmd /c \"echo \\\"hi\\\"\"")]
    [InlineData(new[] { "tool", "/s", "/c", "a \"b\"" }, "tool /s /c \"a \\\"b\\\"\"")]
    [InlineData(new[] { "cmd", "/s", "/c", "echo", "hi" }, "cmd /s /c echo hi")]
    public void ForCreation_gives_cmd_its_command_as_raw_text(string[] argv, string expected) =>
        Assert.Equal(expected, WindowsCommandLine.ForCreation(argv));
}
