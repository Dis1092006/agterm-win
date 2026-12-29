namespace AgTerm.Core.Model;

public sealed partial class AppStore
{
    /// <summary>Fills each saved session's slots with the program its panes run now, and returns how many
    /// were filled. An idle or unreadable pane, a pane without a terminal and a hidden split get an empty
    /// slot. The exit sets <paramref name="keepPending"/>: a pane that was never opened since the launch
    /// keeps the command it still waits to run. Does not save.</summary>
    public int CaptureForegroundCommands(bool keepPending)
    {
        var processes = new ConsoleProcessList();
        var captured = 0;
        foreach (var session in Workspaces.SelectMany(w => w.Sessions).Where(s => s.IsPersistable))
        {
            session.ForegroundCommand =
                Read(session.Surface) ?? (keepPending ? session.PendingForegroundCommand : null);
            session.SplitForegroundCommand = session.IsSplit
                ? Read(session.SplitSurface) ?? (keepPending ? session.PendingSplitForegroundCommand : null)
                : null;
            if (session.ForegroundCommand is not null) captured++;
            if (session.SplitForegroundCommand is not null) captured++;
        }
        return captured;

        string[]? Read(ITerminalSurface? surface) =>
            surface is IRealizableSurface { IsRealized: true } and IForegroundSurface pane
            && pane.ReadForeground(processes) is { IsIdleShell: false, Argv: { Count: > 0 } argv }
                ? [.. argv]
                : null;
    }

    /// <summary>Drops every captured command, saved or still armed for this launch. The pins of
    /// session.restore stay. Does not save.</summary>
    public void ClearForegroundCommands()
    {
        foreach (var session in Workspaces.SelectMany(w => w.Sessions))
        {
            session.ForegroundCommand = null;
            session.SplitForegroundCommand = null;
            session.ClearPendingForegroundCommands();
        }
    }

    /// <summary>Saves the restored tree, which takes the armed commands off the disk before any of them
    /// runs. When that fails none of them runs: the next launch would run them a second time.</summary>
    public void SaveArmedLaunch()
    {
        if (SaveChecked()) return;
        foreach (var session in Workspaces.SelectMany(w => w.Sessions)) session.ClearPendingForegroundCommands();
    }
}
