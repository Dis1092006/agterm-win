using AgTerm.Core.Model;
using AgTerm.App;

namespace AgTerm.Xterm.Tests;

public sealed class SettingsWindowWiringTests
{
    [Fact]
    public void App_owns_one_nonpersisted_window_and_every_opener_uses_it()
    {
        var app = Source("App.xaml.cs");
        Assert.Contains("SettingsWindow? _settingsWindow", app);
        Assert.Contains("_settingsWindow ??=", app);
        Assert.Contains("_settingsWindow.ShowGeneral();", app);
        Assert.Contains("_settingsWindow?.Close();", app);
        var window = Source("MainWindow.xaml.cs");
        Assert.Contains("SettingsShortcuts.AddToManifest(keymap, manifest)", window);
        Assert.Contains("SettingsShortcuts.Opens(hotkeyState.Keymap, physical)", window);
        Assert.Contains("((App)Application.Current).OpenSettings", window);
        Assert.Contains("Click=\"OnSettingsClick\"", Source("MainWindow.xaml"));
    }

    [Fact]
    public void Settings_controls_cover_the_schema_and_use_shared_editor_and_shortcut_catalog()
    {
        var code = SettingsWindowSource.Read();
        Assert.Contains("SettingsEditor.Tabs", code);
        Assert.Contains("SettingsEditor.Layout(", code);
        foreach (var control in Enum.GetValues<SettingControl>())
            Assert.Contains($"SettingControl.{control}", code);
        Assert.Contains("KeybindingsController", code);
        Assert.Contains("FolderPicker", code);
        Assert.Contains("ColorPicker", code);
        Assert.Contains("editor.SetFollowingAsync", code);
        Assert.Contains("editor.ResetAgentStatusAsync", code);
        Assert.Contains("coordinator.Changed -= OnSettingsChanged", code);
        Assert.Contains("navigation.SelectedItem = navigation.MenuItems[0];", SettingsWindowSource.Method("public void ShowGeneral()"));
        Assert.Contains("new SettingsEditor(coordinator)", code);
        Assert.DoesNotContain("new SettingsStore()", code);
        Assert.Contains("notificationSounds.TryPlayAsync", code);
        Assert.Contains("Task.Run(() => soundCatalog.Sounds)", code);
        Assert.Contains(" (unavailable)", code);
        Assert.Contains("NotificationSoundKind.Preview", code);
        Assert.Contains("InstalledFonts.MonospacedFamilies()", code);
    }

    [Fact]
    public void Settings_key_mapping_tab_reloads_the_hooks_and_lists_their_diagnostics()
    {
        var code = SettingsWindowSource.Read();
        Assert.Contains("\"settings-hooks\"", code);
        Assert.Contains("id + \"-reload\"", code);
        Assert.Contains("id + \"-diagnostics\"", code);
        Assert.Contains("reloadHooks, hooksDiagnostics)", code);
        Assert.Contains("applicationHost.ReloadHooksAsync", Source("App.xaml.cs").Replace("_applicationHost", "applicationHost"));
    }

    [Fact]
    public void A_saved_change_updates_the_controls_in_place_so_focus_and_scroll_position_stay()
    {
        var run = SettingsWindowSource.Method("private async Task RunAsync(");
        Assert.Contains("RefreshPage();", run);
        Assert.DoesNotContain("IsEnabled", run);
        Assert.Contains("Refresh(page.Refreshers);", SettingsWindowSource.Method("private void RefreshPage()"));
        Assert.Contains("if (closed || pending > 0) return;", SettingsWindowSource.Method("private void Refresh("));
        // a page is built once
        Assert.Contains("pages.TryGetValue(tab", SettingsWindowSource.Read());
    }

    [Fact]
    public void A_change_made_while_another_is_being_saved_waits_for_its_turn()
    {
        var run = SettingsWindowSource.Method("private async Task RunAsync(");
        Assert.Contains("await operations.WaitAsync();", run);
        Assert.Contains("operations.Release();", run);
    }

    [Fact]
    public void A_slider_saves_after_a_pause_and_closing_the_window_saves_what_is_left()
    {
        var code = SettingsWindowSource.Read();
        Assert.Contains("SliderDelay", SettingsWindowSource.Method("private FrameworkElement SliderControl("));
        var closing = code[code.IndexOf("Closed += (_, _) =>", StringComparison.Ordinal)..];
        Assert.InRange(closing.IndexOf("FlushSliders();", StringComparison.Ordinal), 0,
            closing.IndexOf("closed = true;", StringComparison.Ordinal));
    }

