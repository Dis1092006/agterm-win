using AgTerm.ControlServer;
using AgTerm.Core.Keymap;
using AgTerm.Core.Model;

namespace AgTerm.Xterm;

/// <summary>Duplicate as Companion from the row menu, the palette and a keymap chord. It runs the same
/// control action as the wire command, and shows a refusal over the session, or as a notice when a panel
/// cannot open there.</summary>
public sealed class DuplicateAsCompanionCommand(
    ILiveStoreCoordinator coordinator, HeadlessControlActions actions, Action<LiveFailureNotice> notify)
{
    private const string Name = "Duplicate as Companion";
    private const double PanelSeconds = 5;

    public async Task ExecuteAsync(Guid sessionId)
    {
        string? unshown = null;
        await coordinator.MutateAsync(store =>
        {
            var reply = actions.DuplicateAsCompanion(sessionId.ToString("D"), window: null, select: true);
            if (reply.Ok)
            {
                store.NoteUserActivity();
                return;
            }
            var reason = reply.Error ?? "could not create companion";
            var panel = new HudSpec(CommandFailure.Message(Name, reason), HideAfter: PanelSeconds);
            if (!actions.OpenCommandFailureHud(sessionId, panel, pane: null).Response.Ok) unshown = reason;
        }).ConfigureAwait(false);
        if (unshown is not null) notify(new LiveFailureNotice($"{Name} failed", unshown));
    }
}
