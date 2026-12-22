namespace AgTerm.Xterm.Tests;

// The window code cannot run here, so these pin how quit is wired in it.
public sealed class QuitActionWiringSourceTests
{
    private static string App(string file) => File.ReadAllText(Path.Combine(FindRepoRoot(), "src", "AgTerm.App", file));

    [Fact]
    public void The_main_window_runs_quit_through_the_app()
    {
        var source = App("MainWindow.xaml.cs");

        Assert.Contains("((App)Application.Current).QuitAsync(AskQuitAsync)", source, StringComparison.Ordinal);
        // another dialog is up: no quit question over it
        Assert.Contains("() => !_contentDialogs.IsBusy,", source, StringComparison.Ordinal);
    }

    [Fact]
    public void A_window_closed_under_the_quit_question_cancels_it()
    {
        var source = App("MainWindow.xaml.cs");

        Assert.Contains("Closed += CancelWithTheWindow;", source, StringComparison.Ordinal);
        Assert.Contains("Closed -= CancelWithTheWindow;", source, StringComparison.Ordinal);
    }

    [Fact]
    public void The_app_marks_the_quit_before_it_closes_the_windows()
    {
        var source = App("App.xaml.cs");
        var quit = source.IndexOf("internal Task QuitAsync(", StringComparison.Ordinal);
        Assert.True(quit >= 0, "App has no QuitAsync");

        var mark = source.IndexOf(".BeginQuit();", quit, StringComparison.Ordinal);
        var close = source.IndexOf("RequestManagedCloseAsync()", quit, StringComparison.Ordinal);
        var ask = source.IndexOf("_quitConfirmation.ConfirmAsync(", quit, StringComparison.Ordinal);
        Assert.True(ask >= 0 && mark > ask, "the question comes before the quit");

        Assert.True(mark >= 0 && close > mark, "BeginQuit must run before the windows close");
    }

    [Fact]
    public void Dont_ask_again_saves_the_setting_without_resetting_session_font_sizes()
    {
        var source = App("App.xaml.cs");
        var quit = source.IndexOf("internal Task QuitAsync(", StringComparison.Ordinal);
        Assert.True(quit >= 0, "App has no QuitAsync");
        var update = source.IndexOf("UpdateCurrentAsync(", quit, StringComparison.Ordinal);
        Assert.True(update >= 0, "QuitAsync saves no setting");
        var call = source[update..source.IndexOf(';', update)];

        // an Edit applies the base font size to every pane and drops the per-session sizes
        Assert.Contains("SettingsApplyKind.Command", call, StringComparison.Ordinal);
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AgTerm.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("repo root not found");
    }
}
