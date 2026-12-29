namespace AgTerm.Core.Install;

/// <summary>
/// The programs of Windows that installed hooks start. A hook names them by full path: an agent looks a bare
/// name up in PATH, and Claude Code first in the project directory, so another file with that name could run.
/// </summary>
internal static class SystemTool
{
    private const string CmdName = "cmd.exe";
    private const string PowerShellName = "powershell.exe";

    public static readonly string Cmd = Path.Join(Environment.SystemDirectory, CmdName);
    public static readonly string PowerShell =
        Path.Join(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", PowerShellName);

    public static bool IsCmd(string? program) => Names(program, CmdName, @"\System32\cmd.exe");

    public static bool IsPowerShell(string? program) =>
        Names(program, PowerShellName, @"\System32\WindowsPowerShell\v1.0\powershell.exe");

    // Earlier versions wrote the bare name. The Windows directory is not compared: a profile can come from another PC.
    private static bool Names(string? program, string bareName, string systemPath) => program is not null &&
        (program.Equals(bareName, StringComparison.OrdinalIgnoreCase) ||
         program.EndsWith(systemPath, StringComparison.OrdinalIgnoreCase));
}
