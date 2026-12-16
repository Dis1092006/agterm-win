using AgTerm.Core.Model;
using AgTerm.Core.Protocol;
using AgTerm.Core.Tests.Ported;

namespace AgTerm.Core.Tests.Protocol;

// session.overlay.open --html and session.overlay.reload|navigate at the dispatcher (upstream
// ControlDispatcher+Overlay.swift, 11fe64eb).
public class ControlDispatcherHtmlOverlayTests
{
    private const string File = @"C:\work\r.html";

    private static ControlResponse Err(string error) => new() { Ok = false, Error = error };

    private static async Task<(ControlResponse? Response, MockControlActions Actions)> Post(Command cmd, ControlArgs? args)
    {
        var actions = new MockControlActions();
        var response = await new ControlDispatcher(actions).Dispatch(new ControlRequest { Cmd = cmd, Target = "s", Args = args });
        return (response, actions);
    }

    private static async Task ExpectError(Command cmd, ControlArgs args, string error)
    {
        var (response, actions) = await Post(cmd, args);
        Assert.Equal(Err(error), response);
        Assert.Empty(actions.Calls);
    }

    [Fact]
    public async Task OpenRoutesAFilePageWithItsGrant()
    {
        var (_, actions) = await Post(Command.SessionOverlayOpen, new ControlArgs
        {
            Html = File, Cwd = @"C:\work", Navigation = true, Javascript = true,
            SizePercent = 60, Color = "#102030", Follow = true, Window = "win",
        });

        Assert.Equal(new MockControlActions.Call[]
        {
            new MockControlActions.Call.OverlayOpen("s", "win",
                new ControlSessionOverlayOpenOptions("", Cwd: null, Wait: false, SizePercent: 60,
                    BackgroundColor: "#102030", Follow: true,
                    Page: new HtmlSource.File(File, @"C:\work"), Navigation: true, Javascript: true)),
        }, actions.Calls);
    }

    [Fact]
    public async Task OpenRoutesAFilePageWithoutAGrant()
    {
        var (_, actions) = await Post(Command.SessionOverlayOpen, new ControlArgs { Html = File });

        var call = Assert.IsType<MockControlActions.Call.OverlayOpen>(Assert.Single(actions.Calls));
        Assert.Equal(new HtmlSource.File(File, null), call.Options.Page);
        Assert.False(call.Options.Navigation);
        Assert.False(call.Options.Javascript);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(true)]
    public async Task OpenRoutesAUrlPageAsGiven(bool? javascript)
    {
        var (_, actions) = await Post(Command.SessionOverlayOpen, new ControlArgs
        {
            Url = "HTTP://LocalHost:5173/app", SizePercent = 60, Navigation = true, Javascript = javascript,
        });

        var call = Assert.IsType<MockControlActions.Call.OverlayOpen>(Assert.Single(actions.Calls));
        var page = Assert.IsType<HtmlSource.Url>(call.Options.Page);
        Assert.Equal("HTTP://LocalHost:5173/app", page.Address.OriginalString);
        Assert.Equal("", call.Options.Command);
        Assert.Null(call.Options.Cwd);
        Assert.Equal(60, call.Options.SizePercent);
        Assert.True(call.Options.Navigation);
        Assert.Equal(javascript == true, call.Options.Javascript);
    }

    [Theory]
    [InlineData(File, null, null, false, OverlayHtmlError.HtmlAndUrl)]
    [InlineData(null, "cat", null, false, OverlayHtmlError.CommandAndUrl)]
    [InlineData(null, null, null, true, OverlayHtmlError.WaitWithUrl)]
    [InlineData(null, null, @"C:\work", false, OverlayHtmlError.CwdWithUrl)]
    public Task AUrlPageRefusesWhatAPageCannotTake(string? html, string? command, string? cwd, bool wait, string error) =>
        ExpectError(Command.SessionOverlayOpen,
                    new ControlArgs { Url = "http://localhost:5173/", Html = html, Command = command, Cwd = cwd, Wait = wait,
                                      Color = "bad" },
                    error);

