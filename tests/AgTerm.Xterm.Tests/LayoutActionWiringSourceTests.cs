namespace AgTerm.Xterm.Tests;

// The window code cannot run here, so these pin how the two layout actions are wired in it.
public sealed class LayoutActionWiringSourceTests
{
    private static string App(string file) => File.ReadAllText(Path.Combine(FindRepoRoot(), "src", "AgTerm.App", file));

    [Fact]
    public void The_main_window_answers_both_layout_actions_with_the_handled_no_op()
    {
        var source = App("MainWindow.xaml.cs");

        Assert.Contains("[BuiltinAction.ConvertLayout] = WindowCommandHandler.Handled,", source, StringComparison.Ordinal);
        Assert.Contains("[BuiltinAction.RevertLayout] = WindowCommandHandler.Handled,", source, StringComparison.Ordinal);
    }

    [Fact]
    public void The_quick_terminal_does_not_hand_a_layout_action_to_the_main_window()
    {
        var source = App("QuickTerminalWindow.cs");

        var layoutCase = source.IndexOf("case BuiltinAction.ConvertLayout or BuiltinAction.RevertLayout:", StringComparison.Ordinal);
        var fallThrough = source.IndexOf("case { } action: ((App)Application.Current).DispatchQuickBuiltin(action)", StringComparison.Ordinal);
        Assert.True(layoutCase >= 0, "the quick terminal has no case for the layout actions");
        Assert.True(layoutCase < fallThrough, "the layout case must come before the case that dispatches to the main window");
    }

    [Fact]
    public void A_layout_step_in_the_quick_terminal_counts_as_user_activity()
    {
        var source = App("QuickTerminalWindow.cs");

        Assert.Contains(
            "surface.Pane.Terminal.LayoutStepRequested += (_, _) => Observe(_application.NoteQuickUserActivityAsync());",
            source, StringComparison.Ordinal);
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AgTerm.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("repo root not found");
    }
}
