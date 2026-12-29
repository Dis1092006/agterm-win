using AgTerm.App;

namespace AgTerm.Xterm.Tests;

// upstream titlebarTrailingActions: recent sessions + attention | scratch + split + overlays | dashboard + quick
// terminal + custom commands, each gated by its interface element (the bell by attentionButtonEnabled), with a divider only
// between two full groups. MainWindow is a WinUI type the test project does not compile, so the wiring is
// pinned in source; TitleBarStateTests and AppSettingsTests cover the state and the divider rule.
public sealed class TitleBarActionsSourceTests
{
    [Fact]
    public void Title_bar_right_header_holds_upstreams_buttons_in_order()
    {
        var xaml = Source("MainWindow.xaml");
        var start = xaml.IndexOf("<TitleBar.RightHeader>", StringComparison.Ordinal);
        Assert.True(start >= 0, "TitleBar.RightHeader not found");
        var header = xaml[start..xaml.IndexOf("</TitleBar.RightHeader>", start, StringComparison.Ordinal)];

        string[] order =
        [
            "recent-sessions-button", "attention-button", "x:Name=\"DividerAfterA\"",
            "scratch-toggle", "split-toggle", "overlay-toggle", "x:Name=\"DividerAfterB\"",
            "dashboard-toggle-button", "quick-terminal-toggle", "custom-commands-button",
        ];
        var positions = order.Select(token => header.IndexOf(token, StringComparison.Ordinal)).ToArray();
        Assert.All(positions, position => Assert.True(position >= 0));
        Assert.Equal(positions.Order(), positions);
        Assert.Contains("Opening=\"OnRecentSessionsFlyoutOpening\"", header, StringComparison.Ordinal);
    }

    [Fact]
    public void App_menu_button_is_the_last_action()
    {
        var xaml = Source("MainWindow.xaml");
        var start = xaml.IndexOf("<TitleBar.RightHeader>", StringComparison.Ordinal);
        var header = xaml[start..xaml.IndexOf("</TitleBar.RightHeader>", start, StringComparison.Ordinal)];
        var menu = header.IndexOf("AutomationProperties.AutomationId=\"app-menu-button\"", StringComparison.Ordinal);
        Assert.True(menu > header.IndexOf("custom-commands-button", StringComparison.Ordinal), "app-menu-button must follow custom-commands-button");
        var actionsEnd = header.IndexOf("</StackPanel>", menu, StringComparison.Ordinal);
        Assert.Equal(
            header.IndexOf("<Button x:Name=\"TerminalZoomExitButton\"", StringComparison.Ordinal),
            header.IndexOf("<Button x:Name=", menu, StringComparison.Ordinal));
        Assert.True(actionsEnd < header.IndexOf("<Button x:Name=", menu, StringComparison.Ordinal));

        var button = header[header.LastIndexOf("<Button", menu, StringComparison.Ordinal)..menu]
            + header[menu..actionsEnd];
        Assert.Contains("x:Name=\"AppMenuButton\"", button, StringComparison.Ordinal);
        Assert.Contains("AutomationProperties.Name=\"Menu\"", button, StringComparison.Ordinal);
        Assert.Contains("ToolTipService.ToolTip=\"Menu\"", button, StringComparison.Ordinal);
        Assert.Contains("Glyph=\"&#xE70D;\"", button, StringComparison.Ordinal);
        Assert.Contains("Placement=\"BottomEdgeAlignedRight\"", button, StringComparison.Ordinal);
        Assert.Contains("Opening=\"OnAppMenuFlyoutOpening\"", button, StringComparison.Ordinal);
    }

    // as upstream's title bar and Windows Terminal: Settings is in the menu and on its chords only
    [Fact]
    public void Title_bar_has_no_settings_button()
    {
        var xaml = Source("MainWindow.xaml");

        Assert.DoesNotContain("settings-button", xaml, StringComparison.Ordinal);
        Assert.Equal(1, Count(xaml, "Click=\"OnSettingsClick\""));
        Assert.Contains("Click=\"OnSettingsClick\"", AppMenuFlyout(), StringComparison.Ordinal);
    }

