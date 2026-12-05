namespace AgTerm.Xterm.Tests;

/// <summary>The App project has no WinUI tests: this reads the Settings window source for the wiring of the layout pair control.</summary>
public sealed class LayoutPairSettingsWiringSourceTests
{
    [Fact]
    public void The_control_reads_the_choice_from_the_editor_and_saves_through_it()
    {
        var control = ControlSource();

        Assert.Contains("editor.LayoutPair(InstalledLayoutsOrEmpty())", control);
        Assert.Contains("editor.SetLayoutConversionPairAsync(choice.SelectAutomatic().ToSetting())", control);
        Assert.Contains("editor.SetLayoutConversionPairAsync(choice.SelectPair().ToSetting())", control);
        Assert.Contains("editor.SetLayoutConversionPairAsync(pick(picked.Id).ToSetting())", control);
        Assert.Contains("choice.PickFirst", control);
        Assert.Contains("choice.PickSecond", control);
    }

    [Fact]
    public void The_radios_save_when_checked_so_arrow_keys_save_too_and_building_the_row_does_not()
    {
        var control = ControlSource();

        Assert.Contains("automatic.Checked +=", control);
        Assert.Contains("pair.Checked +=", control);
        Assert.DoesNotContain("pair.Click +=", control);
        Assert.Contains("closed || !automatic.IsLoaded", control);
        Assert.Contains("closed || !pair.IsLoaded", control);
    }

    [Fact]
    public void A_click_on_Automatic_clears_a_saved_pair_that_already_shows_as_Automatic()
    {
        var control = ControlSource();

        Assert.Contains("automatic.Click +=", control);
        Assert.Contains("closed || !choice.IsAutomatic || !editor.HasStoredLayoutConversionPair", control);
        Assert.Contains("editor.SetLayoutConversionPairAsync(null)", control);
    }

    [Fact]
    public void A_failing_layout_lookup_gives_an_empty_list_and_is_traced()
    {
        var source = Source();
        var method = source.IndexOf("IReadOnlyList<KeyboardLayoutInfo> InstalledLayoutsOrEmpty()", StringComparison.Ordinal);
        Assert.True(method >= 0, "SettingsWindow has no guarded layout lookup.");
        var body = source[method..source.IndexOf("private ", method + 10, StringComparison.Ordinal)];

        Assert.Contains("catch (Exception", body);
        Assert.Contains("Trace.TraceError", body);
        Assert.Contains("InstalledInfo()", body);
        Assert.Contains("InstalledLayoutsOrEmpty()", ControlSource());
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
