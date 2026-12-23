using AgTerm.ControlServer;
using AgTerm.Core.Model;
using AgTerm.Core.Protocol;
using WireCommand = AgTerm.Core.Protocol.Command;

namespace AgTerm.Cli;

/// <summary>
/// The page side of `session overlay open --html --block` and `result --page` (upstream HtmlPageRunner,
/// 8cfd0a54). It polls by the page id the open reply names, never by session, so a page reopened in the
/// same slot cannot answer for this one.
/// </summary>
internal static class HtmlPageRunner
{
    public static int Block(CliEnvironment env, IConnectionOptions options, ControlRequest open)
    {
        var pipe = options.PipeName(env.GetEnv);
        var opened = env.Send(pipe, open);
        if (open.Cmd == WireCommand.SessionCompanionPage && CompanionRequest.SaidTooOld(env, options, open, opened)) return 1;
        if (!opened.Response.Ok) return Fail(env, opened, options.Json);
        if (opened.Response.Result?.PageId is not { } pageId)
        {
            env.Error.WriteLine($"error: {open.Cmd.ToWire()} result missing pageID");
            return 1;
        }
        for (var pendingPolls = 0; ; pendingPolls++)
        {
            var polled = Poll(env, options, pipe, pageId, out var exit);
            if (polled is null) return exit;
            if (polled.Value.Outcome.Outcome != HtmlPageOutcomeState.Pending) return Finish(env, options, polled.Value);
            env.Sleep(ModalRunner.PollDelay(pendingPolls));
        }
    }

    public static int Read(CliEnvironment env, IConnectionOptions options, string pageId)
    {
        var polled = Poll(env, options, options.PipeName(env.GetEnv), pageId, out var exit);
        return polled is null ? exit : Finish(env, options, polled.Value);
    }

    public static int ExitCode(HtmlPageOutcomeState outcome) => outcome switch
    {
        HtmlPageOutcomeState.Submitted => 0,
        HtmlPageOutcomeState.Dismissed => 2,
        _ => 1,
    };

    private static (ControlReply Reply, ControlHtmlPageOutcome Outcome)? Poll(
        CliEnvironment env, IConnectionOptions options, string pipe, string pageId, out int exit)
    {
        exit = 1;
        var reply = env.Send(pipe, new ControlRequest
        {
            Cmd = WireCommand.SessionOverlayResult,
            Args = new ControlArgs { Page = pageId },
        });
        if (!reply.Response.Ok)
        {
            Fail(env, reply, options.Json);
            return null;
        }
        if (reply.Response.Result?.PageOutcome is not { } outcome)
        {
            env.Error.WriteLine("error: session.overlay.result missing the page outcome");
            return null;
        }
        return (reply, outcome);
    }

    private static int Finish(CliEnvironment env, IConnectionOptions options, (ControlReply Reply, ControlHtmlPageOutcome Outcome) polled)
    {
        env.Out.WriteLine(options.Json ? polled.Reply.Line : ControlJson.Serialize(polled.Outcome));
        return ExitCode(polled.Outcome.Outcome);
    }

    private static int Fail(CliEnvironment env, ControlReply reply, bool json)
    {
        ClientOutput.PrintResponse(env, reply, json);
        return 1;
    }
}