    [Fact]
    public void App_menu_holds_the_window_group_settings_help_and_quit_in_order()
    {
        var flyout = AppMenuFlyout();
        string[] order =
        [
            "<MenuFlyoutSubItem Text=\"Window\"",
            "Text=\"New Window\"", "Text=\"Open Window\"", "Text=\"Rename Window…\"", "Text=\"Delete Window\"",
            "</MenuFlyoutSubItem>\n                                    <MenuFlyoutSeparator />",
            "Text=\"Settings\"", "Text=\"Keyboard Shortcuts\"",
            "<MenuFlyoutSeparator />\n                                    <MenuFlyoutSubItem Text=\"Help\"",
            "install-command-line-tool", "install-agent-skill", "install-agent-status-hooks",
            "<MenuFlyoutSeparator />", "Text=\"About agterm-win\"",
            "</MenuFlyoutSubItem>\n                                    <MenuFlyoutSeparator />",
            "Text=\"Quit agterm-win\"",
        ];
        var at = 0;
        foreach (var token in order)
        {
            var found = flyout.IndexOf(token, at, StringComparison.Ordinal);
            Assert.True(found >= 0, $"{token} not found in order");
            at = found + token.Length;
        }
    }

    [Theory]
    [InlineData("NewWindowMenuItem", "OnNewWindowClick", "NewWindow")]
    [InlineData("RenameWindowMenuItem", "OnRenameWindowClick", "RenameWindow")]
    [InlineData("DeleteWindowMenuItem", "OnDeleteWindowClick", "DeleteWindow")]
    [InlineData("QuitMenuItem", "OnQuitClick", "Quit")]
    public void App_menu_actions_take_the_router_path_and_its_gating_and_show_the_keymap_chord(
        string item, string handler, string action)
    {
        Assert.Matches($"x:Name=\"{item}\"[^>]*Click=\"{handler}\"", AppMenuFlyout());
        var window = Source("MainWindow.xaml.cs");
        Assert.Contains($"RunAppMenuAction(BuiltinAction.{action});",
            window[window.IndexOf($"void {handler}(", StringComparison.Ordinal)..].Split(';')[0] + ";",
            StringComparison.Ordinal);
        Assert.Contains("router.ExecuteAsync(action)", MethodBody(window, "private void RunAppMenuAction("), StringComparison.Ordinal);
        Assert.Contains("RunFromAppMenu(", MethodBody(window, "private void RunAppMenuAction("), StringComparison.Ordinal);
        Assert.Contains($"EnableFromRouter({item}, BuiltinAction.{action});",
            MethodBody(window, "private void OnAppMenuFlyoutOpening("), StringComparison.Ordinal);
        Assert.Contains($"ShowChord({item}, BuiltinAction.{action});",
            MethodBody(window, "private void ApplyAppMenuChords("), StringComparison.Ordinal);
        Assert.Contains("ApplyAppMenuChords();", MethodBody(window, "private void ApplyShortcutHints("), StringComparison.Ordinal);
        Assert.Contains("_commandRouter?.CanExecute(action) == true",
            MethodBody(window, "private void EnableFromRouter("), StringComparison.Ordinal);
        Assert.Contains("WindowsShortcutText.For(_keymap, action)",
            MethodBody(window, "private void ShowChord("), StringComparison.Ordinal);
    }

    // the question belongs to the GUI action; the wire window.delete goes to the host without it
    [Fact]
    public void Delete_window_asks_before_it_deletes()
    {
        var window = Source("MainWindow.xaml.cs");
        Assert.Matches(@"\[BuiltinAction\.DeleteWindow\] = Async\(\s*\(\) => _applicationHost\.Windows\.Count > 1,\s*DeleteCurrentWindowAsync\)", window);

        var body = MethodBody(window, "private async Task DeleteCurrentWindowAsync(");
        Assert.Contains("SidebarConfirmationRequest.DeleteWindowAsync(", body, StringComparison.Ordinal);
        Assert.Contains("() => DeleteThisWindowAsync()", body, StringComparison.Ordinal);
        Assert.Contains("EnsureWindowCommandSucceeded(await _applicationHost.DeleteWindowAsync(_windowId))",
            MethodBody(window, "private async Task DeleteThisWindowAsync("), StringComparison.Ordinal);
        Assert.Contains("_applicationHost.SessionCount(_windowId)", body, StringComparison.Ordinal);
        Assert.Contains("ConfirmSidebarActionAsync(request)", body, StringComparison.Ordinal);
    }

