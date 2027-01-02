using AgTerm.Core.Keymap;

namespace AgTerm.Core.Tests.Keymap;

public sealed class KeybindingsCatalogTests
{
    [Fact]
    public void Includes_every_builtin_and_fixed_app_shortcut_in_named_groups()
    {
        var groups = KeybindingsCatalog.Create(AgTerm.Core.Keymap.Keymap.Empty);
        var rows = groups.SelectMany(group => group.Items).ToArray();
        Assert.Equal(58, rows.Length);
        foreach (var action in BuiltinActions.All)
            Assert.Single(rows, row => row.Id == action.WireName());
        var session = Assert.Single(rows, row => row.Id == "new_session");
        Assert.Equal("New Session", session.Title);
        Assert.Equal("Alt+N", session.Shortcut);
        Assert.Equal("Unbound", Assert.Single(rows, row => row.Id == "rename_window").Status);
        Assert.Contains(groups, group => group.Name == "Sessions");
        Assert.Equal("Ctrl+Shift+F1", Assert.Single(rows, row => row.Id == "keyboard-shortcuts").Shortcut);
        var overlay = Assert.Single(rows, row => row.Id == "toggle_overlay");
        Assert.Equal("Toggle Overlays", overlay.Title);
        Assert.Equal("Ctrl+Shift+J", overlay.Shortcut);
        Assert.Contains(overlay, Assert.Single(groups, group => group.Name == "Panes").Items);
        var quit = Assert.Single(rows, row => row.Id == "quit");
        Assert.Equal("Quit agterm-win", quit.Title);
        Assert.Contains(quit, Assert.Single(groups, group => group.Name == "Windows").Items);
    }

    [Fact]
    public void A_pause_binding_lists_as_a_bound_shortcut_without_a_conflict()
    {
        var (keymap, _) = KeymapParser.Parse("map pause toggle_split\nmap shift+pause toggle_scratch");
        var rows = KeybindingsCatalog.Create(keymap).SelectMany(group => group.Items).ToArray();

        var split = Assert.Single(rows, row => row.Id == "toggle_split");
        Assert.Equal("Pause", split.Shortcut);
        Assert.Equal("Override", split.Status);
        var scratch = Assert.Single(rows, row => row.Id == "toggle_scratch");
        Assert.Equal("Shift+Pause", scratch.Shortcut);
        Assert.Equal("Override", scratch.Status);
    }

    private static KeybindingRow LayoutRow(AgTerm.Core.Keymap.Keymap keymapTable, string id) =>
        KeybindingsCatalog.Create(keymapTable).SelectMany(group => group.Items).Single(row => row.Id == id);

    [Theory]
    [InlineData("convert_layout", "Retype Last Word in Other Keyboard Layout", "Pause")]
    [InlineData("revert_layout", "Undo Last Retype", "Shift+Pause")]
    public void Lists_the_layout_actions_in_panes_on_their_default_chords(string id, string title, string shortcut)
    {
        var groups = KeybindingsCatalog.Create(AgTerm.Core.Keymap.Keymap.Empty);
        var owner = Assert.Single(groups, g => g.Items.Any(row => row.Id == id));
        var row = Assert.Single(owner.Items, row => row.Id == id);

        Assert.Equal("Panes", owner.Name);
        Assert.Equal(title, row.Title);
        Assert.Equal(shortcut, row.Shortcut);
        Assert.Equal("Default", row.Status);
    }

    [Fact]
    public void A_map_line_for_a_layout_action_makes_it_an_override()
    {
        var (keymap, _) = KeymapParser.Parse("map alt+l convert_layout");

        var row = LayoutRow(keymap, "convert_layout");
        Assert.Equal("Alt+L", row.Shortcut);
        Assert.Equal("Override", row.Status);
        Assert.Equal("Default", LayoutRow(keymap, "revert_layout").Status);
    }

    [Fact]
    public void A_layout_action_whose_chord_the_file_uses_elsewhere_is_unbound()
    {
        var (keymap, _) = KeymapParser.Parse("map pause toggle_split");

        var row = LayoutRow(keymap, "convert_layout");
        Assert.Equal("", row.Shortcut);
        Assert.Equal("Unbound", row.Status);
        Assert.Equal("Override", LayoutRow(keymap, "toggle_split").Status);
    }

    // upstream a2552826: the two membership editors, keyless; ae558e69: the companion action;
    // 078c2829: the top-level session action
    [Theory]
    [InlineData("new_root_session", "New Top-Level Session", "Sessions")]
    [InlineData("new_companion", "New Companion", "Sessions")]
    [InlineData("duplicate_companion", "Duplicate as Companion", "Sessions")]
    [InlineData("edit_flagged_sessions", "Edit Flagged Sessions…", "Sessions")]
    [InlineData("edit_focused_workspaces", "Edit Focused Workspaces…", "Workspaces")]
    [InlineData("previous_window", "Previous Window", "Navigation")]
    [InlineData("next_window", "Next Window", "Navigation")]
    [InlineData("previous_workspace", "Previous Workspace", "Navigation")]
    [InlineData("next_workspace", "Next Workspace", "Navigation")]
    [InlineData("toggle_workspace_collapse", "Collapse Workspace", "Workspaces")]
    public void Lists_the_keyless_actions_unbound(string id, string title, string group)
    {
        var groups = KeybindingsCatalog.Create(AgTerm.Core.Keymap.Keymap.Empty);
        var owner = Assert.Single(groups, g => g.Items.Any(row => row.Id == id));
        var row = Assert.Single(owner.Items, row => row.Id == id);
        Assert.Equal(group, owner.Name);
        Assert.Equal(title, row.Title);
        Assert.Equal("Unbound", row.Status);
    }

