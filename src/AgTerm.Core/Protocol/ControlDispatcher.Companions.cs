using AgTerm.Core.Model;

namespace AgTerm.Core.Protocol;

// Companion sessions (port of ControlDispatcher+Companions.swift, umputun/agterm ae558e69)
public sealed partial class ControlDispatcher
{
    private ControlResponse DispatchCompanionCommand(ControlRequest request)
    {
        var args = request.Args;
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
}
