using AgTerm.ControlServer;
using AgTerm.Core.Protocol;

namespace AgTerm.Cli;

/// <summary>Sends a companion request, naming an app that predates its command (upstream
/// runCompanionRequest and companionSend, ae558e69).</summary>
internal static class CompanionRequest
{
    private const string Companions = "the running app is too old for companions";

    public static int Run(CliEnvironment env, IConnectionOptions options, ControlRequest request,
        bool echoId = true, string tooOld = Companions)
    {
        var reply = env.Send(options.PipeName(env.GetEnv), request);
        if (SaidTooOld(env, options, request, reply, tooOld)) return 1;
        ClientOutput.PrintResponse(env, reply, options.Json, echoId);
        return reply.Response.Ok ? 0 : 1;
    }

    /// <summary>An app from before companions refuses the command by name, so that answer is
    /// replaced with one that says what to do about it.</summary>
    public static bool SaidTooOld(CliEnvironment env, IConnectionOptions options, ControlRequest request, ControlReply reply,
        string tooOld = Companions)
    {
        if (options.Json || !reply.Response.RefusesUnknown(request.Cmd)) return false;
        env.Error.WriteLine($"error: {tooOld}");
        return true;
    }
}
