using AgTerm.Core.Model;
using AgTerm.Core.Tests.Ported;

namespace AgTerm.Core.Tests.Model;

// The pane overlay slots of a session (upstream #343, SessionTests.swift).
public class SessionPaneOverlayTests
{
    private static Session Split(bool shown = true, bool focused = false) => new("/tmp")
    {
        Surface = new SpySurface("main"),
        SplitSurface = new SpySurface("split"),
        HasSplit = true,
        IsSplit = shown,
        SplitFocused = focused,
    };

    [Fact]
    public void PaneOverlayAccessorsReadEachSlotIndependently()
    {
        var session = Split();
        var left = new PaneOverlay("htop");
        var surface = new SpySurface("overlay-right");

        session.SetPaneOverlay(left, OverlayPane.Left);
        session.SetPaneOverlaySurface(surface, OverlayPane.Right);
        session.SetPaneOverlayExitCode(3, OverlayPane.Right);

        Assert.Same(left, session.PaneOverlay(OverlayPane.Left));
        Assert.Null(session.PaneOverlay(OverlayPane.Right));
        Assert.Null(session.PaneOverlaySurface(OverlayPane.Left));
        Assert.Same(surface, session.PaneOverlaySurface(OverlayPane.Right));
        Assert.Null(session.PaneOverlayExitCode(OverlayPane.Left));
        Assert.Equal(3, session.PaneOverlayExitCode(OverlayPane.Right));
    }

    [Fact]
    public void OpenPaneOverlaysAreOrderedLeftThenRight()
    {
        var session = Split();
        session.SetPaneOverlay(new PaneOverlay("top"), OverlayPane.Right);
        Assert.Equal([OverlayPane.Right], session.OpenPaneOverlays);

        session.SetPaneOverlay(new PaneOverlay("htop"), OverlayPane.Left);
        Assert.Equal([OverlayPane.Left, OverlayPane.Right], session.OpenPaneOverlays);
    }

    [Fact]
    public void RendersPaneCoversBothPanesWhileSplitIsShown()
    {
        var session = Split(shown: true);

        Assert.True(session.RendersPane(OverlayPane.Left));
        Assert.True(session.RendersPane(OverlayPane.Right));
    }

    [Fact]
    public void RendersPaneIsRightOnlyForAHiddenSplitWithFocus()
    {
        var session = Split(shown: false, focused: true);

        Assert.False(session.RendersPane(OverlayPane.Left));
        Assert.True(session.RendersPane(OverlayPane.Right));
    }

    [Fact]
    public void RendersPaneIsLeftOnlyWithoutASplitSurface()
    {
        var session = Split(shown: false, focused: true);
        session.SplitSurface = null;

        Assert.True(session.RendersPane(OverlayPane.Left));
        Assert.False(session.RendersPane(OverlayPane.Right));
    }

    [Fact]
    public void RendersPaneIsLeftOnlyForAPlainSession()
    {
        var session = new Session("/tmp") { Surface = new SpySurface("main") };

        Assert.True(session.RendersPane(OverlayPane.Left));
        Assert.False(session.RendersPane(OverlayPane.Right));
    }

    [Fact]
    public void FocusedOverlayPaneIsNilWhenTheFocusedPaneHasNoOverlay()
    {
        var session = Split(focused: true);
        session.SetPaneOverlay(new PaneOverlay("htop"), OverlayPane.Left);

        Assert.Equal(OverlayPane.Right, session.FocusedPane);
        Assert.Null(session.FocusedOverlayPane);
    }

    [Fact]
    public void FocusedOverlayPaneNeedsASplitSurfaceForRight()
    {
        var session = Split(shown: false, focused: true);
        session.SplitSurface = null;
        session.SetPaneOverlay(new PaneOverlay("htop"), OverlayPane.Right);

        Assert.Equal(OverlayPane.Left, session.FocusedPane);
        Assert.Null(session.FocusedOverlayPane);
    }

