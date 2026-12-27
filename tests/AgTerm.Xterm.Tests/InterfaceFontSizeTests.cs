using AgTerm.App;
using AgTerm.Core.Model;

namespace AgTerm.Xterm.Tests;

// upstream #367 (6b74787a): one font size for the palette, the picker, the switcher and the title bar menus,
// and the panels centered over the terminal area
public sealed class InterfaceFontSizeTests
{
    [Fact]
    public void A_palette_row_takes_its_sizes_from_the_metrics_and_tells_the_view()
    {
        var row = new PaletteItemViewModel("id", "Title");
        Assert.Equal((14, 12, 11, 12, 36),
            (row.TitleFontSize, row.SubtitleFontSize, row.BadgeFontSize, row.ShortcutFontSize, row.RowMinHeight));
        var changed = new List<string?>();
        row.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        row.SetMetrics(new InterfaceMetrics(20));

        Assert.Equal((20, 17, 16, 17, 51),
            (row.TitleFontSize, row.SubtitleFontSize, row.BadgeFontSize, row.ShortcutFontSize, row.RowMinHeight));
        Assert.Equal(
            new[] { "TitleFontSize", "SubtitleFontSize", "BadgeFontSize", "ShortcutFontSize", "RowMinHeight" }.Order(),
            changed.Order());

        changed.Clear();
        row.SetMetrics(new InterfaceMetrics(20));
        Assert.Empty(changed);
    }

    // the views are WinUI types the test project does not compile, so the wiring is pinned in source
    [Fact]
    public void The_palette_scales_its_field_rows_and_hint()
    {
        var xaml = Source("PaletteView.xaml");
        foreach (var name in new[] { "TitleFontSize", "SubtitleFontSize", "BadgeFontSize", "ShortcutFontSize" })
            Assert.Contains($"FontSize=\"{{x:Bind {name}, Mode=OneWay}}\"", xaml, StringComparison.Ordinal);
        Assert.Contains("MinHeight=\"{x:Bind RowMinHeight, Mode=OneWay}\"", xaml, StringComparison.Ordinal);

        var apply = MethodBody(Source("PaletteView.xaml.cs"), "public void SetMetrics(InterfaceMetrics metrics)");
        foreach (var part in new[] { "QueryBox.FontSize = metrics.Base;", "SearchIcon.FontSize = metrics.Base;",
                     "HintText.FontSize = metrics.Secondary;", "SearchRow.Height =", "item.SetMetrics(metrics);", "ApplyLayout(" })
            Assert.Contains(part, apply, StringComparison.Ordinal);
        Assert.Contains("item.SetMetrics(_metrics);",
            MethodBody(Source("PaletteView.xaml.cs"), "private void ApplyControllerState()"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("PaletteView.xaml.cs")]
    [InlineData("IconPaletteView.xaml.cs")]
    [InlineData("SessionSwitcherView.xaml.cs")]
    public void Every_panel_is_centered_over_the_terminal_area(string file)
    {
        var view = Source(file);
        Assert.Contains("public void SetTerminalAreaInset(double inset)", view, StringComparison.Ordinal);
        var layout = MethodBody(view, "private void ApplyLayout(");
        Assert.Contains(".FittedPanelWidth(", layout, StringComparison.Ordinal);
        Assert.Contains("PaletteLayout.PanelLeft(", layout, StringComparison.Ordinal);
    }

    [Fact]
    public void The_switcher_scrolls_to_the_selected_row()
    {
        var view = Source("SessionSwitcherView.xaml.cs");
        Assert.Contains("<ScrollViewer x:Name=\"RowsScroller\"", Source("SessionSwitcherView.xaml"), StringComparison.Ordinal);
        Assert.Contains("RowsScroller.MaxHeight = InterfaceMetrics.FittedPanelHeight(", MethodBody(view, "private void ApplyLayout("), StringComparison.Ordinal);
        var show = MethodBody(view, "public void Show(");
        Assert.Contains("new InterfaceMetrics(settings.EffectiveInterfaceFontSize)", show, StringComparison.Ordinal);
        Assert.Contains("StartBringIntoView(", show, StringComparison.Ordinal);
    }

    [Fact]
    public void The_window_follows_the_setting_and_the_sidebar()
    {
        var window = Source("MainWindow.xaml.cs");
        Assert.Contains("PaletteOverlay.SetMetrics(new InterfaceMetrics(settings.EffectiveInterfaceFontSize));",
            MethodBody(window, "private async Task ShowThemePresentationAsync("), StringComparison.Ordinal);
        foreach (var property in new[] { "IsPaneOpenProperty", "DisplayModeProperty", "OpenPaneLengthProperty" })
            Assert.Contains($"ShellSplitView.RegisterPropertyChangedCallback(SplitView.{property}, OnSidebarPlacementChanged);",
                window, StringComparison.Ordinal);
        var changed = MethodBody(window, "private void OnSidebarPlacementChanged(");
        foreach (var overlay in new[] { "PaletteOverlay", "IconPaletteOverlay", "SwitcherOverlay" })
            Assert.Contains($"{overlay}.SetTerminalAreaInset(inset);", changed, StringComparison.Ordinal);
    }

    [Fact]
    public void The_title_bar_menus_take_the_font_size_when_they_open()
    {
        var window = Source("MainWindow.xaml.cs");
        Assert.Contains("FontSize = metrics.Base", MethodBody(window, "private void OnRecentSessionsFlyoutOpening("), StringComparison.Ordinal);
        var command = MethodBody(window, "private MenuFlyoutItem CustomCommandMenuItem(");
        Assert.Contains("FontSize = metrics.Base", command, StringComparison.Ordinal);
        Assert.Contains("metrics.Shortcut", command, StringComparison.Ordinal);
        Assert.Contains("<TextBlock x:Name=\"RowText\" Text=\"{TemplateBinding Text}\" FontSize=\"{TemplateBinding FontSize}\"",
            Source("MainWindow.xaml"), StringComparison.Ordinal);
    }

    private static string MethodBody(string source, string signature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, $"{signature} not found");
        return source[start..source.IndexOf("\n    }", start, StringComparison.Ordinal)];
    }

    private static string Source(string appFile)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "AgTerm.slnx")))
                return File.ReadAllText(Path.Combine(directory.FullName, "src", "AgTerm.App", appFile)).ReplaceLineEndings("\n");
        throw new DirectoryNotFoundException("Could not find the repository root.");
    }
}
