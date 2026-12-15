using AgTerm.Core.Model;
using AgTerm.Core.Protocol;

namespace AgTerm.Core.Tests.Model;

// How each HTML page ended, by page id (upstream HtmlPageOutcomesTests, 8cfd0a54). The port has no pane
// slots and no remote pages, so the pane, swap and settle cases are not here.
public class HtmlPageOutcomesTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("agterm-page-outcomes-").FullName;
    private readonly AppStore _store;
    private readonly Session _session;
    private readonly HtmlPageOutcomes _outcomes = HtmlPageOutcomes.Shared;

    public HtmlPageOutcomesTests()
    {
        _store = new AppStore(persistence: new PersistenceStore(_dir), stateDirectory: _dir);
        var workspaceId = _store.AddWorkspace("work").Id;
        _session = _store.AddSession(workspaceId, "/repo")!;
    }

    public void Dispose()
    {
        _store.PaneFocusDebouncer.Cancel();
        Directory.Delete(_dir, recursive: true);
    }

    private Guid Open()
    {
        var overlay = new HtmlOverlay(new HtmlSource.File(@"C:\work\pick.html", null));
        Assert.Null(_store.OpenHtmlOverlay(_session.Id, overlay, sizePercent: null));
        return overlay.Id;
    }

    private static string Wire(Guid id) => id.ToString("D").ToUpperInvariant();

    private HtmlPageOutcomeState? State(Guid id) => _outcomes.Outcome(id)?.Outcome;

    [Fact]
    public void AnOpenPageIsPendingAndARefusedOpenRegistersNothing()
    {
        var id = Open();
        Assert.Equal(HtmlPageOutcomeState.Pending, State(id));
        var refused = new HtmlOverlay(new HtmlSource.File(@"C:\work\second.html", null));
        Assert.Equal(HtmlOverlayOpenFailure.AlreadyOpen, _store.OpenHtmlOverlay(_session.Id, refused, sizePercent: null));
        Assert.Null(_outcomes.Outcome(refused.Id));
    }

    [Fact]
    public void SubmitRecordsTheValueAndClosesThePage()
    {
        var id = Open();
        Assert.Null(_store.SubmitHtmlOverlay(_session.Id, pane: null, "feature-x"));
        Assert.Equal(new ControlHtmlPageOutcome(Wire(id), HtmlPageOutcomeState.Submitted, "feature-x"), _outcomes.Outcome(id));
        Assert.False(_session.OverlayActive);
    }

    [Fact]
    public void AnEmptyOrMultilineValueIsARealAnswer()
    {
        var first = Open();
        Assert.Null(_store.SubmitHtmlOverlay(_session.Id, pane: null, ""));
        Assert.Equal("", _outcomes.Outcome(first)?.Value);
        var second = Open();
        Assert.Null(_store.SubmitHtmlOverlay(_session.Id, pane: null, "a\nb"));
        Assert.Equal("a\nb", _outcomes.Outcome(second)?.Value);
    }

    [Fact]
    public void SubmitWithoutAPageIsRefused()
    {
        Assert.Equal(HtmlOverlayCommandFailure.NoOverlay, _store.SubmitHtmlOverlay(_session.Id, pane: null, "x"));
        Assert.Equal(HtmlOverlayCommandFailure.UnknownSession, _store.SubmitHtmlOverlay(Guid.NewGuid(), pane: null, "x"));
        Assert.True(_store.OpenOverlay(_session.Id, "cat", cwd: null, wait: false, sizePercent: null));
        Assert.Equal(HtmlOverlayCommandFailure.NotHtml, _store.SubmitHtmlOverlay(_session.Id, pane: null, "x"));
        Assert.True(_session.OverlayActive);
    }

    [Fact]
    public void SubmitAddressesOnlyTheSessionSlot()
    {
        var id = Open();
        Assert.Equal(HtmlOverlayCommandFailure.NoOverlay, _store.SubmitHtmlOverlay(_session.Id, OverlayPane.Right, "x"));
        Assert.Equal(HtmlPageOutcomeState.Pending, State(id));
    }

    [Fact]
    public void ClosingAPendingPageRecordsDismissed()
    {
        var id = Open();
        Assert.True(_store.CloseOverlay(_session.Id));
        Assert.Equal(HtmlPageOutcomeState.Dismissed, State(id));
        Assert.Null(_outcomes.Outcome(id)?.Value);
    }

    [Fact]
    public void EachTransitionHappensOnce()
    {
        var outcomes = new HtmlPageOutcomes();
        var id = Guid.NewGuid();
        outcomes.Register(id);
        Assert.True(outcomes.Submit(id, "first"));
        Assert.False(outcomes.Submit(id, "second"));
        outcomes.Dismiss(id);
        Assert.Equal(HtmlPageOutcomeState.Submitted, outcomes.Outcome(id)?.Outcome);
        Assert.Equal("first", outcomes.Outcome(id)?.Value);
        var unknown = Guid.NewGuid();
        Assert.False(outcomes.Submit(unknown, "x"));
        outcomes.Dismiss(unknown);
        Assert.Null(outcomes.Outcome(unknown));
    }

    [Fact]
    public void TheResultReplyCarriesTheOutcomeOrNamesAnUnknownPage()
    {
        var outcomes = new HtmlPageOutcomes();
        var id = Guid.NewGuid();
        outcomes.Register(id);
        Assert.True(outcomes.Submit(id, "v"));
        var expected = new ControlHtmlPageOutcome(Wire(id), HtmlPageOutcomeState.Submitted, "v");
        Assert.Equal(new ControlResponse { Ok = true, Result = new ControlResult { PageOutcome = expected } },
                     outcomes.Response(id));
        Assert.Equal(new ControlResponse { Ok = false, Error = OverlayHtmlError.UnknownPage },
                     outcomes.Response(Guid.NewGuid()));
    }

    [Fact]
    public void AReadNeverConsumesTheOutcome()
    {
        var outcomes = new HtmlPageOutcomes();
        var id = Guid.NewGuid();
        outcomes.Register(id);
        outcomes.Dismiss(id);
        Assert.Equal(HtmlPageOutcomeState.Dismissed, outcomes.Outcome(id)?.Outcome);
        Assert.Equal(HtmlPageOutcomeState.Dismissed, outcomes.Outcome(id)?.Outcome);
    }

    [Fact]
    public void RetentionEvictsOldFinishedOutcomesButNeverAPendingOne()
    {
        var outcomes = new HtmlPageOutcomes();
        var waiting = Guid.NewGuid();
        outcomes.Register(waiting);
        var finished = Enumerable.Range(0, HtmlPageOutcomes.RetainedLimit + 1).Select(_ => Guid.NewGuid()).ToArray();
        foreach (var id in finished)
        {
            outcomes.Register(id);
            outcomes.Dismiss(id);
        }
        Assert.Null(outcomes.Outcome(finished[0]));
        Assert.Equal(HtmlPageOutcomeState.Dismissed, outcomes.Outcome(finished[1])?.Outcome);
        Assert.Equal(HtmlPageOutcomeState.Pending, outcomes.Outcome(waiting)?.Outcome);
    }

    [Fact]
    public void AnOutcomeOutlivesItsPageAndSession()
    {
        var id = Open();
        Assert.Null(_store.SubmitHtmlOverlay(_session.Id, pane: null, "kept"));
        _store.CloseSession(_session.Id);
        Assert.Equal("kept", _outcomes.Outcome(id)?.Value);
    }

    [Fact]
    public void ASingleSessionCloseDismissesAtOnce()
    {
        var id = Open();
        _store.CloseSession(_session.Id);
        Assert.Equal(HtmlPageOutcomeState.Dismissed, State(id));
    }

    [Fact]
    public void ASoftClosedPageStaysPendingThroughUndoAndIsDismissedWhenTheCloseIsFinal()
    {
        var other = _store.AddSession(_store.Workspaces[0].Id, "/repo")!;
        var id = Open();
        Assert.True(_store.SoftCloseSessions([_session.Id, other.Id], grace: 60));
        Assert.Equal(HtmlPageOutcomeState.Pending, State(id));
        Assert.True(_store.UndoPendingClose());
        Assert.Equal(HtmlPageOutcomeState.Pending, State(id));
        Assert.True(_store.SoftCloseSessions([_session.Id, other.Id], grace: 60));
        _store.FinalizeAllPendingCloses();
        Assert.Equal(HtmlPageOutcomeState.Dismissed, State(id));
    }

    [Theory]
    [InlineData(HtmlPageOutcomeState.Submitted, "main", "{\"pageID\":\"P\",\"outcome\":\"submitted\",\"value\":\"main\"}")]
    [InlineData(HtmlPageOutcomeState.Submitted, "", "{\"pageID\":\"P\",\"outcome\":\"submitted\",\"value\":\"\"}")]
    [InlineData(HtmlPageOutcomeState.Dismissed, null, "{\"pageID\":\"P\",\"outcome\":\"dismissed\"}")]
    [InlineData(HtmlPageOutcomeState.Pending, null, "{\"pageID\":\"P\",\"outcome\":\"pending\"}")]
    public void TheOutcomeEncodesAsUpstreamDoes(HtmlPageOutcomeState state, string? value, string json)
    {
        var outcome = new ControlHtmlPageOutcome("P", state, value);
        Assert.Equal(json, ControlJson.Serialize(outcome));
        Assert.Equal(outcome, ControlJson.Deserialize<ControlHtmlPageOutcome>(json));
    }

    [Fact]
    public void TheResultCarriesTheOutcomeAfterThePageId()
    {
        var result = new ControlResult { PageId = "P", PageOutcome = new ControlHtmlPageOutcome("P", HtmlPageOutcomeState.Dismissed) };
        Assert.Equal("{\"pageID\":\"P\",\"pageOutcome\":{\"pageID\":\"P\",\"outcome\":\"dismissed\"}}", ControlJson.Serialize(result));
    }
}
