namespace AgTerm.Core.Model;

// Port of DashboardTarget.swift (upstream c63c4bf0, aliases from eb29d556).

/// <summary>One dashboard target: a resolvable head plus an optional pane selector. A null Pane is
/// the bare form, which expands to every pane of the session; Primary/Split select that one cell.
/// Parsing is host-free so the dispatcher validates and the host resolves against one grammar.</summary>
public readonly record struct DashboardTarget(string Head, TerminalZoomSurface? Pane)
{
    /// <summary>Parse a raw dashboard target; null when the pane suffix is malformed. Splitting on the
    /// first colon is safe because a valid head never has one (ControlResolve takes only active, a
    /// full UUID or a UUID prefix), so the surface.zoom form surface:&lt;uuid&gt;:left fails here
    /// instead of resolving to a head of "surface". Aliases are case-insensitive; read-back stays
    /// left/right.</summary>
    public static DashboardTarget? Parse(string rawValue)
    {
        var colon = rawValue.IndexOf(':');
        if (colon < 0)
            return rawValue.Length == 0 ? null : new DashboardTarget(rawValue, null);
        var head = rawValue[..colon];
        if (head.Length == 0) return null;
        return rawValue[(colon + 1)..].ToLowerInvariant() switch
        {
            "left" or "top" or "primary" => new DashboardTarget(head, TerminalZoomSurface.Primary),
            "right" or "bottom" or "split" => new DashboardTarget(head, TerminalZoomSurface.Split),
            _ => null,
        };
    }
}

/// <summary>A DashboardTarget whose head resolved to a session. Pane keeps its meaning: null takes
/// every pane, an explicit value takes that cell alone.</summary>
public readonly record struct ResolvedDashboardTarget(Guid Session, TerminalZoomSurface? Pane);
