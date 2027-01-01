using System.Text;
using System.Text.Json;
using AgTerm.Core.Protocol;

namespace AgTerm.Core.Tests.Protocol;

// A page's message turned into the socket's request (upstream HtmlBridgeTests, 8cfd0a54 and c63e5158). The
// port has no zmx commands and no overlay jobs, so the refused commands are not here.
public class HtmlBridgeTests
{
    private static readonly Guid Session = Guid.NewGuid();
    private static readonly HtmlBridgePage Page = new("W1", Session);
    private static readonly string SessionId = Session.ToString("D").ToUpperInvariant();

    private static HtmlBridgeResult Build(string json) => HtmlBridge.Request(Encoding.UTF8.GetBytes(json), Page);

    private static ControlRequest Request(string json) =>
        Build(json).Request ?? throw new Xunit.Sdk.XunitException("refused: " + Build(json).Error);

    [Fact]
    public void A_message_decodes_into_the_socket_request()
    {
        var built = Request("""{"cmd":"theme.set","args":{"name":"Dracula"}}""");
        Assert.Equal(Command.ThemeSet, built.Cmd);
        Assert.Equal("Dracula", built.Args?.Name);
    }

    [Fact]
    public void An_unknown_command_or_wrong_type_gets_the_sockets_error_text()
    {
        var unknown = Build("""{"cmd":"session.nope"}""");
        var wrongType = Build("""{"cmd":"session.overlay.resize","args":{"sizePercent":"big"}}""");
        foreach (var result in new[] { unknown, wrongType })
        {
            Assert.Null(result.Request);
            Assert.StartsWith("invalid request: ", result.Error);
        }
        var socketError = Assert.Throws<JsonException>(() => ControlJson.Deserialize<ControlRequest>("""{"cmd":"session.nope"}"""));
        Assert.Equal(ControlWire.InvalidRequestMessage(socketError), unknown.Error);
    }

    [Theory]
    [InlineData("""{"cmd":"session.rename","args":{"name":"build"}}""")]
    [InlineData("""{"cmd":"session.status","args":{"status":"completed"}}""")]
    public void An_untargeted_session_command_acts_on_the_pages_own_session(string json)
    {
        var built = Request(json);
        Assert.Equal(SessionId, built.Target);
        Assert.Null(built.Args?.Window);
    }

    [Fact]
    public void The_pane_is_filled_only_for_the_pages_own_overlay_commands()
    {
        var panePage = new HtmlBridgePage("W1", Session, AgTerm.Core.Model.OverlayPane.Right);
        ControlRequest FromPane(string json) => HtmlBridge.Request(Encoding.UTF8.GetBytes(json), panePage).Request!;
        foreach (var cmd in new[] { "session.overlay.close", "session.overlay.reload", "session.overlay.navigate",
                                    "session.overlay.submit", "session.overlay.hide", "session.overlay.show",
                                    "session.overlay.toggle", "session.overlay.resize" })
        {
            var built = FromPane($$"""{"cmd":"{{cmd}}"}""");
            Assert.Equal(SessionId, built.Target);
            Assert.Equal("right", built.Args?.Pane);
        }
        Assert.Null(FromPane("""{"cmd":"session.rename","args":{"name":"x"}}""").Args?.Pane);
        Assert.Null(FromPane("""{"cmd":"session.overlay.close","target":"9C41"}""").Args?.Pane);
        Assert.Null(FromPane("""{"cmd":"session.overlay.close","args":{"window":"W2"}}""").Args?.Pane);
        Assert.Null(Request("""{"cmd":"session.overlay.close"}""").Args?.Pane);
    }

    [Fact]
    public void Explicit_targets_windows_and_batches_are_kept_as_given()
    {
        Assert.Equal("active", Request("""{"cmd":"session.rename","target":"active","args":{"name":"x"}}""").Target);
        var other = Request("""{"cmd":"session.select","target":"9C41"}""");
        Assert.Equal("9C41", other.Target);
        Assert.Null(other.Args?.Window);
        var batch = Request("""{"cmd":"session.close","args":{"targets":["A","B"]}}""");
        Assert.Null(batch.Target);
        Assert.Equal(["A", "B"], batch.Args?.Targets);
    }

    [Fact]
    public void Checked_close_does_not_default_to_the_pages_session()
    {
        var built = Request("""{"cmd":"session.close.checked","args":{"expectCompanions":[]}}""");

        Assert.Null(built.Target);
    }

