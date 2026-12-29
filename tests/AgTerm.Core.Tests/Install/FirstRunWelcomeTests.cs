using AgTerm.Core.Install;
using AgTerm.Core.Model;
using AgTerm.Core.Tests.TestSupport;

namespace AgTerm.Core.Tests.Install;

// Upstream 4ca62a38 (#353): FirstRunWelcomeTests.swift, with the port's own copy and third option.
public sealed class FirstRunWelcomeTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("agterm-welcome-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Theory]
    [InlineData(null, false, true)]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(null, true, false)]
    [InlineData(true, true, false)]
    public void The_welcome_is_due_only_without_the_flag_and_without_an_earlier_launch(
        bool? welcomeShown, bool hasPriorState, bool due) =>
        Assert.Equal(due, FirstRunWelcome.IsDue(welcomeShown, hasPriorState));

    [Fact]
    public void An_empty_or_missing_directory_has_no_prior_state()
    {
        Assert.False(FirstRunWelcome.HasPriorState(_directory));
        Assert.False(FirstRunWelcome.HasPriorState(Path.Join(_directory, "missing")));
    }

    [Theory]
    [InlineData("settings.json")]
    [InlineData("workspaces.json")]
    [InlineData("windows.json")]
    public void A_file_of_an_earlier_launch_is_prior_state(string name)
    {
        File.WriteAllText(Path.Join(_directory, name), "{}");
        Assert.True(FirstRunWelcome.HasPriorState(_directory));
    }

    [Fact]
    public void The_windows_directory_is_prior_state()
    {
        Directory.CreateDirectory(Path.Join(_directory, "windows"));
        Assert.True(FirstRunWelcome.HasPriorState(_directory));
    }

    [Theory]
    [InlineData("keymap.conf")]
    [InlineData("hooks.conf")]
    public void A_config_file_written_before_the_first_launch_is_not_prior_state(string name)
    {
        File.WriteAllText(Path.Join(_directory, name), "");
        Assert.False(FirstRunWelcome.HasPriorState(_directory));
    }

    [Fact]
    public void The_options_are_the_three_installers_in_the_order_of_the_help_menu() =>
        Assert.Equal(
            [
                InstallerCommands.InstallCommandLineToolId,
                InstallerCommands.InstallAgentSkillId,
                InstallerCommands.InstallAgentStatusHooksId,
            ],
            FirstRunWelcome.Options.Select(option => option.InstallerId));

    [Theory]
    [InlineData("Claude Code")]
    [InlineData("Copilot CLI")]
    [InlineData("Pi")]
    [InlineData("OpenCode")]
    public void The_status_hooks_option_names_every_agent_the_installer_supports(string agent) =>
        Assert.Contains(agent, FirstRunWelcome.Options
            .Single(option => option.InstallerId == InstallerCommands.InstallAgentStatusHooksId).Description);

    [Fact]
    public void The_flag_is_the_upstream_setting_and_an_absent_one_is_not_written()
    {
        var store = new SettingsStore(_directory);
        store.Save(new AppSettings());
        Assert.DoesNotContain("welcomeShown", File.ReadAllText(store.FilePath));

        store.Save(new AppSettings { WelcomeShown = true });
        Assert.Contains("\"welcomeShown\":true", File.ReadAllText(store.FilePath));
        Assert.True(store.Load().WelcomeShown);
        Assert.Contains("welcomeShown", ParitySurface.Adopted("settings"));
        Assert.Contains("welcomeShown", ParitySurface.UpstreamSettings());
    }
}
