namespace AgTerm.Core.Keymap;

public sealed record KeybindingRow(string Id, string Title, string Shortcut, string Status);

public sealed record KeybindingGroup(string Name, IReadOnlyList<KeybindingRow> Items);

public static class KeybindingsCatalog
{
    public const string OpenerShortcut = "Ctrl+Shift+F1";

    public static IReadOnlyList<KeybindingGroup> Create(
        Keymap keymap,
        IReadOnlyList<KeymapDiagnostic>? diagnostics = null,
        HotkeyManifest? manifest = null)
    {
        ArgumentNullException.ThrowIfNull(keymap);
        var router = new HotkeyRouter(keymap);
        manifest ??= router.CreateManifest(0, _ => true);
        var rows = new List<(string Group, KeybindingRow Row)>();
        foreach (var action in BuiltinActions.All)
        {
            var binds = HotkeyRouter.BindsOf(keymap, action).ToArray();
            var bound = keymap.BuiltinOverrides.ContainsKey(action) || keymap.SequencesFor(action).Count > 0;
            var status = StatusOf(binds, bound ? "Override" : "Default", chords =>
                router.Handle(chords[0]) is { } winner && (winner != action || chords.Length > 1) ? winner.WireName()
                    : chords.Length > 1 ? OwnerOf(chords, action.WireName(), manifest, keymap) : null);
            var shortcut = TextOf(binds);
            rows.Add((GroupFor(action), new(action.WireName(), TitleFor(action), shortcut, status)));
        }
        foreach (var command in keymap.Commands)
        {
            var binds = HotkeyRouter.ShortcutsOf(command).ToArray();
            var status = StatusOf(binds, "Custom", chords =>
                router.Handle(chords[0])?.WireName() ?? OwnerOf(chords, command.Name, manifest, keymap));
            var shortcut = TextOf(binds);
            rows.Add(("Custom Commands", new($"custom-{command.Id:D}", command.Name, shortcut, status)));
        }
        rows.Add(("Application", new("keyboard-shortcuts", "Keyboard Shortcuts", OpenerShortcut, "Fixed app shortcut")));
        if (diagnostics is not null)
        {
            foreach (var diagnostic in diagnostics)
                rows.Add(("Diagnostics", new(diagnostic.Line > 0 ? $"line {diagnostic.Line}" : "",
                    diagnostic.Message, "", "Diagnostic")));
        }
        string[] order = ["Windows", "Workspaces", "Sessions", "Panes", "Navigation", "Appearance", "Palettes",
            "Custom Commands", "Application", "Diagnostics"];
        return order.Select(name => new KeybindingGroup(name,
                rows.Where(item => item.Group == name).Select(item => item.Row).ToArray()))
            .Where(group => group.Items.Count > 0).ToArray();
    }

    private static string TextOf(IEnumerable<PhysicalChord[]> binds) =>
        string.Join(" | ", binds.Select(WindowsShortcutText.Format));

    /// <summary>The state of a row: <paramref name="active"/> when every bind runs it, otherwise what the
    /// lost ones run instead.</summary>
    private static string StatusOf(IReadOnlyList<PhysicalChord[]> binds, string active, Func<PhysicalChord[], string?> winnerOf)
    {
        if (binds.Count == 0) return "Unbound";
        var lost = binds.Select(chords => (Chords: chords, Winner: winnerOf(chords))).Where(bind => bind.Winner is not null).ToArray();
        if (lost.Length == 0) return active;
        if (binds.Count == 1) return $"Conflict: runs {lost[0].Winner}";
        return (lost.Length == binds.Count ? "Conflict: " : $"{active}; conflict: ")
            + string.Join(", ", lost.Select(bind => $"{WindowsShortcutText.Format(bind.Chords)} runs {bind.Winner}"));
    }

    /// <summary>The name of whatever holds a binding's keys in the page manifest, or null when that is the
    /// binding itself.</summary>
    private static string? OwnerOf(PhysicalChord[] chords, string self, HotkeyManifest manifest, Keymap keymap)
    {
        var owner = manifest.CustomBindings
            .Where(item => HotkeyRouter.PrefixesOverlap(item.Chords, chords))
            .Select(item => keymap.Commands.First(command => command.Id == item.CommandId).Name)
            .Concat(manifest.BuiltinSequences.Where(item => HotkeyRouter.PrefixesOverlap(item.Chords, chords)).Select(item => item.Action))
            .FirstOrDefault();
        return owner == self ? null : owner;
    }

    public static IReadOnlyList<KeybindingGroup> Filter(IReadOnlyList<KeybindingGroup> groups, string query)
    {
        var terms = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return groups.Select(group => new KeybindingGroup(group.Name, group.Items.Where(row =>
                terms.All(term => $"{group.Name} {row.Id} {row.Title} {row.Shortcut} {row.Status}"
                    .Contains(term, StringComparison.OrdinalIgnoreCase))).ToArray()))
            .Where(group => group.Items.Count > 0).ToArray();
    }