    [Fact]
    public void Overrides_and_physical_conflicts_match_the_router()
    {
        var (keymap, _) = KeymapParser.Parse("map ctrl+shift+x new_session");
        var rows = KeybindingsCatalog.Create(keymap).SelectMany(group => group.Items).ToArray();
        Assert.Equal("Ctrl+Shift+X", Assert.Single(rows, row => row.Id == "new_session").Shortcut);
        Assert.Equal("Override", Assert.Single(rows, row => row.Id == "new_session").Status);
        var shadowed = Assert.Single(rows, row => row.Id == "previous_attention_session");
        Assert.Contains("Conflict", shadowed.Status);
        Assert.Contains("previous_session", shadowed.Status);
        Assert.Equal("Ctrl+Alt+Up", shadowed.Shortcut);
    }

    [Fact]
    public void Custom_leaders_and_unbound_commands_use_the_effective_manifest()
    {
        var (keymap, diagnostics) = KeymapParser.Parse(
            "command \"Leader\" ctrl+k>j echo ok\ncommand \"Palette only\" echo ok\ncommand \"Collision\" cmd+n echo ok");
        var rows = KeybindingsCatalog.Create(keymap, diagnostics).SelectMany(group => group.Items).ToArray();
        Assert.Equal("Ctrl+K > J", Assert.Single(rows, row => row.Title == "Leader").Shortcut);
        Assert.Equal("Unbound", Assert.Single(rows, row => row.Title == "Palette only").Status);
        // cmd+n folds to Ctrl+N, unlike the Windows Alt+N default, so this is usable.
        Assert.Equal("Ctrl+N", Assert.Single(rows, row => row.Title == "Collision").Shortcut);
    }

    [Fact]
    public void Custom_physical_collisions_are_not_advertised_as_usable()
    {
        var (keymap, diagnostics) = KeymapParser.Parse(
            "command \"First\" cmd+k echo first\ncommand \"Second\" ctrl+k>j echo second\ncommand \"Builtin collision\" ctrl+shift+n echo third");
        var rows = KeybindingsCatalog.Create(keymap, diagnostics).SelectMany(group => group.Items).ToArray();
        Assert.Equal("Custom", Assert.Single(rows, row => row.Title == "First").Status);
        Assert.Contains("First", Assert.Single(rows, row => row.Title == "Second").Status);
        Assert.Contains("new_workspace", Assert.Single(rows, row => row.Title == "Builtin collision").Status);
    }

    [Fact]
    public void Parser_cleared_shortcuts_remain_visible_with_diagnostics()
    {
        var (keymap, diagnostics) = KeymapParser.Parse("command \"Blocked\" alt+n echo no\nbad input");
        var groups = KeybindingsCatalog.Create(keymap, diagnostics);
        Assert.Equal("Unbound", Assert.Single(groups.SelectMany(group => group.Items), row => row.Title == "Blocked").Status);
        var errors = Assert.Single(groups, group => group.Name == "Diagnostics");
        Assert.Contains(errors.Items, row => row.Title.Contains("unknown verb") && row.Id == "line 2");
        Assert.Contains(errors.Items, row => row.Title.Contains("a built-in"));
    }

    [Theory]
    [InlineData("NEW_SESSION", "new_session")]
    [InlineData("sessions alt+n", "new_session")]
    [InlineData("unbound rename", "rename_window")]
    [InlineData("ctrl+shift+f1", "keyboard-shortcuts")]
    public void Search_matches_all_terms_across_title_identifier_group_chord_and_status(string query, string id)
    {
        var filtered = KeybindingsCatalog.Filter(KeybindingsCatalog.Create(AgTerm.Core.Keymap.Keymap.Empty), query);
        Assert.Contains(filtered.SelectMany(group => group.Items), row => row.Id == id);
        Assert.All(filtered, group => Assert.NotEmpty(group.Items));
    }

    [Fact]
    public void Controller_preserves_query_on_reload_and_clears_it_on_reopen()
    {
        var controller = new KeybindingsController();
        controller.Open(KeybindingsCatalog.Create(AgTerm.Core.Keymap.Keymap.Empty));
        Assert.True(controller.IsOpen);
        controller.SetQuery("Ctrl+Shift+X");
        Assert.Empty(controller.Groups);
        var (keymap, _) = KeymapParser.Parse("map ctrl+shift+x new_session");
        controller.Refresh(KeybindingsCatalog.Create(keymap));
        Assert.Equal("Ctrl+Shift+X", controller.Query);
        Assert.Equal("new_session", Assert.Single(Assert.Single(controller.Groups).Items).Id);
        controller.Close();
        Assert.False(controller.IsOpen);
        controller.Open(KeybindingsCatalog.Create(AgTerm.Core.Keymap.Keymap.Empty));
        Assert.Equal("", controller.Query);
        Assert.NotEmpty(controller.Groups);
    }
}
