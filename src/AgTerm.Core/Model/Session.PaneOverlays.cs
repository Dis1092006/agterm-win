namespace AgTerm.Core.Model;

// The pane overlay slots (upstream Session pane overlay accessors, #343).
public sealed partial class Session
{
    private PaneOverlay? _leftOverlay;
    private PaneOverlay? _rightOverlay;
    private ITerminalSurface? _leftOverlaySurface;
    private ITerminalSurface? _rightOverlaySurface;
    private int? _leftOverlayExitCode;
    private int? _rightOverlayExitCode;

    /// <summary>The overlay over this pane, or null for an empty slot. Never persisted.</summary>
    public PaneOverlay? PaneOverlay(OverlayPane pane) => pane == OverlayPane.Left ? _leftOverlay : _rightOverlay;

    /// <summary>The surface of this pane's overlay, kept until its program exits or it is closed.</summary>
    public ITerminalSurface? PaneOverlaySurface(OverlayPane pane) =>
        pane == OverlayPane.Left ? _leftOverlaySurface : _rightOverlaySurface;

    /// <summary>This pane's overlay exit status, recorded on teardown and kept after a close so
    /// session.overlay.result can read it; reset when a new overlay opens on the pane.</summary>
    public int? PaneOverlayExitCode(OverlayPane pane) =>
        pane == OverlayPane.Left ? _leftOverlayExitCode : _rightOverlayExitCode;

    public void SetPaneOverlay(PaneOverlay? overlay, OverlayPane pane)
    {
        if (pane == OverlayPane.Left) _leftOverlay = overlay;
        else _rightOverlay = overlay;
    }

    public void SetPaneOverlaySurface(ITerminalSurface? surface, OverlayPane pane)
    {
        if (pane == OverlayPane.Left) _leftOverlaySurface = surface;
        else _rightOverlaySurface = surface;
    }

    public void SetPaneOverlayExitCode(int? code, OverlayPane pane)
    {
        if (pane == OverlayPane.Left) _leftOverlayExitCode = code;
        else _rightOverlayExitCode = code;
    }

    /// <summary>The panes that hold an overlay, left then right.</summary>
    public IReadOnlyList<OverlayPane> OpenPaneOverlays =>
        [.. Enum.GetValues<OverlayPane>().Where(pane => PaneOverlay(pane) is not null)];

    /// <summary>Whether either pane holds an overlay.</summary>
    public bool HoldsPaneOverlay => _leftOverlay is not null || _rightOverlay is not null;

    /// <summary>The pane that owns keyboard focus now. Right needs SplitFocused and a right pane that
    /// exists: shown (its surface may not be realized yet) or hidden with a live split surface.</summary>
    public OverlayPane FocusedPane =>
        SplitFocused && (IsSplit || SplitSurface is not null) ? OverlayPane.Right : OverlayPane.Left;

    /// <summary>The focused pane when its overlay covers it now; null otherwise.</summary>
    public OverlayPane? FocusedOverlayPane => PaneOverlayVisible(FocusedPane) ? FocusedPane : null;

    /// <summary>Whether this pane holds an overlay that is not hidden.</summary>
    public bool PaneOverlayVisible(OverlayPane pane) => PaneOverlay(pane) is { Hidden: false };

    /// <summary>Whether this pane's slot holds a page rather than a program.</summary>
    public bool PaneOverlayIsHtml(OverlayPane pane) => PaneOverlay(pane)?.Html is not null;

    /// <summary>The pane slot a surface occupies now, or null when it is no pane overlay's surface.</summary>
    public OverlayPane? PaneOverlayRole(ITerminalSurface surface)
    {
        foreach (var pane in Enum.GetValues<OverlayPane>())
        {
            if (ReferenceEquals(PaneOverlaySurface(pane), surface)) return pane;
        }
        return null;
    }

    /// <summary>Frees the pane's overlay where the pane itself goes away: tears the surface down and
    /// clears the slot, the surface and the exit code. AppStore.ClosePaneOverlay keeps the exit code.</summary>
    public void TeardownPaneOverlay(OverlayPane pane)
    {
        PaneOverlaySurface(pane)?.Teardown();
        SetPaneOverlay(null, pane);
        SetPaneOverlaySurface(null, pane);
        SetPaneOverlayExitCode(null, pane);
    }

    public void TeardownPaneOverlays()
    {
        foreach (var pane in Enum.GetValues<OverlayPane>()) TeardownPaneOverlay(pane);
    }

    /// <summary>Whether any host claims this pane's overlay slot: the deck lays the pane out, or terminal
    /// zoom targets that overlay surface. zoomClaims answers for the zoom of the window that holds the
    /// session; the zoom target is a claim from the moment it is set, before the zoom layer mounts.</summary>
    public bool PaneOverlayHosted(OverlayPane pane, Func<Guid, TerminalZoomSurface, bool>? zoomClaims = null) =>
        RendersPane(pane) || zoomClaims?.Invoke(Id, pane.ZoomSurface()) == true;

    /// <summary>Drops a pane overlay that can never come to life: no host claims its slot and its terminal
    /// was never realized, so no program started and nothing would ever close the slot. A realized overlay
    /// stays: unmounting its surface keeps the program running and a re-show remounts it. A page stays too:
    /// it has no terminal to realize. Returns whether it dropped any.</summary>
    public bool DropUnrealizedPaneOverlays(Func<Guid, TerminalZoomSurface, bool>? zoomClaims = null)
    {
        var stranded = Enum.GetValues<OverlayPane>().Where(pane =>
            PaneOverlay(pane) is { Html: null }
            && (PaneOverlaySurface(pane) is null or IRealizableSurface { IsRealized: false })
            && !PaneOverlayHosted(pane, zoomClaims)).ToList();
        foreach (var pane in stranded) TeardownPaneOverlay(pane);
        return stranded.Count > 0;
    }

    /// <summary>Exchanges the two pane overlays with their surfaces and exit codes, for a swap.</summary>
    internal void SwapPaneOverlays()
    {
        (_leftOverlay, _rightOverlay) = (_rightOverlay, _leftOverlay);
        (_leftOverlaySurface, _rightOverlaySurface) = (_rightOverlaySurface, _leftOverlaySurface);
        (_leftOverlayExitCode, _rightOverlayExitCode) = (_rightOverlayExitCode, _leftOverlayExitCode);
    }

    /// <summary>Moves the right pane's overlay (slot, surface and exit code) into the left slot, after
    /// the split survivor that ClosePrimaryPane promotes. The left slot must already be free.</summary>
    public void PromotePaneOverlay()
    {
        SetPaneOverlay(_rightOverlay, OverlayPane.Left);
        SetPaneOverlaySurface(_rightOverlaySurface, OverlayPane.Left);
        SetPaneOverlayExitCode(_rightOverlayExitCode, OverlayPane.Left);
        SetPaneOverlay(null, OverlayPane.Right);
        SetPaneOverlaySurface(null, OverlayPane.Right);
        SetPaneOverlayExitCode(null, OverlayPane.Right);
    }
}
