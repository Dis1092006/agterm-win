using AgTerm.Core.Model;
using AgTerm.Core.Protocol;

namespace AgTerm.Core.Tests.Ported;

/// <summary>Port of the session.restart cases of ControlDispatcherSessionMetadataTests.swift.</summary>
public class ControlDispatcherSessionRestartTests
{
    private readonly MockControlActions _actions = new();

    private Task<ControlResponse?> Dispatch(ControlArgs args) => new ControlDispatcher(_actions).Dispatch(
        new ControlRequest { Cmd = Command.SessionRestart, Target = "session", Args = args });

    [Fact]
    public async Task SessionRestartRoutesLinePaneAndTokenToTheHost()
    {
        const string line = "cld \"brief: $HOME/x.md\" && echo done | tee log";
        var receipt = new ControlRestartReceipt { PaneId = "token", OldPid = 11, NewPid = 22 };
        _actions.NextSessionRestartResponse = new ControlResponse
        {
            Ok = true, Result = new ControlResult { Id = "session", Pane = "right", Restart = receipt },
        };

        var response = await Dispatch(new ControlArgs { Command = line, Window = "win", Pane = "split", PaneId = "token" });
        await Dispatch(new ControlArgs { Command = "cld", Pane = "left" });
        await Dispatch(new ControlArgs { PaneId = "token" });

        Assert.Equal(receipt, response?.Result?.Restart);
        Assert.Equal(new MockControlActions.Call[]
        {
            new MockControlActions.Call.SessionRestart("session", "win", new ControlSessionRestartOptions(line, StatusPane.Right, "token")),
            new MockControlActions.Call.SessionRestart("session", null, new ControlSessionRestartOptions("cld", StatusPane.Left)),
            new MockControlActions.Call.SessionRestart("session", null, new ControlSessionRestartOptions(null, PaneId: "token")),
        }, _actions.Calls);
    }

    public static TheoryData<string?, string?, string?, string> Rejected => new()
    {
        { "", null, "token", "session.restart takes a non-empty command, or none to replay" },
        { "   ", null, "token", "session.restart takes a non-empty command, or none to replay" },
        { "a\nb", null, "token", "command must not contain control characters" },
        { "cld", "middle", null, "--pane must be left, right, or scratch" },
        { "cld", "scratch", null, "session.restart does not address the scratch pane" },
        { "cld", null, null, "session.restart requires --pane-id or --pane" },
        { "cld", null, "", "session.restart requires --pane-id or --pane" },
        { new string('a', 4097), null, "token", "command too long (max 4096 bytes)" },
    };

    [Theory]
    [MemberData(nameof(Rejected))]
    public async Task SessionRestartRejectsBeforeTheHost(string? command, string? pane, string? paneId, string error)
    {
        var response = await Dispatch(new ControlArgs { Command = command, Pane = pane, PaneId = paneId });

        Assert.Equal((false, error), (response!.Ok, response.Error));
        Assert.Empty(_actions.Calls);
    }
}
