namespace AgTerm.Xterm.Tests;

public sealed class ToolbarModeWiringTests
{
    [Fact]
    public void Normal_toolbar_has_two_stacked_labels_and_keeps_native_chrome()
    {
        var xaml = Source("MainWindow.xaml");
        Assert.Contains("<TitleBar.Content>", xaml);
        Assert.Contains("x:Name=\"ToolbarLabels\"", xaml);
        Assert.Contains("x:Name=\"ToolbarTitle\"", xaml);
        Assert.Contains("x:Name=\"ToolbarSubtitle\"", xaml);
        Assert.Contains("IsHitTestVisible=\"False\"", xaml);
        var window = Source("MainWindow.xaml.cs");
        Assert.Contains("AppTitleBar.Height = height;", window);
        Assert.Contains("TitleBarText.ToolbarHeight(settings)", window);
        Assert.Contains("TitleBarText.Subtitle(", window);
        Assert.Contains("_titleBarState.SubtitleDetail", window);
        Assert.Contains("_titleBarState.Context", window);
        Assert.DoesNotContain("SetBorderAndTitleBar(", window);
    }

    // Since Windows App SDK 2.x a non-empty TitleBar.Title is copied into AppWindow.Title, which replaced the
    // "<session> — agterm-win" title that Alt+Tab and the taskbar show.
    [Fact]
    public void Caption_goes_to_the_label_and_the_TitleBar_Title_stays_empty()
    {
        var xaml = Source("MainWindow.xaml");
        var titleBarStart = xaml.IndexOf("<TitleBar x:Name=\"AppTitleBar\"", StringComparison.Ordinal);
        Assert.True(titleBarStart >= 0);
        var titleBarTag = xaml[titleBarStart..xaml.IndexOf('>', titleBarStart)];
        Assert.DoesNotContain(" Title=", titleBarTag);
        var labelsStart = xaml.IndexOf("x:Name=\"ToolbarLabels\"", StringComparison.Ordinal);
        Assert.DoesNotContain("Visibility=", xaml[labelsStart..xaml.IndexOf('>', labelsStart)]);

        var window = Source("MainWindow.xaml.cs");
        Assert.Contains("ToolbarTitle.Text = caption;", window);
        Assert.Contains("AutomationProperties.SetName(AppTitleBar, caption);", window);
        Assert.DoesNotContain("AppTitleBar.Title =", window);
        Assert.DoesNotContain("ToolbarLabels.Visibility", window);
    }

    [Fact]
    public void Settings_picker_displays_the_effective_choice_and_showing_it_does_not_save()
    {
        var picker = SettingsWindowSource.Method("private FrameworkElement ChoiceControl(");
        var read = picker.IndexOf("var selected = editor.ChoiceValue(field.Key);", StringComparison.Ordinal);
        var select = picker.IndexOf("combo.SelectedItem = options.FirstOrDefault(Matches);", StringComparison.Ordinal);
        Assert.True(read >= 0 && select > read);
        var write = picker[picker.IndexOf("combo.SelectionChanged +=", StringComparison.Ordinal)..];
        Assert.InRange(write.IndexOf("Ignore(", StringComparison.Ordinal), 0, write.IndexOf("RunAsync(", StringComparison.Ordinal));
        Assert.Contains("closed || refreshing || (pending == 0 && unchanged)", SettingsWindowSource.Read());
        Assert.Contains("refreshing = true;", SettingsWindowSource.Method("private void RefreshPage()"));
        Assert.DoesNotContain("editor.SetAsync(\"toolbarMode\"", SettingsWindowSource.Read());
    }

    private static string Source(string file)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "AgTerm.slnx")))
                return File.ReadAllText(Path.Combine(directory.FullName, "src", "AgTerm.App", file));
        throw new InvalidOperationException("Repository root not found.");
    }
}
