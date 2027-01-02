using AgTerm.App;
using AgTerm.Core.Install;
using AgTerm.Core.Keymap;
using AgTerm.Core.Model;

namespace AgTerm.Xterm.Tests;

public sealed class WindowPaletteProjectionTests
{
    [Fact]
    public void Sessions_uses_navigable_sessions_with_workspace_and_subtitle_context()
    {
        var store = TestStores.Scratch();
        var visibleWorkspace = store.AddWorkspace("Visible");
        var hiddenWorkspace = store.AddWorkspace("Hidden");
        var visible = store.AddSession(visibleWorkspace.Id, @"C:\visible", select: false)!;
        var hidden = store.AddSession(hiddenWorkspace.Id, @"C:\hidden", select: false)!;
        visible.CustomName = "Visible Session";
        hidden.CustomName = "Hidden Session";
        store.SetAgentIndicator(
            new AgentIndicator(AgentStatus.Blocked, Color: "#123456", Shape: StatusShape.Diamond),
            visible.Id);
        store.SetFocusedWorkspace(visibleWorkspace.Id);

        var snapshot = WindowPaletteProjection.Create(
            WindowPaletteMode.Sessions,
            store,
            Keymap.Empty,
            StateProvider());

        var item = Assert.Single(snapshot.Items);
        Assert.Equal(visible.Id.ToString("D"), item.Id);
        Assert.Equal("Visible Session", item.Title);
        Assert.Equal(@"Visible · C:\visible", item.Subtitle);
        Assert.Equal(AgentStatus.Blocked, item.Status);
        Assert.Equal("#123456", item.StatusColor);
        Assert.Equal(StatusShape.Diamond, item.StatusShape);
    }

    // upstream ae558e69: the tree is gone from these lists, so the title names the parent
    [Fact]
    public void Session_lists_name_a_companion_after_its_parent_and_keep_it_below()
    {
        var store = TestStores.Scratch();
        var work = store.AddWorkspace("work").Id;
        Session Add(string name)
        {
            var session = store.AddSession(work, @"C:\work", select: false)!;
            session.CustomName = name;
            return session;
        }
        var web = Add("web");
        var api = Add("api");
        store.AddCompanion(api.Id, new CompanionOptions { Name = "tests", Select = false });
        var logs = store.AddCompanion(api.Id, new CompanionOptions { Name = "logs", Select = false })!;
        store.SetAgentIndicator(new AgentIndicator(AgentStatus.Blocked), logs.Id);
        WindowPaletteSnapshot Create(WindowPaletteMode mode) =>
            WindowPaletteProjection.Create(mode, store, Keymap.Empty, StateProvider());

        var sessions = Create(WindowPaletteMode.Sessions);
        Assert.Equal(["api", "api › tests", "api › logs", "web"], sessions.Items.Select(i => i.Title));
        Assert.True(sessions.PreserveInputOrderForEmptyQuery);
        Assert.Equal(["web", "api", "api › tests", "api › logs"], Create(WindowPaletteMode.FlaggedEditor).Items.Select(i => i.Title));
        Assert.Contains(web.Id.ToString("D"), sessions.Items[^1].Id);
    }

    // upstream #596: the rows of every open window, in the order the application host read them
    [Fact]
    public void Attention_rows_keep_the_given_order_name_their_window_and_dim_what_a_pick_cannot_reach()
    {
        var other = Guid.NewGuid();
        var here = Guid.NewGuid();
        var blocked = new AttentionEntry(other, Guid.NewGuid(), "api", "other · Two · C:\\blocked",
            new AgentIndicator(AgentStatus.Blocked, Color: "#112233", Shape: StatusShape.Square));
        var active = new AttentionEntry(here, Guid.NewGuid(), "web", "main · One · C:\\active", new AgentIndicator(AgentStatus.Active));

        var snapshot = WindowPaletteProjection.Attention(new AttentionSnapshot(
            [blocked, active], new Dictionary<Guid, AgentIndicator>(), new HashSet<Guid> { active.SessionId }));

        Assert.Equal(WindowPaletteMode.Attention, snapshot.Mode);
        Assert.Equal("Go to a session that needs attention…", snapshot.Placeholder);
        Assert.True(snapshot.PreserveInputOrderForEmptyQuery);
        Assert.True(snapshot.Dimmed);
        Assert.False(snapshot.KeepsOpenOnAccept);
        Assert.Equal([blocked.SessionId, active.SessionId], snapshot.Items.Select(ParseSessionId));
        Assert.Equal([other, here], snapshot.Items.Select(item => item.WindowId!.Value));
        Assert.Equal("other · Two · C:\\blocked", snapshot.Items[0].Subtitle);
        Assert.Equal((AgentStatus.Blocked, "#112233", StatusShape.Square),
            (snapshot.Items[0].Status, snapshot.Items[0].StatusColor, snapshot.Items[0].StatusShape));
        Assert.Equal([false, true], snapshot.Items.Select(item => item.IsEnabled));
    }

