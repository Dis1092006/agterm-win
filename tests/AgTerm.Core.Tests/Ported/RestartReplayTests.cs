using AgTerm.Core.Model;
using AgTerm.Core.Protocol;

namespace AgTerm.Core.Tests.Ported;

/// <summary>Port of RestartReplayTests.swift. The port has no session daemon, so the
/// cases about it are left out.</summary>
public class RestartReplayTests
{
    private const string Tool = @"C:\bin\tool.exe";

    private static RestartReplay.Outcome Resolve(PaneForeground? foreground, params string[] directories) =>
        RestartReplay.Resolve(foreground, RestoreDenylist.Parse("tmux"), directories.Contains);

    private static PaneForeground Program(string[] argv, string? directory = @"C:\work") => new(argv, false, Tool, directory);

    public static TheoryData<string[]> Programs => new()
    {
        new[] { "ping", "-t", "localhost" },
        new[] { "node", @"C:\Program Files\cld.js", "--resume", "an id with spaces" },
        new[] { "pwsh", "-c", "sleep 600; echo 'done'" },
        new[] { "tool", "" },
    };

    [Theory]
    [MemberData(nameof(Programs))]
    public void AReadableProgramReplaysItsExactArgvInItsOwnDirectory(string[] argv)
    {
        var outcome = Resolve(Program(argv), @"C:\work");

        Assert.Null(outcome.Refusal);
        Assert.Equal(argv, outcome.Launch!.Argv);
        Assert.Equal(@"C:\work", outcome.Launch.WorkingDirectory);
    }

    [Fact]
    public void EveryRefusalSaysNothingChangedAndNamesTheWayOut()
    {
        var room = ControlSessionRestartOptions.MaxCommandBytes - CommandRestore.QuotedLine(["tool", ""]).Length;
        string[] fits = ["tool", new string('a', room)], over = ["tool", new string('a', room + 1)];

        Refused("the pane's foreground program cannot be read", null);
        Refused("the pane's foreground program cannot be read", new PaneForeground(null, false, Tool, @"C:\work"));
        Refused("no replayable foreground program: pwsh holds the pane",
            new PaneForeground([@"C:\ps\pwsh.exe", "-NoLogo"], true, @"C:\ps\pwsh.exe", null));
        Refused("no replayable foreground program: cmd holds the pane", new PaneForeground(["cmd"], true, null, null));
        Refused("tmux is on the restore denylist", Program([@"C:\tools\TMUX.exe", "attach"]));
        Refused("tmux is on the restore denylist", Program(["tmux", "a\nb"]));
        Refused("the foreground program's arguments cannot be replayed", Program(["tool", "a\nb"]));
        Refused("the foreground program's command line is too long to replay (max 4096 bytes)", Program(over));
        Refused("the foreground program's working directory is unavailable", Program(["tool"], null));
        Refused("the foreground program's working directory is unavailable", Program(["tool"], @"C:\gone"));
        Assert.Equal(fits, Resolve(Program(fits), @"C:\work").Launch!.Argv);

        static void Refused(string reason, PaneForeground? foreground)
        {
            var outcome = Resolve(foreground, @"C:\work");
            Assert.Null(outcome.Launch);
            Assert.Equal(reason + "; pass --command to name the line. nothing was changed", outcome.Refusal);
        }
    }
}
