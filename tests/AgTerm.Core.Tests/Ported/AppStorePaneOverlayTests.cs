using AgTerm.Core.Model;

namespace AgTerm.Core.Tests.Ported;

/// <summary>Ported from the pane overlay section of agtermCore AppStorePaneTests.swift (#343) and the
/// undo cases of AppStoreTests.swift. AppStore.ZoomClaim stands in for the terminal zoom registry.</summary>
public class AppStorePaneOverlayTests
{
    private static (AppStore Store, Session Session) MakeSession()
    {
        var store = AppStoreFixtures.MakeStore();
        var ws = store.AddWorkspace("work");
        return (store, store.AddSession(ws.Id, "/a")!);
    }

    private static void ShowSplit(Session session)
    {
        session.IsSplit = true;
        session.HasSplit = true;
        session.SplitSurface = new SpySurface();
    }

    [Fact]
    public void OpenPaneOverlayStoresSlotAndClearsStaleExitCode()
    {
        var (store, session) = MakeSession();
        session.SetPaneOverlayExitCode(7, OverlayPane.Left);
        Assert.Null(store.OpenPaneOverlay(session.Id, OverlayPane.Left, "revdiff", cwd: "/b"));
        Assert.Equal(new PaneOverlay("revdiff") { Cwd = "/b" }, session.PaneOverlay(OverlayPane.Left));
        Assert.Null(session.PaneOverlayExitCode(OverlayPane.Left));
        Assert.Null(session.PaneOverlay(OverlayPane.Right));
        Assert.Equal([OverlayPane.Left], session.OpenPaneOverlays);
    }

    [Fact]
    public void OpenPaneOverlayRoundTripsWait()
    {
        var (store, session) = MakeSession();
        Assert.Null(store.OpenPaneOverlay(session.Id, OverlayPane.Left, "make test", wait: true));
        Assert.True(session.PaneOverlay(OverlayPane.Left)!.Wait);
        store.ClosePaneOverlay(session.Id, OverlayPane.Left);
        // omitting it must not leave the previous overlay's flag behind.
        Assert.Null(store.OpenPaneOverlay(session.Id, OverlayPane.Left, "make test"));
        Assert.False(session.PaneOverlay(OverlayPane.Left)!.Wait);
    }

    [Fact]
    public void OpenPaneOverlayOnBothPanesKeepsSlotsIndependent()
    {
        var (store, session) = MakeSession();
        ShowSplit(session);
        Assert.Null(store.OpenPaneOverlay(session.Id, OverlayPane.Left, "revdiff", cwd: "/l",
            backgroundColor: "#111111"));
        Assert.Null(store.OpenPaneOverlay(session.Id, OverlayPane.Right, "htop", cwd: "/r", wait: true,
            backgroundColor: "#222222"));
        Assert.Equal(new PaneOverlay("revdiff") { Cwd = "/l", BackgroundColor = "#111111" },
            session.PaneOverlay(OverlayPane.Left));
        Assert.Equal(new PaneOverlay("htop") { Cwd = "/r", BackgroundColor = "#222222", Wait = true },
            session.PaneOverlay(OverlayPane.Right));
        Assert.Equal([OverlayPane.Left, OverlayPane.Right], session.OpenPaneOverlays);
        // a session-wide overlay is a separate slot: opening one leaves both pane slots untouched.
        Assert.True(store.OpenOverlay(session.Id, "less"));
        Assert.Equal([OverlayPane.Left, OverlayPane.Right], session.OpenPaneOverlays);
        // and closing one pane leaves the sibling and the session-wide overlay alone.
        Assert.True(store.ClosePaneOverlay(session.Id, OverlayPane.Left));
        Assert.Equal([OverlayPane.Right], session.OpenPaneOverlays);
        Assert.True(session.OverlayActive);
    }

