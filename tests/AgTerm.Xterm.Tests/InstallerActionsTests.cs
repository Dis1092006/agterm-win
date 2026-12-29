using AgTerm.App;
using AgTerm.Core.Install;

namespace AgTerm.Xterm.Tests;

[Collection("process-environment")]
public sealed class InstallerActionsTests : IDisposable
{
    private readonly string _root = Path.Join(Path.GetTempPath(), $"agterm-installer-actions-{Guid.NewGuid():N}");

    // the OpenCode of the machine that runs the tests may be configured outside the home directory
    private readonly (string Name, string? Value)[] _openCodeVariables =
        [.. new[] { "OPENCODE_CONFIG_DIR", "XDG_CONFIG_HOME" }.Select(name => (name, Environment.GetEnvironmentVariable(name)))];

    public InstallerActionsTests()
    {
        Directory.CreateDirectory(_root);
        foreach (var (name, _) in _openCodeVariables) Environment.SetEnvironmentVariable(name, null);
    }

    public void Dispose()
    {
        foreach (var (name, value) in _openCodeVariables) Environment.SetEnvironmentVariable(name, value);
        Directory.Delete(_root, recursive: true);
    }

    private static OpenCodeChoice NotAsked() => throw new InvalidOperationException("The OpenCode version was asked");

    [Fact]
    public void The_command_line_tool_is_the_agtermctl_next_to_the_app()
    {
        File.WriteAllText(Path.Join(_root, CliInstall.ToolFileName), "");
        var environment = new FakePathEnvironment();

        var outcome = InstallerActions.InstallCommandLineTool(Path.Join(_root, "agterm-win.exe"), environment);

        Assert.Equal("Command Line Tool Installed", outcome.Title);
        Assert.Equal(_root, environment.UserPath?.Value);
    }

    [Fact]
    public void An_app_folder_without_agtermctl_reports_that_it_is_not_bundled()
    {
        var environment = new FakePathEnvironment();

        var outcome = InstallerActions.InstallCommandLineTool(Path.Join(_root, "agterm-win.exe"), environment);

        Assert.Equal(("Install Failed", "agtermctl is not bundled in this build."), (outcome.Title, outcome.Message));
        Assert.Null(environment.UserPath);
    }

    [Fact]
    public void An_unknown_process_path_reports_that_the_tool_is_not_bundled()
    {
        var outcome = InstallerActions.InstallCommandLineTool(null, new FakePathEnvironment());

        Assert.Equal(("Install Failed", "agtermctl is not bundled in this build."), (outcome.Title, outcome.Message));
    }

    [Fact]
    public void The_skill_install_copies_the_embedded_skill_under_the_home_directory()
    {
        var outcome = InstallerActions.InstallAgentSkill(_root);

        Assert.Equal("Agent Skill Installed", outcome.Title);
        var installed = Path.Join(SkillInstall.SkillDirectory(_root, ".claude"), "SKILL.md");
        Assert.Contains(SkillInstall.Marker, File.ReadAllText(installed), StringComparison.Ordinal);
        Assert.Equal(
            SkillBundle.Files.Select(file => file.RelativePath).Order(StringComparer.Ordinal),
            Directory.EnumerateFiles(SkillInstall.SkillDirectory(_root, ".claude"), "*", SearchOption.AllDirectories)
                .Select(path => Path.GetRelativePath(SkillInstall.SkillDirectory(_root, ".claude"), path).Replace('\\', '/'))
                .Order(StringComparer.Ordinal));
    }

    [Fact]
    public void The_agent_status_installer_reports_missing_bundle_instead_of_claiming_success()
    {
        var outcome = InstallerActions.InstallAgentStatusHooks(_root, Path.Join(_root, "agterm-win.exe"), null, NotAsked);
        Assert.True(outcome.IsWarning);
        Assert.Equal("Install Failed", outcome.Title);
        Assert.False(Directory.Exists(Path.Join(_root, ".claude")));
    }

    [Fact]
    public void The_agent_status_installer_handles_an_unknown_process_path()
    {
        var outcome = InstallerActions.InstallAgentStatusHooks(_root, null, null, NotAsked);
        Assert.Equal("Install Failed", outcome.Title);
        Assert.True(outcome.IsWarning);
    }

    [Fact]
    public void The_agent_status_installer_reads_embedded_scripts_and_installs_claude_hooks()
    {
        File.WriteAllText(Path.Join(_root, CliInstall.ToolFileName), "");

        var outcome = InstallerActions.InstallAgentStatusHooks(_root, Path.Join(_root, "agterm-win.exe"), null, NotAsked);

        Assert.Equal("Agent Status Hooks Installed", outcome.Title);
        Assert.False(outcome.IsWarning);
        Assert.Contains("PermissionRequest", File.ReadAllText(Path.Join(_root, ".claude", "settings.json")));
        Assert.Contains(AgentHooksInstaller.WrapperMarker,
            File.ReadAllText(Path.Join(_root, ".config", "agterm", "agent-status", AgentHooksInstaller.WrapperName)));
        Assert.Equal(AgTerm.Xterm.AgentStatusBundle.Read(AgentHooksInstaller.CopilotLifecycleName),
            File.ReadAllText(Path.Join(_root, ".config", "agterm", "agent-status", AgentHooksInstaller.CopilotLifecycleName)));
    }

