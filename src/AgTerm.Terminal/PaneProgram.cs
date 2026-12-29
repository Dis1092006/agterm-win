using AgTerm.Core.Model;

namespace AgTerm.Terminal;

/// <summary>
/// Which of a pane's processes holds its foreground, and what it was started with. Windows has no
/// foreground process group, so the walk starts at the pane's first process and goes down through
/// shells that wait at their prompt; the first process that is not such a shell is the program
/// (docs/PLATFORM-NOTES.md, "Duplicate as Companion").
/// </summary>
internal static class PaneProgram
{
    internal sealed record Process(int Pid, int ParentPid, long Created, string? ImagePath, string? CommandLine);

    private static readonly string[] PosixShells = ["bash", "sh", "zsh", "dash", "ksh", "fish", "nu"];

    /// <summary>The process in the foreground. <paramref name="others"/> are the pane's other live
    /// processes on its console.</summary>
    internal static Process Find(Process root, IReadOnlyList<Process> others, Func<Process, bool> isOrphan)
    {
        var rest = others.Where(process => !AsksAboutThePane(process)).OrderBy(process => process.Created).ToList();
        var current = root;
        while (IsIdleShell(current))
        {
            var child = rest.Find(p => p.ParentPid == current.Pid && p.Created >= current.Created);
            // an msys shell starts its programs from a fork that ends at once, so they have no parent
            if (child is null && IsPosixShell(current)) child = rest.Find(p => p.Created >= current.Created && isOrphan(p));
            if (child is null) break;
            rest.Remove(child);
            current = child;
        }
        return current;
    }

    internal static PaneForeground Describe(Process process, Func<string?> directory, Func<string, bool> isExecutable)
    {
        var argv = ConPtyNative.SplitCommandLine(process.CommandLine);
        if (argv is null) return new PaneForeground(null, false, process.ImagePath, null);
        var kind = ShellIntegration.Identify(NameOf(process, argv));
        if (IsIdleShell(process))
            // PowerShell and the msys shells do not move their process directory with cd
            return new PaneForeground(argv, true, process.ImagePath, kind == ShellKind.Cmd ? directory() : null);
        if (kind == ShellKind.Cmd && ParseCmd(process.CommandLine!) is { Mode: { } mode } run)
            argv = [argv[0], .. run.Switches, "/s", mode, run.CommandText(isExecutable)];
        return new PaneForeground(argv, false, process.ImagePath, directory());
    }

    /// <summary>True for a full path that names a program cmd can start, with or without its extension.</summary>
    internal static bool IsExecutable(string path) => Path.IsPathFullyQualified(path)
        && (Path.HasExtension(path) && File.Exists(path)
            || new[] { ".com", ".exe", ".bat", ".cmd" }.Any(extension => File.Exists(path + extension)));

    // agtermctl typed at the prompt of the pane it copies or restarts: it would run again, without end
    private static bool AsksAboutThePane(Process process) =>
        Path.GetFileNameWithoutExtension(process.ImagePath)?.Equals("agtermctl", StringComparison.OrdinalIgnoreCase) == true
        && ConPtyNative.SplitCommandLine(process.CommandLine) is { } argv
        && (argv.Contains("duplicate") && argv.Contains("--companion")
            || argv.Contains("session") && argv.Contains("restart"));

    private static string NameOf(Process process, string[] argv) => process.ImagePath ?? argv[0];

    private static bool IsPosixShell(Process process) =>
        process.ImagePath is { } image
        && PosixShells.Contains(Path.GetFileNameWithoutExtension(image), StringComparer.OrdinalIgnoreCase);

    /// <summary>A shell started only with switches, or by this app with its integration script: it
    /// waits at a prompt unless a child runs.</summary>
    private static bool IsIdleShell(Process process)
    {
        if (ConPtyNative.SplitCommandLine(process.CommandLine) is not { } argv) return false;
        switch (ShellIntegration.Identify(NameOf(process, argv)))
        {
            case ShellKind.PowerShellCore or ShellKind.WindowsPowerShell:
                return ShellIntegration.ReportsReadline(argv) || HasOnlyPowerShellSwitches(argv);
            case ShellKind.Cmd:
                return ParseCmd(process.CommandLine!).Mode is null || IsCmdIntegration(argv);
            default:
                return IsPosixShell(process) && HasOnlyPosixSwitches(argv);
        }
    }