    [Fact]
    public void OpenPaneOverlayRejectsASecondOnTheSamePane()
    {
        var (store, session) = MakeSession();
        Assert.Null(store.OpenPaneOverlay(session.Id, OverlayPane.Left, "revdiff"));
        Assert.Equal(PaneOverlayOpenFailure.AlreadyOpen, store.OpenPaneOverlay(session.Id, OverlayPane.Left, "htop"));
        Assert.Equal("revdiff", session.PaneOverlay(OverlayPane.Left)!.Command);
    }

    [Fact]
    public void OpenPaneOverlayRejectsAnUnrenderedPane()
    {
        var (store, session) = MakeSession();
        // no split shown: the right pane is not laid out, so its surface would never be created.
        Assert.Equal(PaneOverlayOpenFailure.PaneNotVisible,
            store.OpenPaneOverlay(session.Id, OverlayPane.Right, "htop"));
        Assert.Null(session.PaneOverlay(OverlayPane.Right));
        // hidden split with the right pane maximized: now the LEFT pane is the unrendered one.
        session.HasSplit = true;
        session.SplitFocused = true;
        session.SplitSurface = new SpySurface();
        Assert.Equal(PaneOverlayOpenFailure.PaneNotVisible,
            store.OpenPaneOverlay(session.Id, OverlayPane.Left, "revdiff"));
        Assert.Null(session.PaneOverlay(OverlayPane.Left));
        Assert.Null(store.OpenPaneOverlay(session.Id, OverlayPane.Right, "htop"));
    }

    [Fact]
    public void OpenPaneOverlayUnknownSessionFails()
    {
        var (store, session) = MakeSession();
        Assert.Equal(PaneOverlayOpenFailure.UnknownSession,
            store.OpenPaneOverlay(Guid.NewGuid(), OverlayPane.Left, "revdiff"));
        Assert.Null(session.PaneOverlay(OverlayPane.Left));
    }

    [Fact]
    public void ClosePaneOverlayTearsDownAndKeepsTheExitCode()
    {
        var (store, session) = MakeSession();
        store.OpenPaneOverlay(session.Id, OverlayPane.Left, "revdiff");
        var surface = new SpySurface();
        session.SetPaneOverlaySurface(surface, OverlayPane.Left);
        store.RecordPaneOverlayExit(session.Id, OverlayPane.Left, 3);
        Assert.True(store.ClosePaneOverlay(session.Id, OverlayPane.Left));
        Assert.Null(session.PaneOverlay(OverlayPane.Left));
        Assert.Null(session.PaneOverlaySurface(OverlayPane.Left));
        Assert.Equal(1, surface.TeardownCount);
        // the exit code survives close (session.overlay.result reads it after the slot goes null)...
        Assert.Equal(3, session.PaneOverlayExitCode(OverlayPane.Left));
        // ...and only the next open on that pane resets it.
        Assert.Null(store.OpenPaneOverlay(session.Id, OverlayPane.Left, "revdiff"));
        Assert.Null(session.PaneOverlayExitCode(OverlayPane.Left));
        // closing again is a no-op.
        store.ClosePaneOverlay(session.Id, OverlayPane.Left);
        Assert.False(store.ClosePaneOverlay(session.Id, OverlayPane.Left));
    }

    [Fact]
    public void ClosePaneOverlayKeepsTheCodeOfAProgramThatAlreadyExited()
    {
        var (store, session) = MakeSession();
        store.OpenPaneOverlay(session.Id, OverlayPane.Left, "revdiff", wait: true);
        session.SetPaneOverlaySurface(new SpySurface { CompletedExitCode = 5 }, OverlayPane.Left);

        Assert.True(store.ClosePaneOverlay(session.Id, OverlayPane.Left));

        Assert.Equal(5, session.PaneOverlayExitCode(OverlayPane.Left));
    }