    [Fact]
    public void The_agent_status_installer_embeds_a_Pi_extension_using_the_batch_hook()
    {
        File.WriteAllText(Path.Join(_root, CliInstall.ToolFileName), "");
        Directory.CreateDirectory(Path.Join(_root, ".pi", "agent"));

        var outcome = InstallerActions.InstallAgentStatusHooks(_root, Path.Join(_root, "agterm-win.exe"), null, NotAsked);

        Assert.False(outcome.IsWarning);
        var extension = File.ReadAllText(Path.Join(_root, ".pi", "agent", "extensions", AgentHooksInstaller.PiName));
        Assert.Contains("pi.exec(`${process.env.SystemRoot || \"C:\\\\Windows\"}\\\\System32\\\\cmd.exe`", extension, StringComparison.Ordinal);
        Assert.Contains("agterm-agent-status.cmd", extension, StringComparison.Ordinal);
        Assert.Contains("timeout: 5_000", extension, StringComparison.Ordinal);
        Assert.DoesNotContain("__AGTERM_STATUS_WRAPPER__", extension, StringComparison.Ordinal);
    }

    [Fact]
    public void The_agent_status_installer_embeds_the_OpenCode_plugin()
    {
        File.WriteAllText(Path.Join(_root, CliInstall.ToolFileName), "");
        Directory.CreateDirectory(Path.Join(_root, ".config", "opencode"));

        var outcome = InstallerActions.InstallAgentStatusHooks(_root, Path.Join(_root, "agterm-win.exe"), () => "1.20.3", NotAsked);

        Assert.False(outcome.IsWarning, outcome.Message);
        Assert.Contains("export const AgtermStatusPlugin", File.ReadAllText(
            Path.Join(_root, ".config", "opencode", "plugins", AgentHooksInstaller.OpenCodeName)), StringComparison.Ordinal);
    }

    [Fact]
    public void The_agent_status_installer_embeds_the_OpenCode_2_plugin_and_asks_for_an_unknown_version()
    {
        File.WriteAllText(Path.Join(_root, CliInstall.ToolFileName), "");
        Directory.CreateDirectory(Path.Join(_root, ".config", "opencode"));

        var outcome = InstallerActions.InstallAgentStatusHooks(_root, Path.Join(_root, "agterm-win.exe"), () => null,
            () => OpenCodeChoice.Version2);

        Assert.False(outcome.IsWarning, outcome.Message);
        Assert.Contains("id: \"agterm.status\"", File.ReadAllText(
            Path.Join(_root, ".config", "opencode", "plugins", "agterm-v2", "tui.js")), StringComparison.Ordinal);
    }

    [Fact]
    public void BothCopilotInstallersUseCopilotHomeInsteadOfTheDefaultDirectory()
    {
        var copilotHome = Path.Join(_root, "custom copilot");
        Directory.CreateDirectory(copilotHome);
        Directory.CreateDirectory(Path.Join(_root, ".copilot"));
        File.WriteAllText(Path.Join(_root, CliInstall.ToolFileName), "");
        var previous = Environment.GetEnvironmentVariable("COPILOT_HOME");
        try
        {
            Environment.SetEnvironmentVariable("COPILOT_HOME", copilotHome);

            var skill = InstallerActions.InstallAgentSkill(_root);
            var hooks = InstallerActions.InstallAgentStatusHooks(_root, Path.Join(_root, "agterm-win.exe"), null, NotAsked);

            Assert.False(skill.IsWarning, skill.Message);
            Assert.False(hooks.IsWarning, hooks.Message);
            Assert.True(File.Exists(Path.Join(copilotHome, "skills", "agterm", "SKILL.md")));
            Assert.True(File.Exists(Path.Join(copilotHome, "hooks", AgentHooksInstaller.CopilotHooksName)));
            Assert.False(Directory.Exists(Path.Join(_root, ".copilot", "skills")));
            Assert.False(Directory.Exists(Path.Join(_root, ".copilot", "hooks")));
        }
        finally { Environment.SetEnvironmentVariable("COPILOT_HOME", previous); }
    }

    private sealed class FakePathEnvironment : IUserPathEnvironment
    {
        public UserPathValue? UserPath { get; private set; }
        public string? ProcessPath { get; private set; }

        public UserPathValue? ReadUserPath() => UserPath;
        public void WriteUserPath(UserPathValue value) => UserPath = value;
        public void BroadcastChange() { }
        public string? ReadProcessPath() => ProcessPath;
        public void WriteProcessPath(string value) => ProcessPath = value;
        public string ExpandVariables(string value) => value;
    }
}
