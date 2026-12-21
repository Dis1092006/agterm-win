using AgTerm.Core.Model;

namespace AgTerm.Core.Tests.Ported;

/// <summary>Ported from agtermCore TerminalZoomTests.swift: the pane overlay zoom surfaces
/// overlay-left and overlay-right (#343).</summary>
public class TerminalZoomPaneOverlayTests
{
    private static (AppStore Store, Session Session) Split()
    {
        var store = AppStoreFixtures.MakeStore();
        var session = store.AddSession(store.AddWorkspace("work").Id, "/a")!;
        store.SelectSession(session.Id);
        session.Surface = new SpySurface();
        store.ToggleSplit(session.Id);
        session.SplitSurface = new SpySurface();
        return (store, session);
    }

    private static TerminalZoomTarget Target(Session session, TerminalZoomSurface surface) =>
        new TerminalZoomTarget.Session(session.Id, surface);

    [Fact]
    public void SurfaceIdsRoundTripPaneOverlayNames()
    {
        var sessionId = Guid.Parse("5E5B1C5B-75C5-49E6-8806-2C61D8D6BBA9");
        var left = new TerminalSurfaceId(sessionId, TerminalZoomSurface.OverlayLeft);
        var right = new TerminalSurfaceId(sessionId, TerminalZoomSurface.OverlayRight);

        Assert.Equal("surface:5E5B1C5B-75C5-49E6-8806-2C61D8D6BBA9:overlay-left", left.RawValue);
        Assert.Equal("surface:5E5B1C5B-75C5-49E6-8806-2C61D8D6BBA9:overlay-right", right.RawValue);
        Assert.Equal(left, TerminalSurfaceId.FromRawValue(left.RawValue));
        Assert.Equal(right, TerminalSurfaceId.FromRawValue(right.RawValue));
        Assert.Null(TerminalSurfaceId.FromRawValue($"surface:{sessionId:D}:overlay-middle"));
    }

    [Fact]
    public void PaneOverlaySurfacesFollowTheOverlayInDeclarationOrderAndHaveNoPaneRole()
    {
        Assert.Equal(
            [TerminalZoomSurface.Primary, TerminalZoomSurface.Split, TerminalZoomSurface.Scratch,
             TerminalZoomSurface.Overlay, TerminalZoomSurface.OverlayLeft, TerminalZoomSurface.OverlayRight],
            TerminalZoomSurfaces.AllCases);
        Assert.Null(TerminalZoomSurface.OverlayLeft.PaneRole());
        Assert.Null(TerminalZoomSurface.OverlayRight.PaneRole());
    }

    [Fact]
    public void AHiddenOverlayIsNeitherTheTargetNorAvailable()
    {
        var (store, session) = Split();
        session.SplitFocused = true;
        Assert.Null(store.OpenPaneOverlay(session.Id, OverlayPane.Right, "htop"));
        Assert.True(store.OpenOverlay(session.Id, "less"));
        Assert.Equal(Target(session, TerminalZoomSurface.Overlay),
                     TerminalZoomController.ResolveTarget(store, quickTerminalVisible: false));

        session.SetOverlayHiddenSlot(true, null);
        Assert.Equal(Target(session, TerminalZoomSurface.OverlayRight),
                     TerminalZoomController.ResolveTarget(store, quickTerminalVisible: false));
        Assert.False(TerminalZoomController.IsTargetValid(Target(session, TerminalZoomSurface.Overlay), store, false));

        Assert.Null(store.SetOverlaysHidden(session.Id, OverlayPane.Right, hidden: true));
        Assert.Equal(Target(session, TerminalZoomSurface.Split),
                     TerminalZoomController.ResolveTarget(store, quickTerminalVisible: false));
        Assert.False(TerminalZoomController.IsTargetValid(Target(session, TerminalZoomSurface.OverlayRight), store, false));
        Assert.True(TerminalZoomSurface.Split.IsVisible(session));
    }

    [Fact]
    public void PaneOverlayTargetsFollowTheirSlotAndFocusedPane()
    {
        var (store, session) = Split();
        session.SplitFocused = false;

        Assert.Null(store.OpenPaneOverlay(session.Id, OverlayPane.Left, "top"));
        Assert.Equal(Target(session, TerminalZoomSurface.OverlayLeft),
                     TerminalZoomController.ResolveTarget(store, quickTerminalVisible: false));
        Assert.True(TerminalZoomController.IsTargetValid(Target(session, TerminalZoomSurface.OverlayLeft), store, false));
        Assert.False(TerminalZoomController.IsTargetValid(Target(session, TerminalZoomSurface.OverlayRight), store, false));

        session.SplitFocused = true;
        Assert.Equal(Target(session, TerminalZoomSurface.Split),
                     TerminalZoomController.ResolveTarget(store, quickTerminalVisible: false));

        Assert.Null(store.OpenPaneOverlay(session.Id, OverlayPane.Right, "top"));
        Assert.Equal(Target(session, TerminalZoomSurface.OverlayRight),
                     TerminalZoomController.ResolveTarget(store, quickTerminalVisible: false));

        Assert.True(store.ClosePaneOverlay(session.Id, OverlayPane.Right));
        Assert.False(TerminalZoomController.IsTargetValid(Target(session, TerminalZoomSurface.OverlayRight), store, false));
        Assert.Equal(Target(session, TerminalZoomSurface.Split),
                     TerminalZoomController.ResolveTarget(store, quickTerminalVisible: false));
    }