    // upstream's Open Window submenu: the whole library, a check on the open ones, rebuilt on every open
    [Fact]
    public void Open_window_lists_the_library_and_selects_like_the_wire_command()
    {
        var window = Source("MainWindow.xaml.cs");
        var opening = MethodBody(window, "private void OnAppMenuFlyoutOpening(");
        Assert.Contains("RebuildOpenWindowMenu();", opening, StringComparison.Ordinal);

        var rebuild = MethodBody(window, "private void RebuildOpenWindowMenu(");
        Assert.Contains("OpenWindowMenu.Items.Clear();", rebuild, StringComparison.Ordinal);
        Assert.Contains("_applicationHost.Windows", rebuild, StringComparison.Ordinal);
        // a row only opens or raises its window, so it is a plain item with a check, not a toggle
        Assert.Contains("new MenuFlyoutItem", rebuild, StringComparison.Ordinal);
        Assert.DoesNotContain("ToggleMenuFlyoutItem", rebuild, StringComparison.Ordinal);
        Assert.Contains("OpenWindowCheck(entry.IsOpen)", rebuild, StringComparison.Ordinal);
        Assert.Contains("AutomationProperties.SetItemStatus(item, entry.IsOpen ? \"Open\" : string.Empty)", rebuild, StringComparison.Ordinal);
        Assert.Contains("OpenWindowMenu.IsEnabled = UiActionsEnabled();", rebuild, StringComparison.Ordinal);
        Assert.Contains("RunFromAppMenu(() => SelectWindowFromMenuAsync(windowId)", rebuild, StringComparison.Ordinal);
        var select = MethodBody(window, "private async Task SelectWindowFromMenuAsync(");
        Assert.Contains("EnsureWindowCommandSucceeded(await _applicationHost.SelectWindowAsync(windowId))", select, StringComparison.Ordinal);
        // upstream disables the rows in zoom and on the dashboard; either can start while the menu is open
        Assert.Contains("if (!UiActionsEnabled())", select, StringComparison.Ordinal);
    }

    // a question or the keymap overlay can open under the open menu; the chord path refuses then
    [Fact]
    public void App_menu_items_take_the_chord_guard_and_give_the_keys_back_to_the_terminal()
    {
        var window = Source("MainWindow.xaml.cs");
        var run = MethodBody(window, "private async Task RunFromAppMenuAsync(");
        var guard = run.IndexOf("if (AnyPaletteOpen || AskOverlay.IsOpen || KeybindingsOverlay.IsOpen)", StringComparison.Ordinal);
        var item = run.IndexOf("await item();", StringComparison.Ordinal);
        var focus = run.IndexOf("FocusActiveTerminal();", StringComparison.Ordinal);
        Assert.True(guard >= 0 && item > guard && focus > item, "guard, item, focus are not in order");

        Assert.Contains("RunFromAppMenu(ShowAboutAsync", MethodBody(window, "private void OnAboutClick("), StringComparison.Ordinal);
        foreach (var id in new[] { "InstallCommandLineToolId", "InstallAgentSkillId", "InstallAgentStatusHooksId" })
            Assert.Contains($"RunFromAppMenu(() => RunInstallerAsync(InstallerCommands.{id})", window, StringComparison.Ordinal);
    }

    [Fact]
    public void The_OpenCode_version_dialog_maps_each_button_to_its_version_and_skips_by_default()
    {
        var window = Source("MainWindow.xaml.cs");
        Assert.Contains("_contentDialogs.RunAsync(AskOpenCodeVersionAsync)",
            MethodBody(window, "private OpenCodeChoice ChooseOpenCodeVersion("), StringComparison.Ordinal);

        var dialog = MethodBody(window, "private async Task<OpenCodeChoice> AskOpenCodeVersionAsync(");
        foreach (var line in new[]
        {
            "PrimaryButtonText = \"OpenCode v1\"", "ContentDialogResult.Primary => OpenCodeChoice.Version1",
            "SecondaryButtonText = \"OpenCode v2\"", "ContentDialogResult.Secondary => OpenCodeChoice.Version2",
            "CloseButtonText = \"Skip OpenCode\"", "_ => OpenCodeChoice.Skip",
            "DefaultButton = ContentDialogButton.Close",
        })
            Assert.Contains(line, dialog, StringComparison.Ordinal);
    }