    [Theory]
    [InlineData("ftp://example.com/")]
    [InlineData("localhost:5173")]
    [InlineData(@"C:\work\r.html")]
    public Task AUrlMustBeAbsoluteHttp(string url) =>
        ExpectError(Command.SessionOverlayOpen, new ControlArgs { Url = url, Color = "bad" }, OverlayHtmlError.InvalidUrl);

    private const string OneSource = "session.overlay.open takes one of a command, --html, --url, --image or --markdown";
    private const string MarkdownOptions =
        "session.overlay.open: --markdown takes no --wait, --cwd, --navigation, --js, --chromeless, --persistent or --browse";
    private const string MarkdownType = "session.overlay.open: --markdown must be a .md or .markdown file";
    private const string ImageOptions =
        "session.overlay.open: --image takes no --wait, --cwd, --navigation, --js, --chromeless, --persistent or --browse";
    private const string ImageType = "session.overlay.open: --image must be a png, jpg, jpeg, gif or webp file";

    // upstream imageOpenRejectsInvalidInputsBeforeCallingActions (#844); the port has no --chromeless to refuse
    public static TheoryData<ControlArgs, string> ImageRejections() => new()
    {
        { new ControlArgs { Command = "cat", Image = @"C:\tmp\a.png" }, OneSource },
        { new ControlArgs { Html = File, Image = @"C:\tmp\a.png" }, OneSource },
        { new ControlArgs { Url = "http://localhost:5173/", Image = @"C:\tmp\a.png" }, OneSource },
        { new ControlArgs { Wait = true, Image = @"C:\tmp\a.png" }, ImageOptions },
        { new ControlArgs { Cwd = @"C:\tmp", Image = @"C:\tmp\a.png" }, ImageOptions },
        { new ControlArgs { Navigation = true, Image = @"C:\tmp\a.png" }, ImageOptions },
        { new ControlArgs { Javascript = true, Image = @"C:\tmp\a.png" }, ImageOptions },
        { new ControlArgs { Browse = true, Image = @"C:\tmp\a.png" }, ImageOptions },
        { new ControlArgs { Persistent = true, Image = @"C:\tmp\a.png" }, ImageOptions },
        { new ControlArgs { Image = "a.png" }, "session.overlay.open: --image must be an absolute path" },
        { new ControlArgs { Image = @"\tmp\a.png" }, "session.overlay.open: --image must be an absolute path" },
        { new ControlArgs { Image = @"C:\tmp\a.svg" }, ImageType },
        { new ControlArgs { Image = @"C:\tmp\a" }, ImageType },
        { new ControlArgs { Width = 400, Image = @"C:\tmp\a.png" }, OverlayPointError.NeedsPercent },
        { new ControlArgs { Image = @"C:\tmp\a.png", MarkdownFile = @"C:\tmp\r.md" }, OneSource },
    };

    [Theory]
    [MemberData(nameof(ImageRejections))]
    public Task AnImageOpenRefusesWhatAPictureCannotTake(ControlArgs args, string error) =>
        ExpectError(Command.SessionOverlayOpen, args, error);

    [Fact]
    public async Task AnImageOpenRoutesTheStandardizedPathAndItsSize()
    {
        var (_, actions) = await Post(Command.SessionOverlayOpen, new ControlArgs
        {
            SizePercent = 60, Follow = true, Width = 400, Image = @"C:\tmp\..\tmp\Shot.PNG",
        });

        Assert.Equal(new MockControlActions.Call[]
        {
            new MockControlActions.Call.OverlayOpen("s", null,
                new ControlSessionOverlayOpenOptions("", Cwd: null, Wait: false, SizePercent: 60,
                    BackgroundColor: null, Follow: true, Points: new OverlayPointSize(400),
                    Page: new HtmlSource.Image(@"C:\tmp\Shot.PNG"))),
        }, actions.Calls);
    }

