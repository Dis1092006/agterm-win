using AgTerm.Core.Model;

namespace AgTerm.Terminal.Tests;

/// <summary>Which process of a pane Duplicate as Companion copies, and with which arguments
/// (docs/PLATFORM-NOTES.md, "Duplicate as Companion").</summary>
public sealed class PaneProgramTests
{
    private const string Pwsh = @"C:\Program Files\PowerShell\7\pwsh.exe";
    private const string Cmd = @"C:\Windows\System32\cmd.exe";
    private const string Bash = @"C:\Program Files\Git\usr\bin\bash.exe";
    private const string Vim = @"C:\Program Files\Git\usr\bin\vim.exe";
    private const string Ping = @"C:\Windows\System32\PING.EXE";

    private static PaneProgram.Process Proc(
        int pid, int parent, string image, string? commandLine, long created = 0) =>
        new(pid, parent, created == 0 ? pid : created, image, commandLine);

    private static PaneForeground Describe(string image, string? commandLine) =>
        PaneProgram.Describe(Proc(1, 0, image, commandLine), () => @"C:\work", _ => false);

    [Theory]
    [InlineData(Pwsh, "pwsh.exe")]
    [InlineData(Pwsh, "\"C:\\Program Files\\PowerShell\\7\\pwsh.exe\" -NoLogo -NoProfile")]
    [InlineData(Pwsh, "pwsh -ExecutionPolicy Bypass -wd C:\\x")]
    [InlineData(Cmd, "cmd")]
    [InlineData(Cmd, "\"cmd\" /Q /D")]
    [InlineData(Cmd, "cmd /v:on")]
    [InlineData(Cmd, "C:/Windows/System32/cmd.exe /q")]
    [InlineData(Bash, "bash --login -i")]
    [InlineData(Bash, "bash --rcfile C:\\x\\rc -i")]
    [InlineData(@"C:\msys64\usr\bin\zsh.exe", "zsh -l")]
    public void A_shell_with_only_flags_is_idle(string image, string commandLine) =>
        Assert.True(Describe(image, commandLine).IsIdleShell);