    [Fact]
    public void Commands_title_the_split_toggles_and_focus_rows_by_the_active_split_axis()
    {
        var store = TestStores.Scratch();
        var workspace = store.AddWorkspace("Work");
        var session = store.AddSession(workspace.Id, @"C:\work")!;
        var states = StateProvider(enabled:
            [BuiltinAction.ToggleSplit, BuiltinAction.ToggleHorizontalSplit, BuiltinAction.FocusLeftPane, BuiltinAction.FocusRightPane]);

        string[] Titles() => WindowPaletteProjection.Create(WindowPaletteMode.Commands, store, Keymap.Empty, states).Items
            .Where(item => WindowPaletteProjection.ParseAction(item.Id) is not null)
            .Select(item => item.Title)
            .OrderBy(title => title, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(
            ["Focus Left Pane", "Focus Right Pane", "Toggle Horizontal Split", "Toggle Vertical Split"], Titles());
        session.SplitAxis = SplitAxis.TopBottom;
        Assert.Equal(
            ["Focus Bottom Pane", "Focus Top Pane", "Toggle Horizontal Split", "Toggle Vertical Split"], Titles());
    }

    [Fact]
    public void Commands_filters_by_router_state_and_uses_dynamic_titles_and_live_shortcuts()
    {
        var store = TestStores.Scratch();
        store.SidebarMode = SidebarMode.Flagged;
        var workspace = store.AddWorkspace("Work");
        var session = store.AddSession(workspace.Id, @"C:\work")!;
        session.Flagged = true;
        var states = StateProvider(
            enabled: [BuiltinAction.ToggleFlag, BuiltinAction.ToggleFlaggedView, BuiltinAction.NewSession]);
        var (keymap, diagnostics) = KeymapParser.Parse("map alt+n new_session");
        Assert.Empty(diagnostics);

        var snapshot = WindowPaletteProjection.Create(
            WindowPaletteMode.Commands,
            store,
            keymap,
            states);

        Assert.Equal(
            ["New Session", "Show All Sessions", "Unflag Session"],
            snapshot.Items
                .Where(item => WindowPaletteProjection.ParseAction(item.Id) is not null)
                .Select(item => item.Title)
                .OrderBy(title => title, StringComparer.Ordinal));
        var newSession = Assert.Single(snapshot.Items, item => item.Id == BuiltinAction.NewSession.WireName());
        Assert.Equal(keymap.GlyphHint(BuiltinAction.NewSession), newSession.Shortcut);
        Assert.DoesNotContain(snapshot.Items, item => item.Id == BuiltinAction.CommandPalette.WireName());
    }

    [Fact]
    public void Commands_leave_out_the_layout_actions_even_when_the_window_can_run_them()
    {
        var states = StateProvider(enabled:
            [BuiltinAction.ConvertLayout, BuiltinAction.RevertLayout, BuiltinAction.NewSession]);

        var snapshot = WindowPaletteProjection.Create(
            WindowPaletteMode.Commands, TestStores.Scratch(), Keymap.Empty, states);

        Assert.Contains(snapshot.Items, item => item.Id == BuiltinAction.NewSession.WireName());
        Assert.DoesNotContain(snapshot.Items, item => item.Id == BuiltinAction.ConvertLayout.WireName());
        Assert.DoesNotContain(snapshot.Items, item => item.Id == BuiltinAction.RevertLayout.WireName());
    }

    [Fact]
    public void Commands_offer_quit()
    {
        var snapshot = WindowPaletteProjection.Create(
            WindowPaletteMode.Commands, TestStores.Scratch(), Keymap.Empty,
            StateProvider(enabled: [BuiltinAction.Quit]));

        var quit = Assert.Single(snapshot.Items, item => item.Id == BuiltinAction.Quit.WireName());
        Assert.Equal("Quit agterm-win", quit.Title);
    }

    // upstream 078c2829: the action palette offers New Top-Level Session
    [Fact]
    public void Commands_offer_new_top_level_session()
    {
        var snapshot = WindowPaletteProjection.Create(
            WindowPaletteMode.Commands, TestStores.Scratch(), Keymap.Empty,
            StateProvider(enabled: [BuiltinAction.NewRootSession]));

        var item = Assert.Single(snapshot.Items, item => item.Id == BuiltinAction.NewRootSession.WireName());
        Assert.Equal("New Top-Level Session", item.Title);
    }

    [Fact]
    public void Commands_end_with_the_app_rows_and_the_installer_items_whatever_the_router_state()
    {
        var snapshot = WindowPaletteProjection.Create(
            WindowPaletteMode.Commands,
            TestStores.Scratch(),
            Keymap.Empty,
            StateProvider());

        Assert.Equal(
            [
                ("app:edit-keymap", "Edit Keymap"),
                ("app:reload-keymap", "Reload Keymap"),
                ("app:edit-hooks", "Edit Hooks"),
                ("app:reload-hooks", "Reload Hooks"),
                ("app:reload-config", "Reload Config"),
                ("app:expand-workspaces", "Expand Workspaces"),
                ("app:collapse-workspaces", "Collapse Workspaces"),
                (InstallerCommands.InstallCommandLineToolId, InstallerCommands.InstallCommandLineTool),
                (InstallerCommands.InstallAgentSkillId, InstallerCommands.InstallAgentSkill),
                (InstallerCommands.InstallAgentStatusHooksId, InstallerCommands.InstallAgentStatusHooks),
            ],
            snapshot.Items.Select(item => (item.Id, item.Title)));
        Assert.All(snapshot.Items, item => Assert.Null(item.Shortcut));
    }

    [Fact]
    public void Commands_end_with_the_tint_rows_for_the_selected_session()
    {
        var store = TestStores.Scratch();
        Assert.DoesNotContain(
            WindowPaletteProjection.Create(WindowPaletteMode.Commands, store, Keymap.Empty, StateProvider()).Items,
            item => item.Id.StartsWith("tint-", StringComparison.Ordinal));
        store.AddSession(store.AddWorkspace("Work").Id, @"C:\work");

        var items = WindowPaletteProjection.Create(WindowPaletteMode.Commands, store, Keymap.Empty, StateProvider()).Items;

        Assert.Equal(
            [
                ("tint-red", "Tint Session: Red"),
                ("tint-orange", "Tint Session: Orange"),
                ("tint-yellow", "Tint Session: Yellow"),
                ("tint-green", "Tint Session: Green"),
                ("tint-blue", "Tint Session: Blue"),
                ("tint-purple", "Tint Session: Purple"),
                ("tint-gray", "Tint Session: Gray"),
                ("tint-none", "Tint Session: None"),
            ],
            items.TakeLast(8).Select(item => (item.Id, item.Title)));
    }

    [Theory]
    [InlineData("tint-red", true, TintColor.Red)]
    [InlineData("tint-gray", true, TintColor.Gray)]
    [InlineData("tint-none", true, null)]
    [InlineData("tint-pink", false, null)]
    [InlineData("tint-Red", false, null)]
    [InlineData("red", false, null)]
    public void Tint_row_ids_parse_back_to_their_color(string itemId, bool parsed, TintColor? expected)
    {
        Assert.Equal(parsed, WindowPaletteProjection.TryParseTint(itemId, out var color));
        Assert.Equal(expected, color);
    }

    [Fact]
    public void Commands_offer_clear_flagged_and_clear_focus_only_when_there_is_something_to_clear()
    {
        var store = TestStores.Scratch();
        var workspace = store.AddWorkspace("Work");
        var session = store.AddSession(workspace.Id, @"C:\work")!;

        static string[] AppRowIds(AppStore store) => WindowPaletteProjection.Create(
                WindowPaletteMode.Commands, store, Keymap.Empty, StateProvider()).Items
            .Where(item => item.Id.StartsWith("app:clear-", StringComparison.Ordinal))
            .Select(item => item.Id)
            .ToArray();

        Assert.Empty(AppRowIds(store));

        session.Flagged = true;
        Assert.Equal(["app:clear-flagged"], AppRowIds(store));

        session.Flagged = false;
        store.SetFocusedWorkspace(workspace.Id);
        Assert.Equal(["app:clear-focus"], AppRowIds(store));

        session.Flagged = true;
        var snapshot = WindowPaletteProjection.Create(
            WindowPaletteMode.Commands, store, Keymap.Empty, StateProvider());
        Assert.Equal(
            [("app:clear-flagged", "Clear Flagged"), ("app:clear-focus", "Clear Focus")],
            snapshot.Items
                .Where(item => item.Id.StartsWith("app:clear-", StringComparison.Ordinal))
                .Select(item => (item.Id, item.Title)));
    }

    [Fact]
    public void Commands_offer_add_workspace_to_focus_until_the_current_workspace_is_marked()
    {
        var store = TestStores.Scratch();
        store.AddWorkspace("Work");

        static bool Offered(AppStore store) => WindowPaletteProjection.Create(
                WindowPaletteMode.Commands, store, Keymap.Empty, StateProvider()).Items
            .Any(item => item.Id == "app:add-workspace-to-focus" && item.Title == "Add Workspace to Focus");

        Assert.True(Offered(store));

        store.SetFocusMembership(store.CurrentWorkspaceId!.Value, true);
        Assert.False(Offered(store));

        // marking is offered in either sidebar mode
        store.SetFocusMembership(store.CurrentWorkspaceId!.Value, false);
        store.SidebarMode = SidebarMode.Flagged;
        Assert.True(Offered(store));
    }

    [Fact]
    public void Commands_offer_toggle_workspace_filter_only_with_a_marked_workspace()
    {
        var store = TestStores.Scratch();
        var workspace = store.AddWorkspace("Work");
        var states = StateProvider(enabled: [BuiltinAction.ToggleWorkspaceFilter]);

        bool Offered() => WindowPaletteProjection.Create(WindowPaletteMode.Commands, store, Keymap.Empty, states)
            .Items.Any(item => item.Id == "toggle_workspace_filter" && item.Title == "Toggle Workspace Filter");

        Assert.False(Offered());

        store.SetFocusMembership(workspace.Id, true);
        Assert.True(Offered());

        // marked but the filter off still offers it: it is how the filter is switched on
        Assert.False(store.FocusEnabled);
    }

    [Fact]
    public void Commands_offer_clear_focus_for_a_marked_set_even_with_the_filter_off()
    {
        var store = TestStores.Scratch();
        var workspace = store.AddWorkspace("Work");
        store.SetFocusMembership(workspace.Id, true);

        var ids = WindowPaletteProjection.Create(
            WindowPaletteMode.Commands, store, Keymap.Empty, StateProvider()).Items.Select(item => item.Id);

        Assert.Contains("app:clear-focus", ids);
    }

    [Fact]
    public void Commands_offer_expand_and_collapse_only_in_the_workspace_tree()
    {
        var store = TestStores.Scratch();
        store.SidebarMode = SidebarMode.Flagged;

        var ids = WindowPaletteProjection.Create(
            WindowPaletteMode.Commands, store, Keymap.Empty, StateProvider()).Items.Select(item => item.Id);

        Assert.DoesNotContain("app:expand-workspaces", ids);
        Assert.DoesNotContain("app:collapse-workspaces", ids);
        Assert.Contains("app:edit-keymap", ids);
        Assert.Contains("app:reload-keymap", ids);
        Assert.Contains("app:reload-config", ids);
    }

    // upstream 902cd853: the flagged view's tree layout has workspace rows, so the folds are offered there too
    [Theory]
    [InlineData(FlaggedViewLayout.Flat, false)]
    [InlineData(FlaggedViewLayout.Plain, false)]
    [InlineData(FlaggedViewLayout.Tree, true)]
    public void Commands_offer_expand_and_collapse_in_the_flagged_tree_layout(FlaggedViewLayout layout, bool offered)
    {
        var store = TestStores.Scratch();
        store.SidebarMode = SidebarMode.Flagged;
        store.FlaggedLayout = layout;

        var ids = WindowPaletteProjection.Create(
            WindowPaletteMode.Commands, store, Keymap.Empty, StateProvider()).Items.Select(item => item.Id).ToList();

        Assert.Equal(offered, ids.Contains("app:expand-workspaces"));
        Assert.Equal(offered, ids.Contains("app:collapse-workspaces"));
    }

    [Fact]
    public void Commands_offer_close_split_only_for_a_session_with_a_split_even_when_hidden()
    {
        var store = TestStores.Scratch();
        var workspace = store.AddWorkspace("Work");
        var session = store.AddSession(workspace.Id, @"C:\work")!;
        store.SelectSession(session.Id);

        static bool Offered(AppStore store) => WindowPaletteProjection.Create(
                WindowPaletteMode.Commands, store, Keymap.Empty, StateProvider()).Items
            .Any(item => item.Id == "app:close-split" && item.Title == "Close Split");

        Assert.False(Offered(store));

        store.ToggleSplit(session.Id);
        Assert.True(Offered(store));

        // a hidden split still exists and is what this row reaches
        store.ToggleSplit(session.Id);
        Assert.False(session.IsSplit);
        Assert.True(Offered(store));

        store.CloseSplit(session.Id);
        Assert.False(Offered(store));
    }

    [Fact]
    public void Commands_offer_swap_panes_only_for_a_session_with_a_split_even_when_hidden()
    {
        var store = TestStores.Scratch();
        var workspace = store.AddWorkspace("Work");
        var session = store.AddSession(workspace.Id, @"C:\work")!;
        store.SelectSession(session.Id);

        static bool Offered(AppStore store) => WindowPaletteProjection.Create(
                WindowPaletteMode.Commands, store, Keymap.Empty, StateProvider()).Items
            .Any(item => item.Id == "app:swap-panes" && item.Title == "Swap Panes");

        Assert.False(Offered(store));

        store.ToggleSplit(session.Id);
        Assert.True(Offered(store));

        store.ToggleSplit(session.Id);
        Assert.True(Offered(store));

        store.CloseSplit(session.Id);
        Assert.False(Offered(store));
    }

    [Fact]
    public void App_rows_are_neither_builtin_actions_nor_installer_items()
    {
        var rows = new (string Id, PaletteAppCommand Command)[]
        {
            ("app:edit-keymap", PaletteAppCommand.EditKeymap),
            ("app:reload-keymap", PaletteAppCommand.ReloadKeymap),
            ("app:edit-hooks", PaletteAppCommand.EditHooks),
            ("app:reload-hooks", PaletteAppCommand.ReloadHooks),
            ("app:reload-config", PaletteAppCommand.ReloadConfig),
            ("app:clear-flagged", PaletteAppCommand.ClearFlagged),
            ("app:clear-focus", PaletteAppCommand.ClearFocus),
            ("app:add-workspace-to-focus", PaletteAppCommand.AddWorkspaceToFocus),
            ("app:expand-workspaces", PaletteAppCommand.ExpandWorkspaces),
            ("app:collapse-workspaces", PaletteAppCommand.CollapseWorkspaces),
            ("app:close-split", PaletteAppCommand.CloseSplit),
            ("app:swap-panes", PaletteAppCommand.SwapPanes),
        };
        Assert.Equal(rows.Select(row => row.Command), PaletteAppCommands.All);
        foreach (var (id, command) in rows)
        {
            Assert.Equal(id, PaletteAppCommands.Id(command));
            Assert.Equal(command, WindowPaletteProjection.ParseAppCommand(id));
            Assert.Null(WindowPaletteProjection.ParseAction(id));
            Assert.Null(WindowPaletteProjection.ParseInstallerCommand(id));
        }
        Assert.Null(WindowPaletteProjection.ParseAppCommand(InstallerCommands.InstallAgentSkillId));
        Assert.Null(WindowPaletteProjection.ParseAppCommand(BuiltinAction.ToggleFlaggedView.WireName()));
        Assert.Null(WindowPaletteProjection.ParseAppCommand("app:edit-ghostty-config"));
    }

    [Fact]
    public void Installer_items_are_not_builtin_actions()
    {
        foreach (var id in new[] { InstallerCommands.InstallCommandLineToolId, InstallerCommands.InstallAgentSkillId, InstallerCommands.InstallAgentStatusHooksId })
        {
            Assert.Null(WindowPaletteProjection.ParseAction(id));
            Assert.Equal(id, WindowPaletteProjection.ParseInstallerCommand(id));
        }
        Assert.Null(WindowPaletteProjection.ParseInstallerCommand(BuiltinAction.ToggleSplit.WireName()));
        Assert.Null(WindowPaletteProjection.ParseInstallerCommand("app:something-else"));
        Assert.Equal(57, BuiltinActions.All.Count);
    }

    [Fact]
    public void CustomCommands_includes_palette_only_rows_and_uses_raw_shortcuts()
    {
        var bound = new CustomCommand("Bound", "echo bound", "ctrl+b", Guid.NewGuid());
        var paletteOnly = new CustomCommand("Palette Only", "echo palette", "", Guid.NewGuid());
        var keymap = new Keymap(new Dictionary<BuiltinAction, Chord>(), [paletteOnly, bound]);

        var snapshot = WindowPaletteProjection.Create(
            WindowPaletteMode.CustomCommands,
            TestStores.Scratch(),
            keymap,
            StateProvider());

        Assert.Equal(2, snapshot.Items.Count);
        Assert.Equal($"custom-{bound.Id:D}", snapshot.Items.Single(item => item.Title == "Bound").Id);
        Assert.Equal("ctrl+b", snapshot.Items.Single(item => item.Title == "Bound").Shortcut);
        Assert.Null(snapshot.Items.Single(item => item.Title == "Palette Only").Shortcut);
        Assert.All(snapshot.Items, item => Assert.Null(item.Badge));
    }

    [Fact]
    public void Themes_uses_stable_catalog_ids_and_marks_the_current_theme()
    {
        var snapshot = WindowPaletteProjection.Create(
            WindowPaletteMode.Themes,
            TestStores.Scratch(),
            Keymap.Empty,
            StateProvider(),
            ThemeCatalog.FromSources(
            [
                ("agterm", ThemeTexts.Valid()),
                ("Builtin Light", ThemeTexts.Valid("#ffffff")),
                ("Dracula", ThemeTexts.Valid()),
            ]),
            currentTheme: "agterm");

        Assert.Equal("Select a theme…", snapshot.Placeholder);
        Assert.Equal(
            ["theme:__default__", "theme:agterm", "theme:Builtin Light", "theme:Dracula"],
            snapshot.Items.Select(item => item.Id));
        Assert.Equal("Current", snapshot.Items.Single(item => item.Id == "theme:agterm").Badge);
        Assert.True(WindowPaletteProjection.TryParseThemeName("theme:__default__", out var defaultTheme));
        Assert.Null(defaultTheme);
        Assert.True(WindowPaletteProjection.TryParseThemeName("theme:Dracula", out var dracula));
        Assert.Equal("Dracula", dracula);
        Assert.False(WindowPaletteProjection.TryParseThemeName("Dracula", out _));
    }

    [Fact]
    public void Open_palette_snapshot_does_not_change_after_keymap_reload_but_reopen_uses_new_commands()
    {
        var first = new CustomCommand("First", "echo first", "", Guid.NewGuid());
        var second = new CustomCommand("Second", "echo second", "ctrl+s", Guid.NewGuid());
        var store = TestStores.Scratch();
        var controller = new PaletteController();
        var firstSnapshot = WindowPaletteProjection.Create(
            WindowPaletteMode.CustomCommands,
            store,
            new Keymap(new Dictionary<BuiltinAction, Chord>(), [first]),
            StateProvider());
        controller.Open(firstSnapshot.Items);

        var reloadedSnapshot = WindowPaletteProjection.Create(
            WindowPaletteMode.CustomCommands,
            store,
            new Keymap(new Dictionary<BuiltinAction, Chord>(), [second]),
            StateProvider());

        Assert.Equal(["First"], controller.FilteredItems.Select(item => item.Title));
        controller.Open(reloadedSnapshot.Items);
        Assert.Equal(["Second"], controller.FilteredItems.Select(item => item.Title));
    }

    [Theory]
    [InlineData(WindowPaletteMode.Sessions, "Go to session…")]
    [InlineData(WindowPaletteMode.Commands, "Run an action…")]
    [InlineData(WindowPaletteMode.CustomCommands, "Run a custom command…")]
    [InlineData(WindowPaletteMode.Themes, "Select a theme…")]
    [InlineData(WindowPaletteMode.FlaggedEditor, "Flag or unflag sessions…")]
    [InlineData(WindowPaletteMode.FocusEditor, "Add or remove focused workspaces…")]
    public void Mode_defines_the_expected_placeholder(WindowPaletteMode mode, string placeholder)
    {
        var snapshot = WindowPaletteProjection.Create(mode, TestStores.Scratch(), Keymap.Empty, StateProvider());

        Assert.Equal(placeholder, snapshot.Placeholder);
    }

    // the theme palettes preview colors on the window, so a scrim would show them darker than they are
    [Theory]
    [InlineData(WindowPaletteMode.Sessions, true)]
    [InlineData(WindowPaletteMode.Commands, true)]
    [InlineData(WindowPaletteMode.CustomCommands, true)]
    [InlineData(WindowPaletteMode.Themes, false)]
    public void Only_the_theme_palette_opens_without_a_scrim(WindowPaletteMode mode, bool dimmed)
    {
        var snapshot = WindowPaletteProjection.Create(mode, TestStores.Scratch(), Keymap.Empty, StateProvider());

        Assert.Equal(dimmed, snapshot.Dimmed);
    }

    [Fact]
    public void The_workspace_theme_palette_opens_without_a_scrim()
    {
        var snapshot = WindowPaletteProjection.WorkspaceThemes(SmallCatalog(), "servers", currentTheme: null);

        Assert.False(snapshot.Dimmed);
    }

    [Fact]
    public void Stable_ids_round_trip_and_reject_other_item_kinds()
    {
        var sessionId = Guid.NewGuid();
        var customId = Guid.NewGuid();

        Assert.Equal(sessionId, WindowPaletteProjection.ParseSessionId(sessionId.ToString("D")));
        Assert.Null(WindowPaletteProjection.ParseSessionId($"custom-{customId:D}"));
        Assert.Equal(BuiltinAction.ToggleSplit, WindowPaletteProjection.ParseAction("toggle_split"));
        Assert.Null(WindowPaletteProjection.ParseAction("custom-command"));
        Assert.Equal(customId, WindowPaletteProjection.ParseCustomCommandId($"custom-{customId:D}"));
        Assert.Null(WindowPaletteProjection.ParseCustomCommandId(sessionId.ToString("D")));
    }

    private static ThemeCatalog SmallCatalog() => ThemeCatalog.FromSources(
    [
        ("agterm", ThemeTexts.Valid()),
        ("Builtin Light", ThemeTexts.Valid("#ffffff")),
        ("Dracula", ThemeTexts.Valid()),
    ]);

    [Fact]
    public void Themes_open_on_the_theme_on_screen()
    {
        var snapshot = WindowPaletteProjection.Create(
            WindowPaletteMode.Themes, TestStores.Scratch(), Keymap.Empty, StateProvider(),
            SmallCatalog(), currentTheme: "Dracula");

        Assert.Equal("theme:Dracula", snapshot.InitialSelectionId);
    }

    [Fact]
    public void Themes_open_on_the_default_row_when_no_theme_is_on_screen()
    {
        var snapshot = WindowPaletteProjection.Create(
            WindowPaletteMode.Themes, TestStores.Scratch(), Keymap.Empty, StateProvider(),
            SmallCatalog(), currentTheme: null);

        Assert.Equal("theme:__default__", snapshot.InitialSelectionId);
    }

    [Fact]
    public void Themes_have_no_default_row_while_following_the_system_appearance()
    {
        var snapshot = WindowPaletteProjection.Create(
            WindowPaletteMode.Themes, TestStores.Scratch(), Keymap.Empty, StateProvider(),
            SmallCatalog(), currentTheme: "agterm", followsSystemAppearance: true);

        Assert.Equal(["theme:agterm", "theme:Builtin Light", "theme:Dracula"], snapshot.Items.Select(item => item.Id));
    }

    [Fact]
    public void Workspace_themes_list_the_global_theme_first_and_keep_that_order()
    {
        var snapshot = WindowPaletteProjection.WorkspaceThemes(SmallCatalog(), "servers", currentTheme: "Dracula");

        Assert.Equal(WindowPaletteMode.WorkspaceTheme, snapshot.Mode);
        Assert.Equal("Select a theme for servers…", snapshot.Placeholder);
        Assert.True(snapshot.PreserveInputOrderForEmptyQuery);
        Assert.Equal(
            ["theme:__default__", "theme:agterm", "theme:Builtin Light", "theme:Dracula"],
            snapshot.Items.Select(item => item.Id));
        Assert.Equal("Use global theme", snapshot.Items[0].Title);
    }

    [Fact]
    public void Workspace_themes_open_on_the_workspace_theme()
    {
        var snapshot = WindowPaletteProjection.WorkspaceThemes(SmallCatalog(), "servers", currentTheme: "Dracula");

        Assert.Equal("theme:Dracula", snapshot.InitialSelectionId);
        Assert.Equal("Current", snapshot.Items.Single(item => item.Id == "theme:Dracula").Badge);
        Assert.Null(snapshot.Items[0].Badge);
    }

    [Fact]
    public void Workspace_themes_open_on_the_global_row_without_a_workspace_theme()
    {
        var snapshot = WindowPaletteProjection.WorkspaceThemes(SmallCatalog(), "servers", currentTheme: null);

        Assert.Equal("theme:__default__", snapshot.InitialSelectionId);
        Assert.Equal("Current", snapshot.Items[0].Badge);
    }

    [Fact]
    public void A_stored_theme_the_catalog_lacks_opens_on_the_global_row_which_is_what_shows()
    {
        var snapshot = WindowPaletteProjection.WorkspaceThemes(SmallCatalog(), "servers", currentTheme: "Gone");

        Assert.Equal("theme:__default__", snapshot.InitialSelectionId);
        Assert.Equal("Current", snapshot.Items[0].Badge);
        Assert.DoesNotContain(snapshot.Items, item => item.Id == "theme:Gone");
    }

    // upstream a2552826 paletteFlaggedEditor: every session in tree order, the filters do not hide any
    [Fact]
    public void The_flagged_editor_lists_every_session_with_its_workspace_and_a_live_flag()
    {
        var store = TestStores.Scratch();
        var one = store.AddWorkspace("One");
        var two = store.AddWorkspace("Two");
        var first = store.AddSession(one.Id, @"C:\first", select: false)!;
        var second = store.AddSession(two.Id, @"C:\second", select: false)!;
        first.CustomName = "First";
        store.SetFlag(true, second.Id);
        store.SetAgentIndicator(new AgentIndicator(AgentStatus.Blocked), first.Id);
        store.SetFocusMembership(one.Id, true);
        store.SetFocusEnabled(true);
        store.SidebarMode = SidebarMode.Flagged;

        var snapshot = WindowPaletteProjection.Create(
            WindowPaletteMode.FlaggedEditor, store, Keymap.Empty, StateProvider());

        var expected = store.Workspaces.SelectMany(w => w.Sessions).Select(s => s.Id.ToString("D"));
        Assert.Equal(expected, snapshot.Items.Select(item => item.Id));
        var firstRow = snapshot.Items.Single(item => item.Id == first.Id.ToString("D"));
        Assert.Equal("First", firstRow.Title);
        Assert.Equal("One", firstRow.Subtitle);
        Assert.Equal(AgentStatus.Blocked, firstRow.Status);
        Assert.Equal(PaletteMark.Flag, firstRow.Mark);
        Assert.False(firstRow.MarkOn);
        Assert.True(snapshot.Items.Single(item => item.Id == second.Id.ToString("D")).MarkOn);
        Assert.True(snapshot.PreserveInputOrderForEmptyQuery);
        Assert.True(snapshot.KeepsOpenOnAccept);
    }

    [Fact]
    public void The_focus_editor_lists_every_workspace_with_its_session_count_and_a_live_mark()
    {
        var store = TestStores.Scratch();
        var one = store.AddWorkspace("One");
        var two = store.AddWorkspace("Two");
        store.AddSession(two.Id, @"C:\a", select: false);
        store.AddSession(two.Id, @"C:\b", select: false);
        store.AddSession(one.Id, @"C:\c", select: false);
        store.SetFocusMembership(two.Id, true);

        var snapshot = WindowPaletteProjection.Create(
            WindowPaletteMode.FocusEditor, store, Keymap.Empty, StateProvider());

        Assert.Equal(store.Workspaces.Select(w => w.Id.ToString("D")), snapshot.Items.Select(item => item.Id));
        var oneRow = snapshot.Items.Single(item => item.Id == one.Id.ToString("D"));
        var twoRow = snapshot.Items.Single(item => item.Id == two.Id.ToString("D"));
        Assert.Equal("One", oneRow.Title);
        Assert.Equal("1 session", oneRow.Subtitle);
        Assert.Equal("2 sessions", twoRow.Subtitle);
        Assert.Equal(PaletteMark.Focus, twoRow.Mark);
        Assert.True(twoRow.MarkOn);
        Assert.False(oneRow.MarkOn);
        Assert.Null(oneRow.Status);
        Assert.True(snapshot.PreserveInputOrderForEmptyQuery);
        Assert.True(snapshot.KeepsOpenOnAccept);
    }

    // until the palette words the root its own way, no list shows it as a blank workspace
    [Fact]
    public void The_session_and_editor_lists_name_the_root_by_its_label()
    {
        var store = TestStores.Scratch();
        store.EnsureRoot();
        var root = store.RootWorkspace!;
        var top = store.AddSession(root.Id, @"C:\top", select: false)!;
        PaletteItemViewModel Row(WindowPaletteMode mode, Guid id) =>
            WindowPaletteProjection.Create(mode, store, Keymap.Empty, StateProvider())
                .Items.Single(item => item.Id == id.ToString("D"));

        Assert.Equal(@"Top-Level Sessions · C:\top", Row(WindowPaletteMode.Sessions, top.Id).Subtitle);
        Assert.Equal("Top-Level Sessions", Row(WindowPaletteMode.FlaggedEditor, top.Id).Subtitle);
        Assert.Equal("Top-Level Sessions", Row(WindowPaletteMode.FocusEditor, root.Id).Title);
    }

    [Theory]
    [InlineData(WindowPaletteMode.Sessions)]
    [InlineData(WindowPaletteMode.Commands)]
    [InlineData(WindowPaletteMode.Themes)]
    public void Other_palettes_close_on_accept_and_show_no_hint(WindowPaletteMode mode)
    {
        var snapshot = WindowPaletteProjection.Create(mode, TestStores.Scratch(), Keymap.Empty, StateProvider());

        Assert.False(snapshot.KeepsOpenOnAccept);
        Assert.Null(snapshot.Hint);
        Assert.All(snapshot.Items, item => Assert.Equal(PaletteMark.None, item.Mark));
    }

    // upstream editorHint: the focus editor adds the filter state, and notes the flagged view ignores it
    [Theory]
    [InlineData(WindowPaletteMode.FlaggedEditor, false, SidebarMode.Tree, "Return toggles · Esc closes · Changes apply immediately")]
    [InlineData(WindowPaletteMode.FlaggedEditor, true, SidebarMode.Flagged, "Return toggles · Esc closes · Changes apply immediately")]
    [InlineData(WindowPaletteMode.FocusEditor, false, SidebarMode.Tree, "Return toggles · Esc closes · Changes apply immediately\nFilter off")]
    [InlineData(WindowPaletteMode.FocusEditor, true, SidebarMode.Tree, "Return toggles · Esc closes · Changes apply immediately\nFilter on")]
    [InlineData(WindowPaletteMode.FocusEditor, true, SidebarMode.Flagged, "Return toggles · Esc closes · Changes apply immediately\nFilter on, applies in tree view")]
    [InlineData(WindowPaletteMode.FocusEditor, false, SidebarMode.Flagged, "Return toggles · Esc closes · Changes apply immediately\nFilter off, applies in tree view")]
    public void The_editors_show_a_hint(WindowPaletteMode mode, bool focusEnabled, SidebarMode sidebarMode, string hint)
    {
        Assert.Equal(hint, WindowPaletteProjection.EditorHint(mode, focusEnabled, sidebarMode));

        var store = TestStores.Scratch();
        var workspace = store.AddWorkspace("One");
        store.AddSession(workspace.Id, @"C:\a", select: false);
        store.SetFocusMembership(workspace.Id, true);
        store.SetFocusEnabled(focusEnabled);
        store.SidebarMode = sidebarMode;
        Assert.Equal(hint, WindowPaletteProjection.Create(mode, store, Keymap.Empty, StateProvider()).Hint);
    }

    // upstream hasSessions and hasCurrentWorkspace; the port hides a row it cannot run
    [Fact]
    public void Commands_offer_the_flagged_editor_once_any_session_exists_selected_or_not()
    {
        var store = TestStores.Scratch();
        var states = StateProvider(enabled: [BuiltinAction.EditFlaggedSessions]);

        bool Offered() => WindowPaletteProjection.Create(WindowPaletteMode.Commands, store, Keymap.Empty, states)
            .Items.Any(item => item.Id == "edit_flagged_sessions" && item.Title == "Edit Flagged Sessions…");

        var workspace = store.AddWorkspace("Work");
        Assert.False(Offered());

        store.AddSession(workspace.Id, @"C:\a", select: false);
        store.SelectSession(null);
        Assert.Null(store.SelectedSessionId);
        Assert.True(Offered());
    }

    // upstream 3624dd05: the title follows what the sidebar shows, and a reveal opens a workspace saved collapsed
    [Fact]
    public void The_collapse_row_is_named_by_what_the_sidebar_shows()
    {
        var store = TestStores.Scratch();
        var workspace = store.AddWorkspace("Work");
        store.AddSession(workspace.Id, @"C:\a");
        var states = StateProvider(enabled: [BuiltinAction.ToggleWorkspaceCollapse]);

        string Title() => WindowPaletteProjection.Create(WindowPaletteMode.Commands, store, Keymap.Empty, states)
            .Items.Single(item => item.Id == "toggle_workspace_collapse").Title;

        Assert.Equal("Collapse Workspace", Title());
        store.SetWorkspaceExpanded(workspace.Id, false);
        Assert.Equal("Expand Workspace", Title());
        store.SetWorkspaceExpanded(workspace.Id, true);
        Assert.Equal("Collapse Workspace", Title());
    }

    [Fact]
    public void Commands_offer_the_focus_editor_with_a_current_workspace()
    {
        var store = TestStores.Scratch();
        var states = StateProvider(enabled: [BuiltinAction.EditFocusedWorkspaces]);

        bool Offered() => WindowPaletteProjection.Create(WindowPaletteMode.Commands, store, Keymap.Empty, states)
            .Items.Any(item => item.Id == "edit_focused_workspaces" && item.Title == "Edit Focused Workspaces…");

        Assert.Null(store.CurrentWorkspaceId);
        Assert.False(Offered());

        store.AddWorkspace("Work");
        Assert.True(Offered());
    }

    [Fact]
    public void Other_palettes_have_no_initial_selection()
    {
        var snapshot = WindowPaletteProjection.Create(
            WindowPaletteMode.Commands, TestStores.Scratch(), Keymap.Empty, StateProvider());

        Assert.Null(snapshot.InitialSelectionId);
    }

    private static Guid ParseSessionId(PaletteItemViewModel item) =>
        WindowPaletteProjection.ParseSessionId(item.Id)!.Value;

    private static Func<BuiltinAction, WindowCommandState> StateProvider(
        IReadOnlyCollection<BuiltinAction>? enabled = null)
    {
        var enabledSet = enabled?.ToHashSet() ?? [];
        return action => new WindowCommandState(
            Implemented: enabledSet.Contains(action),
            CanExecute: enabledSet.Contains(action));
    }
}

public sealed class WindowPaletteAcceptanceTests
{
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task An_attention_row_goes_to_its_window_and_restores_focus_only_when_the_pick_did_not_move_it(
        bool moved, bool expectedRestoreTerminalFocus)
    {
        var sessionId = Guid.NewGuid();
        var windowId = Guid.NewGuid();
        var picks = new List<(Guid, Guid)>();

        var result = await WindowPaletteAcceptance.AcceptAsync(
            WindowPaletteMode.Attention,
            new PaletteItemViewModel(sessionId.ToString("D"), "Item") { WindowId = windowId },
            UnexpectedSessionAsync,
            UnexpectedActionAsync,
            UnexpectedCustomCommandAsync,
            UnexpectedThemeAsync,
            selectAttentionAsync: (window, session, _) =>
            {
                picks.Add((window, session));
                return Task.FromResult(moved);
            });

        Assert.Equal([(windowId, sessionId)], picks);
        Assert.Equal(expectedRestoreTerminalFocus, result.RestoreTerminalFocus);
    }

