using AgTerm.Core.Model;
using AgTerm.Core.Protocol;

namespace AgTerm.Core.Tests.Model;

/// <summary>
/// AppSettings + SettingsStore — the port of agtermCore AppSettings.swift / SettingsStore.swift
/// (spec §8, parity/surface.json#settings): all-optional camelCase fields, null omitted from the
/// JSON, no version field (optionality IS the forward-compat mechanism), seeded default theme on a
/// fresh install, and the host-free formulas the sidebar consumes.
/// </summary>
public class AppSettingsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("agterm-settings-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string FilePath => Path.Combine(_dir, "settings.json");

    [Theory]
    [InlineData(null, null, ToolbarMode.Compact)]
    [InlineData(null, false, ToolbarMode.Normal)]
    [InlineData(null, true, ToolbarMode.Compact)]
    [InlineData("normal", true, ToolbarMode.Normal)]
    [InlineData("compact", false, ToolbarMode.Compact)]
    [InlineData("hidden", false, ToolbarMode.Compact)]
    [InlineData("future", false, ToolbarMode.Normal)]
    [InlineData("future", null, ToolbarMode.Compact)]
    [InlineData("Normal", null, ToolbarMode.Compact)]
    [InlineData("normal ", null, ToolbarMode.Compact)]
    public void Toolbar_mode_resolves_windows_modes_and_legacy_fallback(
        string? raw, bool? legacy, ToolbarMode expected)
    {
        var settings = new AppSettings { ToolbarMode = raw, CompactToolbar = legacy };
        Assert.Equal(expected, settings.EffectiveToolbarMode());
        Assert.Equal(raw, settings.ToolbarMode);
        Assert.Equal(legacy, settings.CompactToolbar);
    }

    [Fact]
    public void Load_with_no_file_seeds_the_default_theme()
    {
        var settings = new SettingsStore(_dir).Load();
        Assert.Equal("agterm", settings.Theme);
        Assert.Null(settings.FontFamily);
        Assert.Null(settings.SidebarFontSize);
    }

    [Fact]
    public void Load_with_corrupt_json_recovers_the_seeded_default()
    {
        File.WriteAllText(FilePath, "{ not json");
        var settings = new SettingsStore(_dir).Load();
        Assert.Equal("agterm", settings.Theme);
    }

    [Fact]
    public void An_existing_file_without_theme_is_not_silently_rethemed()
    {
        File.WriteAllText(FilePath, """{"fontSize":15}""");
        var settings = new SettingsStore(_dir).Load();
        Assert.Null(settings.Theme);
        Assert.Equal(15, settings.FontSize);
    }

    [Fact]
    public void Unknown_keys_do_not_fail_the_load()
    {
        File.WriteAllText(FilePath, """{"fontSize":15,"someFutureKey":{"nested":true}}""");
        Assert.Equal(15, new SettingsStore(_dir).Load().FontSize);
    }

    [Fact]
    public void Save_omits_null_fields_and_uses_camelCase()
    {
        var store = new SettingsStore(_dir);
        store.Save(new AppSettings { Theme = "agterm", SidebarBackgroundShift = 7 });
        var json = File.ReadAllText(FilePath);
        Assert.Contains("\"theme\":\"agterm\"", json);
        Assert.Contains("\"sidebarBackgroundShift\":7", json);
        Assert.DoesNotContain("fontFamily", json);
        Assert.DoesNotContain("null", json);
        Assert.DoesNotContain("version", json);
    }

    [Theory]
    [InlineData(null, SidebarThemeStyle.Off)]
    [InlineData("off", SidebarThemeStyle.Off)]
    [InlineData("row", SidebarThemeStyle.Row)]
    [InlineData("swatch", SidebarThemeStyle.Off)]
    [InlineData("label", SidebarThemeStyle.Label)]
    [InlineData("Label", SidebarThemeStyle.Off)]
    [InlineData("Row", SidebarThemeStyle.Off)]
    [InlineData("label ", SidebarThemeStyle.Off)]
    [InlineData("stripe", SidebarThemeStyle.Off)]
    [InlineData("", SidebarThemeStyle.Off)]
    public void Sidebar_theme_style_reads_exact_values_and_falls_back_to_off(string? raw, SidebarThemeStyle expected) =>
        Assert.Equal(expected, new AppSettings { SidebarThemeStyle = raw }.EffectiveSidebarThemeStyle());

    [Theory]
    [InlineData("""{"sidebarThemeColors":true}""", SidebarThemeStyle.Off)]
    [InlineData("""{"sidebarThemeColors":false}""", SidebarThemeStyle.Off)]
    [InlineData("""{"sidebarThemeColors":false,"sidebarThemeStyle":"label"}""", SidebarThemeStyle.Label)]
    [InlineData("""{"sidebarThemeColors":true,"sidebarThemeStyle":"row"}""", SidebarThemeStyle.Row)]
    public void The_retired_sidebar_theme_colors_key_is_ignored(string json, SidebarThemeStyle expected)
    {
        File.WriteAllText(FilePath, json);
        var settings = new SettingsStore(_dir).Load();
        Assert.Equal(expected, settings.EffectiveSidebarThemeStyle());
        Assert.DoesNotContain("sidebarThemeColors", ControlJson.Serialize(settings));
    }

    [Fact]
    public void Settings_that_differ_only_in_sidebar_theme_style_are_not_equal() =>
        Assert.NotEqual(new AppSettings(), new AppSettings { SidebarThemeStyle = "label" });

    // upstream 902cd853 + f8c3eba3: flaggedViewLayoutDefaultsToFlatResolvesTolerantlyAndIsNotAGhosttyKey
    [Fact]
    public void Flagged_view_layout_defaults_to_flat_and_resolves_tolerantly()
    {
        Assert.Null(new AppSettings().FlaggedViewLayout);
        Assert.Equal(FlaggedViewLayout.Flat, new AppSettings().EffectiveFlaggedViewLayout);
        var store = new SettingsStore(_dir);
        foreach (var layout in FlaggedViewLayouts.All)
        {
            store.Save(new AppSettings { FlaggedViewLayout = layout.RawValue() });
            Assert.Contains($"\"flaggedViewLayout\":\"{layout.RawValue()}\"", File.ReadAllText(FilePath));
            Assert.Equal(layout, store.Load().EffectiveFlaggedViewLayout);
        }
        Assert.Equal(FlaggedViewLayout.Flat, new AppSettings { FlaggedViewLayout = "outline" }.EffectiveFlaggedViewLayout);
        Assert.Equal(FlaggedViewLayout.Flat, new AppSettings { FlaggedViewLayout = "Tree" }.EffectiveFlaggedViewLayout);
        File.WriteAllText(FilePath, """{ "fontSize": 16 }""");
        Assert.Equal(FlaggedViewLayout.Flat, store.Load().EffectiveFlaggedViewLayout);
        Assert.Equal(["Flat list", "Flat list, names only", "Workspace tree"], FlaggedViewLayouts.All.Select(l => l.DisplayName()));
        Assert.Equal(["flat", "plain", "tree"], FlaggedViewLayouts.All.Select(l => l.RawValue()));
        Assert.NotEqual(new AppSettings(), new AppSettings { FlaggedViewLayout = "tree" });
    }

    // upstream e597b63e + f60c20db: linkOpenMode defaults to the browser and resolves tolerantly
    [Fact]
    public void Link_open_mode_defaults_to_the_browser_and_resolves_tolerantly()
    {
        Assert.Null(new AppSettings().LinkOpenMode);
        Assert.Equal(LinkOpenMode.Browser, new AppSettings().EffectiveLinkOpenMode);
        var store = new SettingsStore(_dir);
        foreach (var mode in LinkOpenModes.All)
        {
            store.Save(new AppSettings { LinkOpenMode = mode.RawValue() });
            Assert.Contains($"\"linkOpenMode\":\"{mode.RawValue()}\"", File.ReadAllText(FilePath));
            Assert.Equal(mode, store.Load().EffectiveLinkOpenMode);
        }
        Assert.Equal(LinkOpenMode.Browser, new AppSettings { LinkOpenMode = "tab" }.EffectiveLinkOpenMode);
        Assert.Equal(LinkOpenMode.Browser, new AppSettings { LinkOpenMode = "Overlay" }.EffectiveLinkOpenMode);
        Assert.Equal(["browser", "overlay", "overlay95", "overlay75", "overlay50"], LinkOpenModes.All.Select(m => m.RawValue()));
        Assert.Equal(["Browser", "Session overlay", "Session overlay at 95%", "Session overlay at 75%", "Session overlay at 50%"],
                     LinkOpenModes.All.Select(m => m.DisplayName()));
        Assert.Equal([null, null, 95, 75, 50], LinkOpenModes.All.Select(m => m.OverlaySizePercent()));
        Assert.NotEqual(new AppSettings(), new AppSettings { LinkOpenMode = "overlay" });
    }

    // upstream 9a0e14d9: newSessionPlacement defaults to the end and resolves tolerantly
    [Fact]
    public void New_sessions_go_to_the_end_unless_the_placement_is_after_current()
    {
        Assert.False(new AppSettings().NewSessionsGoAfterCurrent);
        var store = new SettingsStore(_dir);
        store.Save(new AppSettings { NewSessionPlacement = "afterCurrent" });
        Assert.Contains("\"newSessionPlacement\":\"afterCurrent\"", File.ReadAllText(FilePath));
        Assert.True(store.Load().NewSessionsGoAfterCurrent);
        Assert.False(new AppSettings { NewSessionPlacement = "end" }.NewSessionsGoAfterCurrent);
        Assert.False(new AppSettings { NewSessionPlacement = "aftercurrent" }.NewSessionsGoAfterCurrent);
        Assert.NotEqual(new AppSettings(), new AppSettings { NewSessionPlacement = "afterCurrent" });
    }

    // upstream bc345ee3 has it on by default; the port folds on the first click, so on would leave a
    // workspace without the double-click rename
    [Fact]
    public void A_workspace_row_click_expands_only_when_turned_on()
    {
        Assert.False(new AppSettings().EffectiveWorkspaceRowClickExpands);
        var store = new SettingsStore(_dir);
        store.Save(new AppSettings { WorkspaceRowClickExpands = true });
        Assert.Contains("\"workspaceRowClickExpands\":true", File.ReadAllText(FilePath));
        Assert.True(store.Load().EffectiveWorkspaceRowClickExpands);
        Assert.NotEqual(new AppSettings(), new AppSettings { WorkspaceRowClickExpands = true });
    }

    // upstream 2683dbdc: a percent that is not one of the choices reads as the built-in size
    [Fact]
    public void The_quick_terminal_size_is_one_of_the_choices_or_the_default()
    {
        Assert.Null(new AppSettings().EffectiveQuickTerminalSizePercent);
        var store = new SettingsStore(_dir);
        store.Save(new AppSettings { QuickTerminalSizePercent = 70 });
        Assert.Contains("\"quickTerminalSizePercent\":70", File.ReadAllText(FilePath));
        Assert.Equal(70, store.Load().EffectiveQuickTerminalSizePercent);
        Assert.Equal([40, 50, 60, 70, 80, 90], AppSettings.QuickTerminalSizePercentChoices);
        Assert.All(AppSettings.QuickTerminalSizePercentChoices, percent =>
            Assert.Equal(percent, new AppSettings { QuickTerminalSizePercent = percent }.EffectiveQuickTerminalSizePercent));
        Assert.All([75, 400, 0, -40], percent =>
            Assert.Null(new AppSettings { QuickTerminalSizePercent = percent }.EffectiveQuickTerminalSizePercent));
        Assert.NotEqual(new AppSettings(), new AppSettings { QuickTerminalSizePercent = 70 });
    }

    // upstream 46a5386a, without block_hollow, which it does not offer either
    [Fact]
    public void The_cursor_style_is_a_block_unless_a_known_shape_is_stored()
    {
        Assert.Equal(CursorStyle.Block, new AppSettings().EffectiveCursorStyle);
        var store = new SettingsStore(_dir);
        foreach (var style in CursorStyles.All)
        {
            store.Save(new AppSettings { CursorStyle = style.RawValue() });
            Assert.Contains($"\"cursorStyle\":\"{style.RawValue()}\"", File.ReadAllText(FilePath));
            Assert.Equal(style, store.Load().EffectiveCursorStyle);
        }
        Assert.Equal(["block", "bar", "underline"], CursorStyles.All.Select(style => style.RawValue()));
        Assert.Equal(["Block", "Bar", "Underline"], CursorStyles.All.Select(style => style.DisplayName()));
        store.Save(new AppSettings { CursorStyle = "block_hollow" });
        Assert.Equal(CursorStyle.Block, store.Load().EffectiveCursorStyle);
        Assert.Equal("block_hollow", store.Load().CursorStyle);
        Assert.Equal(CursorStyle.Block, new AppSettings { CursorStyle = "Bar" }.EffectiveCursorStyle);
        Assert.NotEqual(new AppSettings(), new AppSettings { CursorStyle = "bar" });
    }

    [Theory]
    [InlineData(true, "\"cursorBlink\":true")]
    [InlineData(false, "\"cursorBlink\":false")]
    public void The_cursor_blink_is_stored_only_when_set(bool blink, string json)
    {
        var store = new SettingsStore(_dir);
        store.Save(new AppSettings { CursorBlink = blink });
        Assert.Contains(json, File.ReadAllText(FilePath));
        Assert.Equal(blink, store.Load().CursorBlink);
        store.Save(new AppSettings());
        Assert.DoesNotContain("cursorBlink", File.ReadAllText(FilePath));
        Assert.NotEqual(new AppSettings(), new AppSettings { CursorBlink = blink });
    }

    // upstream 6b74787a: its own size, not the sidebar's
    [Fact]
    public void The_interface_font_size_is_stored_apart_from_the_sidebar_size()
    {
        var store = new SettingsStore(_dir);
        store.Save(new AppSettings { InterfaceFontSize = 18 });
        Assert.Contains("\"interfaceFontSize\":18", File.ReadAllText(FilePath));
        Assert.Equal(18, store.Load().EffectiveInterfaceFontSize);
        Assert.Null(store.Load().SidebarFontSize);
        Assert.Equal(14, new AppSettings { SidebarFontSize = 20 }.EffectiveInterfaceFontSize);
        Assert.Equal(20, new AppSettings { InterfaceFontSize = 99 }.EffectiveInterfaceFontSize);
        Assert.Equal(9, new AppSettings { InterfaceFontSize = 2 }.EffectiveInterfaceFontSize);
        Assert.NotEqual(new AppSettings(), new AppSettings { InterfaceFontSize = 18 });
    }

    // upstream SettingsModel.setLinkOpenMode: the browser is stored as absent
    [Fact]
    public void Writing_the_browser_link_mode_removes_the_key()
    {
        Assert.Equal("overlay75", LinkOpenMode.Overlay75.WriteTo(new AppSettings()).LinkOpenMode);
        Assert.Null(LinkOpenMode.Browser.WriteTo(new AppSettings { LinkOpenMode = "overlay" }).LinkOpenMode);
    }

    // a clicked markdown file opens at 95% when links go to the browser, else at the mode's size (upstream 14e75f43)
    [Fact]
    public void The_markdown_link_size_follows_the_link_mode()
    {
        Assert.Equal([95, null, 95, 75, 50], LinkOpenModes.All.Select(m => m.MarkdownSizePercent()));
    }

    // upstream SettingsModel.setFlaggedViewLayout: flat is stored as absent, every other layout as its raw value
    [Fact]
    public void Writing_a_flagged_view_layout_stores_flat_as_absent()
    {
        var keep = new AppSettings { FontSize = 15, FlaggedViewLayout = "plain" };
        Assert.Null(FlaggedViewLayout.Flat.WriteTo(keep).FlaggedViewLayout);
        Assert.Equal("tree", FlaggedViewLayout.Tree.WriteTo(keep).FlaggedViewLayout);
        Assert.Equal("plain", FlaggedViewLayout.Plain.WriteTo(new AppSettings()).FlaggedViewLayout);
        Assert.Equal(15, FlaggedViewLayout.Tree.WriteTo(keep).FontSize);
    }

    // upstream 80f822bf: sessionInfoDisplayDefaultsToAlwaysResolvesTolerantlyAndIsNotAGhosttyKey
    [Fact]
    public void Session_info_display_defaults_to_always_and_resolves_tolerantly()
    {
        Assert.Null(new AppSettings().SessionInfoDisplay);
        Assert.Equal(SessionInfoDisplay.Always, new AppSettings().EffectiveSessionInfoDisplay);
        var store = new SettingsStore(_dir);
        foreach (var display in SessionInfoDisplays.All)
        {
            store.Save(new AppSettings { SessionInfoDisplay = display.RawValue() });
            Assert.Contains($"\"sessionInfoDisplay\":\"{display.RawValue()}\"", File.ReadAllText(FilePath));
            Assert.Equal(display, store.Load().EffectiveSessionInfoDisplay);
        }
        Assert.Equal(SessionInfoDisplay.Always, new AppSettings { SessionInfoDisplay = "sometimes" }.EffectiveSessionInfoDisplay);
        Assert.Equal(SessionInfoDisplay.Always, new AppSettings { SessionInfoDisplay = "Flagged" }.EffectiveSessionInfoDisplay);
        File.WriteAllText(FilePath, """{ "fontSize": 16 }""");
        Assert.Equal(SessionInfoDisplay.Always, store.Load().EffectiveSessionInfoDisplay);
        Assert.Equal(["Always", "Flagged", "Off"], SessionInfoDisplays.All.Select(d => d.DisplayName()));
        Assert.Equal(["always", "flagged", "off"], SessionInfoDisplays.All.Select(d => d.RawValue()));
        Assert.NotEqual(new AppSettings(), new AppSettings { SessionInfoDisplay = "off" });
    }

    [Fact]
    public void Save_writes_sidebar_theme_style_only_when_set()
    {
        var store = new SettingsStore(_dir);
        store.Save(new AppSettings { SidebarThemeStyle = "label" });
        Assert.Contains("\"sidebarThemeStyle\":\"label\"", File.ReadAllText(FilePath));

        store.Save(new AppSettings());
        Assert.DoesNotContain("sidebarThemeStyle", File.ReadAllText(FilePath));
    }

    [Fact]
    public void Round_trip_preserves_every_field_kind()
    {
        var store = new SettingsStore(_dir);
        var settings = new AppSettings
        {
            FontFamily = "Cascadia Mono",
            FontSize = 13.5,
            Theme = "3024 Night",
            DarkTheme = "Adwaita Dark",
            FollowSystemAppearance = true,
            BackgroundOpacity = 0.9,
            BackgroundBlur = 20,
            IgnoreReduceTransparency = true,
            NotificationsEnabled = false,
            NotificationBadgeEnabled = false,
            ToolbarMode = "hidden",
            CompactToolbar = false,
            ActiveStatusColorHex = "#112233",
            BlockedStatusColorHex = "#445566",
            CompletedStatusColorHex = "#778899",
            ActiveStatusShape = "star",
            BlockedStatusShape = "triangle",
            CompletedStatusShape = "diamond",
            ConfigDirectory = "C:\\cfg",
            MouseScrollMultiplier = 2,
            InactivePaneMuteStrength = 3,
            SidebarBackgroundShift = 8,
            RestoreRunningCommand = true,
            InheritGlobalGhosttyConfig = true,
            AttentionButtonEnabled = true,
            DockBounce = "once",
            NotificationSoundName = "Glass",
            BlockedStatusSoundName = "Basso",
            RightClickPaste = false,
            NewSessionDirectory = "custom",
            NewSessionCustomDirectory = "C:\\work",
            ConfirmCloseSession = true,
            CloseGraceUndoEnabled = false,
            AutoFollowAttention = "s30",
            AutoFollowStayOnActive = true,
            SidebarFontSize = 15,
            InterfaceFontSize = 16,
            CursorStyle = "bar",
            CursorBlink = false,
            HiddenInterfaceElements = new[] { "flaggedView", "someFutureElement" },
            AutoHideSidebarInactiveWindows = true,
            SidebarThemeStyle = "label",
            RestoreScrollback = false,
            CopyOnSelect = "off",
            SessionInfoDisplay = "flagged",
            FlaggedViewLayout = "tree",
            ResumeAgentSessions = true,
        };
        store.Save(settings);
        Assert.Equal(settings, new SettingsStore(_dir).Load());
    }

    [Fact]
    public void Resume_agent_sessions_is_off_unless_turned_on()
    {
        Assert.False(new AppSettings().EffectiveResumeAgentSessions);
        Assert.True(new AppSettings { ResumeAgentSessions = true }.EffectiveResumeAgentSessions);
        Assert.NotEqual(new AppSettings(), new AppSettings { ResumeAgentSessions = true });

        var store = new SettingsStore(_dir);
        store.Save(new AppSettings { ResumeAgentSessions = true });
        Assert.Contains("\"resumeAgentSessions\":true", File.ReadAllText(FilePath));
    }

    [Fact]
    public void Restore_scrollback_is_on_unless_explicitly_disabled()
    {
        Assert.True(new AppSettings().EffectiveRestoreScrollback);
        Assert.True(new AppSettings { RestoreScrollback = true }.EffectiveRestoreScrollback);
        Assert.False(new AppSettings { RestoreScrollback = false }.EffectiveRestoreScrollback);
        Assert.NotEqual(new AppSettings(), new AppSettings { RestoreScrollback = false });

        var store = new SettingsStore(_dir);
        store.Save(new AppSettings { RestoreScrollback = false });
        Assert.Contains("\"restoreScrollback\":false", File.ReadAllText(FilePath));
    }

    [Fact]
    public void Mute_opacity_scales_and_clamps()
    {
        Assert.Equal(0.0, AppSettings.MuteOpacity(0));
        Assert.Equal(0.4, AppSettings.MuteOpacity(5), 10);
        Assert.Equal(0.8, AppSettings.MuteOpacity(10), 10);
        Assert.Equal(0.0, AppSettings.MuteOpacity(-3));
        Assert.Equal(0.8, AppSettings.MuteOpacity(42), 10);
    }

    [Fact]
    public void Sidebar_shift_is_signed_from_the_neutral_center()
    {
        Assert.Equal(0.0, AppSettings.SidebarShiftAmount(5));
        Assert.Equal(-0.30, AppSettings.SidebarShiftAmount(0), 10);
        Assert.Equal(0.30, AppSettings.SidebarShiftAmount(10), 10);
        Assert.Equal(-0.30, AppSettings.SidebarShiftAmount(-9), 10);
    }

    [Fact]
    public void Sidebar_font_size_clamps_and_maps_to_row_height()
    {
        Assert.Equal(9, AppSettings.ClampSidebarFontSize(1));
        Assert.Equal(20, AppSettings.ClampSidebarFontSize(99));
        Assert.Equal(28, AppSettings.SidebarRowHeight(13)); // the historical default row
        Assert.Equal(35, AppSettings.SidebarRowHeight(20));
    }

    [Fact]
    public void Effective_status_shape_resolves_known_raws_and_ignores_unknown()
    {
        var settings = new AppSettings
        {
            ActiveStatusShape = "star",
            BlockedStatusShape = "not-a-shape",
        };
        Assert.Equal(StatusShape.Star, settings.EffectiveStatusShape(AgentStatus.Active));
        Assert.Null(settings.EffectiveStatusShape(AgentStatus.Blocked));
        Assert.Null(settings.EffectiveStatusShape(AgentStatus.Completed));
        Assert.Null(settings.EffectiveStatusShape(AgentStatus.Idle));
    }

    [Theory]
    [InlineData(null, StatusReset.FirstKey)]
    [InlineData("firstKey", StatusReset.FirstKey)]
    [InlineData("enter", StatusReset.Enter)]
    [InlineData("never", StatusReset.Never)]
    [InlineData("bogus", StatusReset.FirstKey)]
    public void Effective_status_reset_defaults_to_first_key(string? raw, StatusReset expected) =>
        Assert.Equal(expected, new AppSettings { StatusReset = raw }.EffectiveStatusReset);

    // the comparison is written by hand, so a new field is easy to leave out of it
    [Fact]
    public void Every_setting_takes_part_in_equality()
    {
        var ignored = typeof(AppSettings).GetProperties()
            .Where(property => property.IsDefined(typeof(System.Text.Json.Serialization.JsonPropertyNameAttribute), false))
            .Where(property =>
            {
                var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
                object value = type == typeof(string) ? "x"
                    : type == typeof(bool) ? true
                    : type == typeof(IReadOnlyList<string>) ? new[] { "x" }
                    : Convert.ChangeType(1, type, System.Globalization.CultureInfo.InvariantCulture);
                var changed = new AppSettings();
                property.SetValue(changed, value);
                return changed.Equals(new AppSettings());
            })
            .Select(property => property.Name);
        Assert.Empty(ignored);
    }

    [Fact]
    public void Status_reset_takes_part_in_equality()
    {
        Assert.NotEqual(new AppSettings(), new AppSettings { StatusReset = "enter" });
        Assert.Equal(new AppSettings { StatusReset = "never" }, new AppSettings { StatusReset = "never" });
    }

    [Fact]
    public void Status_color_prefers_override_then_settings_then_defaults()
    {
        var settings = new AppSettings { BlockedStatusColorHex = "#123456" };
        Assert.Equal("#ABCDEF", settings.EffectiveStatusColorHex(AgentStatus.Blocked, "#ABCDEF"));
        Assert.Equal("#123456", settings.EffectiveStatusColorHex(AgentStatus.Blocked, "no-hex"));
        Assert.Equal("#123456", settings.EffectiveStatusColorHex(AgentStatus.Blocked, null));
        Assert.Equal("#DBD9E6", settings.EffectiveStatusColorHex(AgentStatus.Active, null));
        Assert.Equal("#FF9500", new AppSettings().EffectiveStatusColorHex(AgentStatus.Blocked, null));
        Assert.Equal("#28CD41", new AppSettings().EffectiveStatusColorHex(AgentStatus.Completed, null));
    }

    [Fact]
    public void New_session_cwd_resolves_the_mode_with_home_fallbacks()
    {
        var home = "C:\\home";
        Assert.Equal(home, new AppSettings().ResolveNewSessionCwd("C:\\cur", home));
        Assert.Equal("C:\\cur", new AppSettings { NewSessionDirectory = "currentSession" }
            .ResolveNewSessionCwd("C:\\cur", home));
        Assert.Equal(home, new AppSettings { NewSessionDirectory = "currentSession" }
            .ResolveNewSessionCwd(null, home));
        Assert.Equal("C:\\work", new AppSettings
        {
            NewSessionDirectory = "custom",
            NewSessionCustomDirectory = "C:\\work",
        }.ResolveNewSessionCwd(null, home));
        Assert.Equal(home, new AppSettings { NewSessionDirectory = "future-mode" }
            .ResolveNewSessionCwd("C:\\cur", home));
    }

    [Fact]
    public void Interface_elements_carry_upstreams_raw_values_in_order()
    {
        Assert.Equal(
            ["sidebarToggle", "workspaceName", "sessionName", "windowName", "sessionContext", "recentSessions",
             "scratch", "split", "overlayToggle", "dashboard", "quickTerminal", "customCommands", "newWorkspace", "newSession", "flaggedView", "focusFilter", "workspaceAddSession",
             "workspaceIcons", "sessionIcons", "sessionFlags", "agentIcons"],
            Enum.GetValues<InterfaceElement>().Select(e => e.RawValue()));
    }

    // Windows-only: the flag glyph on a flagged session row hides on its own.
    [Fact]
    public void Session_flags_hide_independently_of_the_session_icons()
    {
        var settings = new AppSettings { HiddenInterfaceElements = ["sessionFlags"] };

        Assert.True(settings.IsInterfaceElementHidden(InterfaceElement.SessionFlags));
        Assert.False(settings.IsInterfaceElementHidden(InterfaceElement.SessionIcons));
    }

    // Windows-only: the agent icon before a session name hides on its own.
    [Fact]
    public void Agent_icons_hide_independently_of_the_session_icons()
    {
        var settings = new AppSettings { HiddenInterfaceElements = ["agentIcons"] };

        Assert.True(settings.IsInterfaceElementHidden(InterfaceElement.AgentIcons));
        Assert.False(settings.IsInterfaceElementHidden(InterfaceElement.SessionIcons));
        Assert.False(settings.IsInterfaceElementHidden(InterfaceElement.SessionFlags));
    }

    // upstream 91332589 (#865): the row icons are shown by default and hide independently
    [Theory]
    [InlineData(InterfaceElement.WorkspaceIcons, InterfaceElement.SessionIcons)]
    [InlineData(InterfaceElement.SessionIcons, InterfaceElement.WorkspaceIcons)]
    public void Row_icon_elements_hide_independently(InterfaceElement element, InterfaceElement other)
    {
        var settings = new AppSettings { HiddenInterfaceElements = [element.RawValue()] };

        Assert.True(settings.IsInterfaceElementHidden(element));
        Assert.False(settings.IsInterfaceElementHidden(other));
    }

    // upstream InterfaceElement.hiddenByDefault: the opt-in elements start hidden, the rest start shown
    [Fact]
    public void Only_the_opt_in_elements_are_hidden_by_default()
    {
        Assert.Equal([InterfaceElement.WorkspaceName, InterfaceElement.OverlayToggle, InterfaceElement.CustomCommands],
            Enum.GetValues<InterfaceElement>().Where(e => e.HiddenByDefault()));
        Assert.All(Enum.GetValues<InterfaceElement>(),
            e => Assert.Equal(e.HiddenByDefault(), new AppSettings().IsInterfaceElementHidden(e)));
    }

    // upstream resolvedHiddenInterfaceElements: the shown list alone governs an element hidden by
    // default, the hidden list alone governs the rest, and an unknown name in either is ignored
    [Fact]
    public void The_shown_list_alone_governs_an_element_hidden_by_default()
    {
        var shown = new AppSettings { ShownInterfaceElements = ["workspaceName", "teleporter"] };
        Assert.False(shown.IsInterfaceElementHidden(InterfaceElement.WorkspaceName));
        Assert.True(shown.IsInterfaceElementHidden(InterfaceElement.OverlayToggle));
        Assert.False(shown.IsInterfaceElementHidden(InterfaceElement.SessionName));

        var hidden = new AppSettings
        {
            HiddenInterfaceElements = ["workspaceName", "dashboard"],
            ShownInterfaceElements = ["workspaceName", "overlayToggle", "dashboard"],
        };
        Assert.False(hidden.IsInterfaceElementHidden(InterfaceElement.WorkspaceName));
        Assert.False(hidden.IsInterfaceElementHidden(InterfaceElement.OverlayToggle));
        Assert.True(hidden.IsInterfaceElementHidden(InterfaceElement.Dashboard));
    }

    [Fact]
    public void Shown_interface_elements_match_the_raw_value_exactly()
    {
        var settings = new AppSettings { ShownInterfaceElements = ["WorkspaceName"] };

        Assert.True(settings.IsInterfaceElementHidden(InterfaceElement.WorkspaceName));
    }

    [Fact]
    public void Shown_interface_elements_round_trip_and_are_omitted_when_unset()
    {
        var store = new SettingsStore(_dir);
        store.Save(new AppSettings());
        Assert.DoesNotContain("shownInterfaceElements", File.ReadAllText(FilePath));

        var settings = new AppSettings { ShownInterfaceElements = ["overlayToggle", "someFutureElement"] };
        store.Save(settings);
        Assert.Contains("\"shownInterfaceElements\"", File.ReadAllText(FilePath));
        var loaded = new SettingsStore(_dir).Load();
        Assert.Equal(settings, loaded);
        Assert.NotEqual(new AppSettings { ShownInterfaceElements = ["overlayToggle"] }, loaded);
    }

    [Fact]
    public void The_focus_filter_toggle_is_hidden_independently_of_the_flagged_view_toggle()
    {
        var settings = new AppSettings { HiddenInterfaceElements = ["focusFilter"] };

        Assert.True(settings.IsInterfaceElementHidden(InterfaceElement.FocusFilter));
        Assert.False(settings.IsInterfaceElementHidden(InterfaceElement.FlaggedView));
    }

    [Fact]
    public void A_listed_raw_value_hides_only_its_element()
    {
        var settings = new AppSettings { HiddenInterfaceElements = ["workspaceAddSession", "someFutureElement"] };

        Assert.True(settings.IsInterfaceElementHidden(InterfaceElement.WorkspaceAddSession));
        Assert.False(settings.IsInterfaceElementHidden(InterfaceElement.NewSession));
    }

    // upstream InterfaceElement.titlebarGroupDividers, with upstream's cases: A = recent sessions +
    // attention, B = scratch + split, C = dashboard + quick terminal
    [Theory]
    [InlineData(1, 2, 2, false, true)]
    [InlineData(1, 1, 2, false, false)]
    [InlineData(2, 2, 2, true, true)]
    [InlineData(2, 0, 2, false, true)]
    [InlineData(2, 1, 2, false, false)]
    [InlineData(2, 2, 1, true, false)]
    [InlineData(0, 2, 2, false, true)]
    [InlineData(0, 0, 2, false, false)]
    [InlineData(2, 2, 0, true, false)]
    [InlineData(0, 0, 0, false, false)]
    public void Title_bar_dividers_sit_only_between_full_groups(
        int countA, int countB, int countC, bool afterA, bool afterB)
    {
        Assert.Equal((afterA, afterB), InterfaceElementExtensions.TitlebarGroupDividers(countA, countB, countC));
    }

    [Fact]
    public void Hidden_interface_elements_match_the_raw_value_exactly()
    {
        var settings = new AppSettings { HiddenInterfaceElements = ["WorkspaceAddSession"] };

        Assert.False(settings.IsInterfaceElementHidden(InterfaceElement.WorkspaceAddSession));
    }
}