    [Fact]
    public void RecordPaneOverlayExitTargetsOnlyItsOwnPane()
    {
        var (store, session) = MakeSession();
        session.IsSplit = true;
        session.SplitSurface = new SpySurface();
        store.OpenPaneOverlay(session.Id, OverlayPane.Left, "revdiff");
        store.OpenPaneOverlay(session.Id, OverlayPane.Right, "htop");
        store.RecordPaneOverlayExit(session.Id, OverlayPane.Right, 12);
        Assert.Equal(12, session.PaneOverlayExitCode(OverlayPane.Right));
        Assert.Null(session.PaneOverlayExitCode(OverlayPane.Left));
        // a bogus id must be a no-op, not a crash.
        store.RecordPaneOverlayExit(Guid.NewGuid(), OverlayPane.Left, 5);
        Assert.Null(session.PaneOverlayExitCode(OverlayPane.Left));
    }

    [Fact]
    public void CloseSplitFreesOnlyTheRightPaneOverlay()
    {
        var (store, session) = MakeSession();
        ShowSplit(session);
        store.OpenPaneOverlay(session.Id, OverlayPane.Left, "revdiff");
        store.OpenPaneOverlay(session.Id, OverlayPane.Right, "htop");
        SpySurface left = new(), right = new();
        session.SetPaneOverlaySurface(left, OverlayPane.Left);
        session.SetPaneOverlaySurface(right, OverlayPane.Right);
        store.RecordPaneOverlayExit(session.Id, OverlayPane.Right, 4);
        store.CloseSplit(session.Id);
        Assert.Equal(1, right.TeardownCount);
        Assert.Null(session.PaneOverlay(OverlayPane.Right));
        Assert.Null(session.PaneOverlaySurface(OverlayPane.Right));
        Assert.Null(session.PaneOverlayExitCode(OverlayPane.Right));
        Assert.Equal(0, left.TeardownCount);
        Assert.Equal("revdiff", session.PaneOverlay(OverlayPane.Left)!.Command);
        Assert.Same(left, session.PaneOverlaySurface(OverlayPane.Left));
    }

    [Fact]
    public void CloseSplitPaneFreesTheRightPaneOverlay()
    {
        var (store, session) = MakeSession();
        session.Surface = new SpySurface();
        ShowSplit(session);
        store.OpenPaneOverlay(session.Id, OverlayPane.Right, "htop");
        var right = new SpySurface();
        session.SetPaneOverlaySurface(right, OverlayPane.Right);
        store.CloseSplitPane(session.Id);
        Assert.Equal(1, right.TeardownCount);
        Assert.Empty(session.OpenPaneOverlays);
    }

    [Fact]
    public void ClosePrimaryPaneMigratesTheRightPaneOverlayWithItsExitCode()
    {
        var (store, session) = MakeSession();
        session.Surface = new SpySurface();
        ShowSplit(session);
        store.OpenPaneOverlay(session.Id, OverlayPane.Left, "revdiff");
        store.OpenPaneOverlay(session.Id, OverlayPane.Right, "htop", cwd: "/r", backgroundColor: "#222222");
        SpySurface left = new(), right = new();
        session.SetPaneOverlaySurface(left, OverlayPane.Left);
        session.SetPaneOverlaySurface(right, OverlayPane.Right);
        store.RecordPaneOverlayExit(session.Id, OverlayPane.Right, 9);
        store.ClosePrimaryPane(session.Id);
        Assert.Equal(1, left.TeardownCount);
        Assert.Equal(0, right.TeardownCount);
        Assert.Equal(new PaneOverlay("htop") { Cwd = "/r", BackgroundColor = "#222222" },
            session.PaneOverlay(OverlayPane.Left));
        Assert.Same(right, session.PaneOverlaySurface(OverlayPane.Left));
        Assert.Equal(9, session.PaneOverlayExitCode(OverlayPane.Left));
        Assert.Null(session.PaneOverlay(OverlayPane.Right));
        Assert.Null(session.PaneOverlaySurface(OverlayPane.Right));
        Assert.Null(session.PaneOverlayExitCode(OverlayPane.Right));
        Assert.Equal([OverlayPane.Left], session.OpenPaneOverlays);
    }

