using AgTerm.ControlServer;
using AgTerm.Core.Protocol;

namespace AgTerm.Cli;

/// <summary>Sends a request that creates a companion (upstream runCompanionRequest and companionSend, ae558e69).</summary>
internal static class CompanionRequest
{
    public static int Run(CliEnvironment env, IConnectionOptions options, ControlRequest request)
    {
        var reply = env.Send(options.PipeName(env.GetEnv), request);
        if (SaidTooOld(env, options, request, reply)) return 1;
        ClientOutput.PrintResponse(env, reply, options.Json, echoId: true);
        return reply.Response.Ok ? 0 : 1;
    }

    /// <summary>An app from before companions refuses the command by name, so that answer is
    /// replaced with one that says what to do about it.</summary>
    public static bool SaidTooOld(CliEnvironment env, IConnectionOptions options, ControlRequest request, ControlReply reply)
    {
        if (options.Json || !reply.Response.RefusesUnknown(request.Cmd)) return false;
        env.Error.WriteLine("error: the running app is too old for companions");
        return true;
    }
}