    [Theory]
    [InlineData(WindowPaletteMode.Sessions, true, false)]
    [InlineData(WindowPaletteMode.Sessions, false, true)]
    public async Task Session_modes_restore_focus_only_when_selection_did_not_change(
        WindowPaletteMode mode,
        bool selectionChanged,
        bool expectedRestoreTerminalFocus)
    {
        var sessionId = Guid.NewGuid();
        using var cancellationSource = new CancellationTokenSource();
        var calls = 0;
        var result = await WindowPaletteAcceptance.AcceptAsync(
            mode,
            Item(sessionId.ToString("D")),
            (actualSessionId, cancellationToken) =>
            {
                calls++;
                Assert.Equal(sessionId, actualSessionId);
                Assert.Equal(cancellationSource.Token, cancellationToken);
                return Task.FromResult(selectionChanged);
            },
            UnexpectedActionAsync,
            UnexpectedCustomCommandAsync,
            UnexpectedThemeAsync,
            cancellationSource.Token);

        Assert.Equal(1, calls);
        Assert.Equal(expectedRestoreTerminalFocus, result.RestoreTerminalFocus);
    }

    [Theory]
    [InlineData(BuiltinAction.ToggleSidebar, true, true)]
    [InlineData(BuiltinAction.RenameSession, true, false)]
    [InlineData(BuiltinAction.RenameWorkspace, true, false)]
    [InlineData(BuiltinAction.RenameSession, false, true)]
    public async Task Commands_restore_focus_when_execution_failed_or_action_requires_it(
        BuiltinAction action,
        bool executed,
        bool expectedRestoreTerminalFocus)
    {
        using var cancellationSource = new CancellationTokenSource();
        var calls = 0;
        var result = await WindowPaletteAcceptance.AcceptAsync(
            WindowPaletteMode.Commands,
            Item(action.WireName()),
            UnexpectedSessionAsync,
            (actualAction, cancellationToken) =>
            {
                calls++;
                Assert.Equal(action, actualAction);
                Assert.Equal(cancellationSource.Token, cancellationToken);
                return Task.FromResult(executed);
            },
            UnexpectedCustomCommandAsync,
            UnexpectedThemeAsync,
            cancellationSource.Token);

        Assert.Equal(1, calls);
        Assert.Equal(expectedRestoreTerminalFocus, result.RestoreTerminalFocus);
    }

