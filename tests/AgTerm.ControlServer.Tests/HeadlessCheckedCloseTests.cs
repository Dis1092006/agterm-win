using AgTerm.ControlServer;
using AgTerm.Core.Protocol;
using Xunit;

namespace AgTerm.ControlServer.Tests;

/// <summary>session.close.checked (umputun/agterm 1ac04762) over a real named pipe.</summary>
public sealed class HeadlessCheckedCloseTests : IDisposable
{
    private readonly string _stateDir;
    private readonly HeadlessHost _host;
    private readonly ControlPipeClient _client;

    public HeadlessCheckedCloseTests()
    {
        _stateDir = Path.Combine(Path.GetTempPath(), "agterm-headless-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_stateDir);
        _host = new HeadlessHost(new HeadlessHostOptions
        {
            StateDir = _stateDir,
            ConfigDir = _stateDir,
            PipeName = "agterm-test-" + Guid.NewGuid().ToString("N"),
        });
        _host.Start();
        _client = new ControlPipeClient(_host.PipeName);
    }

    public void Dispose()
    {
        _host.Dispose();
        try
        {
            Directory.Delete(_stateDir, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private ControlResponse Send(ControlRequest request) => _client.Send(request);

    private string Window => Send(new ControlRequest { Cmd = Command.WindowList }).Result!.Windows![0].Id;

    private string NewSession() => Send(new ControlRequest { Cmd = Command.SessionNew }).Result!.Id!;

    private IEnumerable<string> SessionIds() => Send(new ControlRequest { Cmd = Command.Tree })
        .Result!.Tree!.Workspaces.SelectMany(w => w.Sessions).Select(s => s.Id);

    private ControlResponse CheckedClose(string target, string window, params string[] companions) =>
        Send(new ControlRequest
        {
            Cmd = Command.SessionCloseChecked, Target = target,
            Args = new ControlArgs { Window = window, ExpectCompanions = companions },
        });

    [Fact]
    public void RefusesACompanionAddedAfterTheTreeWasReadAndClosesTheExactGroup()
    {
        var target = NewSession();
        var companion = Send(new ControlRequest { Cmd = Command.SessionCompanionNew, Target = target }).Result!.Id!;

        var stale = CheckedClose(target, Window);

        Assert.False(stale.Ok);
        Assert.Equal("session companions changed; read tree before retrying", stale.Error);
        Assert.Contains(target, SessionIds());
        Assert.Contains(companion, SessionIds());

        var exact = CheckedClose(target.ToLowerInvariant(), Window, companion);

        Assert.True(exact.Ok, exact.Error);
        Assert.Equal(target, exact.Result!.Id);
        Assert.Equal(2, exact.Result.Affected);
        Assert.Equal([target, companion], exact.Result.Closed);
        Assert.DoesNotContain(target, SessionIds());
        Assert.DoesNotContain(companion, SessionIds());
        var recent = Send(new ControlRequest { Cmd = Command.RecentList }).Result!.Recent!;
        Assert.Equal(exact.Result.RecentId, recent[0].Id);
    }

    [Fact]
    public void RefusesAnUnknownWindowOrSession()
    {
        var target = NewSession();
        var other = Guid.NewGuid().ToString("D").ToUpperInvariant();

        Assert.Equal($"no such window: {other}", CheckedClose(target, other).Error);
        Assert.Equal($"no such session: {other}", CheckedClose(other, Window).Error);
        Assert.Contains(target, SessionIds());
    }
}