    [Fact]
    public void ClosePrimaryPaneWithNoRightOverlayLeavesBothSlotsEmpty()
    {
        var (store, session) = MakeSession();
        session.Surface = new SpySurface();
        ShowSplit(session);
        store.OpenPaneOverlay(session.Id, OverlayPane.Left, "revdiff");
        var left = new SpySurface();
        session.SetPaneOverlaySurface(left, OverlayPane.Left);
        store.RecordPaneOverlayExit(session.Id, OverlayPane.Left, 2);
        store.ClosePrimaryPane(session.Id);
        Assert.Equal(1, left.TeardownCount);
        Assert.Empty(session.OpenPaneOverlays);
        Assert.Null(session.PaneOverlaySurface(OverlayPane.Left));
        Assert.Null(session.PaneOverlayExitCode(OverlayPane.Left));
    }

    [Fact]
    public void SwapPanesExchangesThePaneOverlaysWithTheirSurfacesAndExitCodes()
    {
        var (store, session) = MakeSession();
        session.Surface = new SpySurface();
        ShowSplit(session);
        store.OpenPaneOverlay(session.Id, OverlayPane.Left, "revdiff");
        var left = new SpySurface();
        session.SetPaneOverlaySurface(left, OverlayPane.Left);
        store.RecordPaneOverlayExit(session.Id, OverlayPane.Left, 6);

        Assert.Null(store.SwapPanes(session.Id));

        Assert.Null(session.PaneOverlay(OverlayPane.Left));
        Assert.Null(session.PaneOverlayExitCode(OverlayPane.Left));
        Assert.Equal("revdiff", session.PaneOverlay(OverlayPane.Right)!.Command);
        Assert.Same(left, session.PaneOverlaySurface(OverlayPane.Right));
        Assert.Equal(6, session.PaneOverlayExitCode(OverlayPane.Right));
    }

    [Fact]
    public void ControlTreeReportsOpenPaneOverlays()
    {
        var (store, session) = MakeSession();
        ShowSplit(session);
        Assert.Null(store.ControlTree().Workspaces[0].Sessions[0].PaneOverlays);
        store.OpenPaneOverlay(session.Id, OverlayPane.Right, "htop");
        Assert.Equal(["right"], store.ControlTree().Workspaces[0].Sessions[0].PaneOverlays);
        store.OpenPaneOverlay(session.Id, OverlayPane.Left, "revdiff");
        Assert.Equal(["left", "right"], store.ControlTree().Workspaces[0].Sessions[0].PaneOverlays);
        store.ClosePaneOverlay(session.Id, OverlayPane.Left);
        store.ClosePaneOverlay(session.Id, OverlayPane.Right);
        Assert.Null(store.ControlTree().Workspaces[0].Sessions[0].PaneOverlays);
    }

    [Fact]
    public void CloseSessionFreesBothPaneOverlays()
    {
        var (store, session) = MakeSession();
        var (left, right) = OpenBothPaneOverlays(store, session);
        store.CloseSession(session.Id);
        Assert.Equal(1, left.TeardownCount);
        Assert.Equal(1, right.TeardownCount);
        Assert.Empty(session.OpenPaneOverlays);
        Assert.Null(session.PaneOverlaySurface(OverlayPane.Left));
        Assert.Null(session.PaneOverlaySurface(OverlayPane.Right));
    }

    [Fact]
    public void RemoveWorkspaceFreesBothPaneOverlays()
    {
        var store = AppStoreFixtures.MakeStore();
        var keep = store.AddWorkspace("keep");
        _ = store.AddSession(keep.Id, "/k");
        var ws = store.AddWorkspace("work");
        var session = store.AddSession(ws.Id, "/a")!;
        var (left, right) = OpenBothPaneOverlays(store, session);
        store.RemoveWorkspace(ws.Id);
        Assert.Equal(1, left.TeardownCount);
        Assert.Equal(1, right.TeardownCount);
        Assert.Empty(session.OpenPaneOverlays);
    }

