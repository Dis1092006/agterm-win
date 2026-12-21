using AgTerm.Core.Model;
using AgTerm.Core.Protocol;
using AgTerm.Core.Tests.TestSupport;

namespace AgTerm.Core.Tests.Ported;

/// <summary>The --pane selector of session.overlay.open/.close/.result/.resize (upstream 4b161c90, #343;
/// ControlDispatcher+Overlay.swift at c63e5158).</summary>
public class ControlDispatcherPaneOverlayTests
{
    private readonly MockControlActions _actions = new();
    private readonly ControlDispatcher _dispatcher;

    public ControlDispatcherPaneOverlayTests() => _dispatcher = new ControlDispatcher(_actions);

    private Task<ControlResponse?> Dispatch(Command cmd, ControlArgs? args) =>
        _dispatcher.Dispatch(new ControlRequest { Cmd = cmd, Target = "session", Args = args });

    private async Task ExpectRejected(Command cmd, ControlArgs args, string error)
    {
        var response = await Dispatch(cmd, args);
        Assert.Equal(CanonicalJson.Of(new ControlResponse { Ok = false, Error = error }), CanonicalJson.Of(response!));
        Assert.Empty(_actions.Calls);
    }

    [Theory]
    [InlineData("left", OverlayPane.Left)]
    [InlineData("primary", OverlayPane.Left)]
    [InlineData("right", OverlayPane.Right)]
    [InlineData("split", OverlayPane.Right)]
    public async Task OpenCarriesThePane(string raw, OverlayPane pane)
    {
        await Dispatch(Command.SessionOverlayOpen, new ControlArgs { Command = "htop", Pane = raw, Window = "w" });

        var call = Assert.IsType<MockControlActions.Call.OverlayOpen>(Assert.Single(_actions.Calls));
        Assert.Equal(pane, call.Options.Pane);
        Assert.Equal("w", call.Window);
    }

    [Fact]
    public async Task OpenWithoutAPaneKeepsTheSessionSlot()
    {
        await Dispatch(Command.SessionOverlayOpen, new ControlArgs { Command = "htop" });

        var call = Assert.IsType<MockControlActions.Call.OverlayOpen>(Assert.Single(_actions.Calls));
        Assert.Null(call.Options.Pane);
    }

    [Theory]
    [InlineData("scratch")]
    [InlineData("middle")]
    public Task OpenRejectsAnInvalidPane(string pane) =>
        ExpectRejected(Command.SessionOverlayOpen, new ControlArgs { Command = "htop", Pane = pane },
            "session.overlay: --pane must be left or right");

    [Fact]
    public Task OpenRefusesAPaneWithASizePercent() =>
        ExpectRejected(Command.SessionOverlayOpen, new ControlArgs { Command = "htop", Pane = "left", SizePercent = 50 },
            "session.overlay.open: --pane is mutually exclusive with --size-percent");

    [Fact]
    public Task OpenRefusesAPaneWithPoints() =>
        ExpectRejected(Command.SessionOverlayOpen, new ControlArgs { Command = "htop", Pane = "left", Width = 300 },
            "session.overlay.open: --pane is mutually exclusive with --width/--height");

    [Fact]
    public Task TheColorErrorComesBeforeThePane() =>
        ExpectRejected(Command.SessionOverlayOpen, new ControlArgs { Command = "htop", Pane = "middle", Color = "red" },
            "invalid color: red (#rrggbb)");

    [Fact]
    public Task TheInvalidPaneComesBeforeTheSizeConflict() =>
        ExpectRejected(Command.SessionOverlayOpen, new ControlArgs { Command = "htop", Pane = "middle", SizePercent = 50 },
            "session.overlay: --pane must be left or right");

    [Fact]
    public Task TheSizeConflictComesBeforeTheRange() =>
        ExpectRejected(Command.SessionOverlayOpen, new ControlArgs { Command = "htop", Pane = "left", SizePercent = 500 },
            "session.overlay.open: --pane is mutually exclusive with --size-percent");

    [Theory]
    [InlineData("left", OverlayPane.Left)]
    [InlineData(null, null)]
    public async Task CloseCarriesThePane(string? raw, OverlayPane? pane)
    {
        await Dispatch(Command.SessionOverlayClose, new ControlArgs { Pane = raw, Window = "w" });

        Assert.Equal(new MockControlActions.Call[] { new MockControlActions.Call.OverlayClose("session", "w", pane) },
            _actions.Calls);
    }

    [Fact]
    public Task CloseRejectsAnInvalidPane() =>
        ExpectRejected(Command.SessionOverlayClose, new ControlArgs { Pane = "scratch" },
            "session.overlay: --pane must be left or right");

    [Theory]
    [InlineData("right", OverlayPane.Right)]
    [InlineData(null, null)]
    public async Task ResultCarriesThePane(string? raw, OverlayPane? pane)
    {
        await Dispatch(Command.SessionOverlayResult, new ControlArgs { Pane = raw });

        Assert.Equal(new MockControlActions.Call[] { new MockControlActions.Call.OverlayResult("session", null, pane) },
            _actions.Calls);
    }

    [Fact]
    public Task ResultRejectsAnInvalidPane() =>
        ExpectRejected(Command.SessionOverlayResult, new ControlArgs { Pane = "middle" },
            "session.overlay: --pane must be left or right");

    [Theory]
    [InlineData("left")]
    [InlineData("middle")]
    public Task ResizeRefusesAnyPane(string pane) =>
        ExpectRejected(Command.SessionOverlayResize, new ControlArgs { Pane = pane, SizePercent = 50 },
            "session.overlay.resize: --pane is not supported (pane overlays are always full)");

    [Fact]
    public Task ResizeRefusesThePaneBeforeTheMissingSize() =>
        ExpectRejected(Command.SessionOverlayResize, new ControlArgs { Pane = "left" },
            "session.overlay.resize: --pane is not supported (pane overlays are always full)");
}