    [Fact]
    public async Task Custom_commands_execute_the_parsed_id_and_restore_focus()
    {
        var commandId = Guid.NewGuid();
        using var cancellationSource = new CancellationTokenSource();
        var calls = 0;
        var result = await WindowPaletteAcceptance.AcceptAsync(
            WindowPaletteMode.CustomCommands,
            Item($"custom-{commandId:D}"),
            UnexpectedSessionAsync,
            UnexpectedActionAsync,
            (actualCommandId, cancellationToken) =>
            {
                calls++;
                Assert.Equal(commandId, actualCommandId);
                Assert.Equal(cancellationSource.Token, cancellationToken);
                return Task.CompletedTask;
            },
            UnexpectedThemeAsync,
            cancellationSource.Token);

        Assert.Equal(1, calls);
        Assert.True(result.RestoreTerminalFocus);
    }

    [Theory]
    [InlineData("theme:__default__", null)]
    [InlineData("theme:Dracula", "Dracula")]
    public async Task Themes_set_the_parsed_name_and_restore_focus(string itemId, string? expectedName)
    {
        using var cancellationSource = new CancellationTokenSource();
        var calls = 0;
        var result = await WindowPaletteAcceptance.AcceptAsync(
            WindowPaletteMode.Themes,
            Item(itemId),
            UnexpectedSessionAsync,
            UnexpectedActionAsync,
            UnexpectedCustomCommandAsync,
            (actualName, cancellationToken) =>
            {
                calls++;
                Assert.Equal(expectedName, actualName);
                Assert.Equal(cancellationSource.Token, cancellationToken);
                return Task.CompletedTask;
            },
            cancellationSource.Token);

        Assert.Equal(1, calls);
        Assert.True(result.RestoreTerminalFocus);
    }

