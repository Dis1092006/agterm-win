using System.Diagnostics;
using AgTerm.TestInfrastructure;

namespace AgTerm.Core.Tests.TestSupport;

public class TestTempDirectoryTests
{
    [Fact]
    public void ATestRunHasItsOwnTempDirectory()
    {
        var temp = Path.TrimEndingDirectorySeparator(Path.GetTempPath());

        Assert.Equal($"agterm-run-{Environment.ProcessId}", Path.GetFileName(temp));
        Assert.True(Directory.Exists(temp));
    }

    [Fact]
    public void ASweepRemovesOnlyTheDirectoriesOfEndedRuns()
    {
        var parent = Directory.CreateTempSubdirectory("sweep-").FullName;
        var ended = Directory.CreateDirectory(Path.Combine(parent, $"agterm-run-{EndedProcessId()}", "store")).FullName;
        var readOnly = Path.Combine(ended, "read-only.txt");
        File.WriteAllText(readOnly, "x");
        File.SetAttributes(readOnly, FileAttributes.ReadOnly);
        var running = Directory.CreateDirectory(Path.Combine(parent, $"agterm-run-{Environment.ProcessId}")).FullName;
        var foreign = Directory.CreateDirectory(Path.Combine(parent, "agterm-run-notes")).FullName;

        TestTempDirectory.Sweep(parent);

        Assert.Equal(new[] { running, foreign }.Order(), Directory.GetDirectories(parent).Order());
    }

    private static int EndedProcessId()
    {
        using var process = Process.Start(new ProcessStartInfo("cmd.exe", "/c exit") { CreateNoWindow = true })!;
        process.WaitForExit();
        return process.Id;
    }
}
