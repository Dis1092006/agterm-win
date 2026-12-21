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
}
