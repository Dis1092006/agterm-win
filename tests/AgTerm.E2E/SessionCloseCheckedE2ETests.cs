using System.Text.Json.Nodes;
using Xunit;

namespace AgTerm.E2E;

/// <summary>session.close.checked over the control pipe (upstream 1ac04762): the raw wire form and agtermctl.</summary>
public class SessionCloseCheckedE2ETests : ControlApiTestCase
{
    [Fact]
    public void A_stale_expectation_closes_nothing_and_the_exact_one_closes_the_group()
    {
        var window = SendOk("""{"cmd":"window.list"}""")["windows"]![0]!["id"]!.GetValue<string>();
        var target = SendOk("""{"cmd":"session.new"}""")["id"]!.GetValue<string>();
        var companion = SendOk($$"""{"cmd":"session.companion.new","target":"{{target}}"}""")["id"]!.GetValue<string>();

        var stale = SendCommand(
            $$$"""{"cmd":"session.close.checked","target":"{{{target}}}","args":{"window":"{{{window}}}","expectCompanions":[]}}""");

        Assert.False(stale["ok"]!.GetValue<bool>());
        Assert.Equal("session companions changed; read tree before retrying", stale["error"]!.GetValue<string>());

        var closed = SendOk(
            $$$"""{"cmd":"session.close.checked","target":"{{{target}}}","args":{"window":"{{{window}}}","expectCompanions":["{{{companion}}}"]}}""");

        Assert.Equal([target, companion], closed["closed"]!.AsArray().Select(id => id!.GetValue<string>()));
    }

    [Fact]
    public void Agtermctl_refuses_an_empty_expectation_for_a_group_and_closes_it_with_the_companion()
    {
        var window = SendOk("""{"cmd":"window.list"}""")["windows"]![0]!["id"]!.GetValue<string>();
        var target = SendOk("""{"cmd":"session.new"}""")["id"]!.GetValue<string>();
        var companion = SendOk($$"""{"cmd":"session.companion.new","target":"{{target}}"}""")["id"]!.GetValue<string>();

        var stale = RunCtl("session", "close", "--window", window, "--target", target, "--expect-companions", "", "--json");

        Assert.Equal(1, stale.Exit);
        Assert.Equal("session companions changed; read tree before retrying",
            JsonNode.Parse(stale.Out)!["error"]!.GetValue<string>());

        var closed = RunCtl("session", "close", "--window", window, "--target", target, "--expect-companions", companion, "--json");

        Assert.Equal(0, closed.Exit);
        var result = JsonNode.Parse(closed.Out)!["result"]!;
        Assert.Equal([target, companion], result["closed"]!.AsArray().Select(id => id!.GetValue<string>()));
        Assert.Equal(2, result["affected"]!.GetValue<int>());
    }
}
