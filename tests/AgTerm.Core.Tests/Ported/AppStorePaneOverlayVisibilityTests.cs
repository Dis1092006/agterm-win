using AgTerm.Core.Model;
using AgTerm.Core.Protocol;

namespace AgTerm.Core.Tests.Ported;

/// <summary>Ported from agtermCore AppStoreOverlayVisibilityTests.swift (#343 pane slots, #831 the hold
/// a pane overlay takes on the session cover). Pane pages, remote slots and replicas are left out: the
/// port opens programs only on a pane, and has no remote sessions.</summary>
public class AppStorePaneOverlayVisibilityTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("agterm-pane-visibility-").FullName;
    private readonly List<ControlEventDraft> _events = new();
    private readonly AppStore _store;
    private readonly Session _session;

    public AppStorePaneOverlayVisibilityTests()
    {
        _store = new AppStore(persistence: new PersistenceStore(_dir),
                              controlEventSink: _events.Add,
                              stateDirectory: _dir);
        var workspaceId = _store.AddWorkspace("work").Id;
        _session = _store.AddSession(workspaceId, "/repo")!;
        _session.IsSplit = true;
        _session.HasSplit = true;
        _session.SplitSurface = new SpySurface();
        _events.Clear();
    }

    public void Dispose()
    {
        _store.PaneFocusDebouncer.Cancel();
        Directory.Delete(_dir, recursive: true);
    }

    private Guid Id => _session.Id;

    private int TreeChanges => _events.Count(e => e.Kind == ControlEventKind.TreeChanged);

    private void OpenAll()
    {
        Assert.Null(_store.OpenPaneOverlay(Id, OverlayPane.Left, "htop"));
        Assert.Null(_store.OpenPaneOverlay(Id, OverlayPane.Right, "top"));
        Assert.True(_store.OpenOverlay(Id, "less"));
    }

    private void OpenCover(bool page = false)
    {
        if (page)
            Assert.Null(_store.OpenHtmlOverlay(Id, new HtmlOverlay(new HtmlSource.File(@"C:\w\cover.html", null)), sizePercent: null));
        else
            Assert.True(_store.OpenOverlay(Id, "revdiff"));
    }

    private void OpenOnPane(OverlayPane pane) => Assert.Null(_store.OpenPaneOverlay(Id, pane, "htop"));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APaneOpenerDrawsAboveTheSessionCoverUntilItCloses(bool coverIsPage)
    {
        OpenCover(coverIsPage);

        OpenOnPane(OverlayPane.Left);
        Assert.Equal(["session"], _session.HiddenOverlayNames);
        Assert.True(_session.CoverOverlayActive);
        Assert.False(_session.OverlayHidden); // the user's own hidden bit is untouched
        Assert.Equal(VisibleCover.FocusedPane, _session.VisibleCover);

        Assert.True(_store.ClosePaneOverlay(Id, OverlayPane.Left));
        Assert.Empty(_session.HiddenOverlayNames);
        Assert.Equal(VisibleCover.Session, _session.VisibleCover);
    }

    [Fact]
    public void AFloatingCoverIsHiddenToo()
    {
        Assert.True(_store.OpenOverlay(Id, "revdiff", sizePercent: 60));

        OpenOnPane(OverlayPane.Left);

        Assert.Equal(["session"], _session.HiddenOverlayNames);
        Assert.False(_session.FloatingOverlayVisible);
    }

    [Fact]
    public void AHudStaysUpOverAPaneOpener()
    {
        Assert.True(_store.OpenHud(Id, new HudSpec("x"), null));

        OpenOnPane(OverlayPane.Left);
        Assert.True(_session.HudActive);
        Assert.False(_session.OverlayHidden);
        Assert.True(_store.ClosePaneOverlay(Id, OverlayPane.Left));
        Assert.False(_session.OverlayHidden);
    }

    [Fact]
    public void ACoverHiddenByHandStaysHiddenAfterThePaneCloses()
    {
        OpenCover();
        Assert.Null(_store.SetOverlaysHidden(Id, null, hidden: true));

        OpenOnPane(OverlayPane.Left);
        Assert.True(_store.ClosePaneOverlay(Id, OverlayPane.Left));

        Assert.Equal(["session"], _session.HiddenOverlayNames);
    }

    [Fact]
    public void TheCoverReturnsOnlyAfterTheLastPaneOpenerCloses()
    {
        OpenCover();
        OpenOnPane(OverlayPane.Left);
        OpenOnPane(OverlayPane.Right);

        Assert.True(_store.ClosePaneOverlay(Id, OverlayPane.Left));
        Assert.False(_session.CoverOverlayVisible);
        Assert.True(_store.ClosePaneOverlay(Id, OverlayPane.Right));
        Assert.True(_session.CoverOverlayVisible);
    }

    [Fact]
    public void AToggleRoundTripKeepsThePaneOpenerOnTop()
    {
        OpenCover();
        OpenOnPane(OverlayPane.Left);

        Assert.Null(_store.ToggleOverlaysHidden(Id, null));
        Assert.Equal(["session", "left"], _session.HiddenOverlayNames);
        Assert.Null(_store.ToggleOverlaysHidden(Id, null));

        Assert.True(_session.PaneOverlayVisible(OverlayPane.Left));
        Assert.False(_session.CoverOverlayVisible);
        Assert.Equal(VisibleCover.FocusedPane, _session.VisibleCover);
    }

    [Fact]
    public void HidingThePaneOpenerShowsTheCoverAndAToggleRestoresTheOrder()
    {
        OpenCover();
        OpenOnPane(OverlayPane.Left);

        Assert.Null(_store.SetOverlaysHidden(Id, OverlayPane.Left, hidden: true));
        Assert.True(_session.CoverOverlayVisible);
        Assert.Equal(["left"], _session.HiddenOverlayNames);

        Assert.Null(_store.ToggleOverlaysHidden(Id, null));
        Assert.Null(_store.ToggleOverlaysHidden(Id, null));
        Assert.True(_session.PaneOverlayVisible(OverlayPane.Left));
        Assert.False(_session.CoverOverlayVisible);
    }

    [Fact]
    public void APaneOpenerUnderAHandHiddenCoverStillDrawsAboveItWhenShown()
    {
        OpenCover();
        Assert.Null(_store.SetOverlaysHidden(Id, null, hidden: true));
        OpenOnPane(OverlayPane.Left);

        Assert.Null(_store.SetOverlaysHidden(Id, null, hidden: false));

        Assert.False(_session.CoverOverlayVisible);
        Assert.True(_store.ClosePaneOverlay(Id, OverlayPane.Left));
        Assert.True(_session.CoverOverlayVisible);
    }

    [Fact]
    public void ACoverOpenedAfterThePaneOverlayStaysOnTop()
    {
        OpenOnPane(OverlayPane.Left);

        OpenCover();

        Assert.True(_session.CoverOverlayVisible);
        Assert.Empty(_session.HiddenOverlayNames);
    }

    [Fact]
    public void AHolderOnAPaneTheSessionDoesNotLayOutLeavesTheCoverShown()
    {
        OpenCover();
        OpenOnPane(OverlayPane.Right);
        Assert.False(_session.CoverOverlayVisible);

        _session.SplitFocused = false;
        _session.IsSplit = false;

        Assert.True(_session.CoverOverlayVisible);
        _session.IsSplit = true;
        Assert.False(_session.CoverOverlayVisible);
    }

    [Fact]
    public void AReplacementCoverIsNotHeldByAnOpenerOfTheOldOne()
    {
        OpenCover();
        OpenOnPane(OverlayPane.Left);
        Assert.True(_store.CloseOverlay(Id));
        OpenCover();
        Assert.Equal(VisibleCover.Session, _session.VisibleCover);

        OpenOnPane(OverlayPane.Right);
        Assert.False(_session.CoverOverlayVisible);
        Assert.True(_store.ClosePaneOverlay(Id, OverlayPane.Right));

        Assert.True(_session.CoverOverlayVisible);
    }

    [Fact]
    public void ClosingTheHoldingSplitBringsTheCoverBack()
    {
        OpenCover();
        OpenOnPane(OverlayPane.Right);

        _store.CloseSplit(Id);

        Assert.Empty(_session.OpenPaneOverlays);
        Assert.True(_session.CoverOverlayVisible);
    }

    [Fact]
    public void PromotionAndSwapKeepTheHold()
    {
        _session.Surface = new SpySurface();
        OpenCover();
        OpenOnPane(OverlayPane.Right);

        Assert.Null(_store.SwapPanes(Id));
        Assert.Equal([OverlayPane.Left], _session.OpenPaneOverlays);
        Assert.False(_session.CoverOverlayVisible);

        Assert.Null(_store.SwapPanes(Id));
        _store.ClosePrimaryPane(Id);
        Assert.Equal([OverlayPane.Left], _session.OpenPaneOverlays);
        Assert.False(_session.CoverOverlayVisible);

        Assert.True(_store.ClosePaneOverlay(Id, OverlayPane.Left));
        Assert.True(_session.CoverOverlayVisible);
    }

    [Fact]
    public void HidingAndShowingTheSessionActsOnEverySlotAndKeepsOccupants()
    {
        OpenAll();

        Assert.Null(_store.SetOverlaysHidden(Id, null, hidden: true));
        Assert.Equal(["session", "left", "right"], _session.HiddenOverlayNames);
        Assert.True(_session.OverlayActive);
        Assert.Equal([OverlayPane.Left, OverlayPane.Right], _session.OpenPaneOverlays);
        Assert.False(_session.CoverOverlayVisible);

        Assert.Null(_store.SetOverlaysHidden(Id, null, hidden: false));
        Assert.Empty(_session.HiddenOverlayNames);
        Assert.True(_session.CoverOverlayVisible);
    }

    [Theory]
    [InlineData(OverlayPane.Left, "left")]
    [InlineData(OverlayPane.Right, "right")]
    public void PaneScopeTouchesOnlyThatPane(OverlayPane pane, string name)
    {
        OpenAll();

        Assert.Null(_store.SetOverlaysHidden(Id, pane, hidden: true));

        Assert.Equal([name], _session.HiddenOverlayNames);
    }

    [Fact]
    public void TreeChangedFiresOnlyOnAnActualTransition()
    {
        OpenAll();
        var before = TreeChanges;

        _store.SetOverlaysHidden(Id, OverlayPane.Left, hidden: true);
        Assert.Equal(before + 1, TreeChanges);
        _store.SetOverlaysHidden(Id, OverlayPane.Left, hidden: true);
        Assert.Equal(before + 1, TreeChanges);
        _store.SetOverlaysHidden(Id, OverlayPane.Left, hidden: false);
        Assert.Equal(before + 2, TreeChanges);
        Assert.Null(_store.SetOverlaysHidden(Id, OverlayPane.Left, hidden: false));
        Assert.Equal(before + 2, TreeChanges);
    }

    [Fact]
    public void ToggleHidesEverythingWhileAnyIsShownThenShowsAll()
    {
        OpenAll();
        _store.SetOverlaysHidden(Id, OverlayPane.Left, hidden: true);

        Assert.Null(_store.ToggleOverlaysHidden(Id, null));
        Assert.Equal(["session", "left", "right"], _session.HiddenOverlayNames);

        Assert.Null(_store.ToggleOverlaysHidden(Id, null));
        Assert.Empty(_session.HiddenOverlayNames);
    }

    [Fact]
    public void ToggleWithAPaneFlipsOnlyThatPane()
    {
        OpenAll();

        Assert.Null(_store.ToggleOverlaysHidden(Id, OverlayPane.Right));
        Assert.Equal(["right"], _session.HiddenOverlayNames);
        Assert.Null(_store.ToggleOverlaysHidden(Id, OverlayPane.Right));
        Assert.Empty(_session.HiddenOverlayNames);
    }

    [Fact]
    public void APaneOverlayAloneIsHiddenByTheSessionScope()
    {
        OpenOnPane(OverlayPane.Left);

        Assert.Null(_store.ToggleOverlaysHidden(Id, null));

        Assert.Equal(["left"], _session.HiddenOverlayNames);
    }

    [Fact]
    public void ClosingAPaneSlotClearsItsBitAndAReopenStartsShown()
    {
        Assert.Null(_store.OpenPaneOverlay(Id, OverlayPane.Left, "htop"));
        _store.SetOverlaysHidden(Id, OverlayPane.Left, hidden: true);

        Assert.Equal(PaneOverlayOpenFailure.AlreadyOpen, _store.OpenPaneOverlay(Id, OverlayPane.Left, "top"));
        Assert.True(_store.ClosePaneOverlay(Id, OverlayPane.Left));
        Assert.Null(_store.OpenPaneOverlay(Id, OverlayPane.Left, "top"));
        Assert.True(_session.PaneOverlayVisible(OverlayPane.Left));
    }

    [Fact]
    public void VisibleCoverChangesOnlyWithWhatOwnsTheKeyboard()
    {
        Assert.Null(_session.VisibleCover);

        Assert.True(_store.OpenOverlay(Id, "less"));
        Assert.Equal(VisibleCover.Session, _session.VisibleCover);
        _store.SetOverlaysHidden(Id, null, hidden: true);
        Assert.Null(_session.VisibleCover);
        _store.SetOverlaysHidden(Id, null, hidden: false);
        Assert.Equal(VisibleCover.Session, _session.VisibleCover);
        _store.SetOverlaysHidden(Id, null, hidden: true);
        Assert.True(_store.CloseOverlay(Id));
        Assert.Null(_session.VisibleCover); // closing a hidden overlay leaves the terminal in charge
    }

    [Fact]
    public void TheOtherPanesOverlayNeverChangesTheVisibleCover()
    {
        _session.SplitFocused = false;
        Assert.Null(_store.OpenPaneOverlay(Id, OverlayPane.Right, "htop"));
        Assert.Null(_session.VisibleCover);

        _store.SetOverlaysHidden(Id, OverlayPane.Right, hidden: true);
        Assert.Null(_session.VisibleCover);
        _store.SetOverlaysHidden(Id, OverlayPane.Right, hidden: false);
        Assert.Null(_session.VisibleCover);
        Assert.True(_store.ClosePaneOverlay(Id, OverlayPane.Right));
        Assert.Null(_session.VisibleCover);

        Assert.Null(_store.OpenPaneOverlay(Id, OverlayPane.Left, "htop"));
        Assert.Equal(VisibleCover.FocusedPane, _session.VisibleCover);
        _store.SetOverlaysHidden(Id, OverlayPane.Left, hidden: true);
        Assert.Null(_session.VisibleCover);
    }

    [Fact]
    public void APaneOverlayUnderTheScratchNeverChangesTheVisibleCover()
    {
        _session.SplitFocused = false;
        _session.ScratchActive = true;

        Assert.Null(_store.OpenPaneOverlay(Id, OverlayPane.Left, "htop"));
        Assert.Null(_session.VisibleCover);
        _store.SetOverlaysHidden(Id, OverlayPane.Left, hidden: true);
        Assert.Null(_session.VisibleCover);
        Assert.True(_store.ClosePaneOverlay(Id, OverlayPane.Left));
        Assert.Null(_session.VisibleCover);

        Assert.True(_store.OpenOverlay(Id, "less"));
        Assert.Equal(VisibleCover.Session, _session.VisibleCover); // a session-wide overlay draws above the scratch
    }

    [Fact]
    public void ASessionPageUnderAPaneOverlayReportsItselfHidden()
    {
        OpenCover(page: true);
        OpenOnPane(OverlayPane.Left);

        var node = _store.ControlTree().Workspaces[0].Sessions[0];

        Assert.True(node.HtmlOverlays![0].Hidden);
    }

    [Fact]
    public void TheTreeReportsAHeldSessionCoverAsHidden()
    {
        OpenCover();
        OpenOnPane(OverlayPane.Right);

        var node = _store.ControlTree().Workspaces[0].Sessions[0];

        Assert.Equal(["session"], node.HiddenOverlays);
        Assert.Equal(["right"], node.PaneOverlays);
        Assert.True(node.Overlay);
    }
}
