using AgTerm.Core.Model;

namespace AgTerm.Terminal;

/// <summary>The line that makes a shell run a program with exactly the given arguments.</summary>
public static class ShellReplayLine
{
    // pwsh passes arguments to these the way Windows PowerShell does to every program
    private static readonly string[] LegacyPrograms = ["cmd", "cscript", "wscript", "find", "sqlcmd"];

    /// <summary>Null when this shell would change an argument.</summary>
    public static string? For(string shell, IReadOnlyList<string> argv)
    {
        switch (ShellIntegration.Identify(shell))
        {
            case ShellKind.PowerShellCore:
                return ForPowerShell(argv, legacy: LegacyPrograms.Contains(NameOf(argv[0])));
            case ShellKind.WindowsPowerShell:
                return ForPowerShell(argv, legacy: true);
            case ShellKind.Bash:
                return ForPosixShell(argv);
            case ShellKind.Unsupported when NameOf(shell) is "sh" or "zsh" or "dash" or "ksh":
                return ForPosixShell(argv);
            default:
                return WindowsCommandLine.IsInertForShells(argv) ? WindowsCommandLine.FromArgv(argv) : null;
        }
    }

    private static string? ForPowerShell(IReadOnlyList<string> argv, bool legacy)
    {
        // a cmd command keeps its quotes only when PowerShell adds the outer pair that /s removes
        var cmdText = legacy && NameOf(argv[0]) == "cmd" && argv.Contains("/s") ? argv.Count - 1 : -1;
        for (var i = 1; legacy && i < argv.Count; i++)
        {
            var argument = argv[i];
            if (argument.Length == 0 || argument.EndsWith('\\') && argument.Any(char.IsWhiteSpace)) return null;
            if (argument.Contains('"') && (i != cmdText || !HasSpaceOutsideQuotes(argument))) return null;
        }
        return "& " + string.Join(' ', argv.Select(argument => "'" + string.Concat(argument.Select(Escaped)) + "'"));

        // PowerShell reads the typographic single quotes as the plain one
        static string Escaped(char c) => c is '\'' or '\u2018' or '\u2019' or '\u201A' or '\u201B' ? $"{c}{c}" : c.ToString();
    }

    // an msys shell turns /c into C:\ for a Windows program
    private static string? ForPosixShell(IReadOnlyList<string> argv) =>
        argv.Skip(1).Any(argument => argument.StartsWith('/') || argument.Contains("=/"))
            ? null : CommandRestore.QuotedLine(argv);

    private static bool HasSpaceOutsideQuotes(string text)
    {
        var quoted = false;
        foreach (var c in text)
        {
            if (c == '"') quoted = !quoted;
            else if (!quoted && char.IsWhiteSpace(c)) return true;
        }
        return false;
    }

    private static string NameOf(string program) => Path.GetFileNameWithoutExtension(program).ToLowerInvariant();
}
