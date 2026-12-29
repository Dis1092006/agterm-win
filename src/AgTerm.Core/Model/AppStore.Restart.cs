namespace AgTerm.Core.Model;

public sealed partial class AppStore
{
    /// <summary>Ends the shell of one live pane and leaves its slot empty for the host to open the next
    /// one from the returned restart. The pane keeps its identity, its place in the split, its background
    /// and the command pinned for the next launch. Null for an unknown session or an empty slot.</summary>
    public PaneRestart? BeginRestart(Guid sessionId, StatusPane pane, string line, string? workingDirectory,
                                     int oldPid, IReadOnlyList<string>? replayedArgv = null)
    {
        if (SessionWithId(sessionId) is not { } session) return null;
        var isLeft = pane == StatusPane.Left;
        if (!isLeft && pane != StatusPane.Right) return null;
        if ((isLeft ? session.Surface : session.SplitSurface) is not { } old) return null;
        if ((isLeft ? session.PaneIdentity : session.SplitPaneIdentity) is not { } identity) return null;

        var restart = new PaneRestart
        {
            OldSurface = old, PaneToken = old.PaneToken, Line = line, WorkingDirectory = workingDirectory,
            OldPid = oldPid, ReplayedArgv = replayedArgv,
        };
        session.AddRestart(identity, restart);
        ClearPaneOwnedState(session, isLeft ? OverlayPane.Left : OverlayPane.Right, identity);
        DisposeMailbox(old);
        if (session.SearchSurface is null || ReferenceEquals(session.SearchSurface, old)) session.ClearSearch();
        if (isLeft)
        {
            session.Surface = null;
            session.InitialCommand = null;
            session.CommandWait = false;
            session.ForegroundCommand = null;
            session.PendingForegroundCommand = null;
            session.PendingRestoreCommand = null;
            session.OscTitle = null;
            session.Agent = null;
        }
        else
        {
            session.SplitSurface = null;
            session.SplitInitialCommand = null;
            session.SplitCommandWait = false;
            session.SplitForegroundCommand = null;
            session.PendingSplitForegroundCommand = null;
            session.PendingSplitRestoreCommand = null;
            session.SplitTitle = null;
            session.SplitAgent = null;
        }
        old.Teardown();
        ScheduleTreeChanged();
        Save();
        return restart;
    }

    /// <summary>Port of AppStore.clearPaneOwnedState: the HUD and question anchored to the pane, its
    /// overlay and the status it set describe a shell that is gone.</summary>
    private void ClearPaneOwnedState(Session session, OverlayPane pane, Guid identity)
    {
        if (session.AskPaneIdentity == identity) CancelPendingAsk(session);
        if (session.HudPaneIdentity == identity) CloseHudOf(session);
        ReleasePanePageOf(session, pane);
        session.TeardownPaneOverlay(pane);
        ClearIndicatorOwnedByPane(pane == OverlayPane.Left ? StatusPane.Left : StatusPane.Right, session);
    }
}
