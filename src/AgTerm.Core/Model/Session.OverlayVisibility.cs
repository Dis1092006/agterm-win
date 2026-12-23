namespace AgTerm.Core.Model;

// Which overlay slots are drawn and which can be hidden (port of Session+OverlayVisibility.swift).
public sealed partial class Session
{
    /// <summary>Whether the session-wide occupant is drawn: not hidden by hand, and not under a pane
    /// overlay opened after it and shown on a laid-out pane. OverlayHidden stays the user's own choice.</summary>
    public bool SessionSlotShown => !OverlayHidden && !SessionCoverHeld;

    /// <summary>A pane overlay opened after the session-wide program or page is shown on a laid-out pane,
    /// so it draws above that cover.</summary>
    internal bool SessionCoverHeld =>
        Enum.GetValues<OverlayPane>().Any(pane =>
            PaneOverlay(pane) is { HoldsSessionCover: true, Hidden: false } && RendersPane(pane));

    /// <summary>CoverOverlayActive minus a hidden occupant: whether input goes to the cover.</summary>
    public bool CoverOverlayVisible => CoverOverlayActive && SessionSlotShown;

    /// <summary>The cover that owns the keyboard now, null for the terminal itself. It changes only when
    /// what the user types into changes: the other pane's overlay and a pane overlay under the scratch
    /// leave it alone.</summary>
    public VisibleCover? VisibleCover
    {
        get
        {
            if (CoverOverlayVisible) return Model.VisibleCover.Session;
            if (ScratchActive) return null;
            return FocusedOverlayPane is null ? null : Model.VisibleCover.FocusedPane;
        }
    }

    /// <summary>The hidden bit of the slot pane addresses, the session-wide one for null.</summary>
    public bool OverlayHiddenOf(OverlayPane? pane) =>
        pane is { } p ? PaneOverlay(p)?.Hidden ?? false : OverlayHidden;

    /// <summary>The slots pane scopes that hold a program or page, null standing for the session-wide
    /// slot; every slot of the session for a null pane. A HUD holds nothing that can be hidden, and a page
    /// companion's page is the row itself.</summary>
    public IReadOnlyList<OverlayPane?> HideableOverlaySlots(OverlayPane? pane)
    {
        if (pane is { } p) return PaneOverlay(p) is null ? [] : [p];
        var slots = new List<OverlayPane?>();
        if (CoverOverlayActive && Content == SessionContent.Terminal) slots.Add(null);
        foreach (var open in OpenPaneOverlays) slots.Add(open);
        return slots;
    }

    /// <summary>Whether a slot pane scopes holds a program or page that is not hidden: what a toggle hides.</summary>
    public bool AnyOverlayShown(OverlayPane? pane) => HideableOverlaySlots(pane).Any(slot => !OverlayHiddenOf(slot));

    /// <summary>Whether the slot pane addresses holds an occupant that is not drawn now: hidden by hand
    /// or, for the session-wide slot, under a pane overlay opened after it.</summary>
    public bool OverlayOutOfSight(OverlayPane? pane) => pane is null ? !SessionSlotShown : OverlayHiddenOf(pane);

    /// <summary>The tree's hiddenOverlays: the slots out of sight as session, left, right.</summary>
    public IReadOnlyList<string> HiddenOverlayNames =>
        [.. HideableOverlaySlots(null).Where(OverlayOutOfSight)
                                      .Select(slot => slot is { } pane ? OverlayPanes.Wire(pane) : "session")];

    /// <summary>Drops every pane overlay's hold once the cover it was opened over leaves, so a later
    /// cover is not kept out of sight by overlays that predate it.</summary>
    internal void ForgetSessionCoverHolds()
    {
        foreach (var pane in Enum.GetValues<OverlayPane>())
        {
            if (PaneOverlay(pane) is { } overlay) overlay.HoldsSessionCover = false;
        }
    }

    internal void SetOverlayHiddenSlot(bool hidden, OverlayPane? pane)
    {
        if (pane is not { } p)
        {
            OverlayHidden = hidden;
            return;
        }
        if (PaneOverlay(p) is { } overlay) overlay.Hidden = hidden;
    }
}
