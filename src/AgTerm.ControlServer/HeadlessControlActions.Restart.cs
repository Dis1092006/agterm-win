using AgTerm.Core.Keymap;
using AgTerm.Core.Model;
using AgTerm.Core.Protocol;

namespace AgTerm.ControlServer;

// session.restart (umputun/agterm 9f7439df, 9352da03)
public sealed partial class HeadlessControlActions
{
    /// <summary>The line that runs a program again in the shell new panes get; null when that shell would
    /// change an argument. Unset: the POSIX quoting of the wire.</summary>
    public Func<IReadOnlyList<string>, string?>? ShellReplayLine { get; set; }

    /// <summary>Checks everything, then ends the old shell. The host opens the new one after this returns
    /// and asks <see cref="FinishRestart"/> for the answer.</summary>
    public ControlResponse RestartSession(string? target, string? window, ControlSessionRestartOptions options) =>
        ResolveSession(target, window, (store, id) =>
        {
            if (store.SessionWithId(id) is not { } session) return Err($"no such session: {target ?? "active"}");
            // a token that names nothing is an error even beside --pane: a guess would end the wrong shell
            StatusPane pane;
            if (string.IsNullOrEmpty(options.PaneId)) pane = options.Pane ?? StatusPane.Left;
            else if (session.PaneRole(options.PaneId) is { } role) pane = role;
            else return Err($"unknown pane id: {options.PaneId}");
            if (pane == StatusPane.Scratch) return Err("session.restart does not address the scratch pane");
            if (pane == StatusPane.Right && !session.HasSplit) return Err("session has no split pane");

            var surface = pane == StatusPane.Left ? session.Surface : session.SplitSurface;
            if (surface is not IRealizableSurface { IsRealized: true }) return Err("session not realized");
            if ((surface as IShellProcessSurface)?.ShellProcessId is not { } oldPid)
                return Err("the pane's shell is not running");

            IReadOnlyList<string>? replayed = null;
            string? directory;
            if (options.Command is not { } line)
            {
                var plan = RestartReplay.Resolve((surface as IForegroundSurface)?.ReadForeground(), RestoreDenylist,
                    Directory.Exists);
                if (plan.Launch is not { } launch) return Err(plan.Refusal!);
                if ((ShellReplayLine ?? CommandRestore.QuotedLine)(launch.Argv) is not { } quoted)
                    return Err(RestartReplay.Refuse(RestartReplay.UnreplayableReason).Refusal!);
                (line, replayed, directory) = (quoted, launch.Argv, launch.WorkingDirectory);
            }
            else
            {
                directory = session.CwdFor(pane == StatusPane.Left ? CommandContext.Pane.Left : CommandContext.Pane.Right);
                if (!Directory.Exists(directory)) directory = null;
            }

            if (store.BeginRestart(id, pane, line, directory, oldPid, replayed) is not { } restart)
                return Err("the pane changed before the restart; nothing was started");
            return new ControlResponse
            {
                Ok = true,
                Result = new ControlResult
                {
                    Id = Uuid(id),
                    Restart = new ControlRestartReceipt { PaneId = restart.PaneToken ?? "", OldPid = oldPid, NewPid = 0 },
                },
            };
        });

    /// <summary>Waits for the new shell of a restart outside the host gate, then answers. The second scope
    /// opens what closing a failed pane leaves missing.</summary>
    public async Task<ControlResponse> CompleteRestartAsync(ControlResponse response, Action<Action> runLocked,
                                                            IControlDispatchScopeFactory? scopes)
    {
        if (response is not { Ok: true, Result: { Restart: { } receipt, Id: { } id } }) return response;
        var opening = Task.CompletedTask;
        runLocked(() =>
        {
            var session = _store.SessionWithId(Guid.Parse(id));
            foreach (var identity in new[] { session?.PaneIdentity, session?.SplitPaneIdentity })
            {
                if (identity is { } pane && session!.RestartOf(pane) is { } restart
                    && (restart.PaneToken ?? "") == receipt.PaneId)
                {
                    opening = restart.Opening;
                }
            }
        });
        await opening.ConfigureAwait(false);
        using var scope = scopes?.Begin();
        runLocked(() => response = FinishRestart(response));
        if (scope is not null) await scope.CompleteAsync(CancellationToken.None).ConfigureAwait(false);
        return response;
    }

    /// <summary>The answer to a restart, once the host tried to open the new shell. A pane that got none is
    /// closed. Call it once for every restart that <see cref="RestartSession"/> began.</summary>
    public ControlResponse FinishRestart(ControlResponse response)
    {
        if (response is not { Ok: true, Result: { Restart: { } receipt, Id: { } sessionId } }) return response;
        var ended = $"the old shell ended (pid {receipt.OldPid})";
        var session = _store.SessionWithId(Guid.Parse(sessionId));
        // the panes can have changed places, so find the restart, not the slot it began in
        foreach (var pane in new[] { StatusPane.Left, StatusPane.Right })
        {
            var identity = pane == StatusPane.Left ? session?.PaneIdentity : session?.SplitPaneIdentity;
            if (identity is null || session!.RestartOf(identity.Value) is not { } restart
                || (restart.PaneToken ?? "") != receipt.PaneId)
            {
                continue;
            }
            session.TakeRestart(identity.Value);
            var surface = pane == StatusPane.Left ? session.Surface : session.SplitSurface;
            if (surface is not IRealizableSurface { IsRealized: true })
            {
                if (pane == StatusPane.Left) _store.ClosePrimaryPane(session.Id);
                else _store.CloseSplit(session.Id);
                return Err(restart.StillRunning
                    ? $"{ended} but its program is still running; nothing was started and the pane was closed"
                    : $"{ended} and the pane could not be rebuilt; it was closed");
            }
            if ((surface as IShellProcessSurface)?.ShellProcessId is not { } newPid) break;

            var name = pane == StatusPane.Left ? "left" : "right";
            var text = $"restarted {name} pane: shell {receipt.OldPid} -> {newPid}";
            if (restart.ReplayedArgv is { } argv) text += $"; replay requested: {CommandRestore.QuotedLine(argv)}";
            return new ControlResponse
            {
                Ok = true,
                Result = new ControlResult
                {
                    Id = sessionId, Text = text, Pane = name,
                    Restart = receipt with { NewPid = newPid, ReplayedArgv = restart.ReplayedArgv },
                },
            };
        }
        return Err($"{ended} and no new one was observed");
    }
}