    private static bool IsCmdIntegration(string[] argv) =>
        argv is [_, "/k", "call", var script]
        && script.EndsWith(@"\Integration\integration.cmd", StringComparison.OrdinalIgnoreCase);

    private static bool HasOnlyPowerShellSwitches(string[] argv)
    {
        for (var i = 1; i < argv.Length; i++)
        {
            if (argv[i] is not ['-' or '/', .. var name]) return false;
            name = name.TrimStart('-').ToLowerInvariant();
            if (name is "" or "cwa" or "ec" || Names("command", 1) || Names("commandwithargs", 1)
                || Names("encodedcommand", 1) || Names("file", 1)) return false;
            if (name is "ep" or "wd" or "if" or "inp" or "of"
                || Names("executionpolicy", 2) || Names("workingdirectory", 2) || Names("windowstyle", 1)
                || Names("configurationname", 6) || Names("configurationfile", 6) || Names("custompipename", 3)
                || Names("inputformat", 2) || Names("outputformat", 1) || Names("settingsfile", 3)
                || Names("version", 1) || Names("psconsolefile", 2)) i++;

            // PowerShell takes any prefix of a parameter's name down to a shortest one
            bool Names(string parameter, int shortest) =>
                name.Length >= shortest && parameter.StartsWith(name, StringComparison.Ordinal);
        }
        return true;
    }

    private static bool HasOnlyPosixSwitches(string[] argv)
    {
        for (var i = 1; i < argv.Length; i++)
        {
            var argument = argv[i];
            if (argument is not ['-' or '+', _, ..]) return false;
            if (argument is "--rcfile" or "--init-file" or "-o" or "+o" or "-O" or "+O" or "--config" or "--env-config") i++;
            else if (argument.StartsWith("--command", StringComparison.Ordinal) || argument == "--execute"
                || (argument[1] != '-' && argument.Contains('c'))) return false;
        }
        return true;
    }

    /// <summary>A cmd.exe command line. <paramref name="Mode"/> is /c or /k, null without a command.</summary>
    private readonly record struct CmdLine(IReadOnlyList<string> Switches, bool Strips, string? Mode, string Text)
    {
        /// <summary>The command after cmd's own quote rule (cmd /?): the first and the last quote are
        /// removed, except around the plain path of a program when /s is absent.</summary>
        public string CommandText(Func<string, bool> isExecutable)
        {
            if (!Text.StartsWith('"')) return Text;
            var last = Text.LastIndexOf('"');
            if (last == 0) return Text[1..];
            if (!Strips && Text.AsSpan().Count('"') == 2)
            {
                var quoted = Text[1..last];
                if (quoted.Contains(' ') && quoted.IndexOfAny(['&', '<', '>', '(', ')', '@', '^', '|']) < 0
                    && isExecutable(quoted)) return Text;
            }
            return Text[1..last] + Text[(last + 1)..];
        }
    }

    private static CmdLine ParseCmd(string line)
    {
        line = line.TrimStart();
        var end = line.StartsWith('"') ? line.IndexOf('"', 1) + 1 : line.IndexOfAny([' ', '\t']);
        if (end <= 0) end = line.Length;
        // "cmd/c dir" is valid, and so is C:/Windows/System32/cmd.exe
        var slash = line.IndexOf('/');
        if (slash > 0 && slash < end && ShellIntegration.Identify(line[..slash]) == ShellKind.Cmd) end = slash;
        var rest = line[end..];
        List<string> switches = [];
        var strips = false;
        while (true)
        {
            rest = rest.TrimStart();
            if (rest is not ['/', var letter, ..]) return new CmdLine(switches, strips, null, "");
            switch (char.ToLowerInvariant(letter))
            {
                case 'c' or 'r':
                    return new CmdLine(switches, strips, "/c", rest[2..].Trim());
                case 'k':
                    // /k alone is a prompt
                    var text = rest[2..].Trim();
                    return new CmdLine(switches, strips, text.Length == 0 ? null : "/k", text);
                case 's':
                    strips = true;
                    rest = rest[2..];
                    continue;
            }
            var next = rest.IndexOfAny([' ', '\t', '/'], 1);
            if (next < 0) next = rest.Length;
            switches.Add(rest[..next]);
            rest = rest[next..];
        }
    }
}