    [Fact]
    public void App_menu_suppresses_auto_follow_while_it_is_open()
    {
        var window = Source("MainWindow.xaml.cs");
        Assert.Contains("_appMenuOpen = true;", MethodBody(window, "private void OnAppMenuFlyoutOpening("), StringComparison.Ordinal);
        Assert.Contains("_appMenuOpen = false;", window, StringComparison.Ordinal);
        Assert.Contains("|| _appMenuOpen", MethodBody(window, "private bool UiAutoFollowSuppressed"), StringComparison.Ordinal);
    }

    // WinUI hands the focus back to the button when a menu is dismissed, so Esc left the keys on it
    [Theory]
    [InlineData("AppMenuFlyout", "AppMenuButton")]
    [InlineData("RecentSessionsFlyout", "RecentSessionsButton")]
    [InlineData("CustomCommandsFlyout", "CustomCommandsButton")]
    public void A_dismissed_title_bar_menu_gives_the_keys_back_to_the_terminal(string flyout, string button)
    {
        var window = Source("MainWindow.xaml.cs");
        Assert.Contains($"ReturnFocusOnDismiss({flyout}, {button});", window, StringComparison.Ordinal);
        var helper = MethodBody(window, "private void ReturnFocusOnDismiss(");
        // the window can be gone by the time the queued check runs
        Assert.Contains("_bootstrapCancellation.IsCancellationRequested", helper, StringComparison.Ordinal);
        Assert.Contains("ReferenceEquals(FocusedElement(), button)", helper, StringComparison.Ordinal);
        // a clicked item focuses its own target when it is done, e.g. the session it selects
        Assert.Contains("!_menuItemRuns.AnyRunning(flyout)", helper, StringComparison.Ordinal);
        Assert.Contains("FocusActiveTerminal();", helper, StringComparison.Ordinal);
    }

    // MenuItemRunsTests checks the count itself; here each menu's items run under their own menu
    [Fact]
    public void A_title_bar_menu_item_counts_as_running_in_its_own_menu()
    {
        var window = Source("MainWindow.xaml.cs");
        Assert.Contains("_menuItemRuns.RunAsync(AppMenuFlyout, () => RunFromAppMenuAsync(item))",
            MethodBody(window, "private void RunFromAppMenu("), StringComparison.Ordinal);
        Assert.Contains("_menuItemRuns.RunAsync(RecentSessionsFlyout, () => SelectRecentSessionAsync(sessionId))", window, StringComparison.Ordinal);
        Assert.Contains("_menuItemRuns.RunAsync(CustomCommandsFlyout, () => RunCustomCommandFromMenuAsync(commandId))", window, StringComparison.Ordinal);
    }

    // zoom and the dashboard hide the title-bar actions; the menu hanging from one of them closes too
    [Fact]
    public void Modal_chrome_closes_the_app_menu_with_the_title_bar_actions()
    {
        var chrome = MethodBody(Source("MainWindow.xaml.cs"), "private void ApplyModalChrome(");
        Assert.Contains("if (!chrome.TitleBarActionsVisible)", chrome, StringComparison.Ordinal);
        Assert.Contains("AppMenuFlyout.Hide();", chrome, StringComparison.Ordinal);
    }

    [Fact]
    public void A_dialog_takes_the_theme_of_the_window_chrome()
    {
        // a ContentDialog opens in a popup and does not inherit RootGrid's theme on its own
        var body = MethodBody(Source("MainWindow.xaml.cs"), "private async Task<ContentDialogResult> ShowDialogAsync(");
        Assert.Contains("dialog.RequestedTheme = RootGrid.RequestedTheme;", body, StringComparison.Ordinal);
    }