    [Fact]
    public void PendingCloseFinalizationFreesBothPaneOverlays()
    {
        var (store, session) = MakeSession();
        var (left, right) = OpenBothPaneOverlays(store, session);
        Assert.True(store.SoftCloseSession(session.Id, grace: 60));
        Assert.Equal(0, left.TeardownCount); // the undo window keeps the surfaces alive
        store.FinalizeAllPendingCloses();
        Assert.Equal(1, left.TeardownCount);
        Assert.Equal(1, right.TeardownCount);
        Assert.Empty(session.OpenPaneOverlays);
        Assert.Null(session.PaneOverlayExitCode(OverlayPane.Left));
    }

    private static (SpySurface Left, SpySurface Right) OpenBothPaneOverlays(AppStore store, Session session)
    {
        ShowSplit(session);
        store.OpenPaneOverlay(session.Id, OverlayPane.Left, "revdiff");
        store.OpenPaneOverlay(session.Id, OverlayPane.Right, "htop");
        SpySurface left = new(), right = new();
        session.SetPaneOverlaySurface(left, OverlayPane.Left);
        session.SetPaneOverlaySurface(right, OverlayPane.Right);
        store.RecordPaneOverlayExit(session.Id, OverlayPane.Left, 1);
        return (left, right);
    }

    // the open guard only proves the pane renders at request time; the host realizes the surface later,
    // so a hide in between would leave the slot open with no surface and no program
    [Fact]
    public void HidingTheSplitRetiresAPaneOverlayThatNeverRealized()
    {
        var (store, session) = MakeSession();
        ShowSplit(session);
        Assert.Null(store.OpenPaneOverlay(session.Id, OverlayPane.Left, "revdiff"));
        Assert.Null(store.OpenPaneOverlay(session.Id, OverlayPane.Right, "htop"));

        store.ToggleSplit(session.Id); // hidden with the left pane focused: the right pane stops rendering

        Assert.Null(session.PaneOverlay(OverlayPane.Right));
        Assert.Equal([OverlayPane.Left], session.OpenPaneOverlays);
        Assert.Null(session.PaneOverlayExitCode(OverlayPane.Right));
    }

    [Fact]
    public void HidingTheSplitKeepsARealizedPaneOverlayRunning()
    {
        var (store, session) = MakeSession();
        ShowSplit(session);
        Assert.Null(store.OpenPaneOverlay(session.Id, OverlayPane.Right, "htop"));
        var right = new SpySurface();
        session.SetPaneOverlaySurface(right, OverlayPane.Right);

        store.ToggleSplit(session.Id);
        Assert.Equal("htop", session.PaneOverlay(OverlayPane.Right)?.Command);
        Assert.Same(right, session.PaneOverlaySurface(OverlayPane.Right));
        Assert.Equal(0, right.TeardownCount);

        store.ToggleSplit(session.Id);
        Assert.Equal([OverlayPane.Right], session.OpenPaneOverlays);
    }

    [Fact]
    public void HidingTheSplitKeepsAPaneOverlayTerminalZoomIsHosting()
    {
        var (store, session) = MakeSession();
        ShowSplit(session);
        Assert.Null(store.OpenPaneOverlay(session.Id, OverlayPane.Right, "htop"));
        store.ZoomClaim = (id, surface) => id == session.Id && surface == TerminalZoomSurface.OverlayRight;

        store.ToggleSplit(session.Id);

        Assert.Equal("htop", session.PaneOverlay(OverlayPane.Right)?.Command);
        Assert.True(TerminalZoomSurface.OverlayRight.IsAvailable(session));
    }

    // the zoom that spared a stillborn slot can end while the session sits outside the tree
    [Fact]
    public void UndoingASessionCloseRetiresAPaneOverlayLeftWithoutAHost()
    {
        var (store, session) = MakeSession();
        var parked = HideSplitOverAZoomedStillbornOverlay(store, session, out var zoomed);

        Assert.True(store.SoftCloseSession(session.Id, grace: 60));
        zoomed[0] = false;
        Assert.True(store.UndoPendingClose());

        Assert.Null(session.PaneOverlay(OverlayPane.Right));
        Assert.Null(session.PaneOverlaySurface(OverlayPane.Right));
        Assert.Equal(1, parked.TeardownCount);
    }

