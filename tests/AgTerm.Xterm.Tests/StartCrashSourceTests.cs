using System.Runtime.CompilerServices;

namespace AgTerm.Xterm.Tests;

public class StartCrashSourceTests
{
    // a collapsed control does not apply its template, and TitleBarReveal is the only one that shows it
    [Fact]
    public void Title_bar_starts_collapsed_and_only_the_reveal_shows_it()
    {
        var xaml = Source("MainWindow.xaml");
        var start = xaml.IndexOf("<TitleBar x:Name=\"AppTitleBar\"", StringComparison.Ordinal);
        Assert.Contains("Visibility=\"Collapsed\"", xaml[start..xaml.IndexOf('>', start)], StringComparison.Ordinal);

        var code = Source("MainWindow.xaml.cs");
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(code, @"AppTitleBar\.Visibility ="));
        Assert.Contains("new TitleBarReveal(() => IsMinimized, ShowTitleBar, LayOutTitleBar);", code, StringComparison.Ordinal);
        Assert.Contains("_titleBarReveal.Loaded();", code, StringComparison.Ordinal);
        Assert.Contains("_titleBarReveal.WindowChanged();", code, StringComparison.Ordinal);
    }

    // the handlers look for parts of the template, which are there only after the first layout
    [Fact]
    public void First_layout_of_the_title_bar_sets_up_its_parts()
    {
        var code = Source("MainWindow.xaml.cs");
        Assert.Matches(@"private void LayOutTitleBar\(\)\s*\{\s*AppTitleBar\.UpdateLayout\(\);\s*ApplyInterfaceElements\(_settings\);\s*ApplyShortcutHints\(\);", code);
    }

    [Fact]
    public void An_unhandled_xaml_error_goes_to_the_crash_log_and_still_ends_the_app()
    {
        var code = Source("App.xaml.cs");
        Assert.Contains("UnhandledException += OnUnhandledException;", code, StringComparison.Ordinal);
        Assert.Contains("CrashLog.Write(", code, StringComparison.Ordinal);
        Assert.DoesNotContain("Handled = true", code, StringComparison.Ordinal);
    }

    private static string Source(string file, [CallerFilePath] string here = "") =>
        File.ReadAllText(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "AgTerm.App", file));
}
