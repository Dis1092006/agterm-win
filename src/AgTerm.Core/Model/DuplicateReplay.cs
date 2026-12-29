using System.Text;

namespace AgTerm.Core.Model;

/// <summary>What runs in the foreground of one pane. A null <paramref name="Argv"/> means it could not be
/// read. For an idle shell <paramref name="WorkingDirectory"/> is null when the shell does not keep its
/// process directory in step with <c>cd</c>.</summary>
public sealed record PaneForeground(
    IReadOnlyList<string>? Argv, bool IsIdleShell, string? ExecutablePath, string? WorkingDirectory)
{
    /// <summary>The name of the shell that holds the pane, without the directory and ".exe"; null when a
    /// program holds it.</summary>
    public string? ShellName =>
        IsIdleShell ? Path.GetFileNameWithoutExtension(ExecutablePath ?? Argv?.FirstOrDefault()) : null;
}

/// <summary>The processes of the machine by the console they are attached to. The first pane that needs
/// the list reads it, and the other panes of the same request use it again.</summary>
public sealed class ConsoleProcessList
{
    private ILookup<long, int>? _byConsole;

    public IEnumerable<int> Of(long console, Func<ILookup<long, int>> read) => (_byConsole ??= read())[console];
}

/// <summary>A surface that can name the program in its foreground.</summary>
public interface IForegroundSurface
{
    /// <summary>Null when the pane's processes cannot be read. A caller that reads several panes passes
    /// one <paramref name="processes"/> to all of them.</summary>
    PaneForeground? ReadForeground(ConsoleProcessList? processes = null);
}

/// <summary>Decides how a pane's foreground program can run a second time in a new pane, or why it
/// cannot (port of DuplicateReplay.swift, umputun/agterm ae558e69).</summary>
public static class DuplicateReplay
{
    /// <summary>The longest command line that is copied, in UTF-8 bytes.</summary>
    public const int MaxCommandBytes = 4096;

    /// <summary>How the copy's pane starts: a null argv is a plain shell.</summary>
    public sealed record Plan(IReadOnlyList<string>? Argv, string WorkingDirectory)
    {
        /// <summary>The creation command of the pane, or null for a plain shell.</summary>
        public string? Command => Argv is null ? null : CommandRestore.QuotedLine(Argv);

        /// <summary>The plan with each source id in the arguments replaced by its copy's. An id written
        /// in lowercase stays in lowercase.</summary>
        public Plan Rebinding(IReadOnlyDictionary<string, string> ids) => Argv is null
            ? this
            : this with { Argv = [.. Argv.Select(arg => ids.Aggregate(arg, Rebound))] };

        private static string Rebound(string argument, KeyValuePair<string, string> id) => argument
            .Replace(id.Key.ToLowerInvariant(), id.Value.ToLowerInvariant(), StringComparison.Ordinal)
            .Replace(id.Key, id.Value, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Exactly one of the two is set.</summary>
    public readonly record struct Outcome(Plan? Plan, string? Refusal);

    /// <summary>Plans one pane. <paramref name="fallbackDirectory"/> is where an idle shell starts when its
    /// own directory is unknown or gone.</summary>
    public static Outcome Resolve(PaneForeground? foreground, string pane, string fallbackDirectory,
                                  RestoreDenylist denylist, Func<string, bool> fileExists,
                                  Func<string, bool> directoryExists)
    {
        if (foreground?.Argv is not { Count: > 0 } argv) return Refuse("the pane's foreground program cannot be read");
        var directory = foreground.WorkingDirectory is { } own && directoryExists(own) ? own : null;
        if (foreground.IsIdleShell) return new Outcome(new Plan(null, directory ?? fallbackDirectory), null);

        // a bare or relative name means something else in the new pane, so only a full path is kept
        var program = argv[0];
        if (!Path.IsPathFullyQualified(program) || !fileExists(program))
        {
            if (foreground.ExecutablePath is not { } image)
                return Refuse("the foreground program's executable path cannot be read");
            if (!fileExists(image)) return Refuse("the path the foreground program was started from cannot be found");
            program = image;
        }
        if ((denylist.EntryFor(argv[0]) ?? denylist.EntryFor(program)) is { } listed)
            return Refuse($"{listed} is on the restore denylist");
        string[] replayed = [program, .. argv.Skip(1)];
        if (!CommandRestore.IsReplayable(replayed)) return Refuse("the foreground program's arguments cannot be replayed");
        if (Encoding.UTF8.GetByteCount(CommandRestore.QuotedLine(replayed)) > MaxCommandBytes)
            return Refuse($"the foreground program's command line is too long to replay (max {MaxCommandBytes} bytes)");
        if (directory is null) return Refuse("the foreground program's working directory is unavailable");
        return new Outcome(new Plan(replayed, directory), null);

        Outcome Refuse(string reason) => new(null, $"{pane} pane: {reason}; nothing was created");
    }
}
