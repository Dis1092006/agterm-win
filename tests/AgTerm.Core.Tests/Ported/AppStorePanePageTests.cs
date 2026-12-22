using AgTerm.Core.Model;
using AgTerm.Core.Protocol;

namespace AgTerm.Core.Tests.Ported;

/// <summary>Ported from the pane page cases of agtermCore HtmlOverlayTests.swift, AppStoreTreeProjectionTests.swift
/// and AppStoreOverlayVisibilityTests.swift (#831, c871d8ca): a page in one pane's overlay slot.</summary>
public class AppStorePanePageTests
{
    private readonly AppStore _store = AppStoreFixtures.MakeStore();
    private readonly Session _session;
    private readonly List<Guid> _released = [];

    public AppStorePanePageTests()
    {
        _session = _store.AddSession(_store.AddWorkspace("work").Id, "/a")!;
        _store.HtmlOverlayReleased = _released.Add;
    }

    private void Split()
    {
        _session.Surface = new SpySurface();
        _store.ToggleSplit(_session.Id);
        _session.SplitSurface = new SpySurface();
    }

    private static HtmlOverlay Page(string path = @"C:\w\p.html") => new(new HtmlSource.File(path, null));

    [Fact]
    public void PaneOpenIsRefusedOverAProgramAPageOrAnUnrenderedPane()
    {
        Assert.Equal(HtmlOverlayOpenFailure.PaneNotVisible,
                     _store.OpenHtmlOverlay(_session.Id, Page(), sizePercent: null, pane: OverlayPane.Right));
        Split();
        Assert.Null(_store.OpenPaneOverlay(_session.Id, OverlayPane.Left, "htop"));
        Assert.Equal(HtmlOverlayOpenFailure.AlreadyOpen,
                     _store.OpenHtmlOverlay(_session.Id, Page(), sizePercent: null, pane: OverlayPane.Left));
        Assert.Null(_store.OpenHtmlOverlay(_session.Id, Page(), sizePercent: null, pane: OverlayPane.Right));
        Assert.Equal(HtmlOverlayOpenFailure.AlreadyOpen,
                     _store.OpenHtmlOverlay(_session.Id, Page(), sizePercent: null, pane: OverlayPane.Right));
        Assert.True(_session.PaneOverlayIsHtml(OverlayPane.Right));
        Assert.False(_session.PaneOverlayIsHtml(OverlayPane.Left));
        Assert.False(_session.OverlayActive);
    }

    [Fact]
    public void APaneRefusalUsesThePaneWording()
    {
        Assert.Equal("overlay already open", HtmlOverlayOpenFailure.AlreadyOpen.Message(null));
        Assert.Equal(PaneOverlayError.AlreadyOpen, HtmlOverlayOpenFailure.AlreadyOpen.Message(OverlayPane.Left));
        Assert.Equal(PaneOverlayError.PaneNotVisible, HtmlOverlayOpenFailure.PaneNotVisible.Message(OverlayPane.Right));
        Assert.Equal("no such session", HtmlOverlayOpenFailure.UnknownSession.Message(OverlayPane.Left));
    }

    [Fact]
    public void PaneOpenKeepsTheBackgroundAndTheSessionCoverAndLeavesAHudUp()
    {
        Split();
        Assert.True(_store.OpenOverlay(_session.Id, "less"));
        var page = Page();
        Assert.Null(_store.OpenHtmlOverlay(_session.Id, page, sizePercent: null, backgroundColor: "#102030",
                                           pane: OverlayPane.Left));
        var slot = _session.PaneOverlay(OverlayPane.Left)!;
        Assert.Same(page, slot.Html);
        Assert.Equal("", slot.Command);
        Assert.Equal("#102030", slot.BackgroundColor);
        Assert.True(slot.HoldsSessionCover);
        Assert.Equal("less", _session.OverlayCommand);
    }

    [Fact]
    public void PaneOpenClearsThePanesPriorResult()
    {
        Split();
        Assert.Null(_store.OpenPaneOverlay(_session.Id, OverlayPane.Right, "true"));
        _store.RecordPaneOverlayExit(_session.Id, OverlayPane.Right, 4);
        Assert.True(_store.ClosePaneOverlay(_session.Id, OverlayPane.Right));
        Assert.Null(_store.OpenHtmlOverlay(_session.Id, Page(), sizePercent: null, pane: OverlayPane.Right));
        Assert.Null(_session.PaneOverlayExitCode(OverlayPane.Right));
    }

