using System.Text.Json;

namespace AgTerm.Core.Protocol;

/// <summary>Error texts the socket and the page bridge share.</summary>
public static class ControlWire
{
    /// <summary>The error for a request that does not decode (upstream ControlWire.invalidRequestMessage).</summary>
    public static string InvalidRequestMessage(JsonException error) => $"invalid request: {error.Message}";
}

/// <summary>Where a requesting page sits when its request arrives: its window, the session and the pane slot
/// (null for the session-wide one) holding it (upstream HtmlBridgePage).</summary>
public sealed record HtmlBridgePage(string? Window, Guid Session, Model.OverlayPane? Pane = null);

/// <summary>The request a page's message became, or why it became none.</summary>
public sealed record HtmlBridgeResult(ControlRequest? Request, string? Error);

/// <summary>
/// Turns a page's message into the socket's request, so a page speaks the wire protocol and nothing else
/// (upstream HtmlBridge, 8cfd0a54). What the page left out is filled from where it sits, and only there:
/// an explicit target, <c>active</c>, window or batch resolves exactly as it would over the socket. The
/// port has none of the commands upstream refuses from a page.
/// </summary>
public static class HtmlBridge
{
    // commands that address no session, or address it some other way than by target
    private static readonly HashSet<Command> NotSessionTargeted =
        [Command.SessionNew, Command.SessionGo, Command.SessionCloseChecked];
    // session commands outside the session. names; ask.open joins them unless it asks in the window's GUI
    private static readonly HashSet<Command> SessionTargeted =
        [Command.Notify, Command.FontInc, Command.FontDec, Command.FontReset, Command.KeymapRun];
    // these take their window as target, not as args.window
    private static readonly HashSet<Command> WindowTargeted =
    [
        Command.WindowClose, Command.WindowSelect, Command.WindowRename, Command.WindowDelete, Command.WindowResize,
        Command.WindowMove, Command.WindowZoom, Command.WindowFullscreen, Command.WindowMinimize,
    ];
    // app-global commands that refuse any window
    private static readonly HashSet<Command> Windowless =
        [Command.HooksReload, Command.HooksList, Command.BrowserClear, Command.BrowserLinks];
    // its ids name dashboard cells, and it still lands in the page's window
    private static readonly HashSet<Command> PlacedLocally = [Command.Dashboard];
    // resize included: a pane page's own request then meets the pane refusal instead of resizing the session's
    private static readonly HashSet<Command> OwnOverlay =
    [
        Command.SessionOverlayClose, Command.SessionOverlayReload, Command.SessionOverlayResize,
        Command.SessionOverlayNavigate, Command.SessionOverlaySubmit, Command.SessionOverlayHide,
        Command.SessionOverlayShow, Command.SessionOverlayToggle,
    ];

    public static HtmlBridgeResult Request(ReadOnlySpan<byte> json, HtmlBridgePage page)
    {
        ControlRequest? decoded;
        try
        {
            decoded = ControlJson.Deserialize<ControlRequest>(json);
        }
        catch (JsonException e)
        {
            return new HtmlBridgeResult(null, ControlWire.InvalidRequestMessage(e));
        }
        return decoded is null
            ? new HtmlBridgeResult(null, "invalid request: empty request")
            : new HtmlBridgeResult(WithDefaults(decoded, page), null);
    }

    private static ControlRequest WithDefaults(ControlRequest request, HtmlBridgePage page)
    {
        var args = request.Args ?? new ControlArgs();
        var target = request.Target;
        var addressed = target is not null || args.Targets is not null || args.Window is not null;
        if (request.Cmd == Command.SessionOverlayReload && args.Current is null) args = args with { Current = true };
        if (PlacedLocally.Contains(request.Cmd))
        {
            if (args.Window is null) args = args with { Window = page.Window };
        }
        else if (!addressed && !Windowless.Contains(request.Cmd))
        {
            if (IsSessionTargeted(request.Cmd, args))
            {
                target = page.Session.ToString("D").ToUpperInvariant();
                if (OwnOverlay.Contains(request.Cmd) && args.Pane is null && page.Pane is { } pane)
                    args = args with { Pane = Model.OverlayPanes.Wire(pane) };
            }
            else if (WindowTargeted.Contains(request.Cmd)) target = page.Window;
            else args = args with { Window = page.Window };
        }
        return request with { Target = target, Args = args == new ControlArgs() ? null : args };
    }

    private static bool IsSessionTargeted(Command cmd, ControlArgs args)
    {
        if (cmd == Command.AskOpen) return args.Style != "gui";
        return cmd.ToWire().StartsWith("session.", StringComparison.Ordinal) && !NotSessionTargeted.Contains(cmd)
               || SessionTargeted.Contains(cmd);
    }
}