    private static string GroupFor(BuiltinAction action) => action switch
    {
        BuiltinAction.NewWindow or BuiltinAction.RenameWindow or BuiltinAction.DeleteWindow
            or BuiltinAction.Quit => "Windows",
        BuiltinAction.NewWorkspace or BuiltinAction.RenameWorkspace or BuiltinAction.DeleteWorkspace
            or BuiltinAction.FocusWorkspace or BuiltinAction.ToggleWorkspaceFilter
            or BuiltinAction.EditFocusedWorkspaces or BuiltinAction.ToggleWorkspaceCollapse => "Workspaces",
        BuiltinAction.ToggleSplit or BuiltinAction.ToggleHorizontalSplit or BuiltinAction.ToggleScratch
            or BuiltinAction.ToggleTerminalZoom or BuiltinAction.ToggleOverlay
            or BuiltinAction.FocusLeftPane or BuiltinAction.FocusRightPane or BuiltinAction.QuickTerminal
            or BuiltinAction.ConvertLayout or BuiltinAction.RevertLayout => "Panes",
        BuiltinAction.PreviousSession or BuiltinAction.NextSession or BuiltinAction.PreviousAttentionSession
            or BuiltinAction.NextAttentionSession or BuiltinAction.FirstSession or BuiltinAction.LastSession
            or BuiltinAction.PreviousWorkspace or BuiltinAction.NextWorkspace
            or BuiltinAction.PreviousWindow or BuiltinAction.NextWindow => "Navigation",
        BuiltinAction.IncreaseFontSize or BuiltinAction.DecreaseFontSize or BuiltinAction.ResetFontSize
            or BuiltinAction.ToggleSidebar or BuiltinAction.SelectTheme or BuiltinAction.ToggleFullscreen => "Appearance",
        BuiltinAction.SessionPalette or BuiltinAction.CommandPalette or BuiltinAction.CustomCommandPalette
            or BuiltinAction.ShowAttention => "Palettes",
        _ => "Sessions",
    };

    public static string TitleFor(BuiltinAction action) => action switch
    {
        BuiltinAction.NewWindow => "New Window",
        BuiltinAction.RenameWindow => "Rename Window",
        BuiltinAction.DeleteWindow => "Delete Window",
        BuiltinAction.PreviousWindow => "Previous Window",
        BuiltinAction.NextWindow => "Next Window",
        BuiltinAction.NewWorkspace => "New Workspace",
        BuiltinAction.RenameWorkspace => "Rename Workspace",
        BuiltinAction.DeleteWorkspace => "Delete Workspace",
        BuiltinAction.NewSession => "New Session",
        BuiltinAction.NewRootSession => "New Top-Level Session",
        BuiltinAction.OpenDirectory => "Open Directory…",
        BuiltinAction.RenameSession => "Rename Session",
        BuiltinAction.DuplicateSession => "Duplicate Session",
        BuiltinAction.NewCompanion => "New Companion",
        BuiltinAction.DuplicateCompanion => "Duplicate as Companion",
        BuiltinAction.CloseSession => "Close Session",
        BuiltinAction.ReopenRecent => "Reopen Last Closed Item",
        BuiltinAction.UndoClose => "Reopen Closed Item",
        BuiltinAction.ClearStatus => "Clear Status",
        BuiltinAction.IncreaseFontSize => "Increase Font Size",
        BuiltinAction.DecreaseFontSize => "Decrease Font Size",
        BuiltinAction.ResetFontSize => "Actual Font Size",
        BuiltinAction.ToggleSplit => "Toggle Vertical Split",
        BuiltinAction.ToggleHorizontalSplit => "Toggle Horizontal Split",
        BuiltinAction.ToggleScratch => "Toggle Scratch",
        BuiltinAction.ToggleTerminalZoom => "Toggle Terminal Zoom",
        BuiltinAction.ToggleOverlay => "Toggle Overlays",
        BuiltinAction.ToggleSearch => "Find…",
        BuiltinAction.ToggleSidebar => "Toggle Sidebar",
        BuiltinAction.SelectTheme => "Select Theme…",
        BuiltinAction.ToggleFullscreen => "Toggle Full Screen",
        BuiltinAction.ToggleFlaggedView => "Show Flagged Sessions",
        BuiltinAction.ToggleFlag => "Flag Session",
        BuiltinAction.FocusWorkspace => "Focus Workspace",
        BuiltinAction.ToggleWorkspaceFilter => "Toggle Workspace Filter",
        BuiltinAction.PreviousWorkspace => "Previous Workspace",
        BuiltinAction.NextWorkspace => "Next Workspace",
        BuiltinAction.ToggleWorkspaceCollapse => "Collapse Workspace",
        BuiltinAction.FocusLeftPane => "Focus Left Pane",
        BuiltinAction.FocusRightPane => "Focus Right Pane",
        BuiltinAction.PreviousSession => "Previous Session",
        BuiltinAction.NextSession => "Next Session",
        BuiltinAction.PreviousAttentionSession => "Previous Attention Session",
        BuiltinAction.NextAttentionSession => "Next Attention Session",
        BuiltinAction.FirstSession => "First Session",
        BuiltinAction.LastSession => "Last Session",
        BuiltinAction.QuickTerminal => "Quick Terminal",
        BuiltinAction.ShowAttention => "Show Attention",
        BuiltinAction.Dashboard => "Dashboard",
        BuiltinAction.SessionPalette => "Go to Session…",
        BuiltinAction.CommandPalette => "Run an Action…",
        BuiltinAction.CustomCommandPalette => "Run a Custom Command…",
        BuiltinAction.EditFlaggedSessions => "Edit Flagged Sessions…",
        BuiltinAction.EditFocusedWorkspaces => "Edit Focused Workspaces…",
        BuiltinAction.ConvertLayout => "Retype Last Word in Other Keyboard Layout",
        BuiltinAction.RevertLayout => "Undo Last Retype",
        BuiltinAction.Quit => "Quit agterm-win",
        _ => throw new ArgumentOutOfRangeException(nameof(action)),
    };
}
