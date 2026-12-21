using AgTerm.Core.Model;
using AgTerm.Core.Protocol;
using AgTerm.Core.Tests.Ported;

namespace AgTerm.Core.Tests.Model;

// session.background --pane (upstream 72c1efdf): per-pane overrides of the session background
public class PaneBackgroundsTests
{
    private static readonly BackgroundWatermark Driver = new() { Kind = WatermarkKind.Text, Text = "DRIVER" };
    private static readonly BackgroundWatermark Peer = new() { Kind = WatermarkKind.Text, Text = "PEER" };
    private static readonly BackgroundWatermark Tint = new() { Kind = WatermarkKind.Color, ColorHex = "#201414" };

    private readonly AppStore _store = AppStoreFixtures.MakeStore();
    private readonly Session _session;

    public PaneBackgroundsTests()
    {
        _session = _store.AddSession(_store.AddWorkspace("work").Id, "/tmp")!;
        _session.Surface = new SpySurface("p");
        _store.ToggleSplit(_session.Id);
        _session.SplitSurface = new SpySurface("s");
    }

    [Fact]
    public void TheIndexerReadsEachPaneAndWithWritesIt()
    {
        var backgrounds = new PaneBackgrounds();
        Assert.True(backgrounds.IsEmpty);
        foreach (var pane in new[] { StatusPane.Left, StatusPane.Right, StatusPane.Scratch })
        {
            var set = backgrounds.With(pane, Driver);
            Assert.Equal(Driver, set[pane]);
            Assert.False(set.IsEmpty);
            Assert.True(set.With(pane, null).IsEmpty);
        }
    }

    [Fact]
    public void ThePersistedFormDropsScratchAndCollapsesToNull()
    {
        Assert.Null(new PaneBackgrounds { Scratch = Driver }.Persisted);
        Assert.Null(new PaneBackgrounds().Persisted);
        Assert.Equal(new PaneBackgrounds { Left = Driver, Right = Peer },
            new PaneBackgrounds { Left = Driver, Right = Peer, Scratch = Tint }.Persisted);
    }

    [Fact]
    public void DecodeDropsOnlyTheUndecodablePane()
    {
        const string json = """{"left":{"kind":"text","text":"DRIVER"},"right":{"kind":"bogus"},"scratch":7}""";

        Assert.Equal(new PaneBackgrounds { Left = Driver }, ControlJson.Deserialize<PaneBackgrounds>(json));
    }

    [Fact]
    public void TheEffectiveBackgroundPrefersTheOverrideAndElseInherits()
    {
        _session.BackgroundWatermark = Tint;
        _session.PaneBackgrounds = new PaneBackgrounds { Right = Peer };

        Assert.Equal(Tint, _session.EffectiveBackground(StatusPane.Left));
        Assert.Equal(Peer, _session.EffectiveBackground(StatusPane.Right));
        Assert.Equal(Tint, _session.EffectiveBackground(StatusPane.Scratch));
    }

    [Fact]
    public void SettingTheDefaultLeavesOverridesAndAPaneClearReturnsToInherit()
    {
        Assert.True(_store.SetBackgroundWatermark(Peer, _session.Id, StatusPane.Right));
        Assert.False(_store.SetBackgroundWatermark(Peer, _session.Id, StatusPane.Right));
        Assert.True(_store.SetBackgroundWatermark(Tint, _session.Id));
        Assert.Equal(Peer, _session.PaneBackgrounds.Right);
        Assert.True(_store.SetBackgroundWatermark(null, _session.Id));
        Assert.Null(_session.BackgroundWatermark);
        Assert.Equal(Peer, _session.PaneBackgrounds.Right);
        Assert.True(_store.SetBackgroundWatermark(Tint, _session.Id));
        Assert.True(_store.SetBackgroundWatermark(null, _session.Id, StatusPane.Right));
        Assert.Null(_session.PaneBackgrounds.Right);
        Assert.Equal(Tint, _session.EffectiveBackground(StatusPane.Right));
        Assert.False(_store.SetBackgroundWatermark(null, Guid.NewGuid(), StatusPane.Left));
    }

