namespace AgTerm.Core.Model;

/// <summary>A surface that can name the process of the shell it started.</summary>
public interface IShellProcessSurface
{
    /// <summary>Null when the shell is not running.</summary>
    int? ShellProcessId { get; }
}

/// <summary>A pane between its old shell and its new one. It waits on the session under the pane's
/// identity, which follows the pane when the slots change. Never saved.</summary>
public sealed class PaneRestart
{
    public required ITerminalSurface OldSurface { get; init; }

    /// <summary>The token the new shell gets too, so --pane-id keeps naming this pane.</summary>
    public string? PaneToken { get; init; }

    /// <summary>The line typed into the new shell.</summary>
    public required string Line { get; init; }

    /// <summary>Null: the pane's own directory.</summary>
    public string? WorkingDirectory { get; init; }

    public required int OldPid { get; init; }

    /// <summary>The program asked to run again; null when the caller gave the line.</summary>
    public IReadOnlyList<string>? ReplayedArgv { get; init; }

    /// <summary>The host took this restart to open the new surface. A second opening is not a restart.</summary>
    public bool Started { get; set; }

    /// <summary>Completes when the attempt to open the new surface is over, with or without one.</summary>
    public Task Opening { get; set; } = Task.CompletedTask;

    /// <summary>The old shell ended but a program it ran did not, so no new shell was started.</summary>
    public bool StillRunning { get; set; }
}

public sealed partial class Session
{
    private readonly Dictionary<Guid, PaneRestart> _restarts = [];

    /// <summary>The restart in progress of the pane with this identity.</summary>
    public PaneRestart? RestartOf(Guid paneIdentity) => _restarts.GetValueOrDefault(paneIdentity);

    public PaneRestart? TakeRestart(Guid paneIdentity) =>
        _restarts.Remove(paneIdentity, out var restart) ? restart : null;

    internal void AddRestart(Guid paneIdentity, PaneRestart restart) => _restarts[paneIdentity] = restart;
}