    // upstream markdownOpenRejectsInvalidInputsBeforeCallingActions (#866); the port has no --chromeless to refuse
    public static TheoryData<ControlArgs, string> MarkdownRejections() => new()
    {
        { new ControlArgs { Command = "cat", MarkdownFile = @"C:\tmp\r.md" }, OneSource },
        { new ControlArgs { Html = File, MarkdownFile = @"C:\tmp\r.md" }, OneSource },
        { new ControlArgs { Url = "http://localhost:5173/", MarkdownFile = @"C:\tmp\r.md" }, OneSource },
        { new ControlArgs { Wait = true, MarkdownFile = @"C:\tmp\r.md" }, MarkdownOptions },
        { new ControlArgs { Cwd = @"C:\tmp", MarkdownFile = @"C:\tmp\r.md" }, MarkdownOptions },
        { new ControlArgs { Navigation = true, MarkdownFile = @"C:\tmp\r.md" }, MarkdownOptions },
        { new ControlArgs { Javascript = true, MarkdownFile = @"C:\tmp\r.md" }, MarkdownOptions },
        { new ControlArgs { Browse = true, MarkdownFile = @"C:\tmp\r.md" }, MarkdownOptions },
        { new ControlArgs { Persistent = true, MarkdownFile = @"C:\tmp\r.md" }, MarkdownOptions },
        { new ControlArgs { MarkdownFile = "r.md" }, "session.overlay.open: --markdown must be an absolute path" },
        { new ControlArgs { MarkdownFile = @"\tmp\r.md" }, "session.overlay.open: --markdown must be an absolute path" },
        { new ControlArgs { MarkdownFile = @"C:\tmp\r.txt" }, MarkdownType },
        { new ControlArgs { MarkdownFile = @"C:\tmp\readme" }, MarkdownType },
    };

    [Theory]
    [MemberData(nameof(MarkdownRejections))]
    public Task AMarkdownOpenRefusesWhatAMarkdownPageCannotTake(ControlArgs args, string error) =>
        ExpectError(Command.SessionOverlayOpen, args, error);

    [Theory]
    [InlineData(@"C:\tmp\..\tmp\Notes.MD", @"C:\tmp\Notes.MD")]
    [InlineData(@"C:\tmp\notes.markdown", @"C:\tmp\notes.markdown")]
    public async Task AMarkdownOpenRoutesTheStandardizedPath(string path, string standardized)
    {
        var (_, actions) = await Post(Command.SessionOverlayOpen, new ControlArgs { SizePercent = 95, MarkdownFile = path });

        Assert.Equal(new MockControlActions.Call[]
        {
            new MockControlActions.Call.OverlayOpen("s", null,
                new ControlSessionOverlayOpenOptions("", Cwd: null, Wait: false, SizePercent: 95,
                    BackgroundColor: null, Page: new HtmlSource.Markdown(standardized))),
        }, actions.Calls);
    }

    [Fact]
    public void TheUrlErrorsAreUpstreamText()
    {
        Assert.Equal("session.overlay.open takes --html or --url, not both", OverlayHtmlError.HtmlAndUrl);
        Assert.Equal("session.overlay.open takes a command or --url, not both", OverlayHtmlError.CommandAndUrl);
        Assert.Equal("session.overlay.open: --wait cannot be combined with --url", OverlayHtmlError.WaitWithUrl);
        Assert.Equal("session.overlay.open: --cwd cannot be combined with --url", OverlayHtmlError.CwdWithUrl);
        Assert.Equal("session.overlay.open: --url must be an absolute http or https URL", OverlayHtmlError.InvalidUrl);
        Assert.Equal("session.overlay.open: --browse requires --url", OverlayHtmlError.BrowseRequiresUrl);
        Assert.Equal("session.overlay.open: --persistent requires --url", OverlayHtmlError.PersistentRequiresUrl);
        Assert.Equal("persistent browser storage is not available", OverlayHtmlError.PersistentUnavailable);
    }

    [Fact]
    public async Task AProgramCarriesNoPage()
    {
        var (_, actions) = await Post(Command.SessionOverlayOpen, new ControlArgs { Command = "htop", Cwd = "/tmp" });

        var call = Assert.IsType<MockControlActions.Call.OverlayOpen>(Assert.Single(actions.Calls));
        Assert.Null(call.Options.Page);
        Assert.Equal("/tmp", call.Options.Cwd);
    }