    [Theory]
    [InlineData(InstallerCommands.InstallCommandLineToolId)]
    [InlineData(InstallerCommands.InstallAgentSkillId)]
    [InlineData(InstallerCommands.InstallAgentStatusHooksId)]
    public async Task Installer_items_run_the_installer_handler_and_restore_focus(string itemId)
    {
        using var cancellationSource = new CancellationTokenSource();
        var calls = 0;
        var result = await WindowPaletteAcceptance.AcceptAsync(
            WindowPaletteMode.Commands,
            Item(itemId),
            UnexpectedSessionAsync,
            UnexpectedActionAsync,
            UnexpectedCustomCommandAsync,
            UnexpectedThemeAsync,
            cancellationSource.Token,
            executeInstallerCommandAsync: (actualId, cancellationToken) =>
            {
                calls++;
                Assert.Equal(itemId, actualId);
                Assert.Equal(cancellationSource.Token, cancellationToken);
                return Task.CompletedTask;
            });

        Assert.Equal(1, calls);
        Assert.True(result.RestoreTerminalFocus);
    }

    [Theory]
    [InlineData("tint-blue", TintColor.Blue)]
    [InlineData("tint-none", null)]
    public async Task Tint_rows_run_the_tint_handler_and_restore_focus(string itemId, TintColor? expected)
    {
        using var cancellationSource = new CancellationTokenSource();
        var calls = 0;
        var result = await WindowPaletteAcceptance.AcceptAsync(
            WindowPaletteMode.Commands,
            Item(itemId),
            UnexpectedSessionAsync,
            UnexpectedActionAsync,
            UnexpectedCustomCommandAsync,
            UnexpectedThemeAsync,
            cancellationSource.Token,
            executeAppCommandAsync: (_, _) => throw new InvalidOperationException("The app handler should not be called."),
            executeTintAsync: (actual, cancellationToken) =>
            {
                calls++;
                Assert.Equal(expected, actual);
                Assert.Equal(cancellationSource.Token, cancellationToken);
                return Task.CompletedTask;
            });

        Assert.Equal(1, calls);
        Assert.True(result.RestoreTerminalFocus);
    }

