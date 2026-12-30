using AgTerm.Core.Model;

namespace AgTerm.Core.Tests.Model;

/// <summary>How the Settings window groups the fields and what each row shows.</summary>
public sealed class SettingsEditorLayoutTests : IDisposable
{
    private readonly string directory = Directory.CreateTempSubdirectory("agterm-settings-layout-").FullName;
    private SettingsStore Store => new(directory);
    public void Dispose() => Directory.Delete(directory, recursive: true);

    private SettingsEditor Editor(string json = "{}")
    {
        File.WriteAllText(Store.FilePath, json);
        return new SettingsEditor(new SettingsCoordinator(Store));
    }

    private static string[] Describe(string tab) =>
    [
        .. SettingsEditor.Layout(tab).SelectMany(section => new[] { $"[{section.Name}]" }.Concat(
            section.Rows.Select(row => row.Elements is { } elements ? $"{elements} elements"
                : string.Join("+", row.Fields.Select(field => field.Key))))),
    ];

    [Fact]
    public void General_groups_the_mouse_and_the_sessions()
    {
        Assert.Equal(["[Mouse]", "mouseScrollMultiplier", "rightClickPaste", "copyOnSelect", "linkOpenMode",
            "workspaceRowClickExpands",
            "[Sessions]", "newSessionDirectory", "newSessionCustomDirectory", "newSessionPlacement",
            "restoreRunningCommand", "resumeAgentSessions", "restoreScrollback", "confirmCloseSession", "confirmQuit",
            "closeOnShellExit", "closeGraceUndoEnabled", "flaggedViewLayout", "inheritGlobalGhosttyConfig"],
            Describe("General"));
    }

    [Fact]
    public void Appearance_groups_the_terminal_and_the_window_and_shares_the_font_and_cursor_rows()
    {
        Assert.Equal(["[Terminal]", "fontFamily+fontSize", "cursorStyle+cursorBlink", "theme", "followSystemAppearance",
            "darkTheme",
            "[Window]", "toolbarMode", "backgroundOpacity", "backgroundBlur", "ignoreReduceTransparency", "overlayOpacity", "sidebarBackgroundShift",
            "sidebarThemeStyle", "sidebarFontSize", "interfaceFontSize", "inactivePaneMuteStrength"],
            Describe("Appearance"));
        Assert.Equal(["Font", "Cursor"], SettingsEditor.Layout("Appearance")[0].Rows.Take(2).Select(row => row.Label));
    }

    [Fact]
    public void Interface_lists_the_elements_of_each_surface_in_its_own_section()
    {
        Assert.Equal(["[Title bar]", "TitleBar elements",
            "[Sidebar]", "Sidebar elements", "sessionInfoDisplay", "autoHideSidebarInactiveWindows",
            "[Quick terminal]", "quickTerminalSizePercent"], Describe("Interface"));
    }

    [Fact]
    public void Notifications_have_one_section_without_a_name()
    {
        Assert.Equal(["[]", "notificationsEnabled", "notificationBadgeEnabled", "dockBounce", "notificationSoundName",
            "attentionButtonEnabled"], Describe("Notifications"));
    }

    [Fact]
    public void Agent_status_puts_the_color_and_shape_of_a_status_in_one_row()
    {
        Assert.Equal(["[Colors and shapes]", "activeStatusColorHex+activeStatusShape",
            "blockedStatusColorHex+blockedStatusShape", "completedStatusColorHex+completedStatusShape",
            "[Sound]", "blockedStatusSoundName",
            "[Typing]", "statusReset",
            "[Navigation]", "attentionIncludesActive", "attentionNavigationAcrossWindows", "autoFollowAttention",
            "autoFollowStayOnActive"], Describe("Agent Status"));
        Assert.Equal(["Active", "Blocked", "Completed"],
            SettingsEditor.Layout("Agent Status")[0].Rows.Select(row => row.Label));
    }