    [Fact]
    public void APageCommandIsRefusedOnAnEmptySlotOrAProgram()
    {
        Split();
        Assert.Equal(HtmlOverlayCommandFailure.NoOverlay, _store.HtmlOverlayCommandFailure(_session.Id, null));
        Assert.Null(_store.OpenPaneOverlay(_session.Id, OverlayPane.Left, "htop"));
        Assert.Equal(HtmlOverlayCommandFailure.NotHtml, _store.HtmlOverlayCommandFailure(_session.Id, OverlayPane.Left));
        Assert.Null(_store.OpenHtmlOverlay(_session.Id, Page(), sizePercent: null, pane: OverlayPane.Right));
        Assert.Null(_store.HtmlOverlayCommandFailure(_session.Id, OverlayPane.Right));
    }

    [Fact]
    public void ReloadIsRefusedOnAnEmptySlotOrAProgram()
    {
        Split();
        Assert.Equal(HtmlOverlayCommandFailure.NoOverlay, _store.ReloadHtmlOverlay(_session.Id, null));
        Assert.Equal(HtmlOverlayCommandFailure.NoOverlay, _store.ReloadHtmlOverlay(_session.Id, OverlayPane.Left));
        Assert.True(_store.OpenOverlay(_session.Id, "htop"));
        Assert.Equal(HtmlOverlayCommandFailure.NotHtml, _store.ReloadHtmlOverlay(_session.Id, null));
        Assert.Null(_store.OpenPaneOverlay(_session.Id, OverlayPane.Left, "htop"));
        Assert.Equal(HtmlOverlayCommandFailure.NotHtml, _store.ReloadHtmlOverlay(_session.Id, OverlayPane.Left));
        Assert.Equal(HtmlOverlayCommandFailure.UnknownSession, _store.ReloadHtmlOverlay(Guid.NewGuid(), null));
    }

    [Fact]
    public void SubmitAnswersThePanePageAndClosesOnlyItsSlot()
    {
        Split();
        Assert.True(_store.OpenOverlay(_session.Id, "less"));
        var page = Page();
        Assert.Null(_store.OpenHtmlOverlay(_session.Id, page, sizePercent: null, pane: OverlayPane.Right));
        Assert.Null(_store.SubmitHtmlOverlay(_session.Id, OverlayPane.Right, "ok"));
        Assert.Null(_session.PaneOverlay(OverlayPane.Right));
        Assert.True(_session.OverlayActive);
        Assert.Equal([page.Id], _released);
        var outcome = HtmlPageOutcomes.Shared.Outcome(page.Id)!;
        Assert.Equal(HtmlPageOutcomeState.Submitted, outcome.Outcome);
        Assert.Equal("ok", outcome.Value);
    }

    [Fact]
    public void LoadStateReachesTheSlotByOccupantId()
    {
        Split();
        var page = Page();
        Assert.Null(_store.OpenHtmlOverlay(_session.Id, page, sizePercent: null, pane: OverlayPane.Right));
        _store.SetHtmlLoadState(page.Id, HtmlLoadState.Loaded, null);
        Assert.Equal(HtmlLoadState.Loaded, _session.PaneOverlay(OverlayPane.Right)!.Html!.LoadState);
        _store.SetHtmlLoadState(Guid.NewGuid(), HtmlLoadState.Failed, "stray");
        Assert.Equal(HtmlLoadState.Loaded, _session.PaneOverlay(OverlayPane.Right)!.Html!.LoadState);
    }

