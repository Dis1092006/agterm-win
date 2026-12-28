using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.Principal;
using AgTerm.Core.Protocol;
using Xunit;
using WireCommand = AgTerm.Core.Protocol.Command;

namespace AgTerm.ControlServer.Tests;

// Another process can take the pipe name while the app is not running, or in the gap between two
// connections of the serial accept loop. agtermctl then has to refuse that pipe before it writes the
// request, which can carry the text for session type.
[SupportedOSPlatform("windows")]
public class ControlPipeOwnerTests
{
    private static readonly SecurityIdentifier LocalSystem = new(WellKnownSidType.LocalSystemSid, null);
    private static readonly SecurityIdentifier Administrators = new(WellKnownSidType.BuiltinAdministratorsSid, null);

    private static string TestPipeName() => "agterm-test-" + Guid.NewGuid().ToString("N");

    [Fact]
    public async Task A_pipe_owned_by_another_account_is_refused_before_the_request_is_written()
    {
        var name = TestPipeName();
        var server = new NamedPipeServerStream(name, PipeDirection.InOut, maxNumberOfServerInstances: 1,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        // read while the client runs: the pipe has no buffer, so a write would block until it is read.
        var received = Task.Run(() => ReadUntilClosed(server));
        var client = new ControlPipeClient(name, ownerOf: _ => LocalSystem);

        var error = await Task.Run(() => Assert.Throws<PipeClientException>(
            () => client.Send(new ControlRequest { Cmd = WireCommand.Tree })));

        Assert.Equal($"connect({name}) failed: the pipe is not owned by the current user", error.Message);
        Assert.Equal(PipeConnectFailure.Other, error.ConnectFailure);
        Assert.Equal(0, await received);
    }

    /// <summary>Every byte the client wrote before it closed its end. Closing the server at the end, also
    /// on a timeout, releases a client that wrote and now waits for a reply.</summary>
    private static async Task<int> ReadUntilClosed(NamedPipeServerStream server)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var total = 0;
        try
        {
            await server.WaitForConnectionAsync(timeout.Token);
            var buffer = new byte[4096];
            int read;
            while ((read = await server.ReadAsync(buffer, timeout.Token)) > 0) total += read;
        }
        catch (OperationCanceledException)
        {
            // the client kept the pipe open: what it wrote so far is the answer
        }
        finally
        {
            await server.DisposeAsync();
        }
        return total;
    }

    [Fact]
    public void The_app_pipe_is_owned_by_the_current_user_and_accepted()
    {
        using var server = new ControlPipeServer(TestPipeName(),
            _ => Task.FromResult<ControlResponse?>(new ControlResponse { Ok = true }));
        server.Start();
        SecurityIdentifier? seen = null;
        var client = new ControlPipeClient(server.PipeName, ownerOf: pipe => seen = ControlPipeOwner.Read(pipe));

        Assert.True(client.Send(new ControlRequest { Cmd = WireCommand.Tree }).Ok);
        using var identity = WindowsIdentity.GetCurrent();
        Assert.Equal(identity.Owner, seen);
    }

    // An elevated process owns what it creates as Administrators, a normal one as the user. A normal
    // agtermctl accepts only the user; an elevated one also accepts a normal app's user-owned pipe.
    [Fact]
    public void Trusted_owners_are_the_token_user_and_the_token_default_owner()
    {
        var user = new SecurityIdentifier("S-1-5-21-1-2-3-1001");

        Assert.True(ControlPipeOwner.IsTrusted(user, user, user));
        Assert.True(ControlPipeOwner.IsTrusted(Administrators, user, Administrators));
        Assert.True(ControlPipeOwner.IsTrusted(user, user, Administrators));
        Assert.False(ControlPipeOwner.IsTrusted(LocalSystem, user, user));
        Assert.False(ControlPipeOwner.IsTrusted(Administrators, user, user));
        Assert.False(ControlPipeOwner.IsTrusted(null, user, user));
    }
}
