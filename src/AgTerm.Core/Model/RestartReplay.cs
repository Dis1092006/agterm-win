using System.Text;
using AgTerm.Core.Protocol;

namespace AgTerm.Core.Model;

/// <summary>Decides whether session.restart can run a pane's foreground program again in the same pane,
/// or why it cannot (port of RestartReplay.swift, umputun/agterm 9352da03). Unlike a duplicate, the pane
/// keeps its place and its shell setup, so the arguments are kept exactly as they were.</summary>
public static class RestartReplay
{
    public const string UnreplayableReason = "the foreground program's arguments cannot be replayed";

    public sealed record Launch(IReadOnlyList<string> Argv, string WorkingDirectory);

    /// <summary>Exactly one of the two is set.</summary>
    public readonly record struct Outcome(Launch? Launch, string? Refusal);

    public static Outcome Resolve(PaneForeground? foreground, RestoreDenylist denylist,
                                  Func<string, bool> directoryExists)
    {
        if (foreground?.Argv is not { Count: > 0 } argv) return Refuse("the pane's foreground program cannot be read");
        if (foreground.ShellName is { } shell)
            return Refuse($"no replayable foreground program: {shell} holds the pane");
        if (denylist.EntryFor(argv[0]) is { } listed) return Refuse($"{listed} is on the restore denylist");
        if (!CommandRestore.IsReplayable(argv)) return Refuse(UnreplayableReason);
        if (Encoding.UTF8.GetByteCount(CommandRestore.QuotedLine(argv)) > ControlSessionRestartOptions.MaxCommandBytes)
        {
            return Refuse("the foreground program's command line is too long to replay "
                + $"(max {ControlSessionRestartOptions.MaxCommandBytes} bytes)");
        }
        if (foreground.WorkingDirectory is not { } directory || !directoryExists(directory))
            return Refuse("the foreground program's working directory is unavailable");
        return new Outcome(new Launch(argv, directory), null);
    }

    public static Outcome Refuse(string reason) =>
        new(null, $"{reason}; pass --command to name the line. nothing was changed");
}
