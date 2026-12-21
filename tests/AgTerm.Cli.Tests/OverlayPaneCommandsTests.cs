using AgTerm.Cli;
using AgTerm.Cli.Tests.TestSupport;
using AgTerm.Core.Protocol;
using Xunit;
using WireCommand = AgTerm.Core.Protocol.Command;

namespace AgTerm.Cli.Tests;

// session overlay open|close|result --pane (upstream 4b161c90, #343; CommandsTests.swift at c63e5158)
public class OverlayPaneCommandsTests
{
    private static ControlRequest Request(params string[] argv) =>
        Agtermctl.ParseAsRoot(argv).MakeRequest();

    private static string? ValidationMessage(params string[] argv)
    {
        try
        {
            Agtermctl.ParseAsRoot(argv);
            return null;
        }
        catch (Exception e)
        {
            return Agtermctl.Message(e);
        }
    }

    [Fact]
    public void OpenCarriesThePane()
    {
        var expected = new ControlRequest
        {
            Cmd = WireCommand.SessionOverlayOpen, Target = "active",
            Args = new ControlArgs { Command = "htop", Pane = "right" },
        };
        CanonicalJson.AssertEqual(expected, Request("session", "overlay", "open", "htop", "--pane", "right"));
    }

    [Theory]
    [InlineData("open", "cmd")]
    [InlineData("close")]
    [InlineData("result")]
    public void ThePaneIsLeftOrRight(params string[] verb)
    {
        Assert.Equal("--pane must be left or right",
            ValidationMessage(["session", "overlay", .. verb, "--pane", "scratch"]));
        Assert.Equal("--pane must be left or right",
            ValidationMessage(["session", "overlay", .. verb, "--pane", "middle"]));
    }

    [Fact]
    public void OpenRejectsPaneWithSizePercent()
    {
        Assert.Equal("--pane cannot be combined with --size-percent (pane overlays are always full)",
            ValidationMessage("session", "overlay", "open", "cmd", "--pane", "left", "--size-percent", "70"));
        Assert.Equal("--pane cannot be combined with --size-percent (pane overlays are always full)",
            ValidationMessage("session", "overlay", "open", "cmd", "--pane", "left", "--size-percent", "150"));
    }

    [Fact]
    public void OpenRejectsPaneWithPoints()
    {
        Assert.Equal("--pane cannot be combined with --width/--height (pane overlays are always full)",
            ValidationMessage("session", "overlay", "open", "cmd", "--pane", "left", "--width", "300"));
    }

    [Fact]
    public void ABlockedPaneOpenStillRejectsWait()
    {
        Assert.Equal("--block cannot be combined with --wait",
            ValidationMessage("session", "overlay", "open", "cmd", "--pane", "left", "--block", "--wait"));
    }

    [Fact]
    public void CloseWithAndWithoutPane()
    {
        CanonicalJson.AssertEqual(
            new ControlRequest
            {
                Cmd = WireCommand.SessionOverlayClose, Target = "active", Args = new ControlArgs { Pane = "left" },
            },
            Request("session", "overlay", "close", "--pane", "left"));
        Assert.Null(Request("session", "overlay", "close").Args);
    }

    [Fact]
    public void ResultWithAndWithoutPane()
    {
        CanonicalJson.AssertEqual(
            new ControlRequest
            {
                Cmd = WireCommand.SessionOverlayResult, Target = "9f3c", Args = new ControlArgs { Pane = "right" },
            },
            Request("session", "overlay", "result", "--pane", "right", "--target", "9f3c"));
        Assert.Null(Request("session", "overlay", "result").Args);
    }

    [Fact]
    public void ResultRejectsPageWithPane()
    {
        Assert.Equal("--page cannot be combined with --pane",
            ValidationMessage("session", "overlay", "result", "--page", "1", "--pane", "left"));
    }

    [Fact]
    public void ResizeHasNoPaneOption()
    {
        Assert.NotNull(ValidationMessage("session", "overlay", "resize", "--full", "--pane", "left"));
    }

    // polling a pane overlay without the pane would read the session-wide slot and block forever
    [Fact]
    public void TheBlockPollCarriesThePane()
    {
        var open = Assert.IsType<SessionCommands.Overlay.Open>(
            Agtermctl.ParseAsRoot(["session", "overlay", "open", "revdiff", "--block", "--pane", "right"]));

        CanonicalJson.AssertEqual(
            new ControlRequest
            {
                Cmd = WireCommand.SessionOverlayResult, Target = "9f3c", Args = new ControlArgs { Pane = "right" },
            },
            open.ResultRequest("9f3c"));
    }

    [Fact]
    public void TheBlockPollWithoutAPaneReadsTheSessionSlot()
    {
        var open = Assert.IsType<SessionCommands.Overlay.Open>(
            Agtermctl.ParseAsRoot(["session", "overlay", "open", "revdiff", "--block"]));

        CanonicalJson.AssertEqual(
            new ControlRequest { Cmd = WireCommand.SessionOverlayResult, Target = "9f3c" },
            open.ResultRequest("9f3c"));
    }
}