    [Fact]
    public void SwapKeepsEachPageWithItsIdentity()
    {
        Split();
        var left = Page(@"C:\w\l.html");
        var right = Page(@"C:\w\r.html");
        Assert.Null(_store.OpenHtmlOverlay(_session.Id, left, sizePercent: null, pane: OverlayPane.Left));
        Assert.Null(_store.OpenHtmlOverlay(_session.Id, right, sizePercent: null, pane: OverlayPane.Right));

        Assert.Null(_store.SwapPanes(_session.Id));
        Assert.Same(right, _session.PaneOverlay(OverlayPane.Left)!.Html);
        Assert.Same(left, _session.PaneOverlay(OverlayPane.Right)!.Html);

        _store.SetHtmlLoadState(right.Id, HtmlLoadState.Loaded, null);
        Assert.Equal(HtmlLoadState.Loaded, _session.PaneOverlay(OverlayPane.Left)!.Html!.LoadState);
        Assert.Null(_store.ReloadHtmlOverlay(_session.Id, OverlayPane.Left));
        Assert.Equal(1, right.ReloadRevision);
        Assert.Empty(_released);
    }

    [Fact]
    public void PromotionMovesTheRightPageIntoTheLeftSlot()
    {
        Split();
        var right = Page();
        Assert.Null(_store.OpenHtmlOverlay(_session.Id, right, sizePercent: null, pane: OverlayPane.Right));

        _store.ClosePrimaryPane(_session.Id);
        Assert.Same(right, _session.PaneOverlay(OverlayPane.Left)!.Html);
        Assert.Null(_session.PaneOverlay(OverlayPane.Right));
        Assert.Empty(_released);

        Assert.True(_store.ClosePaneOverlay(_session.Id, OverlayPane.Left));
        Assert.Equal([right.Id], _released);
    }

    [Fact]
    public void ClosingTheLeftPaneReleasesItsPage()
    {
        Split();
        var left = Page();
        Assert.Null(_store.OpenHtmlOverlay(_session.Id, left, sizePercent: null, pane: OverlayPane.Left));
        _store.ClosePrimaryPane(_session.Id);
        Assert.Equal([left.Id], _released);
        Assert.Null(_session.PaneOverlay(OverlayPane.Left));
    }

    [Fact]
    public void DropUnrealizedPaneOverlaysKeepsAPage()
    {
        Split();
        Assert.Null(_store.OpenHtmlOverlay(_session.Id, Page(), sizePercent: null, pane: OverlayPane.Right));
        _session.IsSplit = false;
        _session.SplitFocused = false;
        _session.DropUnrealizedPaneOverlays();
        Assert.True(_session.PaneOverlayIsHtml(OverlayPane.Right));
        _session.IsSplit = true;
        Assert.True(_session.PaneOverlayIsHtml(OverlayPane.Right));
    }

    [Fact]
    public void ExplicitClosesReleaseEachPageOnce()
    {
        Split();
        var wide = Page();
        Assert.Null(_store.OpenHtmlOverlay(_session.Id, wide, sizePercent: null));
        Assert.True(_store.CloseOverlay(_session.Id));
        Assert.False(_store.CloseOverlay(_session.Id));

        var left = Page();
        Assert.Null(_store.OpenHtmlOverlay(_session.Id, left, sizePercent: null, pane: OverlayPane.Left));
        Assert.True(_store.ClosePaneOverlay(_session.Id, OverlayPane.Left));
        Assert.False(_store.ClosePaneOverlay(_session.Id, OverlayPane.Left));

        Assert.Equal([wide.Id, left.Id], _released);
        Assert.Equal(HtmlPageOutcomeState.Dismissed, HtmlPageOutcomes.Shared.Outcome(left.Id)!.Outcome);
    }

    [Fact]
    public void SessionCloseReleasesBothKindsOfPageOnce()
    {
        Split();
        var left = Page();
        var wide = Page();
        Assert.Null(_store.OpenHtmlOverlay(_session.Id, left, sizePercent: null, pane: OverlayPane.Left));
        Assert.Null(_store.OpenHtmlOverlay(_session.Id, wide, sizePercent: null));

        _store.CloseSession(_session.Id);
        Assert.Equal(2, _released.Count);
        Assert.Equal(new HashSet<Guid> { left.Id, wide.Id }, _released.ToHashSet());
    }

    [Fact]
    public void SplitCloseReleasesTheSplitPanesPage()
    {
        Split();
        var right = Page();
        Assert.Null(_store.OpenHtmlOverlay(_session.Id, right, sizePercent: null, pane: OverlayPane.Right));
        _store.CloseSplit(_session.Id);
        Assert.Equal([right.Id], _released);
    }

