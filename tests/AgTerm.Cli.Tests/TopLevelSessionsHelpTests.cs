using AgTerm.Cli;
using AgTerm.Cli.Tests.TestSupport;
using AgTerm.Core.Protocol;
using Xunit;

namespace AgTerm.Cli.Tests;

/// <summary>The help names the root target where a command takes it (upstream 078c2829).</summary>
[Collection(ConsoleCollection.Name)]
public class TopLevelSessionsHelpTests
{
    [Fact]
    public void SessionNewNamesTheRootTarget()
    {
        Assert.Contains(
            "Target workspace by id/prefix/active, or 'root' for top-level sessions (defaults to the current one). Excludes --workspace-name.",
            Help("session", "new"), StringComparison.Ordinal);
    }

    [Fact]
    public void SessionMoveNamesTheRootDestination()
    {
        Assert.Contains(
            "Destination workspace id/prefix, or root for the top-level sessions (relocate). Omit with --to or --after/--before.",
            Help("session", "move"), StringComparison.Ordinal);
    }

    [Fact]
    public void WorkspaceFocusAndFlagNameTheRootTarget()
    {
        Assert.Contains(
            $"Mark a workspace in the sidebar focus set ({ControlWorkspaceFocusModes.ValidNamesList}); use --target root for the top-level sessions.",
            Help("workspace", "focus"), StringComparison.Ordinal);
        Assert.Contains(
            "Flag or unflag every session in a workspace (on|off|toggle); use --target root for the top-level sessions.",
            Help("workspace", "flag"), StringComparison.Ordinal);
    }

    // the rendered `--help`, with its line wrapping collapsed
    private static string Help(params string[] path)
    {
        var writer = new StringWriter();
        var original = Console.Out;
        Console.SetOut(writer);
        try
        {
            Agtermctl.Run([.. path, "--help"]);
        }
        finally
        {
            Console.SetOut(original);
        }
        return string.Join(' ', writer.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }
}
