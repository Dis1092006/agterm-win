namespace AgTerm.Xterm.Tests;

/// <summary>The App project has no WinUI tests: this reads its source for the wiring of the terminalInputSource lock.</summary>
public sealed class TerminalLayoutLockWiringSourceTests
{
    [Fact]
    public void The_settings_row_lists_the_layouts_from_the_editor()
    {
        Assert.Contains("case SettingControl.Layout:", SettingsWindowSource.Method("private FrameworkElement CreateControl("));
        Assert.Contains("editor.TerminalLayoutChoices(InstalledLayoutsOrEmpty())",
            SettingsWindowSource.Method("private IEnumerable<SettingOption> Options("));
    }

    [Fact]
    public void The_settings_window_reads_the_layouts_again_when_it_becomes_active()
    {
        Assert.Contains("Activated += OnActivated;", SettingsWindowSource.Read());
        var handler = SettingsWindowSource.Method("private void OnActivated(");

        Assert.Contains("WindowActivationState.Deactivated", handler);
        Assert.Contains("Refresh(layoutRefreshers)", handler);
    }

    [Fact]
    public void The_lock_exists_before_the_settings_reach_it()
    {
        var launch = Body("App.xaml.cs", "protected override async void OnLaunched(");

        var created = launch.IndexOf("_terminalLayoutLock = new TerminalLayoutLock(", StringComparison.Ordinal);
        var applied = launch.IndexOf("_terminalLayoutLock.SetTarget(snapshot.Settings.TerminalInputSource)", StringComparison.Ordinal);
        Assert.True(created >= 0 && created < applied);
        Assert.Contains("FocusManager.GotFocus += OnFocusMoved;", launch);
    }

    [Fact]
    public void Every_activation_change_of_a_window_reaches_the_lock()
    {
        var handler = Body("App.xaml.cs", "private void OnAttentionWindowActivated(");

        var refresh = handler.IndexOf("RefreshTerminalLayout();", StringComparison.Ordinal);
        Assert.True(refresh >= 0 && refresh < handler.IndexOf("if (", StringComparison.Ordinal),
            "a deactivated window must reach the lock too: that is when the earlier layout returns");
    }

    [Fact]
    public void The_last_window_returns_the_earlier_layout()
    {
        var closed = Body("App.xaml.cs", "private void OnWindowClosed(");

        Assert.True(closed.IndexOf("_terminalLayoutLock?.Stop();", StringComparison.Ordinal)
            > closed.IndexOf("if (_windows.Count == 0)", StringComparison.Ordinal));
    }

    [Fact]
    public void Both_kinds_of_terminal_window_answer_for_the_keyboard()
    {
        var app = Read("App.xaml.cs");

        Assert.Contains("_windows.Values.Any(window => window.TerminalHoldsKeyboard)", app);
        Assert.Contains("_quickWindow?.TerminalHoldsKeyboard == true", app);
    }

    [Theory]
    [InlineData("MainWindow.xaml.cs")]
    [InlineData("QuickTerminalWindow.cs")]
    public void A_text_field_of_the_page_is_not_a_terminal(string file)
    {
        var source = Read(file);

        Assert.Contains("page.TextFieldFocusChanged += ", source);
        var start = source.IndexOf("internal bool TerminalHoldsKeyboard", StringComparison.Ordinal);
        Assert.True(start >= 0, $"{file} does not say whether its terminal has the keyboard.");
        var property = source[start..source.IndexOf(';', start)];
        Assert.Contains("_windowIsActive", property);
        Assert.Contains("TextFieldHasFocus: false", property);
    }

    private static string Body(string file, string declaration)
    {
        var source = Read(file);
        var start = source.IndexOf(declaration, StringComparison.Ordinal);
        Assert.True(start >= 0, $"{file} has no `{declaration}`.");
        return source[start..source.IndexOf("\n    }", start, StringComparison.Ordinal)];
    }

    private static string Read(string file)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "AgTerm.slnx")))
                return File.ReadAllText(Path.Combine(directory.FullName, "src", "AgTerm.App", file)).Replace("\r\n", "\n");
        throw new DirectoryNotFoundException("Repository root not found.");
    }
}