    [Fact]
    public void FocusedOverlayPaneFollowsAShownSplitBeforeItsSurfaceRealizes()
    {
        var session = Split(shown: true, focused: true);
        session.SplitSurface = null;
        session.SetPaneOverlay(new PaneOverlay("htop"), OverlayPane.Right);

        Assert.Equal(OverlayPane.Right, session.FocusedOverlayPane);
    }

    [Fact]
    public void FocusedOverlayPaneSkipsAHiddenOverlay()
    {
        var session = Split();
        session.SetPaneOverlay(new PaneOverlay("htop") { Hidden = true }, OverlayPane.Left);

        Assert.Null(session.FocusedOverlayPane);
    }

    [Fact]
    public void PaneOverlayRoleResolvesTheSlotASurfaceCurrentlyOccupies()
    {
        var session = Split();
        var left = new SpySurface("ol");
        var right = new SpySurface("or");
        session.SetPaneOverlaySurface(left, OverlayPane.Left);
        session.SetPaneOverlaySurface(right, OverlayPane.Right);

        Assert.Equal(OverlayPane.Left, session.PaneOverlayRole(left));
        Assert.Equal(OverlayPane.Right, session.PaneOverlayRole(right));
        Assert.Null(session.PaneOverlayRole(session.Surface!));
    }

    [Fact]
    public void TeardownPaneOverlayClearsTheSlotTheSurfaceAndTheExitCode()
    {
        var session = Split();
        var surface = new SpySurface("ol");
        session.SetPaneOverlay(new PaneOverlay("htop"), OverlayPane.Left);
        session.SetPaneOverlaySurface(surface, OverlayPane.Left);
        session.SetPaneOverlayExitCode(1, OverlayPane.Left);
        session.SetPaneOverlay(new PaneOverlay("top"), OverlayPane.Right);

        session.TeardownPaneOverlay(OverlayPane.Left);

        Assert.Equal(1, surface.TeardownCount);
        Assert.Null(session.PaneOverlay(OverlayPane.Left));
        Assert.Null(session.PaneOverlaySurface(OverlayPane.Left));
        Assert.Null(session.PaneOverlayExitCode(OverlayPane.Left));
        Assert.NotNull(session.PaneOverlay(OverlayPane.Right));
    }

    [Fact]
    public void TeardownPaneOverlaysFreesBothSlots()
    {
        var session = Split();
        var left = new SpySurface("ol");
        var right = new SpySurface("or");
        session.SetPaneOverlay(new PaneOverlay("htop"), OverlayPane.Left);
        session.SetPaneOverlaySurface(left, OverlayPane.Left);
        session.SetPaneOverlay(new PaneOverlay("top"), OverlayPane.Right);
        session.SetPaneOverlaySurface(right, OverlayPane.Right);

        session.TeardownPaneOverlays();

        Assert.Empty(session.OpenPaneOverlays);
        Assert.Equal(1, left.TeardownCount);
        Assert.Equal(1, right.TeardownCount);
    }

    [Fact]
    public void PromotePaneOverlayMovesTheRightSlotLeftWithItsExitCode()
    {
        var session = Split();
        var overlay = new PaneOverlay("top");
        var surface = new SpySurface("or");
        session.SetPaneOverlay(overlay, OverlayPane.Right);
        session.SetPaneOverlaySurface(surface, OverlayPane.Right);
        session.SetPaneOverlayExitCode(4, OverlayPane.Right);

        session.PromotePaneOverlay();

        Assert.Same(overlay, session.PaneOverlay(OverlayPane.Left));
        Assert.Same(surface, session.PaneOverlaySurface(OverlayPane.Left));
        Assert.Equal(4, session.PaneOverlayExitCode(OverlayPane.Left));
        Assert.Null(session.PaneOverlay(OverlayPane.Right));
        Assert.Null(session.PaneOverlaySurface(OverlayPane.Right));
        Assert.Null(session.PaneOverlayExitCode(OverlayPane.Right));
        Assert.Equal(OverlayPane.Left, session.PaneOverlayRole(surface));
    }