    [Fact]
    public void Palette_app_rows_reach_the_same_paths_as_the_sidebar_and_the_wire()
    {
        var window = Source("MainWindow.xaml.cs");
        Assert.Contains("executeAppCommandAsync: ExecutePaletteAppCommandAsync", window, StringComparison.Ordinal);

        var body = MethodBody(window, "private async Task ExecutePaletteAppCommandAsync(");
        foreach (var command in PaletteAppCommands.All)
            Assert.Contains($"case PaletteAppCommand.{command}:", body, StringComparison.Ordinal);
        Assert.Contains("editor.OpenAsync(", body, StringComparison.Ordinal);
        Assert.Contains("ConfigEditor.Command(Path.GetFileName(keymapPath))", body, StringComparison.Ordinal);
        Assert.Contains("_applicationHost.ReloadKeymapAsync(", body, StringComparison.Ordinal);
        Assert.Contains("_applicationHost.ReloadConfigAsync(", body, StringComparison.Ordinal);
        Assert.Contains("_applicationHost.ReloadHooksAsync(", window, StringComparison.Ordinal);
        Assert.Contains("ReloadHooksReportingAsync(", body, StringComparison.Ordinal);
        Assert.Contains("_applicationHost.Hooks", body, StringComparison.Ordinal);
        Assert.Contains("EnsureStarter()", body, StringComparison.Ordinal);
        Assert.Contains("_sidebar?.RequestClearFlags()", body, StringComparison.Ordinal);
        Assert.Contains("_sidebar?.ClearFocus()", body, StringComparison.Ordinal);
        Assert.Contains("_sidebar?.AddActiveWorkspaceToFocus()", body, StringComparison.Ordinal);
        Assert.Contains("store.ExpandAllWorkspaces()", body, StringComparison.Ordinal);
        Assert.Contains("store.CollapseOtherWorkspaces()", body, StringComparison.Ordinal);

        // closing the keymap editor reloads the keymap in every window, like Reload Keymap
        Assert.Contains("() => _applicationHost.ReloadKeymapAsync()", window, StringComparison.Ordinal);
        Assert.Contains("_keymapEditOverlay?.Dispose();", window, StringComparison.Ordinal);
        // and closing the hooks editor reloads the hooks
        Assert.Contains("() => ReloadHooksReportingAsync()", window, StringComparison.Ordinal);
        Assert.Contains("_hooksEditOverlay?.Dispose();", window, StringComparison.Ordinal);
    }

    [Fact]
    public void Hook_banners_reach_the_ui_thread_from_one_place()
    {
        // upstream SettingsModel.reloadHooks posts the diagnostics banner for every reload (palette, editor
        // close, Settings, agtermctl hooks reload, a moved config directory, launch); the controller raises
        // Reloaded and HookFailed off the UI thread, so App hops to the dispatcher before touching a window
        var app = Source("App.xaml.cs");
        Assert.Contains("hooks.Reloaded += count =>", app, StringComparison.Ordinal);
        Assert.Contains("hooks.HookFailed += (kind, command, detail) =>", app, StringComparison.Ordinal);
        var report = MethodBody(app, "private void ReportHooksNotice(");
        Assert.Contains("_dispatcherQueue?.TryEnqueue(", report, StringComparison.Ordinal);
        Assert.Equal(1, Count(app, "HooksNotices.Diagnostics("));

        var window = Source("MainWindow.xaml.cs");
        Assert.DoesNotContain("HooksNotices.Diagnostics(", window, StringComparison.Ordinal);
        Assert.Contains("QueueFailureNotice(", MethodBody(window, "private void ReportPaletteReload("), StringComparison.Ordinal);
    }

    private static int Count(string source, string token)
    {
        var count = 0;
        for (var at = source.IndexOf(token, StringComparison.Ordinal); at >= 0; at = source.IndexOf(token, at + 1, StringComparison.Ordinal))
            count++;
        return count;
    }

    [Fact]
    public void Header_content_keeps_the_title_bar_at_its_compact_height()
    {
        // TitleBar switches to TitleBarExpandedHeight (48) once it has header content; the buttons fit
        // the compact 32, so the expanded height is overridden on the control itself
        var xaml = Source("MainWindow.xaml");
        var start = xaml.IndexOf("<TitleBar.Resources>", StringComparison.Ordinal);
        Assert.True(start >= 0, "TitleBar.Resources not found");
        var resources = xaml[start..xaml.IndexOf("</TitleBar.Resources>", start, StringComparison.Ordinal)];

        Assert.Contains("<x:Double x:Key=\"TitleBarExpandedHeight\">32</x:Double>", resources, StringComparison.Ordinal);
    }