    [Fact]
    public void APanePageLeavesNoTerminalFocusTarget()
    {
        Split();
        _session.SplitFocused = true;
        Assert.Null(_store.OpenHtmlOverlay(_session.Id, Page(), sizePercent: null, pane: OverlayPane.Right));
        Assert.Null(_session.TopmostSurface);
        Assert.Null(_session.FocusTarget(wantSplit: true));
        Assert.True(_session.HtmlCovers(OverlayPane.Right));
        Assert.False(_session.HtmlCovers(OverlayPane.Left));
        Assert.False(_session.HtmlCovers(null));
    }

    [Theory]
    [InlineData(OverlayPane.Left, null, true)]
    [InlineData(OverlayPane.Left, StatusPane.Left, true)]
    [InlineData(OverlayPane.Left, StatusPane.Right, false)]
    [InlineData(OverlayPane.Right, null, false)]
    [InlineData(OverlayPane.Right, StatusPane.Right, true)]
    [InlineData(OverlayPane.Right, StatusPane.Scratch, false)]
    public void APanePageHidesOnlyItsOwnTerminal(OverlayPane slot, StatusPane? pane, bool hidden)
    {
        Split();
        Assert.Null(_store.OpenHtmlOverlay(_session.Id, Page(), sizePercent: null, pane: slot));
        Assert.Equal(hidden, _session.HtmlHidesTerminal(pane));
    }

    [Fact]
    public void APageIsFoundAndClosedByItsIdentityAfterASwap()
    {
        Split();
        var page = Page();
        Assert.Null(_store.OpenHtmlOverlay(_session.Id, page, sizePercent: null, pane: OverlayPane.Left));
        Assert.Null(_store.SwapPanes(_session.Id));

        var slot = _store.HtmlOverlaySlot(page.Id);
        Assert.NotNull(slot);
        Assert.Same(_session, slot.Value.Session);
        Assert.Equal(OverlayPane.Right, slot.Value.Pane);
        Assert.True(_store.CloseHtmlOverlay(page.Id));
        Assert.Null(_session.PaneOverlay(OverlayPane.Right));
        Assert.Equal([page.Id], _released);
        Assert.False(_store.CloseHtmlOverlay(page.Id));
        Assert.Null(_store.HtmlOverlaySlot(page.Id));
    }

    [Fact]
    public void TheTopmostPageFollowsWhatCoversTheFocusedPane()
    {
        Split();
        _session.SplitFocused = false;
        Assert.Null(_session.TopmostHtmlOverlay);
        var right = Page(@"C:\w\r.html");
        Assert.Null(_store.OpenHtmlOverlay(_session.Id, right, sizePercent: null, pane: OverlayPane.Right));
        Assert.Null(_session.TopmostHtmlOverlay);
        _session.SplitFocused = true;
        Assert.Same(right, _session.TopmostHtmlOverlay);
        _session.ScratchActive = true;
        Assert.Null(_session.TopmostHtmlOverlay);
        _session.ScratchActive = false;
        var wide = Page(@"C:\w\w.html");
        Assert.Null(_store.OpenHtmlOverlay(_session.Id, wide, sizePercent: null));
        Assert.Same(wide, _session.TopmostHtmlOverlay);
    }

    [Theory]
    [InlineData(OverlayPane.Left)]
    [InlineData(OverlayPane.Right)]
    public void ZoomHasNoTargetUnderAPageOnTheFocusedPane(OverlayPane pane)
    {
        Split();
        _store.SelectSession(_session.Id);
        _session.SplitFocused = pane == OverlayPane.Right;
        Assert.Null(_store.OpenHtmlOverlay(_session.Id, Page(), sizePercent: null, pane: pane));
        Assert.Null(TerminalZoomController.ResolveTarget(_store, quickTerminalVisible: false));
        Assert.False(pane.ZoomSurface().IsAvailable(_session));
        Assert.False(pane.ZoomSurface().IsVisible(_session));
    }