    [Fact]
    public void PaneOverlayTakesItsPanesVisibilityAndSessionCoversHideBoth()
    {
        var (store, session) = Split();
        Assert.Null(store.OpenPaneOverlay(session.Id, OverlayPane.Right, "top"));
        // realized, so hiding its pane below only unmounts it: an unrealized slot is retired instead.
        session.SetPaneOverlaySurface(new SpySurface(), OverlayPane.Right);

        Assert.True(TerminalZoomSurface.OverlayRight.IsVisible(session));
        Assert.False(TerminalZoomSurface.Split.IsVisible(session));
        Assert.True(TerminalZoomSurface.Primary.IsVisible(session));

        // the split hidden with the LEFT pane focused stops laying the right pane out at all.
        session.SplitFocused = false;
        store.ToggleSplit(session.Id);
        Assert.False(TerminalZoomSurface.OverlayRight.IsVisible(session));
        Assert.True(TerminalZoomSurface.OverlayRight.IsAvailable(session));

        store.ToggleSplit(session.Id);
        session.ScratchActive = true;
        Assert.False(TerminalZoomSurface.OverlayRight.IsVisible(session));
        session.ScratchActive = false;
        session.OverlayActive = true;
        Assert.False(TerminalZoomSurface.OverlayRight.IsVisible(session));
    }

    [Fact]
    public void ExactlyOneSurfaceIsActiveAndItIsTheOneTheDeckShowsAcrossEverySessionShape()
    {
        var store = AppStoreFixtures.MakeStore();
        var session = store.AddSession(store.AddWorkspace("work").Id, "/a")!;
        store.SelectSession(session.Id);
        string[] names = ["isSplit", "hasSplit", "focusRight", "splitSurface", "scratch", "sessionOverlay",
                          "leftOverlay", "rightOverlay", "hud"];

        for (var combination = 0; combination < 1 << names.Length; combination++)
        {
            bool On(int bit) => (combination & (1 << bit)) != 0;
            session.IsSplit = On(0);
            session.HasSplit = On(1);
            session.SplitFocused = On(2);
            session.SplitSurface = On(3) ? new SpySurface() : null;
            session.ScratchActive = On(4);
            session.OverlayActive = On(5);
            session.SetPaneOverlay(On(6) ? new PaneOverlay("top") : null, OverlayPane.Left);
            session.SetPaneOverlay(On(7) ? new PaneOverlay("top") : null, OverlayPane.Right);
            session.Hud = On(8) ? new HudSpec("gathering options") : null;

            // derived from the deck's own predicates (FocusedPane, the pane slots), never from IsActive,
            // so a wrong but unique active case cannot pass by cardinality alone.
            var focused = session.FocusedPane;
            TerminalZoomSurface expected;
            if (session.ProgramOverlayActive)
                expected = TerminalZoomSurface.Overlay;
            else if (session.ScratchActive)
                expected = TerminalZoomSurface.Scratch;
            else if (session.PaneOverlay(focused) is not null)
                expected = focused.ZoomSurface();
            else
                expected = focused == OverlayPane.Left ? TerminalZoomSurface.Primary : TerminalZoomSurface.Split;

            var active = TerminalZoomSurfaces.AllCases.Where(s => s.IsActive(session)).ToArray();
            var shape = string.Join("+", Enumerable.Range(0, names.Length).Where(On).Select(i => names[i]));
            Assert.True(active.SequenceEqual([expected]),
                        $"[{(shape.Length == 0 ? "bare" : shape)}] resolved to {string.Join(",", active)}");
            Assert.Equal(Target(session, expected), TerminalZoomController.ResolveTarget(store, quickTerminalVisible: false));
            // a pane overlay is only ever the active target while its own pane is the one on screen.
            if (expected is TerminalZoomSurface.OverlayLeft or TerminalZoomSurface.OverlayRight)
                Assert.True(session.FocusedOverlayPane == focused && session.RendersPane(focused), $"[{shape}]");
        }
    }

    [Fact]
    public void AHudLeavesThePaneOverlayTargetIntact()
    {
        var store = AppStoreFixtures.MakeStore();
        var session = store.AddSession(store.AddWorkspace("work").Id, "/a")!;
        store.SelectSession(session.Id);
        session.Surface = new SpySurface();
        Assert.True(store.OpenHud(session.Id, new HudSpec("working"), null));

        Assert.Null(store.OpenPaneOverlay(session.Id, OverlayPane.Left, "top"));
        Assert.Equal([TerminalZoomSurface.OverlayLeft], TerminalZoomSurfaces.AllCases.Where(s => s.IsActive(session)));
        Assert.True(TerminalZoomSurface.OverlayLeft.IsVisible(session));
        Assert.Equal(Target(session, TerminalZoomSurface.OverlayLeft),
                     TerminalZoomController.ResolveTarget(store, quickTerminalVisible: false));
    }
}
