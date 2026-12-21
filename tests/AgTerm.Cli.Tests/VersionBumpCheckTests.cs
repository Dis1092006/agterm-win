using System.Diagnostics;

namespace AgTerm.Cli.Tests;

/// <summary>
/// tools/check-version-bump.ps1 runs in CI on a pull request. Two open PRs that raise the version to the same
/// number both pass alone, and the second one to merge fails the release tag. The check compares the PR with
/// the current tip of its base branch, so the second PR fails before the merge.
/// </summary>
public sealed class VersionBumpCheckTests : IDisposable
{
    private readonly string _repo = Path.Combine(Path.GetTempPath(), "agterm-version-check-" + Guid.NewGuid().ToString("N"));

    public VersionBumpCheckTests()
    {
        Directory.CreateDirectory(_repo);
        Git("init", "-q", "-b", "main");
        Git("config", "user.email", "test@example.invalid");
        Git("config", "user.name", "test");
        Git("config", "core.autocrlf", "false");
        WriteAppVersion("0.1.10");
        WritePluginVersion("0.2.5");
        Write("plugins/agterm/skills/agterm/SKILL.md", "skill");
        Write("src/Code.cs", "code");
        Commit("base");
        Git("branch", "base");
    }

    public void Dispose()
    {
        foreach (var file in Directory.EnumerateFiles(_repo, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(_repo, recursive: true);
    }

    [Fact]
    public void A_change_without_a_raised_app_version_fails()
    {
        Write("src/Code.cs", "changed");
        Commit("change");

        var (exit, output) = Check();

        Assert.NotEqual(0, exit);
        Assert.Contains("Directory.Build.props", output, StringComparison.Ordinal);
        Assert.Contains("0.1.10", output, StringComparison.Ordinal);
    }

    [Fact]
    public void A_lower_app_version_fails()
    {
        WriteAppVersion("0.1.9");
        Commit("lower");

        Assert.NotEqual(0, Check().Exit);
    }

    [Fact]
    public void A_raised_app_version_passes()
    {
        Write("src/Code.cs", "changed");
        WriteAppVersion("0.1.11");
        Commit("change");

        var (exit, output) = Check();

        Assert.True(exit == 0, output);
    }

    [Fact]
    public void A_version_compares_by_number_not_by_text()
    {
        WriteAppVersion("0.1.100");
        Commit("change");

        var (exit, output) = Check();

        Assert.True(exit == 0, output);
    }

    [Fact]
    public void A_skill_change_without_a_raised_plugin_version_fails()
    {
        Write("plugins/agterm/skills/agterm/SKILL.md", "changed skill");
        WriteAppVersion("0.1.11");
        Commit("skill");

        var (exit, output) = Check();

        Assert.NotEqual(0, exit);
        Assert.Contains("plugin.json", output, StringComparison.Ordinal);
        Assert.Contains("0.2.5", output, StringComparison.Ordinal);
    }

    [Fact]
    public void A_skill_change_with_a_raised_plugin_version_passes()
    {
        Write("plugins/agterm/skills/agterm/SKILL.md", "changed skill");
        WriteAppVersion("0.1.11");
        WritePluginVersion("0.2.6");
        Commit("skill");

        var (exit, output) = Check();

        Assert.True(exit == 0, output);
    }

    private (int Exit, string Output) Check()
    {
        var script = Path.Combine(SkillTextTests.FindRepoRoot(), "tools", "check-version-bump.ps1");
        var (exit, output) = Run("pwsh", "-NoLogo", "-NoProfile", "-NonInteractive", "-File", script, "-Base", "base");
        return (exit, output);
    }

    private void WriteAppVersion(string version) => Write("Directory.Build.props",
        $"<Project>\n  <PropertyGroup>\n    <Version>{version}</Version>\n  </PropertyGroup>\n</Project>\n");

    private void WritePluginVersion(string version) => Write("plugins/agterm/.claude-plugin/plugin.json",
        $"{{\n  \"name\": \"agterm\",\n  \"version\": \"{version}\"\n}}\n");

    private void Write(string relative, string text)
    {
        var path = Path.Combine(_repo, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private void Commit(string message)
    {
        Git("add", "-A");
        Git("commit", "-q", "-m", message);
    }

    private void Git(params string[] args)
    {
        var (exit, output) = Run("git", args);
        Assert.True(exit == 0, $"git {string.Join(' ', args)}: {output}");
    }

    private (int Exit, string Output) Run(string program, params string[] args)
    {
        var info = new ProcessStartInfo(program)
        {
            WorkingDirectory = _repo,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        using var process = Process.Start(info)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        return (process.ExitCode, stdout.Result + stderr.Result);
    }
}
