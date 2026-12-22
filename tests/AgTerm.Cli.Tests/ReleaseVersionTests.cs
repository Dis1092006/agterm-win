using System.Diagnostics;

namespace AgTerm.Cli.Tests;

/// <summary>
/// tools/get-release-version.ps1 names the release zips and stops a release whose tag does not match the
/// version the build stamps into the exes.
/// </summary>
public sealed class ReleaseVersionTests : IDisposable
{
    private static readonly TimeSpan ProcessTimeout = TimeSpan.FromSeconds(60);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "agterm-release-version-" + Guid.NewGuid().ToString("N"));

    public ReleaseVersionTests()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(Path.Combine(_root, "Directory.Build.props"),
            "<Project>\n  <PropertyGroup>\n    <Version>0.2.0</Version>\n  </PropertyGroup>\n</Project>\n");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void Prints_the_version_without_a_tag()
    {
        var (exit, stdout, stderr) = Run();

        Assert.True(exit == 0, stderr);
        Assert.Equal("0.2.0", stdout.Trim());
    }

    [Fact]
    public void A_matching_tag_passes()
    {
        var (exit, stdout, stderr) = Run("-Tag", "v0.2.0");

        Assert.True(exit == 0, stderr);
        Assert.Equal("0.2.0", stdout.Trim());
    }

    [Fact]
    public void A_tag_without_the_v_fails()
    {
        var (exit, _, stderr) = Run("-Tag", "0.2.0");

        Assert.Equal(1, exit);
        Assert.Contains("tag 0.2.0 does not match <Version> 0.2.0 in Directory.Build.props", stderr, StringComparison.Ordinal);
    }

    [Fact]
    public void A_different_tag_fails()
    {
        var (exit, _, stderr) = Run("-Tag", "v0.2.1");

        Assert.Equal(1, exit);
        Assert.Contains("tag v0.2.1 does not match <Version> 0.2.0 in Directory.Build.props", stderr, StringComparison.Ordinal);
    }

    private (int Exit, string Stdout, string Stderr) Run(params string[] args)
    {
        var script = Path.Combine(SkillTextTests.FindRepoRoot(), "tools", "get-release-version.ps1");
        var info = new ProcessStartInfo("pwsh")
        {
            WorkingDirectory = _root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var arg in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-File", script }.Concat(args))
            info.ArgumentList.Add(arg);
        using var process = Process.Start(info)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(ProcessTimeout))
        {
            process.Kill(entireProcessTree: true);
            Assert.Fail($"pwsh {string.Join(' ', args)} did not exit in {ProcessTimeout.TotalSeconds} s");
        }
        return (process.ExitCode, stdout.Result, stderr.Result);
    }
}
