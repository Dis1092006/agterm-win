using AgTerm.Cli;
using AgTerm.Cli.Tests.TestSupport;
using AgTerm.Core.Protocol;
using Xunit;
using WireCommand = AgTerm.Core.Protocol.Command;

namespace AgTerm.Cli.Tests;

// session overlay copy and text (parity/adopted.json, upstream 85a07bbf SessionCommands.swift)
[Collection(ConsoleCollection.Name)]
public class OverlayReadCommandsTests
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

    // the rendered `--help`, with its line wrapping collapsed
    private static string Help(params string[] path)
    {
        var writer = new StringWriter();
        var original = Console.Out;
        Console.SetOut(writer);
        try
        {
            Agtermctl.Run([.. path, "--help"]);
        }
        finally
        {
            Console.SetOut(original);
        }
        return string.Join(' ', writer.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    [Fact]
    public void CopySendsNoArgsWithoutAPane()
    {
        CanonicalJson.AssertEqual(
            new ControlRequest { Cmd = WireCommand.SessionOverlayCopy, Target = "s" },
            Request("session", "overlay", "copy", "--target", "s"));
        CanonicalJson.AssertEqual(
            new ControlRequest
            {
                Cmd = WireCommand.SessionOverlayCopy, Target = "active",
                Args = new ControlArgs { Pane = "right", Window = "w" },
            },
            Request("session", "overlay", "copy", "--pane", "right", "--window", "w"));
        Assert.Equal("--pane must be left or right", ValidationMessage("session", "overlay", "copy", "--pane", "scratch"));
    }

    [Fact]
    public void TextSendsAllOnlyWhenSetAndTheLinesAndPane()
    {
        CanonicalJson.AssertEqual(
            new ControlRequest { Cmd = WireCommand.SessionOverlayText, Target = "s", Args = new ControlArgs() },
            Request("session", "overlay", "text", "--target", "s"));
        CanonicalJson.AssertEqual(
            new ControlRequest
            {
                Cmd = WireCommand.SessionOverlayText, Target = "s",
                Args = new ControlArgs { All = true, Pane = "left" },
            },
            Request("session", "overlay", "text", "--all", "--pane", "left", "--target", "s"));
        CanonicalJson.AssertEqual(
            new ControlRequest
            {
                Cmd = WireCommand.SessionOverlayText, Target = "s",
                Args = new ControlArgs { Lines = 5 },
            },
            Request("session", "overlay", "text", "--lines", "5", "--target", "s"));
    }

    [Theory]
    [InlineData("use either --all or --lines, not both", "--all", "--lines", "3", "--pane", "scratch")]
    [InlineData("--lines must be greater than 0", "--lines", "0", "--pane", "scratch")]
    [InlineData("--pane must be left or right", "--pane", "scratch")]
    public void TextValidatesTheExtentBeforeThePane(string message, params string[] flags)
    {
        Assert.Equal(message, ValidationMessage(["session", "overlay", "text", .. flags]));
    }

    [Fact]
    public void HelpStatesWhatEachCommandReads()
    {
        var copy = Help("session", "overlay", "copy");
        Assert.Contains("Print the selection made INSIDE the overlay (session copy reads the pane underneath).", copy, StringComparison.Ordinal);
        Assert.Contains("Read that split pane's overlay (primary/left/top or split/right/bottom); omit for the session-wide overlay.", copy, StringComparison.Ordinal);
        var text = Help("session", "overlay", "text");
        Assert.Contains("Print the overlay's terminal buffer as plain text (a TUI's drawn screen, wrapped as rendered).", text, StringComparison.Ordinal);
        Assert.Contains("Read the full screen + scrollback instead of just the visible screen.", text, StringComparison.Ordinal);
        Assert.Contains("Keep only the last N lines of the full buffer.", text, StringComparison.Ordinal);
        Assert.Contains("Open, read, resize, or close an ephemeral overlay terminal on a session.", Help("session", "overlay"), StringComparison.Ordinal);
    }

    [Fact]
    public void OverlayHelpListsCopyAndTextAfterSubmit()
    {
        var help = Help("session", "overlay");
        help = help[help.IndexOf("Commands:", StringComparison.Ordinal)..];
        var order = new[] { "result", "submit", "copy", "text" }
            .Select(verb => help.IndexOf($" {verb} ", StringComparison.Ordinal)).ToList();
        Assert.DoesNotContain(-1, order);
        Assert.Equal(order.OrderBy(i => i), order);
    }
}
