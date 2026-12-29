namespace AgTerm.Xterm.Tests;

// SidebarView is a WinUI type the test project does not compile, so these tests pin in its source
// that a Tint choice leaves the row menu and its Tint submenu open.
public sealed class SidebarTintMenuSourceTests
{
    [Fact]
    public void A_tint_choice_updates_the_open_submenu_and_asks_to_keep_it_open()
    {
        var tintMenu = MethodBody(Source(), "private MenuFlyoutSubItem TintMenu(");

        Assert.Contains("new SidebarTintMenuState(current, parts)", tintMenu, StringComparison.Ordinal);
        Assert.Contains("state.Apply(choice);", tintMenu, StringComparison.Ordinal);
        Assert.Contains("_tintSubmenuToReopen = tint;", tintMenu, StringComparison.Ordinal);
        Assert.Contains("ShowEntries(colorItems, state.Colors);", tintMenu, StringComparison.Ordinal);
        Assert.Contains("ShowEntries(placementItems, state.Placements);", tintMenu, StringComparison.Ordinal);
        // a second click in the open submenu takes the choice the current tints give, not the one at open time
        Assert.Contains("Choose(state.Colors[at].Choice)", tintMenu, StringComparison.Ordinal);
        Assert.Contains("Choose(state.Placements[at].Choice)", tintMenu, StringComparison.Ordinal);
    }

    [Fact]
    public void The_row_menu_cancels_one_closing_and_opens_the_tint_submenu_again()
    {
        var source = Source();
        var closing = MethodBody(source, "private void OnRowMenuClosing(");

        Assert.Contains("flyout.Closing += OnRowMenuClosing;", MethodBody(source, "private void OnRowContextRequested("),
            StringComparison.Ordinal);
        Assert.Contains("_tintSubmenuToReopen = null;", closing, StringComparison.Ordinal);
        Assert.Contains("args.Cancel = true;", closing, StringComparison.Ordinal);
        Assert.Contains("DispatcherQueue.TryEnqueue(() => Expand(tint));", closing, StringComparison.Ordinal);
        var expand = MethodBody(source, "private static void Expand(MenuFlyoutSubItem submenu)");
        Assert.Contains("PatternInterface.ExpandCollapse", expand, StringComparison.Ordinal);
        Assert.Contains("expandable.Expand();", expand, StringComparison.Ordinal);
    }

    private static string MethodBody(string source, string signature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, $"{signature} not found");
        var end = source.IndexOf("\n    }", start, StringComparison.Ordinal);
        return source[start..end];
    }

    private static string Source()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var path = Path.Combine(directory.FullName, "src", "AgTerm.App", "SidebarView.xaml.cs");
            if (File.Exists(path)) return File.ReadAllText(path);
        }
        throw new InvalidOperationException("SidebarView.xaml.cs not found above the test output.");
    }
}