    [Fact]
    public Task APageTakesNoCommand() =>
        ExpectError(Command.SessionOverlayOpen, new ControlArgs { Html = File, Command = "htop", Color = "bad" },
                    OverlayHtmlError.CommandAndHtml);

    [Fact]
    public Task APageTakesNoWait() =>
        ExpectError(Command.SessionOverlayOpen, new ControlArgs { Html = File, Wait = true }, OverlayHtmlError.WaitWithHtml);

    [Fact]
    public Task NavigationNeedsAPage() =>
        ExpectError(Command.SessionOverlayOpen, new ControlArgs { Navigation = true }, OverlayHtmlError.NavigationWithoutPage);

    [Fact]
    public Task JavascriptNeedsAPage() =>
        ExpectError(Command.SessionOverlayOpen, new ControlArgs { Javascript = true, Command = "htop" },
                    OverlayHtmlError.JavascriptWithoutPage);

    // upstream #708: --browse lets a URL page leave its first origin, so it means nothing without --url;
    // the program arm checks it after --navigation and --js, the --html arm before the grant
    [Fact]
    public Task BrowseNeedsAUrl() =>
        ExpectError(Command.SessionOverlayOpen, new ControlArgs { Browse = true, Command = "htop" },
                    OverlayHtmlError.BrowseRequiresUrl);

    [Fact]
    public Task BrowseIsCheckedAfterTheProgramFlags() =>
        ExpectError(Command.SessionOverlayOpen, new ControlArgs { Browse = true, Javascript = true },
                    OverlayHtmlError.JavascriptWithoutPage);

    [Fact]
    public Task AFilePageRefusesBrowseBeforeItsGrant() =>
        ExpectError(Command.SessionOverlayOpen, new ControlArgs { Html = "r.html", Browse = true },
                    OverlayHtmlError.BrowseRequiresUrl);

    [Fact]
    public Task AFilePageRefusesWaitBeforeBrowse() =>
        ExpectError(Command.SessionOverlayOpen, new ControlArgs { Html = File, Wait = true, Browse = true },
                    OverlayHtmlError.WaitWithHtml);