    [Fact]
    public void Key_mapping_holds_the_layout_conversion_and_the_config_directory()
    {
        Assert.Equal(["[Keyboard layout]", "layoutConversionPair", "terminalInputSource", "[Configuration files]", "configDirectory"],
            Describe("Key Mapping"));
    }

    [Fact]
    public void Every_field_is_in_exactly_one_row_apart_from_the_interface_elements()
    {
        var keys = SettingsEditor.Tabs.SelectMany(SettingsEditor.Layout).SelectMany(section => section.Rows)
            .Where(row => row.Elements is null).SelectMany(row => row.Fields).Select(field => field.Key);
        Assert.Equal(SettingsEditor.Fields.Select(field => field.Key).Where(key => key != "hiddenInterfaceElements").Order(),
            keys.Order());
    }

    [Fact]
    public async Task The_custom_directory_row_shows_only_for_the_custom_choice()
    {
        var editor = Editor();
        Assert.False(editor.IsVisible("newSessionCustomDirectory"));
        await editor.SetAsync("newSessionDirectory", "custom");
        Assert.True(editor.IsVisible("newSessionCustomDirectory"));
        Assert.True(editor.IsVisible("newSessionDirectory"));
    }

    [Fact]
    public async Task Following_windows_adds_the_dark_theme_row_and_renames_the_theme_row()
    {
        var editor = Editor("""{"theme":"agterm"}""");
        var theme = SettingsEditor.Fields.Single(field => field.Key == "theme");
        Assert.Equal("Theme", editor.LabelFor(theme));
        Assert.False(editor.IsVisible("darkTheme"));

        await editor.SetFollowingAsync(true, systemDark: false);

        Assert.Equal("Light theme", editor.LabelFor(theme));
        Assert.True(editor.IsVisible("darkTheme"));
    }

    [Fact]
    public async Task Blur_needs_a_translucent_background()
    {
        var editor = Editor();
        Assert.False(editor.IsEnabled("backgroundBlur"));
        await editor.SetAsync("backgroundOpacity", 0.8);
        Assert.True(editor.IsEnabled("backgroundBlur"));
    }

    [Theory]
    [InlineData("{}", "fontSize", false)]
    [InlineData("""{"fontSize":14}""", "fontSize", false)]
    [InlineData("""{"fontSize":15}""", "fontSize", true)]
    [InlineData("""{"rightClickPaste":true}""", "rightClickPaste", false)]
    [InlineData("""{"rightClickPaste":false}""", "rightClickPaste", true)]
    [InlineData("""{"copyOnSelect":"selection"}""", "copyOnSelect", false)]
    [InlineData("""{"copyOnSelect":"off"}""", "copyOnSelect", true)]
    [InlineData("""{"cursorBlink":false}""", "cursorBlink", true)]
    [InlineData("""{"compactToolbar":false}""", "toolbarMode", true)]
    [InlineData("""{"compactToolbar":true}""", "toolbarMode", false)]
    [InlineData("""{"toolbarMode":"hidden"}""", "toolbarMode", false)]
    [InlineData("""{"theme":"agterm"}""", "theme", true)]
    [InlineData("""{"theme":"agterm","darkTheme":"agterm","followSystemAppearance":true}""", "theme", false)]
    [InlineData("""{"theme":"agterm","darkTheme":"agterm","followSystemAppearance":true}""", "darkTheme", false)]
    [InlineData("""{"theme":"agterm","darkTheme":"agterm","followSystemAppearance":true}""", "followSystemAppearance", true)]
    [InlineData("""{"layoutConversionPair":["00000409","00000419"]}""", "layoutConversionPair", false)]
    [InlineData("""{"hiddenInterfaceElements":["scratch"]}""", "hiddenInterfaceElements", false)]
    [InlineData("""{"inheritGlobalGhosttyConfig":true}""", "inheritGlobalGhosttyConfig", false)]
    [InlineData("""{"overlayOpacity":1}""", "overlayOpacity", true)]
    [InlineData("""{"autoFollowStayOnActive":true}""", "autoFollowStayOnActive", true)]
    public void A_field_can_be_reset_only_when_its_stored_value_differs_from_the_default(string json, string key, bool expected)
    {
        Assert.Equal(expected, Editor(json).CanReset(key));
    }