    [Fact]
    public void An_explicit_window_gets_no_page_session()
    {
        var rename = Request("""{"cmd":"session.rename","args":{"name":"x","window":"W2"}}""");
        Assert.Null(rename.Target);
        Assert.Equal("W2", rename.Args?.Window);
        Assert.Null(Request("""{"cmd":"session.overlay.close","args":{"window":"W2"}}""").Target);
    }

    [Fact]
    public void The_window_is_filled_only_when_nothing_else_addresses_the_request()
    {
        Assert.Equal("W1", Request("""{"cmd":"tree"}""").Args?.Window);
        var go = Request("""{"cmd":"session.go","args":{"to":"next"}}""");
        Assert.Equal("W1", go.Args?.Window);
        Assert.Null(go.Target);
        Assert.Null(Request("""{"cmd":"workspace.select","target":"WS"}""").Args);
    }

    [Theory]
    [InlineData("hooks.reload")]
    [InlineData("hooks.list")]
    [InlineData("browser.clear")]
    [InlineData("browser.links")]
    public void A_command_refusing_any_window_gets_none(string cmd)
    {
        var built = Request($$"""{"cmd":"{{cmd}}"}""");
        Assert.Null(built.Target);
        Assert.Null(built.Args);
    }

    [Theory]
    [InlineData("window.close")]
    [InlineData("window.select")]
    [InlineData("window.rename")]
    [InlineData("window.delete")]
    [InlineData("window.resize")]
    [InlineData("window.move")]
    [InlineData("window.zoom")]
    [InlineData("window.fullscreen")]
    [InlineData("window.minimize")]
    public void An_untargeted_window_command_acts_on_the_pages_window(string cmd)
    {
        Assert.Equal("W1", Request($$"""{"cmd":"{{cmd}}"}""").Target);
        Assert.Equal("W2", Request($$"""{"cmd":"{{cmd}}","target":"W2"}""").Target);
    }

    [Theory]
    [InlineData("font.inc")]
    [InlineData("font.dec")]
    [InlineData("font.reset")]
    [InlineData("notify")]
    public void An_untargeted_font_or_notify_command_acts_on_the_pages_session(string cmd)
    {
        var built = Request($$"""{"cmd":"{{cmd}}"}""");
        Assert.Equal(SessionId, built.Target);
        Assert.Null(built.Args?.Window);
    }

    [Fact]
    public void An_untargeted_keymap_run_acts_on_the_pages_session()
    {
        var built = Request("""{"cmd":"keymap.run","args":{"name":"Deploy"}}""");
        Assert.Equal(SessionId, built.Target);
        Assert.Null(built.Args?.Window);
        Assert.Equal("other", Request("""{"cmd":"keymap.run","target":"other","args":{"name":"Deploy"}}""").Target);
    }

    [Fact]
    public void A_terminal_ask_goes_to_the_pages_session_and_a_gui_ask_to_its_window()
    {
        Assert.Equal(SessionId, Request("""{"cmd":"ask.open","args":{"title":"t"}}""").Target);
        var gui = Request("""{"cmd":"ask.open","args":{"title":"t","style":"gui"}}""");
        Assert.Null(gui.Target);
        Assert.Equal("W1", gui.Args?.Window);
    }

    [Fact]
    public void A_dashboard_keeps_its_ids_and_lands_in_the_pages_window()
    {
        var dashboard = Request("""{"cmd":"dashboard","args":{"targets":["A","B"]}}""");
        Assert.Equal(["A", "B"], dashboard.Args?.Targets);
        Assert.Equal("W1", dashboard.Args?.Window);
        Assert.Equal("W2", Request("""{"cmd":"dashboard","args":{"targets":["A"],"window":"W2"}}""").Args?.Window);
    }

    [Theory]
    [InlineData("session.overlay.close")]
    [InlineData("session.overlay.reload")]
    [InlineData("session.overlay.navigate")]
    [InlineData("session.overlay.submit")]
    public void The_pages_own_overlay_commands_act_on_its_session(string cmd)
    {
        var built = Request($$"""{"cmd":"{{cmd}}"}""");
        Assert.Equal(SessionId, built.Target);
        Assert.Null(built.Args?.Pane);
    }

    [Fact]
    public void Reload_is_current_only_when_current_was_omitted()
    {
        Assert.True(Request("""{"cmd":"session.overlay.reload"}""").Args?.Current);
        Assert.False(Request("""{"cmd":"session.overlay.reload","args":{"current":false}}""").Args?.Current);
    }

    [Fact]
    public void A_page_with_no_window_leaves_the_window_unset()
    {
        var built = HtmlBridge.Request("""{"cmd":"tree"}"""u8.ToArray(), new HtmlBridgePage(null, Session)).Request;
        Assert.NotNull(built);
        Assert.Null(built.Args);
    }
}