    [Fact]
    public void UndoingASessionCloseKeepsARealizedPaneOverlayRunning()
    {
        var (store, session) = MakeSession();
        ShowSplit(session);
        Assert.Null(store.OpenPaneOverlay(session.Id, OverlayPane.Right, "htop"));
        var right = new SpySurface();
        session.SetPaneOverlaySurface(right, OverlayPane.Right);
        store.ToggleSplit(session.Id);

        Assert.True(store.SoftCloseSession(session.Id, grace: 60));
        Assert.True(store.UndoPendingClose());

        Assert.Equal("htop", session.PaneOverlay(OverlayPane.Right)?.Command);
        Assert.Same(right, session.PaneOverlaySurface(OverlayPane.Right));
        Assert.Equal(0, right.TeardownCount);
    }

    [Fact]
    public void UndoingAWorkspaceCloseRetiresAPaneOverlayLeftWithoutAHost()
    {
        var store = AppStoreFixtures.MakeStore();
        store.AddWorkspace("keep");
        var doomed = store.AddWorkspace("doomed");
        var session = store.AddSession(doomed.Id, "/a")!;
        var parked = HideSplitOverAZoomedStillbornOverlay(store, session, out var zoomed);

        Assert.True(store.SoftRemoveWorkspace(doomed.Id, grace: 60));
        zoomed[0] = false;
        Assert.True(store.UndoPendingClose());

        Assert.Same(session, store.Workspaces[^1].Sessions[0]);
        Assert.Null(session.PaneOverlay(OverlayPane.Right));
        Assert.Null(session.PaneOverlaySurface(OverlayPane.Right));
        Assert.Equal(1, parked.TeardownCount);
    }

    // ⌘F over the focused pane's own overlay has no searchable target (upstream AppActions.searchTarget)
    [Fact]
    public void OpenSearchRefusesTheFocusedPanesOwnOverlay()
    {
        var (store, session) = MakeSession();
        ShowSplit(session);
        session.SplitFocused = true;
        Assert.Null(store.OpenPaneOverlay(session.Id, OverlayPane.Right, "htop"));

        Assert.False(store.OpenSearch(session.Id));
        Assert.False(session.SearchActive);
    }

    [Fact]
    public void OpenSearchKeepsTheFocusedPaneWhenTheOtherPaneHoldsTheOverlay()
    {
        var (store, session) = MakeSession();
        ShowSplit(session);
        session.SplitFocused = true;
        Assert.Null(store.OpenPaneOverlay(session.Id, OverlayPane.Left, "htop"));

        Assert.True(store.OpenSearch(session.Id));
        Assert.Same(session.SplitSurface, session.SearchSurface);
    }

    [Fact]
    public void OpenSearchOverAScratchCoveringThePaneOverlayOpensOnTheScratch()
    {
        var (store, session) = MakeSession();
        Assert.Null(store.OpenPaneOverlay(session.Id, OverlayPane.Left, "htop"));
        var scratch = new SpySurface();
        session.ScratchSurface = scratch;
        session.ScratchActive = true;

        Assert.True(store.OpenSearch(session.Id));
        Assert.Same(scratch, session.SearchSurface);
    }

    private static SpySurface HideSplitOverAZoomedStillbornOverlay(AppStore store, Session session, out bool[] zoomed)
    {
        ShowSplit(session);
        Assert.Null(store.OpenPaneOverlay(session.Id, OverlayPane.Right, "htop"));
        var parked = new SpySurface { IsRealized = false };
        session.SetPaneOverlaySurface(parked, OverlayPane.Right);
        var claim = new[] { true };
        store.ZoomClaim = (id, surface) =>
            claim[0] && id == session.Id && surface == TerminalZoomSurface.OverlayRight;
        store.ToggleSplit(session.Id);
        Assert.Equal("htop", session.PaneOverlay(OverlayPane.Right)?.Command);
        zoomed = claim;
        return parked;
    }
}