    [Theory]
    [InlineData("mouseScrollMultiplier", 3d, "3x")]
    [InlineData("mouseScrollMultiplier", 2.5, "2.5x")]
    [InlineData("backgroundOpacity", 0.85, "85%")]
    [InlineData("overlayOpacity", 0.286, "29%")]
    [InlineData("overlayOpacity", null, "Theme default")]
    [InlineData("sidebarBackgroundShift", 5d, "None")]
    [InlineData("sidebarBackgroundShift", 3d, "Lighter 2")]
    [InlineData("sidebarBackgroundShift", 6d, "Darker 1")]
    [InlineData("backgroundBlur", 40d, "40")]
    [InlineData("inactivePaneMuteStrength", 5d, "5")]
    public void A_slider_names_its_value(string key, double? value, string text)
    {
        var field = SettingsEditor.Fields.Single(field => field.Key == key);
        Assert.Equal(SettingControl.Slider, field.Control);
        Assert.Equal(text, field.TextFor(value));
    }

    [Fact]
    public void The_number_of_a_field_falls_back_to_its_default()
    {
        var editor = Editor("""{"backgroundOpacity":0.4}""");
        Assert.Equal(0.4, editor.NumberValue("backgroundOpacity"));
        Assert.Equal(3, editor.NumberValue("mouseScrollMultiplier"));
        Assert.Equal(14, editor.NumberValue("fontSize"));
        Assert.Null(editor.NumberValue("overlayOpacity"));
    }

    [Fact]
    public void No_choice_list_names_the_default_twice()
    {
        foreach (var field in SettingsEditor.Fields.Where(field => field.Choices is not null))
        {
            Assert.Equal(field.Choices!.Length, field.Choices.Select(choice => choice.Label).Distinct().Count());
            Assert.DoesNotContain(field.Choices, choice => choice.Label.StartsWith("Default (", StringComparison.Ordinal));
            if (field.Choices.Any(choice => choice.Value is null))
                Assert.DoesNotContain(field.Choices, choice => choice.Value is not null && Equals(choice.Value, field.Default));
        }
    }

    [Theory]
    [InlineData("newSessionDirectory", "home", "Home directory")]
    [InlineData("copyOnSelect", "selection", "Selection buffer")]
    [InlineData("closeOnShellExit", "graceful", "Successful exit only")]
    [InlineData("activeStatusShape", "circle", "Circle")]
    [InlineData("statusReset", "firstKey", "On first key")]
    public async Task A_stored_default_shows_as_the_one_default_choice(string key, string stored, string label)
    {
        var editor = Editor($$"""{"{{key}}":"{{stored}}"}""");
        var selected = editor.ChoiceValue(key);
        Assert.Equal(label, SettingsEditor.Fields.Single(field => field.Key == key).Choices!
            .Single(choice => choice.Value == selected).Label);
        await editor.SetAsync(key, stored);
        Assert.Null(editor.Value(key));
    }

    [Fact]
    public void Interface_elements_have_upstream_names_and_text_only_elements_come_first()
    {
        string[] Names(InterfaceElementSection section) =>
            [.. InterfaceElementExtensions.SettingsOrder(section).Select(element => element.DisplayName())];

        Assert.Equal(["Workspace name", "Session name", "Window name", "Session context", "Sidebar toggle",
            "Recent sessions", "Scratch terminal", "Split view", "Hide overlays", "Dashboard", "Quick terminal",
            "Custom commands"], Names(InterfaceElementSection.TitleBar));
        Assert.Equal(["New workspace", "New session", "Flagged view", "Workspace filter", "Workspace add-session",
            "Workspace icons", "Session icons", "Session flags", "Agent icons"], Names(InterfaceElementSection.Sidebar));
    }
}
