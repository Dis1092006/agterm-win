namespace AgTerm.Xterm.Tests;

/// <summary>The App project has no WinUI tests: this reads the Settings window source for the wiring of the layout pair control.</summary>
public sealed class LayoutPairSettingsWiringSourceTests
{
    [Fact]
    public void The_control_reads_the_choice_from_the_editor_and_saves_through_it()
    {
        var control = ControlSource();

        Assert.Contains("editor.LayoutPair(installedLayouts)", control);
        Assert.Contains("editor.SetLayoutConversionPairAsync(choice.SelectAutomatic().ToSetting())", control);
        Assert.Contains("editor.SetLayoutConversionPairAsync(choice.SelectPair().ToSetting())", control);
        Assert.Contains("editor.SetLayoutConversionPairAsync(pick(picked.Id).ToSetting())", control);
        Assert.Contains("choice.PickFirst", control);
        Assert.Contains("choice.PickSecond", control);
    }

    [Fact]
    public void Layouts_come_from_the_system_list_and_are_shown_by_display_name()
    {
        var source = Source();

        Assert.Contains("InstalledInfo()", source);
        Assert.Contains("DisplayName", ControlSource());
    }

    [Fact]
    public void The_lists_and_the_pair_radio_follow_the_model()
    {
        var control = ControlSource();

        Assert.Contains("choice.CanChoosePair", control);
        Assert.Contains("!choice.IsAutomatic", control);
    }

    [Fact]
    public void Automatic_is_the_default_so_the_row_has_no_use_default_button()
    {
        var source = Source();
        var condition = source[..source.IndexOf("var reset = Button(\"Use default\"", StringComparison.Ordinal)];
        condition = condition[condition.LastIndexOf("if (field.Editable", StringComparison.Ordinal)..];

        Assert.Contains("SettingControl.LayoutPair", condition);
    }

    private static string ControlSource()
    {
        var source = Source();
        Assert.Contains("case SettingControl.LayoutPair:", source);
        var start = source.IndexOf("private FrameworkElement LayoutPairControl(", StringComparison.Ordinal);
        Assert.True(start >= 0, "SettingsWindow has no layout pair control.");
        var end = source.IndexOf("private async Task RunAsync(", start, StringComparison.Ordinal);
        return source[start..end];
    }

    private static string Source()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "AgTerm.slnx")))
                return File.ReadAllText(Path.Combine(directory.FullName, "src", "AgTerm.App", "SettingsWindow.cs"));
        throw new DirectoryNotFoundException("Repository root not found.");
    }
}