    [Theory]
    [InlineData("app:edit-keymap", PaletteAppCommand.EditKeymap)]
    [InlineData("app:reload-keymap", PaletteAppCommand.ReloadKeymap)]
    [InlineData("app:edit-hooks", PaletteAppCommand.EditHooks)]
    [InlineData("app:reload-hooks", PaletteAppCommand.ReloadHooks)]
    [InlineData("app:reload-config", PaletteAppCommand.ReloadConfig)]
    [InlineData("app:clear-flagged", PaletteAppCommand.ClearFlagged)]
    [InlineData("app:clear-focus", PaletteAppCommand.ClearFocus)]
    [InlineData("app:expand-workspaces", PaletteAppCommand.ExpandWorkspaces)]
    [InlineData("app:collapse-workspaces", PaletteAppCommand.CollapseWorkspaces)]
    public async Task App_rows_run_the_app_command_handler_and_restore_focus(
        string itemId,
        PaletteAppCommand expected)
    {
        using var cancellationSource = new CancellationTokenSource();
        var calls = 0;
        var result = await WindowPaletteAcceptance.AcceptAsync(
            WindowPaletteMode.Commands,
            Item(itemId),
            UnexpectedSessionAsync,
            UnexpectedActionAsync,
            UnexpectedCustomCommandAsync,
            UnexpectedThemeAsync,
            cancellationSource.Token,
            executeInstallerCommandAsync: (_, _) =>
                throw new InvalidOperationException("The installer handler should not be called."),
            executeAppCommandAsync: (actual, cancellationToken) =>
            {
                calls++;
                Assert.Equal(expected, actual);
                Assert.Equal(cancellationSource.Token, cancellationToken);
                return Task.CompletedTask;
            });

        Assert.Equal(1, calls);
        Assert.True(result.RestoreTerminalFocus);
    }

    [Theory]
    [InlineData(WindowPaletteMode.Sessions, "app:clear-flagged")]
    [InlineData(WindowPaletteMode.CustomCommands, "app:edit-keymap")]
    [InlineData(WindowPaletteMode.Themes, "app:reload-config")]
    [InlineData(WindowPaletteMode.Commands, "app:edit-ghostty-config")]
    public async Task App_ids_outside_the_commands_mode_or_unknown_do_not_run_the_app_handler(
        WindowPaletteMode mode,
        string itemId)
    {
        var calls = 0;
        var result = await WindowPaletteAcceptance.AcceptAsync(
            mode,
            Item(itemId),
            (_, _) =>
            {
                calls++;
                return Task.FromResult(true);
            },
            (_, _) =>
            {
                calls++;
                return Task.FromResult(true);
            },
            (_, _) =>
            {
                calls++;
                return Task.CompletedTask;
            },
            (_, _) =>
            {
                calls++;
                return Task.CompletedTask;
            },
            CancellationToken.None,
            (_, _) =>
            {
                calls++;
                return Task.CompletedTask;
            },
            (_, _) =>
            {
                calls++;
                return Task.CompletedTask;
            });

        Assert.Equal(0, calls);
        Assert.True(result.RestoreTerminalFocus);
    }

    [Theory]
    [InlineData(WindowPaletteMode.Sessions, "not-a-session")]
    [InlineData(WindowPaletteMode.Attention, "not-a-session")]
    [InlineData(WindowPaletteMode.Commands, "not_an_action")]
    [InlineData(WindowPaletteMode.CustomCommands, "not-a-custom-command")]
    [InlineData(WindowPaletteMode.Themes, "not-a-theme")]
    [InlineData((WindowPaletteMode)999, "toggle_sidebar")]
    [InlineData(WindowPaletteMode.Sessions, InstallerCommands.InstallAgentSkillId)]
    [InlineData(WindowPaletteMode.CustomCommands, InstallerCommands.InstallCommandLineToolId)]
    public async Task Malformed_ids_and_unknown_modes_do_not_invoke_handlers_and_restore_focus(
        WindowPaletteMode mode,
        string itemId)
    {
        var calls = 0;
        var result = await WindowPaletteAcceptance.AcceptAsync(
            mode,
            Item(itemId),
            (_, _) =>
            {
                calls++;
                return Task.FromResult(true);
            },
            (_, _) =>
            {
                calls++;
                return Task.FromResult(true);
            },
            (_, _) =>
            {
                calls++;
                return Task.CompletedTask;
            },
            (_, _) =>
            {
                calls++;
                return Task.CompletedTask;
            },
            CancellationToken.None,
            (_, _) =>
            {
                calls++;
                return Task.CompletedTask;
            });

        Assert.Equal(0, calls);
        Assert.True(result.RestoreTerminalFocus);
    }

    [Theory]
    [InlineData(WindowPaletteMode.Sessions, "SESSION")]
    [InlineData(WindowPaletteMode.Attention, "SESSION")]
    [InlineData(WindowPaletteMode.Commands, "new_session")]
    [InlineData(WindowPaletteMode.Commands, "close_session")]
    [InlineData(WindowPaletteMode.Commands, "toggle_fullscreen")]
    [InlineData(WindowPaletteMode.Commands, "app:reload-config")]
    [InlineData(WindowPaletteMode.Commands, InstallerCommands.InstallAgentSkillId)]
    [InlineData(WindowPaletteMode.CustomCommands, "CUSTOM")]
    public async Task With_ui_actions_disabled_a_row_runs_nothing_and_restores_focus(
        WindowPaletteMode mode,
        string itemId)
    {
        itemId = itemId
            .Replace("SESSION", Guid.NewGuid().ToString("D"), StringComparison.Ordinal)
            .Replace("CUSTOM", $"custom-{Guid.NewGuid():D}", StringComparison.Ordinal);
        var calls = 0;
        var result = await WindowPaletteAcceptance.AcceptAsync(
            mode,
            new PaletteItemViewModel(itemId, "Item") { WindowId = Guid.NewGuid() },
            (_, _) => { calls++; return Task.FromResult(true); },
            (_, _) => { calls++; return Task.FromResult(true); },
            (_, _) => { calls++; return Task.CompletedTask; },
            (_, _) => { calls++; return Task.CompletedTask; },
            CancellationToken.None,
            (_, _) => { calls++; return Task.CompletedTask; },
            (_, _) => { calls++; return Task.CompletedTask; },
            uiActionsEnabled: false,
            selectAttentionAsync: (_, _, _) => { calls++; return Task.FromResult(true); });

        Assert.Equal(0, calls);
        Assert.True(result.RestoreTerminalFocus);
    }

    [Fact]
    public async Task With_ui_actions_disabled_the_zoom_toggle_row_still_runs()
    {
        var calls = 0;
        await WindowPaletteAcceptance.AcceptAsync(
            WindowPaletteMode.Commands,
            Item(BuiltinAction.ToggleTerminalZoom.WireName()),
            UnexpectedSessionAsync,
            (action, _) =>
            {
                calls++;
                Assert.Equal(BuiltinAction.ToggleTerminalZoom, action);
                return Task.FromResult(true);
            },
            UnexpectedCustomCommandAsync,
            UnexpectedThemeAsync,
            uiActionsEnabled: false);

        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task With_ui_actions_disabled_a_theme_row_still_applies()
    {
        var calls = 0;
        await WindowPaletteAcceptance.AcceptAsync(
            WindowPaletteMode.Themes,
            Item("theme:Dracula"),
            UnexpectedSessionAsync,
            UnexpectedActionAsync,
            UnexpectedCustomCommandAsync,
            (_, _) => { calls++; return Task.CompletedTask; },
            uiActionsEnabled: false);

        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task Handler_cancellation_is_propagated()
    {
        var sessionId = Guid.NewGuid();
        using var cancellationSource = new CancellationTokenSource();
        var calls = 0;
        CancellationToken observedToken = default;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await WindowPaletteAcceptance.AcceptAsync(
                WindowPaletteMode.Sessions,
                Item(sessionId.ToString("D")),
                (_, cancellationToken) =>
                {
                    calls++;
                    observedToken = cancellationToken;
                    cancellationSource.Cancel();
                    return Task.FromCanceled<bool>(cancellationToken);
                },
                UnexpectedActionAsync,
                UnexpectedCustomCommandAsync,
                UnexpectedThemeAsync,
                cancellationSource.Token));

        Assert.Equal(1, calls);
        Assert.Equal(cancellationSource.Token, observedToken);
    }

    private static PaletteItemViewModel Item(string id) => new(id, "Item");

    private static Task<bool> UnexpectedSessionAsync(Guid _, CancellationToken __) =>
        throw new InvalidOperationException("The session handler should not be called.");

    private static Task<bool> UnexpectedActionAsync(BuiltinAction _, CancellationToken __) =>
        throw new InvalidOperationException("The action handler should not be called.");

    private static Task UnexpectedCustomCommandAsync(Guid _, CancellationToken __) =>
        throw new InvalidOperationException("The custom-command handler should not be called.");

    private static Task UnexpectedThemeAsync(string? _, CancellationToken __) =>
        throw new InvalidOperationException("The theme handler should not be called.");
}

public sealed class WindowPaletteActionsTests
{
    [Fact]
    public void SelectSession_resolves_current_target_notes_activity_and_selects_across_focus()
    {
        var store = TestStores.Scratch();
        var firstWorkspace = store.AddWorkspace("First");
        var secondWorkspace = store.AddWorkspace("Second");
        var first = store.AddSession(firstWorkspace.Id, @"C:\first")!;
        var second = store.AddSession(secondWorkspace.Id, @"C:\second", select: false)!;
        store.SetFocusedWorkspace(firstWorkspace.Id);

        var selected = WindowPaletteActions.SelectSession(store, second.Id);

        Assert.True(selected);
        Assert.Equal(second.Id, store.SelectedSessionId);
        Assert.Null(store.SoleFocusedWorkspaceId);
    }

