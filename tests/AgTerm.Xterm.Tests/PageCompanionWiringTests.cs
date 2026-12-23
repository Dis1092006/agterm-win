namespace AgTerm.Xterm.Tests;

// A page companion's row has no terminal, so the window gives its page what a terminal row gives its
// pane. MainWindow is a WinUI type the test project does not compile, so the wiring is pinned in source.
public sealed class PageCompanionWiringTests
{
    [Fact]
    public void The_keyboard_goes_to_the_page_of_a_page_row()
    {
        var window = Source("MainWindow.xaml.cs");
        Assert.Contains("if (ShownRowPage is { } page)", Body(window, "private void FocusActiveTerminal()"));
        Assert.Contains("HtmlOverlayPanel.FocusPage(", Body(window, "private void FocusRowPage("));
    }

    [Theory]
    [InlineData("private void PresentHtmlOverlay(")]
    [InlineData("private async Task RealizeHtmlPageAsync(")]
    public void A_page_row_takes_the_keyboard_when_its_page_comes_up(string method) =>
        Assert.Matches(@"if \([^\n]*ShownRowPage[^\n]*\)\s+FocusActiveTerminal\(\);", Body(Source("MainWindow.xaml.cs"), method));

    [Fact]
    public void The_empty_layout_of_a_page_row_keeps_the_rows_title()
    {
        var window = Source("MainWindow.xaml.cs");
        var empty = window[window.IndexOf("case TerminalLayout.Empty:", StringComparison.Ordinal)..];
        empty = empty[..empty.IndexOf("break;", StringComparison.Ordinal)];
        Assert.Contains("ShowSessionTitle(_selection.IsPage ? _selection.DisplayName : null);", empty);
    }

    [Fact]
    public void The_strip_closes_a_page_row_as_a_session_and_offers_no_hide()
    {
        var window = Source("MainWindow.xaml.cs");
        var close = window[window.IndexOf("HtmlOverlayPanel.CloseRequested +=", StringComparison.Ordinal)..];
        close = close[..close.IndexOf("};", StringComparison.Ordinal)];
        Assert.Matches(@"_selection\.IsPage[\s\S]*CloseSessionsAsync\([\s\S]*CurrentSidebarCloseOptions\(\)", close);
        Assert.Contains("canHide: !snapshot.IsPage", Body(window, "private void PresentHtmlOverlay("));
    }

    [Theory]
    [InlineData("ToggleSplit")]
    [InlineData("ToggleHorizontalSplit")]
    [InlineData("ToggleScratch")]
    [InlineData("ToggleSearch")]
    public void A_terminal_command_is_off_on_a_page_row(string action) =>
        Assert.Matches($@"\[BuiltinAction\.{action}\] = Async\(\s+HasSelectedTerminal,", Source("MainWindow.xaml.cs"));

    [Fact]
    public void Hiding_the_overlay_is_off_on_a_page_row()
    {
        var window = Source("MainWindow.xaml.cs");
        Assert.Contains("bool HasSelectedTerminal() => HasSelectedSession() && !_selection.IsPage;", window);
        Assert.Matches(@"\[BuiltinAction\.ToggleOverlay\] = Async\(\s+\(\) => _selection\.OverlayActive && !_selection\.IsPage,", window);
    }

    [Theory]
    [InlineData("ScratchButton")]
    [InlineData("SplitButton")]
    public void A_terminal_button_is_off_on_a_page_row(string button) =>
        Assert.Contains($"{button}.IsEnabled = state.HasActiveTerminal;", Source("MainWindow.xaml.cs"));

    private static string Body(string source, string signature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, $"{signature} not found");
        return source[start..source.IndexOf("\n    }", start, StringComparison.Ordinal)];
    }

    private static string Source(string appFile)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(directory!.FullName, "AgTerm.slnx"))) directory = directory.Parent;
        return File.ReadAllText(Path.Combine(directory.FullName, "src", "AgTerm.App", appFile));
    }
}
