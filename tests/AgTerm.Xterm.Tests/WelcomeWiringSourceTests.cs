namespace AgTerm.Xterm.Tests;

// The window code cannot run here, so these pin how the welcome is wired in it.
public sealed class WelcomeWiringSourceTests
{
    private static string App(string file) => File.ReadAllText(Path.Combine(FindRepoRoot(), "src", "AgTerm.App", file));

    [Fact]
    public void The_app_shows_the_welcome_last_after_the_windows_and_the_control_server_are_up()
    {
        var source = App("App.xaml.cs");
        var launched = source.IndexOf("async void OnLaunched(", StringComparison.Ordinal);
        var ready = source.IndexOf("_launchReady.TrySetResult();", launched, StringComparison.Ordinal);
        var end = source.IndexOf("\n    }", launched, StringComparison.Ordinal);
        var welcome = source.IndexOf("await ShowWelcomeOnFirstLaunchAsync(applicationHost);", launched, StringComparison.Ordinal);

        Assert.True(launched >= 0 && ready > launched, "OnLaunched has no ready point");
        Assert.True(welcome > ready && welcome < end, "OnLaunched must show the welcome after the launch is ready");
    }

    [Fact]
    public void Later_installs_nothing_and_install_runs_the_checked_installers_one_after_another()
    {
        var source = App("MainWindow.xaml.cs");
        var start = source.IndexOf("internal async Task ShowWelcomeAsync()", StringComparison.Ordinal);
        Assert.True(start >= 0, "MainWindow has no ShowWelcomeAsync");
        var body = source[start..];
        body = body[..body.IndexOf("\n    }", StringComparison.Ordinal)];

        Assert.Contains("ShowDialogAsync(dialog) == ContentDialogResult.Primary", body, StringComparison.Ordinal);
        Assert.Contains("WelcomeDialog.Checked(dialog)", body, StringComparison.Ordinal);
        Assert.Contains("await RunInstallerAsync(installerId)", body, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_option_starts_checked_and_install_is_the_default_button()
    {
        var source = App("WelcomeDialog.cs");

        Assert.Contains("FirstRunWelcome.Options", source, StringComparison.Ordinal);
        Assert.Contains("IsChecked = true", source, StringComparison.Ordinal);
        Assert.Contains("DefaultButton = ContentDialogButton.Primary", source, StringComparison.Ordinal);
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AgTerm.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("repo root not found");
    }
}