    [Theory]
    [InlineData(null, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task AUrlPageCarriesBrowse(bool? browse, bool expected)
    {
        var (_, actions) = await Post(Command.SessionOverlayOpen,
                                      new ControlArgs { Url = "https://example.com/", Browse = browse });

        var call = Assert.IsType<MockControlActions.Call.OverlayOpen>(Assert.Single(actions.Calls));
        Assert.Equal(expected, call.Options.Browse);
    }

    // upstream #689: only a URL page can use the saved browser store; the program arm checks it after
    // --navigation and --js and before --browse, the --html arm after --wait and before --browse and the grant
    [Fact]
    public Task PersistentNeedsAUrl() =>
        ExpectError(Command.SessionOverlayOpen, new ControlArgs { Persistent = true, Command = "htop" },
                    OverlayHtmlError.PersistentRequiresUrl);

    [Fact]
    public async Task PersistentIsCheckedAfterTheProgramFlagsAndBeforeBrowse()
    {
        await ExpectError(Command.SessionOverlayOpen, new ControlArgs { Persistent = true, Javascript = true },
                          OverlayHtmlError.JavascriptWithoutPage);
        await ExpectError(Command.SessionOverlayOpen, new ControlArgs { Persistent = true, Browse = true },
                          OverlayHtmlError.PersistentRequiresUrl);
    }

    [Fact]
    public Task AFilePageRefusesPersistentBeforeBrowseAndItsGrant() =>
        ExpectError(Command.SessionOverlayOpen, new ControlArgs { Html = "r.html", Persistent = true, Browse = true },
                    OverlayHtmlError.PersistentRequiresUrl);

    [Fact]
    public Task AFilePageRefusesWaitBeforePersistent() =>
        ExpectError(Command.SessionOverlayOpen, new ControlArgs { Html = File, Wait = true, Persistent = true },
                    OverlayHtmlError.WaitWithHtml);

    [Theory]
    [InlineData(null, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task AUrlPageCarriesPersistent(bool? persistent, bool expected)
    {
        var (_, actions) = await Post(Command.SessionOverlayOpen,
                                      new ControlArgs { Url = "https://example.com/", Persistent = persistent });

        var call = Assert.IsType<MockControlActions.Call.OverlayOpen>(Assert.Single(actions.Calls));
        Assert.Equal(expected, call.Options.Persistent);
    }

    [Fact]
    public Task FalseFlagsNeedNoPage() =>
        ExpectError(Command.SessionOverlayOpen,
                    new ControlArgs { Navigation = false, Javascript = false, Browse = false, Persistent = false, Chromeless = false },
                    "session.overlay.open requires a command");

    // upstream #678, #750: --chromeless drops the strip that names the page, so it takes an --html page or a
    // --url page on this PC only, and nothing that adds the strip back
    [Fact]
    public void TheChromelessErrorsAreUpstreamText()
    {
        Assert.Equal("session.overlay.open: --chromeless requires --html or a loopback --url",
                     OverlayHtmlError.ChromelessRequiresFile);
        Assert.Equal("session.overlay.open: --chromeless with --url requires a loopback host: 127.0.0.1, ::1 or localhost",
                     OverlayHtmlError.ChromelessRequiresLoopback);
        Assert.Equal("session.overlay.open: --chromeless cannot be combined with --navigation",
                     OverlayHtmlError.ChromelessWithNavigation);
        Assert.Equal("session.overlay.open: --chromeless cannot be combined with --browse",
                     OverlayHtmlError.ChromelessWithBrowse);
    }

    // upstream htmlOpenRejectsInvalidInputsBeforeCallingActions, the chromeless rows, and the order of the checks
    public static TheoryData<ControlArgs, string> ChromelessRejections() => new()
    {
        { new ControlArgs { Command = "cat", Chromeless = true }, OverlayHtmlError.ChromelessRequiresFile },
        { new ControlArgs { Url = "http://example.com/", Chromeless = true }, OverlayHtmlError.ChromelessRequiresLoopback },
        { new ControlArgs { Url = "http://127.0.0.2:8792/", Chromeless = true }, OverlayHtmlError.ChromelessRequiresLoopback },
        { new ControlArgs { Url = "http://localhost:5173/", Navigation = true, Chromeless = true }, OverlayHtmlError.ChromelessWithNavigation },
        { new ControlArgs { Html = File, Navigation = true, Chromeless = true }, OverlayHtmlError.ChromelessWithNavigation },
        { new ControlArgs { Url = "http://localhost:5173/", Chromeless = true, Browse = true }, OverlayHtmlError.ChromelessWithBrowse },
        { new ControlArgs { Chromeless = true, Image = @"C:\tmp\a.png" }, ImageOptions },
        { new ControlArgs { Chromeless = true, MarkdownFile = @"C:\tmp\r.md" }, MarkdownOptions },
        // the program arm: after --navigation and --js, before --persistent and --browse
        { new ControlArgs { Javascript = true, Chromeless = true }, OverlayHtmlError.JavascriptWithoutPage },
        { new ControlArgs { Chromeless = true, Persistent = true, Browse = true }, OverlayHtmlError.ChromelessRequiresFile },
        // the --html arm: after --wait, before --persistent, --browse and the grant
        { new ControlArgs { Html = File, Wait = true, Navigation = true, Chromeless = true }, OverlayHtmlError.WaitWithHtml },
        { new ControlArgs { Html = "r.html", Navigation = true, Chromeless = true, Persistent = true }, OverlayHtmlError.ChromelessWithNavigation },
        { new ControlArgs { Html = File, Chromeless = true, Persistent = true }, OverlayHtmlError.PersistentRequiresUrl },
        // the --url arm: after --cwd, --navigation before --browse, both before the address
        { new ControlArgs { Url = "http://example.com/", Cwd = @"C:\tmp", Navigation = true, Chromeless = true }, OverlayHtmlError.CwdWithUrl },
        { new ControlArgs { Url = "ftp://x/", Navigation = true, Chromeless = true, Browse = true }, OverlayHtmlError.ChromelessWithNavigation },
        { new ControlArgs { Url = "ftp://x/", Chromeless = true, Browse = true }, OverlayHtmlError.ChromelessWithBrowse },
        { new ControlArgs { Url = "localhost:5173", Chromeless = true }, OverlayHtmlError.InvalidUrl },
    };

    [Theory]
    [MemberData(nameof(ChromelessRejections))]
    public Task AChromelessOpenRefusesWhatWouldNameThePageOrLeaveThisPC(ControlArgs args, string error) =>
        ExpectError(Command.SessionOverlayOpen, args, error);

    [Theory]
    [InlineData(null)]
    [InlineData(true)]
    public async Task AFilePageCarriesChromeless(bool? chromeless)
    {
        var (_, actions) = await Post(Command.SessionOverlayOpen,
                                      new ControlArgs { Html = File, Javascript = true, Chromeless = chromeless });

        Assert.Equal(new MockControlActions.Call[]
        {
            new MockControlActions.Call.OverlayOpen("s", null,
                new ControlSessionOverlayOpenOptions("", Cwd: null, Wait: false, SizePercent: null, BackgroundColor: null,
                    Page: new HtmlSource.File(File, null), Javascript: true, Chromeless: chromeless == true)),
        }, actions.Calls);
    }

    [Theory]
    [InlineData("http://127.0.0.1:8792/")]
    [InlineData("http://[::1]:8792/")]
    [InlineData("http://localhost:5173/app")]
    public async Task AChromelessLoopbackPageIsRouted(string url)
    {
        var (response, actions) = await Post(Command.SessionOverlayOpen,
                                             new ControlArgs { Url = url, Javascript = true, Chromeless = true, Persistent = true });

        Assert.True(response!.Ok);
        var call = Assert.IsType<MockControlActions.Call.OverlayOpen>(Assert.Single(actions.Calls));
        Assert.Equal(url, Assert.IsType<HtmlSource.Url>(call.Options.Page).Address.OriginalString);
        Assert.True(call.Options.Javascript);
        Assert.True(call.Options.Chromeless);
        Assert.True(call.Options.Persistent);
    }

    [Theory]
    [InlineData(@"r.html", null, "html file must be an absolute path")]
    [InlineData(File, "work", "cwd must be an absolute path")]
    [InlineData(File, @"C:\", "cwd must not be / or the home directory")]
    [InlineData(File, @"C:\other", "html file is outside cwd")]
    public Task TheGrantIsCheckedBeforeTheColor(string html, string? cwd, string error) =>
        ExpectError(Command.SessionOverlayOpen, new ControlArgs { Html = html, Cwd = cwd, Color = "bad" },
                    "session.overlay.open: " + error);

    [Fact]
    public Task TheHomeDirectoryIsNoGrant()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return ExpectError(Command.SessionOverlayOpen, new ControlArgs { Html = Path.Combine(home, "r.html"), Cwd = home },
                           "session.overlay.open: cwd must not be / or the home directory");
    }

    [Fact]
    public Task APageKeepsTheSizeChecks() =>
        ExpectError(Command.SessionOverlayOpen, new ControlArgs { Html = File, Width = 300 }, OverlayPointError.NeedsPercent);

    [Fact]
    public async Task ReloadRoutesTheTarget()
    {
        var (_, actions) = await Post(Command.SessionOverlayReload, new ControlArgs { Window = "win" });
        var (_, current) = await Post(Command.SessionOverlayReload, new ControlArgs { Current = true, Pane = "left" });

        Assert.Equal([new MockControlActions.Call.OverlayReload("s", "win", null, false)], actions.Calls);
        Assert.Equal([new MockControlActions.Call.OverlayReload("s", null, OverlayPane.Left, true)], current.Calls);
    }

    [Fact]
    public async Task SubmitRoutesTheValue()
    {
        var (_, actions) = await Post(Command.SessionOverlaySubmit, new ControlArgs { Value = "main", Window = "win" });
        var (_, empty) = await Post(Command.SessionOverlaySubmit, new ControlArgs { Value = "", Pane = "right" });

        Assert.Equal([new MockControlActions.Call.OverlaySubmit("s", "win", null, "main")], actions.Calls);
        Assert.Equal([new MockControlActions.Call.OverlaySubmit("s", null, OverlayPane.Right, "")], empty.Calls);
    }

    [Fact]
    public Task SubmitRequiresAValueBeforeThePane() =>
        ExpectError(Command.SessionOverlaySubmit, new ControlArgs { Pane = "middle" }, OverlayHtmlError.SubmitValue);

    [Fact]
    public Task SubmitRefusesABadPane() =>
        ExpectError(Command.SessionOverlaySubmit, new ControlArgs { Value = "x", Pane = "middle" }, PaneOverlayError.InvalidPane);

    [Fact]
    public async Task ResultWithAPageReadsItsOutcomeAndNoSession()
    {
        var id = Guid.NewGuid();
        HtmlPageOutcomes.Shared.Register(id);
        HtmlPageOutcomes.Shared.Submit(id, "v");

        var (response, actions) = await Post(Command.SessionOverlayResult,
            new ControlArgs { Page = id.ToString("D").ToLowerInvariant(), Pane = "middle" });

        Assert.Equal(HtmlPageOutcomes.Shared.Response(id), response);
        Assert.Equal("v", response?.Result?.PageOutcome?.Value);
        Assert.Empty(actions.Calls);
    }

    [Fact]
    public async Task ResultNamesAnUnknownPage()
    {
        var (response, _) = await Post(Command.SessionOverlayResult, new ControlArgs { Page = Guid.NewGuid().ToString() });
        Assert.Equal(Err(OverlayHtmlError.UnknownPage), response);
    }

    [Theory]
    [InlineData("")]
    [InlineData("nope")]
    [InlineData("{0B0C0D0E-0000-0000-0000-000000000000}")]
    public Task ResultRefusesAPageIdThatIsNotAUuid(string page) =>
        ExpectError(Command.SessionOverlayResult, new ControlArgs { Page = page }, OverlayHtmlError.InvalidPageId);

    [Fact]
    public Task ReloadRefusesABadPane() =>
        ExpectError(Command.SessionOverlayReload, new ControlArgs { Pane = "middle" }, PaneOverlayError.InvalidPane);

    [Theory]
    [InlineData("back", HtmlNavigation.Back)]
    [InlineData("forward", HtmlNavigation.Forward)]
    [InlineData("browser", HtmlNavigation.Browser)]
    [InlineData("finder", HtmlNavigation.Finder)]
    public async Task NavigateRoutesTheStep(string to, HtmlNavigation navigation)
    {
        var (_, actions) = await Post(Command.SessionOverlayNavigate, new ControlArgs { To = to, Window = "win" });

        Assert.Equal([new MockControlActions.Call.OverlayNavigate("s", "win", null, navigation)], actions.Calls);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("up")]
    [InlineData("Back")]
    public Task NavigateRefusesAnUnknownStepBeforeThePane(string? to) =>
        ExpectError(Command.SessionOverlayNavigate, new ControlArgs { To = to, Pane = "middle" }, OverlayHtmlError.Navigation);

    [Fact]
    public Task NavigateRefusesABadPane() =>
        ExpectError(Command.SessionOverlayNavigate, new ControlArgs { To = "back", Pane = "middle" }, PaneOverlayError.InvalidPane);

    [Fact]
    public void TheCommandsHaveUpstreamWireNames()
    {
        Assert.Equal("session.overlay.reload", Command.SessionOverlayReload.ToWire());
        Assert.Equal("session.overlay.navigate", Command.SessionOverlayNavigate.ToWire());
    }

    [Fact]
    public void TheArgsUseUpstreamKeys()
    {
        var args = ControlJson.Deserialize<ControlArgs>(
            "{\"html\":\"C:\\\\r.html\",\"url\":\"http://a/\",\"current\":true,\"navigation\":true,\"javascript\":true}")!;

        Assert.Equal(@"C:\r.html", args.Html);
        Assert.Equal("http://a/", args.Url);
        Assert.True(args.Current);
        Assert.True(args.Navigation);
        Assert.True(args.Javascript);
    }

    [Fact]
    public void ThePageIdIsWrittenAsPageID() =>
        Assert.Equal("{\"id\":\"S\",\"pageID\":\"P\"}", ControlJson.Serialize(new ControlResult { Id = "S", PageId = "P" }));
}
