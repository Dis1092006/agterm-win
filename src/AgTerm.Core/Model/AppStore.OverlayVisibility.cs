namespace AgTerm.Core.Model;

// Hiding overlays without closing them (port of AppStore+OverlayVisibility.swift)

public sealed partial class AppStore
{
    /// <summary>Hides or shows a session's overlays: one pane's, or every program and page of the
    /// session for a null pane. A hidden overlay keeps running and stays addressable. Null on success,
    /// including when nothing changed; tree.changed fires only on a change.</summary>
    public OverlayVisibilityFailure? SetOverlaysHidden(Guid sessionId, OverlayPane? pane, bool hidden)
    {
        if (SessionWithId(sessionId) is not { } session) return OverlayVisibilityFailure.UnknownSession;
        var slots = session.HideableOverlaySlots(pane);
        if (slots.Count == 0) return OverlayVisibilityFailure.NoOverlay;
        var changing = slots.Where(slot => session.OverlayHiddenOf(slot) != hidden).ToList();
        if (changing.Count == 0) return null;
        foreach (var slot in changing) session.SetOverlayHiddenSlot(hidden, slot);
        NotifySidebar();
        ScheduleTreeChanged();
        return null;
    }

    /// <summary>Hides the scoped overlays when any of them is shown, otherwise shows them all.</summary>
    public OverlayVisibilityFailure? ToggleOverlaysHidden(Guid sessionId, OverlayPane? pane)
    {
        if (SessionWithId(sessionId) is not { } session) return OverlayVisibilityFailure.UnknownSession;
        return SetOverlaysHidden(sessionId, pane, hidden: session.AnyOverlayShown(pane));
    }

    /// <summary>Runs a control mode against the scoped overlays. A page companion's page is always shown,
    /// so asking to show it succeeds.</summary>
    public OverlayVisibilityFailure? ApplyOverlayVisibility(Guid sessionId, OverlayPane? pane, OverlayVisibilityMode mode) =>
        mode == OverlayVisibilityMode.Show && pane is null
        && SessionWithId(sessionId)?.Content == SessionContent.Page ? null : mode switch
        {
            OverlayVisibilityMode.Hide => SetOverlaysHidden(sessionId, pane, hidden: true),
            OverlayVisibilityMode.Show => SetOverlaysHidden(sessionId, pane, hidden: false),
            _ => ToggleOverlaysHidden(sessionId, pane),
        };
}
