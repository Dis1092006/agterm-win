using AgTerm.Core.Model;
using AgTerm.Core.Protocol;
using AgTerm.Core.Tests.TestSupport;

namespace AgTerm.Core.Tests.Ported;

/// <summary>
/// Ported 1:1 from agtermCore ControlDispatcherDashboardTests.swift: dispatcher tests for the
/// dashboard --mru open path. They live here rather than in ControlDispatcherTests.cs only because
/// the upstream file was split at its 2000-line test-file cap; they share MockControlActions.
/// </summary>
public class ControlDispatcherDashboardTests
{
    private static ControlResponse Ok(ControlResult? result = null) => new() { Ok = true, Result = result };
    private static ControlResponse Err(string error) => new() { Ok = false, Error = error };

    private static void ExpectResponse(ControlResponse expected, ControlResponse? actual)
        => Assert.Equal(CanonicalJson.Of(expected), CanonicalJson.Of(actual!));

    [Fact]
    public async Task DashboardMruRoutesWithMruTrueAndNoTargets()
    {
        var actions = new MockControlActions();
        var dispatcher = new ControlDispatcher(actions);

        var plain = await dispatcher.Dispatch(new ControlRequest
        {
            Cmd = Command.Dashboard, Args = new ControlArgs { Mru = true },
        });
        var autoSized = await dispatcher.Dispatch(new ControlRequest
        {
            Cmd = Command.Dashboard, Args = new ControlArgs { Window = "win", AutoSize = true, Mru = true },
        });
        var fixedSize = await dispatcher.Dispatch(new ControlRequest
        {
            Cmd = Command.Dashboard, Args = new ControlArgs { FontSize = 12, Mru = true },
        });

        ExpectResponse(Ok(), plain);
        ExpectResponse(Ok(), autoSized);
        ExpectResponse(Ok(), fixedSize);
        Assert.Equal(new MockControlActions.Call[]
        {
            new MockControlActions.Call.Dashboard(Array.Empty<string>(), null, Close: false,
                new DashboardFontMode.Untouched(), Mru: true),
            new MockControlActions.Call.Dashboard(Array.Empty<string>(), "win", Close: false,
                new DashboardFontMode.Auto(), Mru: true),
            new MockControlActions.Call.Dashboard(Array.Empty<string>(), null, Close: false,
                new DashboardFontMode.Fixed(12), Mru: true),
        }, actions.Calls);
    }

    [Fact]
    public async Task DashboardMruRejectsExplicitIdsAndClose()
    {
        var actions = new MockControlActions();
        var dispatcher = new ControlDispatcher(actions);

        var withIds = await dispatcher.Dispatch(new ControlRequest
        {
            Cmd = Command.Dashboard, Args = new ControlArgs { Targets = new[] { "a" }, Mru = true },
        });
        var withClose = await dispatcher.Dispatch(new ControlRequest
        {
            Cmd = Command.Dashboard, Args = new ControlArgs { Close = true, Mru = true },
        });

        ExpectResponse(Err("dashboard --mru cannot be combined with explicit session ids"), withIds);
        ExpectResponse(Err("dashboard --close takes no ids, --mru, or font options"), withClose);
        Assert.Empty(actions.Calls);
    }

    // Pane refs (upstream c63c4bf0, #334; alias list from eb29d556).

    [Fact]
    public async Task PaneRefsPassThroughVerbatim()
    {
        var actions = new MockControlActions();
        var dispatcher = new ControlDispatcher(actions);
        var targets = new[] { "a:left", "b:right", "c", "active:left" };

        var response = await dispatcher.Dispatch(new ControlRequest
        {
            Cmd = Command.Dashboard, Args = new ControlArgs { Targets = targets },
        });

        ExpectResponse(Ok(), response);
        Assert.Equal(new MockControlActions.Call[]
        {
            new MockControlActions.Call.Dashboard(targets, null, Close: false,
                new DashboardFontMode.Untouched(), Mru: false),
        }, actions.Calls);
    }

    [Theory]
    [InlineData("a:lft")]
    [InlineData("a:scratch")]
    [InlineData("a:overlay")]
    [InlineData("a:")]
    [InlineData(":left")]
    [InlineData("surface:9F3CAAAA-0000-0000-0000-000000000001:left")]
    public async Task MalformedPaneRefIsRejected(string target)
    {
        var actions = new MockControlActions();
        var dispatcher = new ControlDispatcher(actions);

        var response = await dispatcher.Dispatch(new ControlRequest
        {
            Cmd = Command.Dashboard, Args = new ControlArgs { Targets = new[] { target } },
        });

        ExpectResponse(Err($"dashboard: invalid session id '{target}' — use <id>, <id>:left, or <id>:right"), response);
        Assert.Empty(actions.Calls);
    }

    [Fact]
    public async Task OneMalformedRefRejectsTheWholeRequest()
    {
        var actions = new MockControlActions();
        var dispatcher = new ControlDispatcher(actions);

        var response = await dispatcher.Dispatch(new ControlRequest
        {
            Cmd = Command.Dashboard, Args = new ControlArgs { Targets = new[] { "a:left", "b:nope" } },
        });

        Assert.False(response!.Ok);
        Assert.Empty(actions.Calls);
    }

    [Fact]
    public async Task CloseStillIgnoresTargetGrammar()
    {
        var actions = new MockControlActions();
        var dispatcher = new ControlDispatcher(actions);

        var response = await dispatcher.Dispatch(new ControlRequest
        {
            Cmd = Command.Dashboard, Args = new ControlArgs { Targets = new[] { "a:nope" }, Close = true },
        });

        ExpectResponse(Err("dashboard --close takes no ids, --mru, or font options"), response);
        Assert.Empty(actions.Calls);
    }
}