    [Fact]
    public void TopmostSurfaceRanksTheFocusedPaneOverlayBelowScratchAndTheSessionOverlay()
    {
        var primary = new SpySurface("main");
        var scratch = new SpySurface("scratch");
        var overlay = new SpySurface("overlay");
        var leftOverlay = new SpySurface("overlay-left");
        var session = new Session("/repo") { Surface = primary, ScratchSurface = scratch, OverlaySurface = overlay };
        session.SetPaneOverlay(new PaneOverlay("revdiff"), OverlayPane.Left);
        session.SetPaneOverlaySurface(leftOverlay, OverlayPane.Left);
        Assert.Same(leftOverlay, session.TopmostSurface);

        session.ScratchActive = true;
        Assert.Same(scratch, session.TopmostSurface);
        session.OverlayActive = true;
        Assert.Same(overlay, session.TopmostSurface);

        session.OverlayActive = false;
        session.ScratchActive = false;
        session.SetPaneOverlay(null, OverlayPane.Left);
        Assert.Same(primary, session.TopmostSurface);
    }

    [Fact]
    public void TopmostSurfaceIgnoresAnOverlayOnTheUnfocusedPane()
    {
        var session = Split();
        var rightOverlay = new SpySurface("overlay-right");
        session.SetPaneOverlay(new PaneOverlay("lazygit"), OverlayPane.Right);
        session.SetPaneOverlaySurface(rightOverlay, OverlayPane.Right);
        Assert.Same(session.Surface, session.TopmostSurface);

        session.SplitFocused = true;
        Assert.Same(rightOverlay, session.TopmostSurface);
    }

    [Fact]
    public void TopmostSurfaceIsNullWhileACoveringPaneOverlayHasNotRealized()
    {
        var session = new Session("/repo") { Surface = new SpySurface("main") };
        session.SetPaneOverlay(new PaneOverlay("revdiff"), OverlayPane.Left);

        Assert.Null(session.TopmostSurface);
    }

    [Fact]
    public void FocusTargetRoutesThroughTheRequestedPanesOwnOverlay()
    {
        var session = Split();
        var rightOverlay = new SpySurface("overlay-right");
        session.SetPaneOverlay(new PaneOverlay("lazygit"), OverlayPane.Right);
        session.SetPaneOverlaySurface(rightOverlay, OverlayPane.Right);

        Assert.Same(rightOverlay, session.FocusTarget(wantSplit: true));
        Assert.Same(session.Surface, session.FocusTarget(wantSplit: false));
    }

    [Fact]
    public void FocusTargetKeepsASessionWideCoverOverAPaneOverlay()
    {
        var session = Split();
        var scratch = new SpySurface("scratch");
        session.ScratchSurface = scratch;
        session.SetPaneOverlay(new PaneOverlay("revdiff"), OverlayPane.Left);
        session.SetPaneOverlaySurface(new SpySurface("overlay-left"), OverlayPane.Left);
        session.ScratchActive = true;

        Assert.Same(scratch, session.FocusTarget(wantSplit: false));
        Assert.Same(scratch, session.FocusTarget(wantSplit: true));
    }

    [Fact]
    public void DropUnrealizedPaneOverlaysRetiresOnlyTheStrandedSlot()
    {
        var session = Split(shown: false);
        session.SetPaneOverlay(new PaneOverlay("revdiff"), OverlayPane.Left);
        session.SetPaneOverlay(new PaneOverlay("htop"), OverlayPane.Right);

        Assert.True(session.DropUnrealizedPaneOverlays());
        Assert.Equal([OverlayPane.Left], session.OpenPaneOverlays);

        // a realized overlay on an un-rendered pane keeps its program: a re-show remounts it
        var realized = new SpySurface("overlay-right");
        session.SetPaneOverlay(new PaneOverlay("htop"), OverlayPane.Right);
        session.SetPaneOverlaySurface(realized, OverlayPane.Right);
        Assert.False(session.DropUnrealizedPaneOverlays());
        Assert.Equal([OverlayPane.Left, OverlayPane.Right], session.OpenPaneOverlays);
        Assert.Equal(0, realized.TeardownCount);
    }