    // upstream HtmlOverlayPage webView.onFocus: a page on a pane focuses the pane it covers
    [Fact]
    public void FocusingAPanePageFocusesItsPaneAndASessionPageNothing()
    {
        Split();
        var right = Page();
        var wide = Page(@"C:\w\wide.html");
        Assert.Null(_store.OpenHtmlOverlay(_session.Id, right, sizePercent: null, pane: OverlayPane.Right));
        Assert.Null(_store.OpenHtmlOverlay(_session.Id, wide, sizePercent: 50));
        _session.SplitFocused = false;

        Assert.False(_store.FocusHtmlOverlayPane(wide.Id));
        Assert.False(_session.SplitFocused);
        Assert.True(_store.FocusHtmlOverlayPane(right.Id));
        Assert.True(_session.SplitFocused);
        Assert.False(_store.FocusHtmlOverlayPane(right.Id));
        Assert.False(_store.FocusHtmlOverlayPane(Guid.NewGuid()));
    }

    [Fact]
    public void HtmlOverlaysProjectEachPageWithItsPane()
    {
        Split();
        var wide = new HtmlOverlay(new HtmlSource.File(@"C:\a\wide.html", @"C:\a")) { Navigation = true, Javascript = true };
        var right = new HtmlOverlay(new HtmlSource.Url(new Uri("http://localhost:5173/"))) { Persistent = true, Browse = true };
        var left = new HtmlOverlay(new HtmlSource.File(@"C:\a\bare.html", null)) { Chromeless = true };
        Assert.Null(_store.OpenHtmlOverlay(_session.Id, right, sizePercent: null, pane: OverlayPane.Right));
        Assert.Null(_store.OpenHtmlOverlay(_session.Id, left, sizePercent: null, pane: OverlayPane.Left));
        Assert.Null(_store.OpenHtmlOverlay(_session.Id, wide, sizePercent: 70));
        _store.SetHtmlLoadState(right.Id, HtmlLoadState.Failed, "not found");

        var node = _store.ControlTree().Workspaces[0].Sessions[0];
        Assert.Equal(["left", "right"], node.PaneOverlays!);
        var pages = node.HtmlOverlays!;
        Assert.Equal([null, "left", "right"], pages.Select(p => p.Pane));
        Assert.Equal(@"C:\a\wide.html", pages[0].File);
        Assert.Equal(@"C:\a\bare.html", pages[1].File);
        Assert.True(pages[1].Chromeless);
        Assert.Equal(left.Id.ToString("D").ToUpperInvariant(), pages[1].Id);
        Assert.Equal("http://localhost:5173/", pages[2].Url);
        Assert.Equal("failed", pages[2].State);
        Assert.Equal("not found", pages[2].Error);
        Assert.True(pages[2].Persistent);
        Assert.Null(pages[2].Hidden);
    }

    [Fact]
    public void APanePageCountsAsPersistentAndItsHideIsFlagged()
    {
        Split();
        var right = new HtmlOverlay(new HtmlSource.Url(new Uri("http://localhost:5173/"))) { Persistent = true };
        Assert.Null(_store.OpenHtmlOverlay(_session.Id, right, sizePercent: null, pane: OverlayPane.Right));
        Assert.Equal(1, _store.PersistentHtmlOverlayCount());
        Assert.True(_store.HideHtmlOverlay(right.Id));
        Assert.True(_store.ControlTree().Workspaces[0].Sessions[0].HtmlOverlays![0].Hidden);
    }

    [Fact]
    public void APagesOwnHideUsesThePageScope()
    {
        Split();
        var panePage = Page();
        Assert.Null(_store.OpenHtmlOverlay(_session.Id, panePage, sizePercent: null, pane: OverlayPane.Right));
        Assert.True(_store.OpenOverlay(_session.Id, "less"));

        Assert.True(_store.HideHtmlOverlay(panePage.Id));
        Assert.Equal(["right"], _session.HiddenOverlayNames);

        Assert.True(_store.ClosePaneOverlay(_session.Id, OverlayPane.Right));
        Assert.False(_store.HideHtmlOverlay(panePage.Id));
    }

    [Fact]
    public void ASessionWidePagesOwnHideHidesEverySlot()
    {
        Assert.Null(_store.OpenPaneOverlay(_session.Id, OverlayPane.Left, "htop"));
        var page = Page();
        Assert.Null(_store.OpenHtmlOverlay(_session.Id, page, sizePercent: null));
        Assert.True(_store.HideHtmlOverlay(page.Id));
        Assert.Equal(["session", "left"], _session.HiddenOverlayNames);
    }
}
