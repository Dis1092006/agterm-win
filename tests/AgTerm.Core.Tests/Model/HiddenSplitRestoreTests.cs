using AgTerm.Core.Model;
using AgTerm.Core.Protocol;
using AgTerm.Core.Tests.Ported;

namespace AgTerm.Core.Tests.Model;

/// <summary>A split hidden at quit comes back hidden (upstream ea54f3f5: hasSplit, paneIdentity and
/// splitPaneIdentity in the saved session).</summary>
public class HiddenSplitRestoreTests
{
    private readonly AppStore _store = AppStoreFixtures.MakeStore();
    private readonly Session _session;

    public HiddenSplitRestoreTests()
    {
        var workspace = _store.AddWorkspace("work");
        _session = _store.AddSession(workspace.Id, "/a")!;
    }

    private void HideASplit()
    {
        _store.ToggleSplit(_session.Id, SplitAxis.TopBottom);
        _store.ToggleSplit(_session.Id);
        Assert.False(_session.IsSplit);
    }

    [Fact]
    public void AHiddenSplitComesBackHiddenWithTheFocusOnTheLeftPane()
    {
        HideASplit();
        _session.SplitFocused = true;

        var restored = _store.SessionFrom(_session.ToSnapshot());

        Assert.True(restored.HasSplit);
        Assert.False(restored.IsSplit);
        Assert.False(restored.SplitFocused);
        Assert.Equal(SplitAxis.TopBottom, restored.SplitAxis);
    }

    [Fact]
    public void ALaunchArmsTheCommandsOfAHiddenSplit()
    {
        HideASplit();
        _session.SplitInitialCommand = "ssh host";
        _session.SplitCommandWait = true;
        _session.SplitRestoreCommand = "claude --resume abc";
        _session.SplitForegroundCommand = ["ping", "-t", "127.0.0.1"];

        var restored = _store.SessionFrom(_session.ToSnapshot(), launchRestore: true);

        Assert.Equal("ssh host", restored.SplitInitialCommand);
        Assert.True(restored.SplitCommandWait);
        Assert.Equal("claude --resume abc", restored.SplitRestoreCommand);
        Assert.Equal("claude --resume abc", restored.PendingSplitRestoreCommand);
        Assert.Equal(["ping", "-t", "127.0.0.1"], restored.PendingSplitForegroundCommand);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheIdentityOfEachPaneSurvivesASwapAndARestore(bool shown)
    {
        HideASplit();
        if (shown) _store.ToggleSplit(_session.Id);
        var (left, right) = (_session.PaneIdentity, _session.SplitPaneIdentity);
        _session.SwapPaneIdentities();

        var restored = _store.SessionFrom(_session.ToSnapshot());

        Assert.Equal(right, restored.PaneIdentity);
        Assert.Equal(left, restored.SplitPaneIdentity);
    }

    [Fact]
    public void ASessionWithoutASplitWritesOnlyItsOwnIdentity()
    {
        var json = ControlJson.Serialize(_session.ToSnapshot());

        Assert.Contains($"\"paneIdentity\":\"{_session.PaneIdentity.ToString().ToUpperInvariant()}\"", json);
        Assert.DoesNotContain("splitPaneIdentity", json);
        Assert.DoesNotContain("hasSplit", json);
    }

    [Theory]
    [InlineData("\"isSplit\":true", true)] // a file saved before hasSplit follows isSplit
    [InlineData("\"isSplit\":false", false)]
    [InlineData("\"isSplit\":false,\"hasSplit\":true", true)]
    [InlineData("\"isSplit\":true,\"hasSplit\":false", true)]
    [InlineData("\"isSplit\":false,\"hasSplit\":\"yes\"", false)]
    [InlineData("\"hasSplit\":true,\"paneIdentity\":7,\"splitPaneIdentity\":\"bad\"", true)]
    public void AnOldOrHandEditedFileStillRestoresTheSession(string fields, bool hasSplit)
    {
        var snapshot = ControlJson.Deserialize<SessionSnapshot>(
            "{\"id\":\"" + Guid.NewGuid() + "\",\"cwd\":\"/h\"," + fields + "}")!;

        var restored = _store.SessionFrom(snapshot);

        Assert.Equal(hasSplit, restored.HasSplit);
        Assert.NotEqual(Guid.Empty, restored.PaneIdentity);
        Assert.Equal(hasSplit, restored.SplitPaneIdentity is not null);
    }

    [Fact]
    public void TheExitKeepsTheCommandAHiddenSplitNeverRan()
    {
        HideASplit();
        _session.PendingSplitForegroundCommand = ["waiting"];

        Assert.Equal(0, _store.CaptureForegroundCommands(keepPending: false));
        Assert.Null(_session.SplitForegroundCommand);

        Assert.Equal(1, _store.CaptureForegroundCommands(keepPending: true));
        Assert.Equal(["waiting"], _session.SplitForegroundCommand);
    }
}