    [Fact]
    public void DropUnrealizedPaneOverlaysCoversAFocusFlipOnAHiddenSplit()
    {
        var session = Split(shown: false, focused: true);
        session.SetPaneOverlay(new PaneOverlay("htop"), OverlayPane.Right);
        session.DropUnrealizedPaneOverlays();
        Assert.Equal("htop", session.PaneOverlay(OverlayPane.Right)?.Command);

        session.SplitFocused = false;
        session.DropUnrealizedPaneOverlays();
        Assert.Null(session.PaneOverlay(OverlayPane.Right));
    }

    [Fact]
    public void DropUnrealizedPaneOverlaysRetiresASlotWhoseTerminalWasNeverCreated()
    {
        var session = Split(shown: false, focused: true);
        var parked = new SpySurface("overlay-right") { IsRealized = false };
        session.SetPaneOverlay(new PaneOverlay("htop"), OverlayPane.Right);
        session.SetPaneOverlaySurface(parked, OverlayPane.Right);

        session.SplitFocused = false;
        session.DropUnrealizedPaneOverlays();

        Assert.Null(session.PaneOverlay(OverlayPane.Right));
        Assert.Null(session.PaneOverlaySurface(OverlayPane.Right));
        Assert.Equal(1, parked.TeardownCount);
    }

    [Fact]
    public void DropUnrealizedPaneOverlaysSparesASlotTerminalZoomIsHosting()
    {
        var session = Split(shown: false, focused: true);
        session.SetPaneOverlay(new PaneOverlay("htop"), OverlayPane.Right);
        TerminalZoomTarget? zoom = new TerminalZoomTarget.Session(session.Id, TerminalZoomSurface.OverlayRight);
        bool Claims(Guid id, TerminalZoomSurface surface) => zoom == new TerminalZoomTarget.Session(id, surface);

        session.SplitFocused = false;
        Assert.False(session.RendersPane(OverlayPane.Right));
        Assert.True(session.PaneOverlayHosted(OverlayPane.Right, Claims));
        session.DropUnrealizedPaneOverlays(Claims);
        Assert.Equal("htop", session.PaneOverlay(OverlayPane.Right)?.Command);

        // leaving zoom takes the last host away, so the still-unrealized slot is retired then
        zoom = null;
        Assert.False(session.PaneOverlayHosted(OverlayPane.Right, Claims));
        session.DropUnrealizedPaneOverlays(Claims);
        Assert.Null(session.PaneOverlay(OverlayPane.Right));
    }

    [Fact]
    public void DropUnrealizedPaneOverlaysRetiresASlotZoomIsNotTargeting()
    {
        var session = Split(shown: false, focused: true);
        session.SetPaneOverlay(new PaneOverlay("htop"), OverlayPane.Right);
        // the pane, not that pane's overlay, and another session's overlay slot: neither hosts this one
        TerminalZoomTarget zoom = new TerminalZoomTarget.Session(session.Id, TerminalZoomSurface.Split);
        bool Claims(Guid id, TerminalZoomSurface surface) => zoom == new TerminalZoomTarget.Session(id, surface);
        session.SplitFocused = false;
        session.DropUnrealizedPaneOverlays(Claims);
        Assert.Null(session.PaneOverlay(OverlayPane.Right));

        session.SplitFocused = true;
        session.SetPaneOverlay(new PaneOverlay("htop"), OverlayPane.Right);
        zoom = new TerminalZoomTarget.Session(Guid.NewGuid(), TerminalZoomSurface.OverlayRight);
        session.SplitFocused = false;
        session.DropUnrealizedPaneOverlays(Claims);
        Assert.Null(session.PaneOverlay(OverlayPane.Right));
    }
}