    [Fact]
    public void Buttons_follow_the_snapshot_and_the_settings()
    {
        var window = Source("MainWindow.xaml.cs");

        Assert.Contains("ApplyTitleBarState(snapshot.TitleBar);",
            MethodBody(window, "private void ApplyChrome(SidebarSnapshot snapshot)"), StringComparison.Ordinal);
        Assert.Contains("RefreshTitleBarActions(settings);",
            MethodBody(window, "private void ApplyInterfaceElements(AppSettings settings)"), StringComparison.Ordinal);
        var refresh = MethodBody(window, "private void RefreshTitleBarActions(AppSettings settings)");
        Assert.Contains("InterfaceElementExtensions.TitlebarGroupDividers(", refresh, StringComparison.Ordinal);
        Assert.Contains("settings.AttentionButtonEnabled == true", refresh, StringComparison.Ordinal);
        foreach (var element in new[] { "RecentSessions", "Scratch", "Split", "OverlayToggle", "Dashboard", "QuickTerminal", "CustomCommands" })
            Assert.Contains($"InterfaceElement.{element})", refresh, StringComparison.Ordinal);
        Assert.Contains("(showScratch ? 1 : 0) + (showSplit ? 1 : 0) + (showOverlay ? 1 : 0)", refresh, StringComparison.Ordinal);
        Assert.Contains("(showDashboard ? 1 : 0) + (showQuick ? 1 : 0) + (showCustom ? 1 : 0)", refresh, StringComparison.Ordinal);
    }

    // upstream 7f450d17 (#790) overlayToggleButton: disabled with no overlay, crossed out while one is
    // hidden, and the tooltip names what a click does. Zoom and the dashboard hide the whole row.
    [Fact]
    public void Overlay_button_follows_the_active_sessions_overlay()
    {
        var refresh = MethodBody(Source("MainWindow.xaml.cs"), "private void RefreshTitleBarActions(AppSettings settings)");

        Assert.Contains("OverlayButton.Visibility = VisibleIf(showOverlay);", refresh, StringComparison.Ordinal);
        Assert.Contains("OverlayButton.IsEnabled = state.Overlay != TitleBarOverlay.None;", refresh, StringComparison.Ordinal);
        Assert.Contains("OverlaySlash.Visibility = VisibleIf(state.Overlay == TitleBarOverlay.Hidden);", refresh, StringComparison.Ordinal);
        Assert.Contains("state.Overlay == TitleBarOverlay.Shown ? \"Hide Overlays\" : \"Show Overlays\",", refresh, StringComparison.Ordinal);
        Assert.Contains("_keymap, BuiltinAction.ToggleOverlay));", refresh, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"OverlaySlash\"", Source("MainWindow.xaml"), StringComparison.Ordinal);
    }

    // a Windows extension: upstream draws no open state on these two buttons
    [Fact]
    public void Dashboard_and_quick_terminal_buttons_mark_an_open_surface()
    {
        var xaml = Source("MainWindow.xaml");
        foreach (var indicator in new[] { "DashboardOpenIndicator", "QuickTerminalOpenIndicator" })
            Assert.Contains($"<Rectangle x:Name=\"{indicator}\" Style=\"{{StaticResource TitleBarOpenIndicatorStyle}}\" />",
                xaml, StringComparison.Ordinal);
        Assert.Contains("<Setter Property=\"Fill\" Value=\"{ThemeResource AccentFillColorDefaultBrush}\" />", xaml, StringComparison.Ordinal);

        var window = Source("MainWindow.xaml.cs");
        var refresh = MethodBody(window, "private void RefreshTitleBarActions(AppSettings settings)");
        Assert.Contains("ShowOpen(DashboardButton, DashboardOpenIndicator, _selection.DashboardOpen);", refresh, StringComparison.Ordinal);
        Assert.Contains("ShowOpen(QuickTerminalButton, QuickTerminalOpenIndicator, _selection.QuickVisible);", refresh, StringComparison.Ordinal);
        Assert.Contains("AutomationProperties.SetItemStatus(button, open ? \"Open\" : string.Empty);",
            MethodBody(window, "private static void ShowOpen("), StringComparison.Ordinal);

        var selectionUpdate = window[window.IndexOf("_selection = snapshot;", StringComparison.Ordinal)..];
        selectionUpdate = selectionUpdate[..selectionUpdate.IndexOf("SubmitLayout();", StringComparison.Ordinal)];
        Assert.Contains("RefreshTitleBarActions(_settings);", selectionUpdate, StringComparison.Ordinal);
    }

