namespace AgTerm.Core.Model;

/// <summary>One pane's overlay program: the session overlay's fields minus the size percent, since
/// a pane overlay always covers the whole pane (upstream PaneOverlay). The surface and the exit code
/// live beside it on the Session, per pane.</summary>
public sealed record PaneOverlay(string Command)
{
    /// <summary>The overlay's working directory, or null to inherit EffectiveCwd.</summary>
    public string? Cwd { get; init; }

    /// <summary>The overlay's own solid background as #rrggbb, or null for the theme default.</summary>
    public string? BackgroundColor { get; init; }

    /// <summary>Whether the overlay keeps its surface open after the command exits.</summary>
    public bool Wait { get; init; }

    /// <summary>Whether the overlay is hidden: its program keeps running, but it covers nothing.
    /// A new occupant starts shown.</summary>
    public bool Hidden { get; set; }

    /// <summary>Set when the overlay opened while the session slot held a program or a page, so it
    /// draws above that cover while shown (see Session.SessionSlotShown).</summary>
    public bool HoldsSessionCover { get; set; }
}