    [Theory]
    [InlineData("pwsh.exe")]
    [InlineData("cmd.exe")]
    [InlineData("bash.exe")]
    public void A_shell_with_the_ports_integration_is_idle(string shell)
    {
        var argv = ShellIntegration.Inject([shell], @"C:\app\Integration");

        Assert.True(Describe(@"C:\bin\" + shell, WindowsCommandLine.FromArgv(argv)).IsIdleShell);
    }

    [Theory]
    [InlineData(Pwsh, "pwsh -NoExit -Command Get-Date")]
    [InlineData(Pwsh, "pwsh -c Get-Date")]
    [InlineData(Pwsh, "pwsh -File x.ps1")]
    [InlineData(Pwsh, "pwsh x.ps1")]
    [InlineData(Pwsh, "pwsh -enc AAAA")]
    [InlineData(Cmd, "cmd /c dir")]
    [InlineData(Cmd, "cmd /k dir")]
    [InlineData(Cmd, "cmd/c dir")]
    [InlineData(Bash, "bash -lc ls")]
    [InlineData(Bash, "bash script.sh")]
    [InlineData(Ping, "ping -n 30 127.0.0.1")]
    public void A_shell_that_runs_something_and_any_other_image_is_a_program(string image, string commandLine) =>
        Assert.False(Describe(image, commandLine).IsIdleShell);

    [Fact]
    public void Of_the_shells_only_cmd_keeps_its_process_directory_in_step_with_cd()
    {
        Assert.Equal(@"C:\work", Describe(Cmd, "cmd").WorkingDirectory);
        Assert.Null(Describe(Pwsh, "pwsh").WorkingDirectory);
        Assert.Null(Describe(Bash, "bash").WorkingDirectory);
        Assert.Equal(@"C:\work", Describe(Ping, "ping localhost").WorkingDirectory);
    }

    [Fact]
    public void A_program_keeps_its_arguments_and_names_its_image()
    {
        var program = Describe(Ping, "ping -n 30 \"a b\" \\\"q\\\"");

        Assert.Equal(["ping", "-n", "30", "a b", "\"q\""], program.Argv);
        Assert.Equal(Ping, program.ExecutablePath);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void A_command_line_that_cannot_be_read_gives_no_arguments(string? commandLine) =>
        Assert.Null(Describe(Ping, commandLine).Argv);

    // cmd reads everything after /c as raw text, so splitting it into arguments loses the quotes
    [Theory]
    [InlineData("cmd.exe /c \"\"C:\\n p\\tool.cmd\" --flag \"x y\"\"", "/c", "\"C:\\n p\\tool.cmd\" --flag \"x y\"")]
    [InlineData("cmd /d /s /c \"echo \"hi\"\"", "/c", "echo \"hi\"")]
    [InlineData("cmd /C dir /b", "/c", "dir /b")]
    [InlineData("cmd /k set X=1", "/k", "set X=1")]
    [InlineData("cmd /c \"C:\\n p\\tool.exe\"", "/c", "\"C:\\n p\\tool.exe\"")]
    [InlineData("cmd /c \"C:\\n p\\missing.exe\"", "/c", "C:\\n p\\missing.exe")]
    public void A_cmd_line_keeps_the_text_cmd_would_run(string commandLine, string mode, string text)
    {
        var program = PaneProgram.Describe(
            Proc(1, 0, Cmd, commandLine), () => @"C:\work", path => path == @"C:\n p\tool.exe");

        Assert.Equal(["/s", mode, text], program.Argv!.TakeLast(3));
    }

    [Fact]
    public void Cmds_other_switches_are_kept() =>
        Assert.Equal(["cmd", "/d", "/v:on", "/s", "/c", "dir"], Describe(Cmd, "cmd /d/v:on /c dir").Argv);

    private static int Find(PaneProgram.Process root, PaneProgram.Process[] others, params int[] dead) =>
        PaneProgram.Find(root, others, child => dead.Contains(child.ParentPid)).Pid;

    [Fact]
    public void An_idle_shell_without_children_is_the_foreground() =>
        Assert.Equal(1, Find(Proc(1, 0, Pwsh, "pwsh"), []));

    [Fact]
    public void The_walk_goes_through_nested_idle_shells_to_the_program() =>
        Assert.Equal(3, Find(
            Proc(1, 0, Pwsh, "pwsh"),
            [Proc(2, 1, Cmd, "cmd"), Proc(3, 2, Ping, "ping x"), Proc(4, 3, Ping, "ping y")]));

    [Fact]
    public void The_first_program_of_a_pipeline_is_taken() =>
        Assert.Equal(3, Find(
            Proc(1, 0, Pwsh, "pwsh"), [Proc(2, 1, Ping, "ping b", 20), Proc(3, 1, Ping, "ping a", 10)]));

    [Fact]
    public void A_child_older_than_its_parent_belongs_to_a_reused_pid() =>
        Assert.Equal(1, Find(Proc(1, 0, Pwsh, "pwsh", 50), [Proc(2, 1, Ping, "ping", 10)]));

    [Fact]
    public void A_program_is_not_walked_past() =>
        Assert.Equal(1, Find(Proc(1, 0, Ping, "ping"), [Proc(2, 1, Cmd, "cmd")]));

    // an msys program's parent is a fork that ended when it started the program
    [Fact]
    public void Under_bash_an_orphan_is_the_program() =>
        Assert.Equal(3, Find(Proc(1, 0, Bash, "bash -i"), [Proc(3, 2, Vim, "vim x")], 2));

    [Fact]
    public void Under_another_shell_an_orphan_is_left_alone() =>
        Assert.Equal(1, Find(Proc(1, 0, Pwsh, "pwsh"), [Proc(3, 2, Vim, "vim x")], 2));

    [Fact]
    public void A_process_whose_parent_is_alive_elsewhere_is_left_alone() =>
        Assert.Equal(1, Find(Proc(1, 0, Bash, "bash -i"), [Proc(3, 2, Vim, "vim x")]));

    // typed at the prompt of the pane it copies, it would otherwise start itself again without end
    [Fact]
    public void The_command_that_asks_for_the_copy_is_not_the_program()
    {
        const string ctl = @"C:\bin\agtermctl.exe";

        Assert.Equal(1, Find(
            Proc(1, 0, Pwsh, "pwsh"), [Proc(2, 1, ctl, "agtermctl session duplicate --companion")]));
        Assert.Equal(1, Find(
            Proc(1, 0, Pwsh, "pwsh"), [Proc(2, 1, ctl, "agtermctl session restart --pane left")]));
        Assert.Equal(2, Find(Proc(1, 0, Pwsh, "pwsh"), [Proc(2, 1, ctl, "agtermctl events --follow")]));
    }
}
