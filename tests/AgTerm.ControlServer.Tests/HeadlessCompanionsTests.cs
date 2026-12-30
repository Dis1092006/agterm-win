using AgTerm.ControlServer;
using AgTerm.Core.Model;
using AgTerm.Core.Protocol;
using Xunit;

namespace AgTerm.ControlServer.Tests;

/// <summary>Companion sessions over the pipe against the headless host (upstream ae558e69, #840;
/// ports of ControlServerCompanionsTests).</summary>
public sealed class HeadlessCompanionsTests : IDisposable
{
    private readonly List<(HeadlessHost Host, string Dir)> _hosts = [];
    private readonly HeadlessHost _host;

    public HeadlessCompanionsTests() => _host = StartHost(graceUndo: false);

    private HeadlessHost StartHost(bool graceUndo)
    {
        var dir = Directory.CreateTempSubdirectory("agterm-companions-").FullName;
        var host = new HeadlessHost(new HeadlessHostOptions
        {
            StateDir = dir,
            ConfigDir = dir,
            PipeName = "agterm-companions-" + Guid.NewGuid().ToString("N"),
            CloseGraceUndoEnabled = graceUndo,
        });
        host.Start();
        _hosts.Add((host, dir));
        return host;
    }

    public void Dispose()
    {
        foreach (var (host, dir) in _hosts)
        {
            host.Dispose();
            try
            {
                Directory.Delete(dir, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private ControlResponse Send(Command cmd, string? target = null, ControlArgs? args = null, HeadlessHost? host = null) =>
        new ControlPipeClient((host ?? _host).PipeName).Send(new ControlRequest { Cmd = cmd, Target = target, Args = args });

    private static ControlResult Ok(ControlResponse response)
    {
        Assert.True(response.Ok, response.Error);
        return response.Result ?? new ControlResult();
    }

    private string NewSession(HeadlessHost? host = null) => Ok(Send(Command.SessionNew, host: host)).Id!;

    private string NewCompanion(string parent, HeadlessHost? host = null) =>
        Ok(Send(Command.SessionCompanionNew, parent, host: host)).Id!;

    private ControlWorkspaceNode[] Tree(HeadlessHost? host = null) =>
        Ok(Send(Command.Tree, host: host)).Tree!.Workspaces.ToArray();

    private ControlSessionNode? Node(string id, HeadlessHost? host = null) =>
        Tree(host).SelectMany(w => w.Sessions).FirstOrDefault(s => s.Id == id);

    [Fact]
    public void ACompanionIsCreatedUnderItsParentAndTheReplyNamesBoth()
    {
        var parent = NewSession();
        var other = NewSession();

        var created = Ok(Send(Command.SessionCompanionNew, parent,
            new ControlArgs { Name = "logs", Tint = "red", NoSelect = true }));

        Assert.Equal(parent, created.Parent);
        var ids = Tree().SelectMany(w => w.Sessions).Select(s => s.Id).ToList();
        Assert.Equal(ids.IndexOf(parent) + 1, ids.IndexOf(created.Id!));
        var node = Node(created.Id!)!;
        Assert.Equal(parent, node.Parent);
        Assert.Equal("logs", node.Name);
        Assert.Equal("red", node.Tint);
        Assert.False(node.Active);
        Assert.True(Node(other)!.Active);
    }

    [Fact]
    public void ACompanionTargetMeansItsParent()
    {
        var parent = NewSession();
        var first = NewCompanion(parent);

        var second = Ok(Send(Command.SessionCompanionNew, first));

        Assert.Equal(parent, second.Parent);
    }

    [Fact]
    public void ClosingAParentReportsEveryClosedSession()
    {
        var parent = NewSession();
        var first = NewCompanion(parent);
        var second = NewCompanion(parent);
        var alone = NewSession();

        var group = Ok(Send(Command.SessionClose, parent));
        var single = Ok(Send(Command.SessionClose, alone));

        Assert.Equal(parent, group.Id);
        Assert.Equal(3, group.Affected);
        Assert.Equal([parent, first, second], group.Closed!);
        Assert.Null(single.Affected);
        Assert.Equal([alone], single.Closed!);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ABatchCloseCountsEachSessionOnce(bool graceUndo)
    {
        var host = StartHost(graceUndo);
        var parent = NewSession(host);
        var named = NewCompanion(parent, host);
        var other = NewSession(host);
        // created last, so the reply has to follow the group and not the order of the targets
        var unnamed = NewCompanion(parent, host);

        var closed = Ok(Send(Command.SessionClose, args: new ControlArgs { Targets = [named, other, parent] }, host: host));

        Assert.Equal(4, closed.Affected);
        Assert.Equal([other, parent, named, unnamed], closed.Closed!);
        Assert.Null(Node(unnamed, host));
    }

    [Fact]
    public void ABatchNamingTheCompanionFirstRecordsOneEntryForTheGroup()
    {
        var parent = NewSession();
        var companion = NewCompanion(parent);

        Ok(Send(Command.SessionClose, args: new ControlArgs { Targets = [companion, parent] }));

        var item = Assert.Single(Ok(Send(Command.RecentList)).Recent!);
        Assert.Equal([parent, companion], item.SessionIds);
    }

    [Fact]
    public void ACompanionIsNotMovedOutOfItsGroup()
    {
        const string refusal = "a companion moves only among its siblings";
        var parent = NewSession();
        var companion = NewCompanion(parent);
        var other = NewSession();
        var workspace = Ok(Send(Command.WorkspaceNew)).Id!;

        Assert.Equal(refusal, Send(Command.SessionMove, companion, new ControlArgs { Workspace = workspace }).Error);
        Assert.Equal(refusal, Send(Command.SessionMove, companion, new ControlArgs { After = other }).Error);
        var batch = new[] { companion, NewCompanion(parent) };
        Assert.Equal(refusal, Send(Command.SessionMove, args: new ControlArgs { Targets = batch, Workspace = workspace }).Error);
        Assert.Equal(refusal, Send(Command.SessionMove, args: new ControlArgs { Targets = batch, After = other }).Error);
        Assert.Equal(parent, Node(companion)!.Parent);
    }

    [Fact]
    public void AMoveThatChangesNothingIsStillOk()
    {
        var parent = NewSession();
        var companion = NewCompanion(parent);

        Ok(Send(Command.SessionMove, parent, new ControlArgs { After = parent }));
        Ok(Send(Command.SessionMove, companion, new ControlArgs { After = companion }));
        Ok(Send(Command.SessionMove, companion, new ControlArgs { To = "up" }));
    }

    [Fact]
    public void FoldingIsSavedAndNeedsCompanions()
    {
        var parent = NewSession();
        var companion = NewCompanion(parent);

        Assert.Equal(parent, Ok(Send(Command.SessionCollapse, parent)).Id);
        Assert.True(Node(parent)!.Collapsed);
        Assert.True(Node(companion)!.Active);
        Assert.Equal(parent, Ok(Send(Command.SessionExpand, parent)).Id);
        Assert.Null(Node(parent)!.Collapsed);
        Assert.Equal("session has no companions", Send(Command.SessionCollapse, companion).Error);
    }

    [Fact]
    public void ReopeningACompanionReopensItsClosedParentFirst()
    {
        var parent = NewSession();
        var companion = NewCompanion(parent);
        Ok(Send(Command.SessionClose, companion));
        Ok(Send(Command.SessionClose, parent));
        var entry = Ok(Send(Command.RecentList)).Recent!.Single(i => i.SessionIds.Contains(companion));

        var open = Ok(Send(Command.RecentOpen, entry.Id)).RecentOpen!;

        Assert.True(open.Complete);
        Assert.Equal(parent, Node(companion)!.Parent);
        Assert.Empty(Ok(Send(Command.RecentList)).Recent ?? []);
    }

    [Fact]
    public void ReopeningAnOrphanNamesTheReason()
    {
        var parent = NewSession();
        var companion = NewCompanion(parent);
        Ok(Send(Command.SessionClose, companion));
        // the parent is gone from the tree and from the list: closed, then its entry pushed out
        Ok(Send(Command.SessionClose, parent));
        var store = new RecentClosedStore(_hosts[0].Dir);
        store.Remove(store.Load().Single(i => i.Session!.Snapshot.Id == Guid.Parse(parent)).Id);

        var open = Send(Command.RecentOpen);

        Assert.Equal("parent session is not open or in Recent Closed", open.Error);
        Assert.Single(Ok(Send(Command.RecentList)).Recent!);
    }

    // MARK: - page companions

    private ControlResult NewPage(string parent, ControlArgs? args = null) =>
        Ok(Send(Command.SessionCompanionPage, parent, args ?? new ControlArgs { Html = @"C:\tmp\report.html" }));

    [Fact]
    public void APageCompanionIsCreatedWithoutTouchingTheParentsOverlaySlot()
    {
        var parent = NewSession();

        var created = NewPage(parent, new ControlArgs { Html = @"C:\tmp\report.html", Color = "#112233" });

        Assert.Equal(parent, created.Parent);
        Assert.NotNull(created.PageId);
        var node = Node(created.Id!)!;
        Assert.Equal("page", node.Content);
        Assert.Equal("report.html", node.Name);
        Assert.Equal(parent, node.Parent);
        Assert.False(node.Active);
        Assert.Null(Node(parent)!.Content);
        // the parent's own slot is free
        Ok(Send(Command.SessionOverlayOpen, parent, new ControlArgs { Html = @"C:\tmp\other.html" }));
    }

    [Fact]
    public void FollowSelectsTheNewPageCompanion()
    {
        var parent = NewSession();

        var created = NewPage(parent, new ControlArgs { Html = @"C:\tmp\report.html", Follow = true });

        Assert.True(Node(created.Id!)!.Active);
    }

    [Fact]
    public void SubmittingOrClosingThePageRemovesTheRow()
    {
        var parent = NewSession();
        var answered = NewPage(parent);
        var closed = NewPage(parent);

        Ok(Send(Command.SessionOverlaySubmit, answered.Id, new ControlArgs { Value = "yes" }));
        Ok(Send(Command.SessionOverlayClose, closed.Id));

        Assert.Null(Node(answered.Id!));
        Assert.Null(Node(closed.Id!));
        Assert.NotNull(Node(parent));
    }

    public static TheoryData<Command, ControlArgs?, string> RefusedOnAPage => new()
    {
        { Command.SessionType, new ControlArgs { Text = "ls" }, "" },
        { Command.SessionText, null, "" },
        { Command.SessionCopy, null, "" },
        { Command.SessionPaste, null, "" },
        { Command.SessionSelectAll, null, "" },
        { Command.SessionSearch, new ControlArgs { Text = "x" }, "" },
        { Command.SessionBackground, null, "" },
        { Command.SessionSwap, null, "" },
        { Command.SessionFocus, new ControlArgs { Pane = "right" }, "" },
        { Command.SessionResize, null, "" },
        { Command.SessionSplit, null, "" },
        { Command.SessionSplitClose, null, "" },
        { Command.SessionScratch, null, "" },
        { Command.SessionRestore, null, "" },
        { Command.SessionRestart, new ControlArgs { Pane = "left" }, "" },
        { Command.SessionOverlayOpen, new ControlArgs { Html = @"C:\tmp\other.html" }, "" },
        { Command.SessionHudOpen, null, "" },
        { Command.SessionOverlayResize, new ControlArgs { SizePercent = 50 }, "" },
        { Command.AskOpen, null, "" },
        { Command.SurfaceCursor, null, "" },
        { Command.SurfaceZoom, new ControlArgs { Mode = "show" }, "surface:{0}:left" },
    };

    [Theory]
    [MemberData(nameof(RefusedOnAPage))]
    public void APageCompanionRefusesTerminalCommands(Command cmd, ControlArgs? args, string target)
    {
        var page = NewPage(NewSession()).Id!;

        Assert.Equal($"{cmd.ToWire()}: not available on a page companion",
            Send(cmd, target.Length == 0 ? page : string.Format(target, page), args).Error);
    }

    [Fact]
    public void APageCompanionTakesTheOrdinaryRowCommands()
    {
        var parent = NewSession();
        var page = NewPage(parent).Id!;

        Ok(Send(Command.SessionRename, page, new ControlArgs { Name = "report" }));
        Ok(Send(Command.SessionFlag, page, new ControlArgs { Mode = "on" }));
        Ok(Send(Command.SessionOverlayResize, page, new ControlArgs { Full = true }));
        Ok(Send(Command.SessionOverlayReload, page));
        Assert.Equal("report", Node(page)!.Name);
        Ok(Send(Command.SessionClose, page));
        Assert.Null(Node(page));
    }

    // `active` names the zoom target for these, never the selected row
    [Fact]
    public void WithAPageSelectedActiveZoomAndCursorAreNotRefused()
    {
        NewPage(NewSession(), new ControlArgs { Html = @"C:\tmp\report.html", Follow = true });
        const string refusal = "not available on a page companion";

        foreach (var mode in new[] { "hide", "toggle", "show" })
            Assert.DoesNotContain(refusal, Send(Command.SurfaceZoom, null, new ControlArgs { Mode = mode }).Error ?? "");
        Assert.DoesNotContain(refusal, Send(Command.SurfaceCursor, "active").Error ?? "");
        Assert.Contains(refusal, Send(Command.SessionType, "active", new ControlArgs { Text = "ls" }).Error);
    }

    private Session Model(string id) => _host.Store.SessionWithId(Guid.Parse(id))!;

    private static FakeSurface Running(params string[] argv) => new()
    {
        Foreground = new PaneForeground(argv, IsIdleShell: false, Environment.ProcessPath, Path.GetTempPath()),
    };

    private int SessionCount => Tree().Sum(w => w.Sessions.Count());

    [Fact]
    public void DuplicateAsCompanionStartsEachPanesProgramAgain()
    {
        var parent = NewSession();
        var other = NewSession();
        Ok(Send(Command.SessionSplit, parent, new ControlArgs { Mode = "on" }));
        _host.RunLocked(() =>
        {
            Model(parent).Surface = Running("tool", "--id", parent);
            Model(parent).SplitSurface = new FakeSurface();
        });

        var created = Ok(Send(Command.SessionCompanionDuplicate, parent, new ControlArgs { NoSelect = true }));

        Assert.Equal(parent, created.Parent);
        var copy = Model(created.Id!);
        Assert.Equal(CommandRestore.QuotedLine([Environment.ProcessPath!, "--id", created.Id!]), copy.InitialCommand);
        Assert.Equal(Path.GetTempPath(), copy.InitialCwd);
        Assert.True(copy.IsSplit);
        Assert.Null(copy.SplitInitialCommand);
        Assert.True(Node(other)!.Active);

        var sibling = Ok(Send(Command.SessionCompanionDuplicate, parent));
        Assert.True(Node(sibling.Id!)!.Active);
    }

    [Fact]
    public void DuplicateAsCompanionCreatesNothingWhenAPaneIsRefused()
    {
        var parent = NewSession();
        var page = Ok(Send(Command.SessionCompanionPage, parent, new ControlArgs { Html = @"C:\tmp\page.html" })).Id!;
        var before = SessionCount;

        Refused(page, "a page companion has no terminal to duplicate");
        Refused(parent, "left pane is not realized; nothing was created");
        _host.RunLocked(() => Model(parent).Surface = new FakeSurface { Realized = false });
        Refused(parent, "left pane is not realized; nothing was created");
        _host.RunLocked(() => Model(parent).Surface = new FakeSurface { Foreground = null });
        Refused(parent, "left pane: the pane's foreground program cannot be read; nothing was created");
        _host.Actions.RestoreDenylist = RestoreDenylist.Parse("tool");
        _host.RunLocked(() => Model(parent).Surface = Running("tool"));
        Refused(parent, "left pane: tool is on the restore denylist; nothing was created");
        _host.RunLocked(() => Model(parent).Surface = new FakeSurface());
        Ok(Send(Command.SessionSplit, parent, new ControlArgs { Mode = "on" }));
        Refused(parent, "right pane is not realized; nothing was created");
        Ok(Send(Command.SessionOverlayOpen, parent, new ControlArgs { Command = "cat", Pane = "right" }));
        Refused(parent, "right pane is covered by a program overlay; nothing was created");
        Ok(Send(Command.SessionOverlayOpen, parent, new ControlArgs { Command = "cat" }));
        Refused(parent, "a program overlay covers the session; nothing was created");
        Assert.Equal(before, SessionCount);

        void Refused(string target, string error)
        {
            var response = Send(Command.SessionCompanionDuplicate, target);
            Assert.Equal((false, error), (response.Ok, response.Error));
        }
    }

    [Fact]
    public void AnHtmlPageOverAPaneDoesNotStopTheDuplicate()
    {
        var parent = NewSession();
        _host.RunLocked(() => Model(parent).Surface = new FakeSurface());
        Ok(Send(Command.SessionOverlayOpen, parent, new ControlArgs { Html = @"C:\tmp\page.html" }));

        Assert.Equal(parent, Ok(Send(Command.SessionCompanionDuplicate, parent)).Parent);
    }
}
