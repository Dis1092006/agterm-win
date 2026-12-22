namespace AgTerm.Xterm.Tests;

// The window code cannot run here, so these pin how quit is wired in it.
public sealed class QuitActionWiringSourceTests
{
    private static string App(string file) => File.ReadAllText(Path.Combine(FindRepoRoot(), "src", "AgTerm.App", file));

    [Fact]
    public void The_main_window_runs_quit_through_the_app()
    {
        Assert.Contains("[BuiltinAction.Quit] = Async(() => true, ((App)Application.Current).QuitAsync),",
            App("MainWindow.xaml.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void The_app_marks_the_quit_before_it_closes_the_windows()
    {
        var source = App("App.xaml.cs");
        var quit = source.IndexOf("internal Task QuitAsync()", StringComparison.Ordinal);
        Assert.True(quit >= 0, "App has no QuitAsync");

        var mark = source.IndexOf(".BeginQuit();", quit, StringComparison.Ordinal);
        var close = source.IndexOf("RequestManagedCloseAsync()", quit, StringComparison.Ordinal);

        Assert.True(mark >= 0 && close > mark, "BeginQuit must run before the windows close");
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AgTerm.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("repo root not found");
    }
}