    [Fact]
    public void ClosingTheSplitDropsOnlyTheRightOverride()
    {
        _session.PaneBackgrounds = new PaneBackgrounds { Left = Driver, Right = Peer, Scratch = Tint };

        _store.CloseSplit(_session.Id);

        Assert.Equal(new PaneBackgrounds { Left = Driver, Scratch = Tint }, _session.PaneBackgrounds);
    }

    [Fact]
    public void PromotionMovesTheSurvivorsOverrideLeft()
    {
        _session.PaneBackgrounds = new PaneBackgrounds { Left = Driver, Right = Peer };

        _store.ClosePrimaryPane(_session.Id);

        Assert.Equal(new PaneBackgrounds { Left = Peer }, _session.PaneBackgrounds);
        Assert.Equal(Peer, _session.EffectiveBackground(StatusPane.Left));
    }

    [Fact]
    public void PromotionOfAnUnlabelledSurvivorLeavesLeftInheriting()
    {
        _session.PaneBackgrounds = new PaneBackgrounds { Left = Driver };

        _store.ClosePrimaryPane(_session.Id);

        Assert.True(_session.PaneBackgrounds.IsEmpty);
    }

    [Fact]
    public void TheScratchOverrideSurvivesHideAndShowButNotClose()
    {
        _session.ScratchSurface = new SpySurface("x");
        _store.ToggleScratch(_session.Id);
        Assert.True(_store.SetBackgroundWatermark(Driver, _session.Id, StatusPane.Scratch));
        _store.ToggleScratch(_session.Id);
        _store.ToggleScratch(_session.Id);
        Assert.Equal(Driver, _session.PaneBackgrounds.Scratch);

        Assert.True(_store.CloseScratch(_session.Id));

        Assert.Null(_session.PaneBackgrounds.Scratch);
    }

    [Fact]
    public void TheSnapshotPersistsLeftAndRightButNeverScratch()
    {
        _session.PaneBackgrounds = new PaneBackgrounds { Left = Driver, Right = Peer, Scratch = Tint };

        var persisted = _store.Snapshot().Workspaces[0].Sessions[0];

        Assert.Equal(new PaneBackgrounds { Left = Driver, Right = Peer }, persisted.PaneBackgrounds);
        Assert.Equal(new PaneBackgrounds { Left = Driver, Right = Peer },
            _store.SessionFrom(persisted).PaneBackgrounds);
    }

    [Fact]
    public void TheSnapshotOmitsPaneBackgroundsWhenNoPaneHasOne()
    {
        _session.PaneBackgrounds = new PaneBackgrounds { Scratch = Tint };

        Assert.DoesNotContain("paneBackgrounds", ControlJson.Serialize(_store.Snapshot()));
    }

    [Fact]
    public void RestoreDropsARightOverrideWithoutASplit()
    {
        var persisted = new SessionSnapshot
        {
            Id = Guid.NewGuid(), Cwd = "/tmp",
            PaneBackgrounds = new PaneBackgrounds { Left = Driver, Right = Peer },
        };

        Assert.Equal(new PaneBackgrounds { Left = Driver }, _store.SessionFrom(persisted).PaneBackgrounds);
    }

    [Fact]
    public void AnUndecodablePaneBackgroundsDropsOnlyThatField()
    {
        var id = Guid.NewGuid();
        var json = $$"""{"id":"{{id}}","cwd":"/tmp","paneBackgrounds":7,"customName":"keep"}""";

        var decoded = ControlJson.Deserialize<SessionSnapshot>(json)!;

        Assert.Null(decoded.PaneBackgrounds);
        Assert.Equal("keep", decoded.CustomName);
    }

    [Fact]
    public void TheTreeProjectsOverridesOnlyNeverTheInheritedDefault()
    {
        _session.BackgroundWatermark = Tint;

        var defaultOnly = _store.ControlTree().Workspaces[0].Sessions[0];
        Assert.Equal(Tint, defaultOnly.Background);
        Assert.Null(defaultOnly.PaneBackgrounds);

        _session.PaneBackgrounds = new PaneBackgrounds { Right = Peer };
        var overridden = _store.ControlTree().Workspaces[0].Sessions[0];
        Assert.Equal(Tint, overridden.Background);
        Assert.Equal(new PaneBackgrounds { Right = Peer }, overridden.PaneBackgrounds);
    }
}