    // upstream 28f79f17 (#582) and 68e17937 (#584) customCommandsButton: a menu of the keymap's commands, the
    // most-used ones first past five, enabled with commands and an active session. A row runs the command
    // the way the palette does, then focuses the terminal. The menu holds auto-follow while it is open.
    [Fact]
    public void Custom_commands_button_opens_the_keymap_commands()
    {
        var xaml = Source("MainWindow.xaml");
        var start = xaml.IndexOf("<TitleBar.RightHeader>", StringComparison.Ordinal);
        var header = xaml[start..xaml.IndexOf("</TitleBar.RightHeader>", start, StringComparison.Ordinal)];
        var id = header.IndexOf("AutomationProperties.AutomationId=\"custom-commands-button\"", StringComparison.Ordinal);
        Assert.True(id >= 0, "custom-commands-button not found");
        var button = header[header.LastIndexOf("<Button", id, StringComparison.Ordinal)..header.IndexOf("</Button>", id, StringComparison.Ordinal)];
        Assert.Contains("x:Name=\"CustomCommandsButton\"", button, StringComparison.Ordinal);
        Assert.Contains("AutomationProperties.Name=\"Custom commands\"", button, StringComparison.Ordinal);
        Assert.Contains("<MenuFlyout x:Name=\"CustomCommandsFlyout\"", button, StringComparison.Ordinal);
        Assert.Contains("Opening=\"OnCustomCommandsFlyoutOpening\"", button, StringComparison.Ordinal);

        var window = Source("MainWindow.xaml.cs");
        var refresh = MethodBody(window, "private void RefreshTitleBarActions(AppSettings settings)");
        Assert.Contains("CustomCommandsButton.Visibility = VisibleIf(showCustom);", refresh, StringComparison.Ordinal);
        Assert.Contains("CustomCommandsButton.IsEnabled = _keymap.Commands.Count > 0 && state.HasActiveSession;", refresh, StringComparison.Ordinal);
        Assert.Contains("CustomCommandsFlyout.Hide();", refresh, StringComparison.Ordinal);
        Assert.Contains("WindowsShortcutText.Hint(\"Custom commands\", _keymap, BuiltinAction.CustomCommandPalette)", refresh, StringComparison.Ordinal);

        var opening = MethodBody(window, "private void OnCustomCommandsFlyoutOpening(");
        Assert.Contains("_customCommandsOpen = true;", opening, StringComparison.Ordinal);
        Assert.Contains("RefreshUiAutoFollowSuppression();", opening, StringComparison.Ordinal);
        Assert.Contains("CustomCommandMenuGroups.From(_keymap.Commands, _applicationHost.CustomCommandUsage.Load())", opening, StringComparison.Ordinal);
        Assert.Contains("new MenuFlyoutSeparator()", opening, StringComparison.Ordinal);
        Assert.Contains("\"custom-command-top-row\"", opening, StringComparison.Ordinal);
        Assert.Contains("\"custom-command-row\"", opening, StringComparison.Ordinal);
        Assert.Contains("KeyboardAcceleratorTextOverride = command.Shortcut", window, StringComparison.Ordinal);
        Assert.Contains("_customCommandsOpen = false;", window, StringComparison.Ordinal);
        Assert.Contains("|| _customCommandsOpen", window, StringComparison.Ordinal);

        var run = MethodBody(window, "private async Task RunCustomCommandFromMenuAsync(");
        string[] steps =
        [
            "NoteUserActivity();",
            "ExecuteCustomCommandAsync(new CustomCommandExecutionRequest(commandId, CustomCommandSource.Palette))",
            "FocusActiveTerminal();",
        ];
        var positions = steps.Select(step => run.IndexOf(step, StringComparison.Ordinal)).ToArray();
        Assert.All(positions, position => Assert.True(position >= 0));
        Assert.Equal(positions.Order(), positions);

        // every window counts runs in the one store the menu reads
        Assert.Contains("new CustomCommandProcessRunner(usage: _applicationHost.CustomCommandUsage)", window, StringComparison.Ordinal);
    }

