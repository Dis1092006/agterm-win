using AgTerm.Core.Model;

namespace AgTerm.Core.Protocol;

// Companion sessions (port of ControlDispatcher+Companions.swift, umputun/agterm ae558e69)
public sealed partial class ControlDispatcher
{
    private ControlResponse DispatchCompanionCommand(ControlRequest request)
    {
        var args = request.Args;
        if (request.Cmd == Command.SessionCompanionPage) return DispatchCompanionPage(request);
        if (request.Cmd == Command.SessionCompanionDuplicate)
            return _actions.DuplicateAsCompanion(request.Target, args?.Window, select: args?.NoSelect != true);
        if (request.Cmd != Command.SessionCompanionNew)
            return _actions.SetSessionExpansion(request.Target, args?.Window, request.Cmd == Command.SessionExpand);

        if (args is { Workspace: not null } or { WorkspaceName: not null } or { CreateWorkspace: true }
            or { After: not null } or { Before: not null })
            return Err("a companion takes no workspace or placement: it lands under its parent");
        if (args is { Wait: true, Command: null }) return Err("--wait requires --command");
        if (CreationTint(args, session: true, out var tint) is { } badTint) return badTint;
        return _actions.CreateCompanion(request.Target, new CompanionOptions
        {
            Cwd = args?.Cwd,
            Command = args?.Command,
            Name = args?.Name,
            Wait = args?.Wait == true,
            Select = args?.NoSelect != true,
            Tint = tint,
        }, args?.Window);
    }

    // a page companion's page is the row, so it is always full size and session-wide
    private ControlResponse DispatchCompanionPage(ControlRequest request)
    {
        var args = request.Args;
        if (OverlayContent(args?.Command ?? "", args, out var page) is { } badContent) return badContent;
        if (page is not (HtmlSource.File or HtmlSource.Url)) return Err(OverlayHtmlError.CompanionNeedsPage);
        if (args is { Pane: not null } or { SizePercent: not null } or { Width: not null } or { Height: not null })
            return Err("a page companion is full size: it takes no --pane, --size-percent, --width or --height");
        if (args?.Color is { } color && !WatermarkConfig.IsValidColorHex(color))
            return Err($"invalid color: {color} (#rrggbb)");
        return _actions.CreatePageCompanion(request.Target, args?.Window, new ControlSessionOverlayOpenOptions("",
            Cwd: null, Wait: false, SizePercent: null, BackgroundColor: args?.Color, Follow: args?.Follow ?? false,
            Page: page, Navigation: args?.Navigation == true, Javascript: args?.Javascript == true,
            Browse: args?.Browse == true, Persistent: args?.Persistent == true, Chromeless: args?.Chromeless == true));
    }
}