    [Fact]
    public void A_row_offers_a_reset_only_when_one_of_its_fields_was_changed()
    {
        var row = SettingsWindowSource.Method("private FrameworkElement CreateRow(");
        Assert.Contains("editor.CanReset(field.Key)", row);
        Assert.Contains("editor.IsVisible(field.Key)", row);
        Assert.Contains("editor.LabelFor(", row);
        Assert.DoesNotContain("Use default", SettingsWindowSource.Read());
    }

    [Fact]
    public void The_window_size_follows_the_display_scale()
    {
        Assert.Contains("GetDpiForWindow(handle) / 96.0", SettingsWindowSource.Read());
    }

    [Fact]
    public void Shortcuts_show_native_global_hotkey_errors_without_changing_keymap_diagnostics()
    {
        Assert.Contains("global-hotkey-error", SettingsWindowSource.Read());
        Assert.Contains("() => _quickWindow?.GlobalHotkeyError", Source("App.xaml.cs"));
    }

    [Fact]
    public void Quick_settings_preserve_font_zoom_until_the_base_font_changes_and_failed_pages_are_released()
    {
        var code = Source("QuickTerminalWindow.cs");
        Assert.Contains("if (resetFontSize || _appliedBaseFontSize != fontSize)", code);
        Assert.Contains("SettingsApplyKind.Edit or SettingsApplyKind.Reload", code);
        Assert.Contains("preservePaneFontSizes: !resetFontSize", code);
        Assert.DoesNotContain("token, presentation.Theme", code);
        Assert.Contains("ResetPage();", code);
        Assert.Contains("ReferenceEquals(_view, view)", code);
    }

    [Fact]
    public void Detached_quick_dispatches_the_application_bindings_its_manifest_intercepts()
    {
        Assert.Contains("page.CustomCommandPressed +=", Source("QuickTerminalWindow.cs"));
        Assert.Contains("WindowCommandRouter.ActionImplementations", Source("QuickTerminalWindow.cs"));
        Assert.Contains("page.SwitcherKeyPressed +=", Source("QuickTerminalWindow.cs"));
        Assert.Contains("page.KeyboardShortcutsRequested +=", Source("QuickTerminalWindow.cs"));
        Assert.Contains("ExecuteQuickCustomCommandAsync", Source("App.xaml.cs"));
        Assert.Contains("ExecuteBuiltinHotkey", Source("MainWindow.xaml.cs"));
        Assert.Contains("CustomCommandInvocationResolver.Resolve", Source("MainWindow.xaml.cs"));
    }

    [Fact]
    public void Installed_font_choices_are_sorted_unique_and_include_windows_monospaced_fonts()
    {
        var fonts = InstalledFonts.MonospacedFamilies();
        Assert.NotEmpty(fonts);
        Assert.Equal(fonts.Order(StringComparer.CurrentCultureIgnoreCase), fonts);
        Assert.Equal(fonts.Distinct(StringComparer.CurrentCultureIgnoreCase).Count(), fonts.Count);
        Assert.Contains("Consolas", fonts);
        Assert.Contains("Courier New", fonts);
        Assert.DoesNotContain("Arial", fonts);
        Assert.DoesNotContain(fonts, font => font.StartsWith('@'));
    }

    [Fact]
    public void Settings_chrome_uses_applied_global_theme_and_observes_windows_appearance()
    {
        var code = SettingsWindowSource.Read();
        Assert.Contains("LiveThemeSettings.Resolve(coordinator.State.Snapshot.Settings", code);
        Assert.Contains("presentation.UseDarkChrome", code);
        Assert.Contains("root.RequestedTheme", code);
        Assert.Contains("titleBarTheming = new TitleBarTheming(", code);
        Assert.Contains("titleBarTheming.Set(presentation.UseDarkChrome);", code);
        Assert.Equal(2, code.Split("TitleBar.PreferredTheme").Length);
        Assert.Contains("uiSettings.ColorValuesChanged += OnSystemAppearanceChanged", code);
        Assert.Contains("uiSettings.ColorValuesChanged -= OnSystemAppearanceChanged", code);
    }

    [Fact]
    public void Detached_quick_applies_the_focus_failure_policy_instead_of_reporting_native_denials_directly()
    {
        var code = Source("QuickTerminalWindow.cs");
        Assert.Contains("QuickPanelFocus.ActivationCompleted(", code);
        Assert.Contains("QuickPanelFocus.RestoreDenied(", code);
        Assert.DoesNotContain("Report(\"Quick terminal focus\", \"Windows denied", code);
    }

    private static string Source(string file)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AgTerm.slnx"))) directory = directory.Parent;
        Assert.NotNull(directory);
        return File.ReadAllText(Path.Combine(directory.FullName, "src", "AgTerm.App", file));
    }
}