    [Fact]
    public void SelectSession_noops_when_palette_target_was_deleted_while_open()
    {
        var store = TestStores.Scratch();
        var workspace = store.AddWorkspace("Work");
        var current = store.AddSession(workspace.Id, @"C:\current")!;
        var staleId = Guid.NewGuid();

        var selected = WindowPaletteActions.SelectSession(store, staleId);

        Assert.False(selected);
        Assert.Equal(current.Id, store.SelectedSessionId);
    }

    [Fact]
    public void SelectSession_reports_no_selection_change_for_the_already_selected_target()
    {
        var store = TestStores.Scratch();
        var workspace = store.AddWorkspace("Work");
        var current = store.AddSession(workspace.Id, @"C:\current")!;

        var changed = WindowPaletteActions.SelectSession(store, current.Id);

        Assert.False(changed);
        Assert.Equal(current.Id, store.SelectedSessionId);
    }

    // the palette's rows outlive a selection change made while it is open, so the target is read at run
    [Fact]
    public void TintSelectedSession_tints_the_session_selected_when_the_row_runs()
    {
        var store = TestStores.Scratch();
        var workspace = store.AddWorkspace("Work");
        var first = store.AddSession(workspace.Id, @"C:\first")!;
        var second = store.AddSession(workspace.Id, @"C:\second", select: false)!;
        store.SetSessionTint(second.Id, new SidebarTint(TintColor.Green, TintParts.Name));
        store.SelectSession(second.Id);

        WindowPaletteActions.TintSelectedSession(store, TintColor.Red);

        Assert.Null(first.Tint);
        Assert.Equal(new SidebarTint(TintColor.Red, TintParts.Name), second.Tint);
        WindowPaletteActions.TintSelectedSession(store, null);
        Assert.Null(second.Tint);
    }

    // upstream a2552826: the row reads the live flag when it runs, so a toggle made elsewhere is not undone
    [Fact]
    public void ToggleMembership_flips_the_live_flag_of_the_row_session()
    {
        var store = TestStores.Scratch();
        var workspace = store.AddWorkspace("Work");
        var session = store.AddSession(workspace.Id, @"C:\a", select: false)!;
        var id = session.Id.ToString("D");

        Assert.True(WindowPaletteActions.ToggleMembership(store, WindowPaletteMode.FlaggedEditor, id));
        Assert.True(session.Flagged);
        Assert.True(WindowPaletteActions.ToggleMembership(store, WindowPaletteMode.FlaggedEditor, id));
        Assert.False(session.Flagged);
        Assert.Null(store.SelectedSessionId);
    }

    [Fact]
    public void ToggleMembership_flips_focus_membership_without_turning_the_filter_on()
    {
        var store = TestStores.Scratch();
        var workspace = store.AddWorkspace("Work");
        var id = workspace.Id.ToString("D");

        Assert.True(WindowPaletteActions.ToggleMembership(store, WindowPaletteMode.FocusEditor, id));
        Assert.Contains(workspace.Id, store.FocusedWorkspaceIds);
        Assert.False(store.FocusEnabled);
        Assert.True(WindowPaletteActions.ToggleMembership(store, WindowPaletteMode.FocusEditor, id));
        Assert.DoesNotContain(workspace.Id, store.FocusedWorkspaceIds);
    }

    // a row outlives the session or workspace it names; it then does nothing
    [Theory]
    [InlineData(WindowPaletteMode.FlaggedEditor)]
    [InlineData(WindowPaletteMode.FocusEditor)]
    public void ToggleMembership_does_nothing_for_a_row_whose_target_is_gone(WindowPaletteMode mode)
    {
        var store = TestStores.Scratch();
        store.AddWorkspace("Work");

        Assert.False(WindowPaletteActions.ToggleMembership(store, mode, Guid.NewGuid().ToString("D")));
        Assert.False(WindowPaletteActions.ToggleMembership(store, mode, "not-a-guid"));
        Assert.Empty(store.FocusedWorkspaceIds);
        Assert.Empty(store.FlaggedSessions);
    }

    [Fact]
    public void ToggleMembership_does_nothing_in_other_modes()
    {
        var store = TestStores.Scratch();
        var workspace = store.AddWorkspace("Work");
        var session = store.AddSession(workspace.Id, @"C:\a", select: false)!;

        Assert.False(WindowPaletteActions.ToggleMembership(store, WindowPaletteMode.Sessions, session.Id.ToString("D")));
        Assert.False(session.Flagged);
    }

    [Fact]
    public void TintSelectedSession_does_nothing_without_a_selected_session()
    {
        var store = TestStores.Scratch();

        WindowPaletteActions.TintSelectedSession(store, TintColor.Red);

        Assert.Null(store.SelectedSessionId);
    }

    [Theory]
    [InlineData(BuiltinAction.ToggleSidebar, true)]
    [InlineData(BuiltinAction.ToggleFlag, true)]
    [InlineData(BuiltinAction.RenameSession, false)]
    [InlineData(BuiltinAction.OpenDirectory, true)]
    [InlineData(BuiltinAction.ToggleSearch, false)]
    [InlineData(BuiltinAction.ShowAttention, false)]
    [InlineData(BuiltinAction.SelectTheme, false)]
    [InlineData(BuiltinAction.FocusLeftPane, false)]
    [InlineData(BuiltinAction.FocusRightPane, false)]
    [InlineData(BuiltinAction.EditFlaggedSessions, false)]
    [InlineData(BuiltinAction.EditFocusedWorkspaces, false)]
    [InlineData(BuiltinAction.PreviousWindow, true)]
    [InlineData(BuiltinAction.NextWindow, true)]
    [InlineData(BuiltinAction.NextWorkspace, true)]
    public void Command_focus_policy_preserves_follow_on_UI_owners(
        BuiltinAction action,
        bool expected)
    {
        Assert.Equal(expected, WindowPaletteActions.ShouldRestoreTerminalFocus(action));
    }

    [Fact]
    public void Custom_command_context_uses_exact_terminal_panes_and_falls_back_from_quick_or_hidden_overlay()
    {
        var selection = new LiveSelectionSnapshot(
            Guid.NewGuid(),
            "session",
            MainPaneId: "main",
            SplitPaneId: "split",
            IsSplit: true,
            SplitFocused: true,
            ScratchPaneId: "scratch",
            ScratchActive: true,
            OverlayPaneId: "overlay",
            OverlayVisible: true,
            QuickPaneId: "quick",
            QuickVisible: true);

        Assert.Equal("split", WindowPaletteActions.CustomCommandPaneId(
            selection, CustomCommandSource.Palette, null));
        Assert.Equal("main", WindowPaletteActions.CustomCommandPaneId(
            selection with { SplitPaneId = null }, CustomCommandSource.Palette, null));
        Assert.Equal("main", WindowPaletteActions.CustomCommandPaneId(
            selection, CustomCommandSource.Hotkey, "main"));
        Assert.Equal("split", WindowPaletteActions.CustomCommandPaneId(
            selection, CustomCommandSource.Hotkey, "split"));
        Assert.Equal("scratch", WindowPaletteActions.CustomCommandPaneId(
            selection, CustomCommandSource.Hotkey, "scratch"));
        Assert.Equal("split", WindowPaletteActions.CustomCommandPaneId(
            selection, CustomCommandSource.Hotkey, "quick"));
        // upstream 85a07bbf: a chord in the overlay reads the overlay's own selection
        Assert.Equal("overlay", WindowPaletteActions.CustomCommandPaneId(
            selection, CustomCommandSource.Hotkey, "overlay"));
        Assert.Equal("split", WindowPaletteActions.CustomCommandPaneId(
            selection with { OverlayVisible = false }, CustomCommandSource.Hotkey, "overlay"));
    }

    // upstream CustomCommandRunner.runNoSurface at 7df70fe (256-266): a chord on the dashboard has no
    // surface it fired from, so it runs as run(_:) does, in the selected session's focused pane and
    // not in the highlighted tile.
    [Fact]
    public void Dashboard_hotkey_drops_the_tile_pane_and_uses_the_selected_focused_pane()
    {
        var selection = new LiveSelectionSnapshot(
            Guid.NewGuid(),
            "session",
            MainPaneId: "main",
            SplitPaneId: "split",
            IsSplit: true);
        var commandId = Guid.NewGuid();
        var chord = new PhysicalChord(false, true, false, "f");

        var fromTile = CustomCommandExecutionRequest.FromHotkey(
            new CustomHotkeyEvent("split", commandId, 3, chord, Dashboard: true));
        Assert.Equal(new CustomCommandExecutionRequest(commandId, CustomCommandSource.Hotkey, null, 3), fromTile);
        Assert.Equal("main", WindowPaletteActions.CustomCommandPaneId(
            selection, fromTile.Source, fromTile.PaneId));
        Assert.Equal("split", WindowPaletteActions.CustomCommandPaneId(
            selection with { SplitFocused = true }, fromTile.Source, fromTile.PaneId));

        var fromPane = CustomCommandExecutionRequest.FromHotkey(
            new CustomHotkeyEvent("split", commandId, 3, chord));
        Assert.Equal(new CustomCommandExecutionRequest(commandId, CustomCommandSource.Hotkey, "split", 3), fromPane);
    }