    // upstream #596: the bell and the open attention palette follow every open window, not this one
    [Fact]
    public void The_bell_and_the_attention_palette_follow_every_open_window()
    {
        var window = Source("MainWindow.xaml.cs");

        Assert.Contains("_attentionFeed = new AttentionFeed(_applicationHost,", window, StringComparison.Ordinal);
        Assert.Contains("_attentionFeed.Dispose();", window, StringComparison.Ordinal);

        var apply = MethodBody(window, "private void ApplyAttention(AttentionSnapshot attention)");
        Assert.Contains("_attention = attention;", apply, StringComparison.Ordinal);
        Assert.Contains("RefreshAttentionPalette();", apply, StringComparison.Ordinal);
        Assert.Contains("RefreshTitleBarActions(_settings);", apply, StringComparison.Ordinal);
        Assert.Contains("_attention.Bell", MethodBody(window, "private void RefreshTitleBarActions(AppSettings settings)"), StringComparison.Ordinal);

        // this window's own statuses would turn the rows of the other windows idle
        Assert.DoesNotContain("WindowPaletteMode.Attention",
            MethodBody(window, "private void ApplyTitleBarState(TitleBarState state)"), StringComparison.Ordinal);
        var palette = MethodBody(window, "private void RefreshAttentionPalette()");
        Assert.Contains("_openPaletteMode != WindowPaletteMode.Attention || _shownPickId is not null", palette, StringComparison.Ordinal);
        Assert.Contains("PaletteOverlay.RefreshIndicators(_attention.Indicators, _settings, liveSessions: true);", palette, StringComparison.Ordinal);
        Assert.Contains("PaletteOverlay.RefreshEnabled(_attention.Selectable);", palette, StringComparison.Ordinal);

        Assert.Contains("WindowPaletteProjection.Attention(await _applicationHost.ReadAttentionAsync(cancellationToken))",
            MethodBody(window, "private async Task OpenPaletteAsync("), StringComparison.Ordinal);
        Assert.Contains("_applicationHost.SelectAttentionAsync(_windowId, windowId, sessionId, cancellationToken)",
            MethodBody(window, "private async Task<bool> SelectAttentionAsync("), StringComparison.Ordinal);
    }

    [Fact]
    public void Buttons_run_the_same_builtin_actions_as_the_hotkeys()
    {
        var window = Source("MainWindow.xaml.cs");

        Assert.Contains("ExecuteTitleBarAction(BuiltinAction.ShowAttention)", window, StringComparison.Ordinal);
        Assert.Contains("ExecuteTitleBarAction(BuiltinAction.ToggleScratch)", window, StringComparison.Ordinal);
        Assert.Contains("ExecuteTitleBarAction(SplitToggleAction(_titleBarState))", window, StringComparison.Ordinal);
        Assert.Contains("BuiltinAction.ToggleHorizontalSplit : BuiltinAction.ToggleSplit", window, StringComparison.Ordinal);
        Assert.Contains("ExecuteTitleBarAction(BuiltinAction.Dashboard)", window, StringComparison.Ordinal);
        Assert.Contains("ExecuteTitleBarAction(BuiltinAction.QuickTerminal)", window, StringComparison.Ordinal);
        Assert.Contains("ExecuteTitleBarAction(BuiltinAction.ToggleOverlay)", window, StringComparison.Ordinal);
        Assert.Contains("WindowPaletteActions.SelectSession(store, sessionId)",
            MethodBody(window, "private async Task SelectRecentSessionAsync(Guid sessionId)"), StringComparison.Ordinal);
    }

    private static string AppMenuFlyout()
    {
        var xaml = Source("MainWindow.xaml").ReplaceLineEndings("\n");
        var start = xaml.IndexOf("<MenuFlyout x:Name=\"AppMenuFlyout\"", StringComparison.Ordinal);
        Assert.True(start >= 0, "AppMenuFlyout not found");
        return xaml[start..xaml.IndexOf("</MenuFlyout>", start, StringComparison.Ordinal)];
    }

    // from the signature to the first line that closes a member at class indentation
    private static string MethodBody(string source, string signature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, $"{signature} not found");
        var end = source.IndexOf("\n    }", start, StringComparison.Ordinal);
        return source[start..end];
    }

    private static string Source(string appFile) =>
        File.ReadAllText(Path.Combine(FindRepoRoot(), "src", "AgTerm.App", appFile));

    private static string FindRepoRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory);
             directory is not null;
             directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "AgTerm.slnx")))
                return directory.FullName;
        }

        throw new DirectoryNotFoundException("Could not find the repository root.");
    }
}
