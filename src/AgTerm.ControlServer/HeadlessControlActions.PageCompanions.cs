using AgTerm.Core.Model;
using AgTerm.Core.Protocol;

namespace AgTerm.ControlServer;

// What a page companion refuses (port of ControlServer+Companions.swift, umputun/agterm ae558e69)
public sealed partial class HeadlessControlActions
{
    /// <summary>Answers a request a page companion cannot take, before any command runs, so a pipe client
    /// and a page's bridge get the same refusal. Null for any other request. Called under the gate.</summary>
    public ControlResponse? PageCompanionRefusal(ControlRequest request)
    {
        // `active` names the zoomed terminal for these two, never the selection, and a hide changes nothing
        var namesSurface = request.Target is not (null or "active");
        var refused = request.Cmd switch
        {
            Command.SessionOverlayResize => request.Args?.Full != true,
            Command.AskOpen => request.Args?.Style != "gui",
            Command.SurfaceCursor => namesSurface,
            Command.SurfaceZoom => namesSurface && request.Args?.Mode != "hide",
            _ => ActsOnATerminal(request.Cmd),
        };
        if (!refused || ResolveWindowGate(request.Args?.Window) is not null) return null;
        var resolution = ControlResolve.Resolve(SessionPart(request.Target ?? "active"), AllSessionIds(_store),
            _store.SelectedSessionId);
        return resolution.Kind == TargetResolution.Outcome.Resolved
            && _store.SessionWithId(resolution.Id)?.Content == SessionContent.Page
            ? Err($"{request.Cmd.ToWire()}: not available on a page companion")
            : null;
    }

    // these act on a terminal, or would cover or float the page
    private static bool ActsOnATerminal(Command command) => command is
        Command.SessionType
        or Command.SessionText
        or Command.SessionCopy
        or Command.SessionPaste
        or Command.SessionSelectAll
        or Command.SessionSearch
        or Command.SessionBackground
        or Command.SessionSwap
        or Command.SessionFocus
        or Command.SessionResize
        or Command.SessionSplit
        or Command.SessionSplitClose
        or Command.SessionScratch
        or Command.SessionRestore
        or Command.SessionRestart
        or Command.SessionOverlayOpen
        or Command.SessionHudOpen;

    // surface:<session>:<slot> names its session in the middle
    private static string SessionPart(string target) =>
        target.Split(':') is ["surface", var session, _] ? session : target;
}