    [Fact]
    public async Task Command_acceptance_rechecks_router_CanExecute_after_palette_open()
    {
        var enabled = true;
        var calls = 0;
        var handlers = WindowCommandRouter.ActionImplementations
            .Where(pair => pair.Value)
            .ToDictionary(
                pair => pair.Key,
                pair => pair.Key == BuiltinAction.ToggleSplit
                    ? new WindowCommandHandler(() => enabled, () =>
                    {
                        calls++;
                        return Task.CompletedTask;
                    })
                    : new WindowCommandHandler(() => true, () => Task.CompletedTask));
        var router = new WindowCommandRouter(handlers);
        Assert.True(router.GetState(BuiltinAction.ToggleSplit).CanExecute);

        enabled = false;
        var executed = await router.ExecuteAsync(BuiltinAction.ToggleSplit);

        Assert.False(executed);
        Assert.Equal(0, calls);
    }
}

public sealed class MainWindowPaletteWiringTests
{
    [Fact]
    public void MainWindow_wires_all_palette_modes_acceptance_cancellation_and_fresh_projection()
    {
        var source = File.ReadAllText(Path.Combine(FindRepoRoot(), "src", "AgTerm.App", "MainWindow.xaml.cs"));

        Assert.Contains("PaletteOverlay.ItemAccepted +=", source, StringComparison.Ordinal);
        Assert.Contains("PaletteOverlay.Cancelled +=", source, StringComparison.Ordinal);
        Assert.Contains("WindowPaletteProjection.Create", source, StringComparison.Ordinal);
        Assert.Contains("WindowPaletteAcceptance.AcceptAsync", source, StringComparison.Ordinal);
        Assert.Contains("snapshot.PreserveInputOrderForEmptyQuery", source, StringComparison.Ordinal);
        Assert.Contains("WindowPaletteActions.SelectSession", source, StringComparison.Ordinal);
        Assert.Contains("WindowPaletteActions.TintSelectedSession", source, StringComparison.Ordinal);
        Assert.Contains("FocusActiveTerminal", source, StringComparison.Ordinal);
        Assert.Contains("[BuiltinAction.SessionPalette]", source, StringComparison.Ordinal);
        Assert.Contains("[BuiltinAction.CommandPalette]", source, StringComparison.Ordinal);
        Assert.Contains("[BuiltinAction.CustomCommandPalette]", source, StringComparison.Ordinal);
        Assert.Contains("[BuiltinAction.ShowAttention]", source, StringComparison.Ordinal);
        Assert.Contains("WindowPaletteMode.Sessions", source, StringComparison.Ordinal);
        Assert.Contains("WindowPaletteMode.Commands", source, StringComparison.Ordinal);
        Assert.Contains("WindowPaletteMode.CustomCommands", source, StringComparison.Ordinal);
        Assert.Contains("WindowPaletteMode.Attention", source, StringComparison.Ordinal);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(
            source,
            "private async Task OpenPaletteAsync").Cast<object>());
    }

    // upstream 3624dd05 and 99c8c50d
    [Fact]
    public void Main_window_wires_the_workspace_and_window_steps()
    {
        var source = File.ReadAllText(Path.Combine(FindRepoRoot(), "src", "AgTerm.App", "MainWindow.xaml.cs"));

        foreach (var (previous, next, call) in new[]
                 {
                     ("PreviousWindow", "NextWindow", "_applicationHost.StepWindowAsync(_windowId, "),
                     ("PreviousWorkspace", "NextWorkspace", "sidebar.NavigateWorkspace("),
                 })
        {
            Assert.Matches($@"\[BuiltinAction\.{previous}\][^\[]*{System.Text.RegularExpressions.Regex.Escape(call)}WorkspaceNavigation\.Previous\)", source);
            Assert.Matches($@"\[BuiltinAction\.{next}\][^\[]*{System.Text.RegularExpressions.Regex.Escape(call)}WorkspaceNavigation\.Next\)", source);
        }
        Assert.Matches(@"\[BuiltinAction\.ToggleWorkspaceCollapse\][^\[]*sidebar\.ToggleCurrentWorkspaceCollapse", source);
    }

    // upstream a2552826: the editors open from the keymap, run a row in place, and redraw from the store
    [Fact]
    public void Main_window_wires_the_membership_editors()
    {
        var source = File.ReadAllText(Path.Combine(FindRepoRoot(), "src", "AgTerm.App", "MainWindow.xaml.cs"));

        Assert.Contains("[BuiltinAction.EditFlaggedSessions]", source, StringComparison.Ordinal);
        Assert.Contains("[BuiltinAction.EditFocusedWorkspaces]", source, StringComparison.Ordinal);
        Assert.Contains("ToggleWindowPaletteAsync(WindowPaletteMode.FlaggedEditor)", source, StringComparison.Ordinal);
        Assert.Contains("ToggleWindowPaletteAsync(WindowPaletteMode.FocusEditor)", source, StringComparison.Ordinal);
        Assert.Contains("KeepsOpenOnAccept = snapshot.KeepsOpenOnAccept", source, StringComparison.Ordinal);
        Assert.Contains("Hint = snapshot.Hint", source, StringComparison.Ordinal);
        Assert.Contains("WindowPaletteActions.ToggleMembership(store, editorMode, item.Id)", source, StringComparison.Ordinal);
        Assert.Contains("PaletteOverlay.RefreshMarks(", source, StringComparison.Ordinal);
        Assert.Contains("PaletteOverlay.SetHint(WindowPaletteProjection.EditorHint(", source, StringComparison.Ordinal);
    }

    [Fact]
    public void Palette_open_and_close_balance_auto_follow_suppression()
    {
        var source = File.ReadAllText(Path.Combine(FindRepoRoot(), "src", "AgTerm.App", "MainWindow.xaml.cs"));

        Assert.Contains("store.SuppressAutoFollow()", source, StringComparison.Ordinal);
        Assert.Contains("store.ResumeAutoFollow()", source, StringComparison.Ordinal);
        Assert.Contains("FinishPaletteCloseAsync(restoreFocus: false)", source, StringComparison.Ordinal);
        Assert.Contains("WindowPaletteAcceptance.AcceptAsync", source, StringComparison.Ordinal);
        Assert.Contains("_paletteTransitions.RunAsync", source, StringComparison.Ordinal);
        Assert.Contains("ModalActionGate.Allows(action, host.ZoomActive, _selection.DashboardOpen)", source, StringComparison.Ordinal);
        Assert.Contains("host.ZoomActiveChanged +=", source, StringComparison.Ordinal);
        Assert.Contains("RefreshInterceptChords", source, StringComparison.Ordinal);
    }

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

public sealed class PaletteTransitionCoordinatorTests
{
    [Fact]
    public async Task RunAsync_serializes_parallel_palette_transitions()
    {
        var coordinator = new PaletteTransitionCoordinator();
        var firstEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondEntered = false;
        var active = 0;
        var maximumActive = 0;

        var first = coordinator.RunAsync(async () =>
        {
            maximumActive = Math.Max(maximumActive, Interlocked.Increment(ref active));
            firstEntered.TrySetResult();
            await releaseFirst.Task;
            Interlocked.Decrement(ref active);
        });
        await firstEntered.Task;

        var second = coordinator.RunAsync(() =>
        {
            secondEntered = true;
            maximumActive = Math.Max(maximumActive, Interlocked.Increment(ref active));
            Interlocked.Decrement(ref active);
            return Task.CompletedTask;
        });

        Assert.False(secondEntered);
        releaseFirst.TrySetResult();
        await Task.WhenAll(first, second);
        Assert.True(secondEntered);
        Assert.Equal(1, maximumActive);
    }

    [Fact]
    public async Task RunAsync_does_not_let_a_child_task_inherit_transition_ownership()
    {
        var coordinator = new PaletteTransitionCoordinator();
        var childAttempted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseParent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var childEntered = false;
        Task? child = null;

        var parent = coordinator.RunAsync(async () =>
        {
            child = Task.Run(async () =>
            {
                childAttempted.TrySetResult();
                await coordinator.RunAsync(() =>
                {
                    childEntered = true;
                    return Task.CompletedTask;
                });
            });
            await releaseParent.Task;
        });

        await childAttempted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(childEntered);

        releaseParent.TrySetResult();
        await parent;
        await child!.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(childEntered);
    }
}

public sealed class PaletteAutoFollowLeaseTests
{
    [Fact]
    public async Task Acquire_is_idempotent_and_successful_release_clears_ownership()
    {
        var lease = new PaletteAutoFollowLease();
        var suppressionCount = 0;

        await lease.AcquireAsync(() =>
        {
            suppressionCount++;
            return Task.CompletedTask;
        });
        await lease.AcquireAsync(() =>
        {
            suppressionCount++;
            return Task.CompletedTask;
        });
        await lease.ReleaseAsync(() =>
        {
            suppressionCount--;
            return Task.CompletedTask;
        });

        Assert.False(lease.IsHeld);
        Assert.Equal(0, suppressionCount);
    }

    [Fact]
    public async Task Failed_release_keeps_ownership_so_a_later_retry_can_balance_the_count()
    {
        var lease = new PaletteAutoFollowLease();
        var suppressionCount = 0;
        await lease.AcquireAsync(() =>
        {
            suppressionCount++;
            return Task.CompletedTask;
        });

        await Assert.ThrowsAsync<InvalidOperationException>(() => lease.ReleaseAsync(() =>
            Task.FromException(new InvalidOperationException("resume failed"))));

        Assert.True(lease.IsHeld);
        Assert.Equal(1, suppressionCount);

        await lease.ReleaseAsync(() =>
        {
            suppressionCount--;
            return Task.CompletedTask;
        });

        Assert.False(lease.IsHeld);
        Assert.Equal(0, suppressionCount);
    }
}

public sealed class PaletteStatusColorTests
{
    [Theory]
    [InlineData("#1122AA", 0xFF1122AAu)]
    [InlineData("#abcdef", 0xFFABCDEFu)]
    public void Resolve_returns_per_item_argb(string value, uint expected)
    {
        Assert.Equal(expected, PaletteStatusColor.Resolve(value));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("red")]
    [InlineData("#GGGGGG")]
    public void Resolve_returns_null_for_default_or_invalid_color(string? value)
    {
        Assert.Null(PaletteStatusColor.Resolve(value));
    }
}