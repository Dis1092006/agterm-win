using AgTerm.Core.Model;
using AgTerm.Core.Protocol;

namespace AgTerm.Core.Tests.Ported;

/// <summary>Ported from agtermCore ControlDispatcherSessionCloseTests.swift (umputun/agterm 1ac04762). The
/// catalog operation arguments and the remote refusal are left out: the port has neither.</summary>
public class ControlDispatcherSessionCloseTests
{
    private static readonly string Id = "11111111-AAAA-4BBB-8CCC-000000000001";
    private static readonly string Window = "22222222-AAAA-4BBB-8CCC-000000000002";
    private static readonly string Companion = "33333333-AAAA-4BBB-8CCC-000000000003";

    private static async Task<(ControlResponse? Response, List<MockControlActions.Call> Calls)> Dispatch(
        string? target, ControlArgs? args, CheckedSessionClose? answer = null)
    {
        var actions = new MockControlActions();
        if (answer is not null) actions.NextCheckedClose = answer;
        var response = await new ControlDispatcher(actions).Dispatch(
            new ControlRequest { Cmd = Command.SessionCloseChecked, Target = target, Args = args });
        return (response, actions.Calls);
    }

    private static ControlArgs Valid(params string[] companions) =>
        new() { Window = Window, ExpectCompanions = companions };

    public static TheoryData<string?, ControlArgs?, string> Refused => new()
    {
        { null, Valid(), "session.close.checked requires one full target UUID" },
        { "active", Valid(), "session.close.checked requires one full target UUID" },
        { Id[..8], Valid(), "session.close.checked requires one full target UUID" },
        { $" {Id}", Valid(), "session.close.checked requires one full target UUID" },
        { "+" + Id[1..], Valid(), "session.close.checked requires one full target UUID" },
        { Id, null, "session.close.checked requires expectCompanions (use [] for none)" },
        { Id, new ControlArgs { Window = Window }, "session.close.checked requires expectCompanions (use [] for none)" },
        {
            Id, new ControlArgs { Targets = [Id], Window = Window, ExpectCompanions = [] },
            "session.close.checked does not support batch or undoable close"
        },
        {
            Id, new ControlArgs { Window = Window, Undoable = true, ExpectCompanions = [] },
            "session.close.checked does not support batch or undoable close"
        },
        { Id, new ControlArgs { ExpectCompanions = [] }, "session.close.checked requires a full UUID for --window" },
        {
            Id, new ControlArgs { Window = "active", ExpectCompanions = [] },
            "session.close.checked requires a full UUID for --window"
        },
        { Id, Valid("not-a-uuid"), "session.close.checked requires full UUIDs in expectCompanions" },
        { Id, Valid(Companion, "active"), "session.close.checked requires full UUIDs in expectCompanions" },
    };

    [Theory]
    [MemberData(nameof(Refused))]
    public async Task CheckedCloseRefusesAMalformedRequestBeforeAnyAction(string? target, ControlArgs? args, string error)
    {
        var (response, calls) = await Dispatch(target, args);

        Assert.False(response!.Ok);
        Assert.Equal(error, response.Error);
        Assert.Empty(calls);
    }

    [Fact]
    public async Task CheckedCloseRoutesParsedIds()
    {
        var (_, calls) = await Dispatch(Id.ToLowerInvariant(), Valid(Companion.ToLowerInvariant(), Companion));

        var call = Assert.IsType<MockControlActions.Call.SessionCloseChecked>(Assert.Single(calls));
        Assert.Equal(Guid.Parse(Id), call.Target);
        Assert.Equal(Guid.Parse(Window), call.Window);
        Assert.Equal([Guid.Parse(Companion)], call.ExpectCompanions);
    }

    [Fact]
    public async Task CheckedCloseAnswersTheClosedGroupAndItsRecentEntry()
    {
        var recent = Guid.Parse("44444444-AAAA-4BBB-8CCC-000000000004");

        var (response, _) = await Dispatch(Id, Valid(Companion),
            new CheckedSessionClose([Guid.Parse(Id), Guid.Parse(Companion)], recent));

        Assert.True(response!.Ok, response.Error);
        Assert.Equal(Id, response.Result!.Id);
        Assert.Equal(2, response.Result.Affected);
        Assert.Equal([Id, Companion], response.Result.Closed);
        Assert.Equal(recent.ToString("D").ToUpperInvariant(), response.Result.RecentId);
    }

    [Fact]
    public async Task CheckedCloseOfALoneSessionKeepsTheBareReceipt()
    {
        var (response, _) = await Dispatch(Id, Valid(), new CheckedSessionClose([Guid.Parse(Id)], null));

        Assert.Equal(
            $$$"""{"ok":true,"result":{"id":"{{{Id}}}","closed":["{{{Id}}}"]}}""",
            ControlJson.Serialize(response!));
    }

    [Theory]
    [InlineData(CheckedCloseRefusal.MissingSession, "no such session: 11111111-AAAA-4BBB-8CCC-000000000001")]
    [InlineData(CheckedCloseRefusal.AmbiguousSession, "a session or companion UUID is duplicated in the selected window")]
    [InlineData(CheckedCloseRefusal.WindowNotFound, "no such window: 22222222-AAAA-4BBB-8CCC-000000000002")]
    [InlineData(CheckedCloseRefusal.CompanionsChanged, "session companions changed; read tree before retrying")]
    [InlineData(CheckedCloseRefusal.ParkedCompanions, "session group has companions pending undo")]
    public async Task CheckedCloseWordsEachRefusal(CheckedCloseRefusal refusal, string error)
    {
        var (response, _) = await Dispatch(Id, Valid(), CheckedSessionClose.Refused(refusal));

        Assert.False(response!.Ok);
        Assert.Equal(error, response.Error);
        Assert.Null(response.Result);
    }
}
