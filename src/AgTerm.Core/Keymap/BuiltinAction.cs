namespace AgTerm.Core.Keymap;

/// <summary>
/// A rebindable built-in action. Each member has a canonical kitty-style raw name (the token the
/// user writes after map in keymap.conf) and a default chord — the shortcut shipped out of the box.
/// Parity pin: agterm 7df70fe, 41 actions; toggle_workspace_filter is adopted from upstream 6722755a,
/// toggle_horizontal_split from eb29d556, which also moved dashboard from cmd+shift+d to cmd+shift+g;
/// edit_flagged_sessions and edit_focused_workspaces (keyless) from a2552826; toggle_overlay from 7f450d17;
/// new_companion and duplicate_companion (keyless) from ae558e69; the workspace steps and
/// toggle_workspace_collapse (keyless) from 3624dd05, the window steps (keyless) from 99c8c50d,
/// new_root_session (keyless) from 078c2829.
/// convert_layout and revert_layout are Windows-only (parity/windows-only.json): upstream has no such
/// action, so the surface gives them no chord and <see cref="WindowsDefaultChords"/> ships theirs.
/// quit is Windows-only too and ships without a chord (upstream quits from the macOS app menu).
/// </summary>
public enum BuiltinAction
{
    NewWindow, RenameWindow, DeleteWindow, PreviousWindow, NextWindow,
    NewWorkspace, RenameWorkspace, DeleteWorkspace,
    NewSession, NewRootSession, OpenDirectory, RenameSession, DuplicateSession, NewCompanion, DuplicateCompanion,
    CloseSession, ReopenRecent, UndoClose, ClearStatus,
    IncreaseFontSize, DecreaseFontSize, ResetFontSize,
    ToggleSplit, ToggleHorizontalSplit, ToggleScratch, ToggleTerminalZoom, ToggleOverlay, ToggleSearch,
    ToggleSidebar, SelectTheme, ToggleFullscreen,
    ToggleFlaggedView, ToggleFlag, FocusWorkspace, ToggleWorkspaceFilter,
    PreviousWorkspace, NextWorkspace, ToggleWorkspaceCollapse,
    FocusLeftPane, FocusRightPane,
    PreviousSession, NextSession,
    PreviousAttentionSession, NextAttentionSession,
    FirstSession, LastSession,
    QuickTerminal, SessionPalette, CommandPalette,
    CustomCommandPalette, ShowAttention,
    Dashboard,
    EditFlaggedSessions, EditFocusedWorkspaces,
    ConvertLayout, RevertLayout,
    Quit,
}

public static class BuiltinActions
{
    private static readonly (BuiltinAction Action, string Wire)[] Map =
    {
        (BuiltinAction.NewWindow, "new_window"),
        (BuiltinAction.RenameWindow, "rename_window"),
        (BuiltinAction.DeleteWindow, "delete_window"),
        (BuiltinAction.PreviousWindow, "previous_window"),
        (BuiltinAction.NextWindow, "next_window"),
        (BuiltinAction.NewWorkspace, "new_workspace"),
        (BuiltinAction.RenameWorkspace, "rename_workspace"),
        (BuiltinAction.DeleteWorkspace, "delete_workspace"),
        (BuiltinAction.NewSession, "new_session"),
        (BuiltinAction.NewRootSession, "new_root_session"),
        (BuiltinAction.OpenDirectory, "open_directory"),
        (BuiltinAction.RenameSession, "rename_session"),
        (BuiltinAction.DuplicateSession, "duplicate_session"),
        (BuiltinAction.NewCompanion, "new_companion"),
        (BuiltinAction.DuplicateCompanion, "duplicate_companion"),
        (BuiltinAction.CloseSession, "close_session"),
        (BuiltinAction.ReopenRecent, "reopen_recent"),
        (BuiltinAction.UndoClose, "undo_close"),
        (BuiltinAction.ClearStatus, "clear_status"),
        (BuiltinAction.IncreaseFontSize, "increase_font_size"),
        (BuiltinAction.DecreaseFontSize, "decrease_font_size"),
        (BuiltinAction.ResetFontSize, "reset_font_size"),
        (BuiltinAction.ToggleSplit, "toggle_split"),
        (BuiltinAction.ToggleHorizontalSplit, "toggle_horizontal_split"),
        (BuiltinAction.ToggleScratch, "toggle_scratch"),
        (BuiltinAction.ToggleTerminalZoom, "toggle_terminal_zoom"),
        (BuiltinAction.ToggleOverlay, "toggle_overlay"),
        (BuiltinAction.ToggleSearch, "toggle_search"),
        (BuiltinAction.ToggleSidebar, "toggle_sidebar"),
        (BuiltinAction.SelectTheme, "select_theme"),
        (BuiltinAction.ToggleFullscreen, "toggle_fullscreen"),
        (BuiltinAction.ToggleFlaggedView, "toggle_flagged_view"),
        (BuiltinAction.ToggleFlag, "toggle_flag"),
        (BuiltinAction.FocusWorkspace, "focus_workspace"),
        (BuiltinAction.ToggleWorkspaceFilter, "toggle_workspace_filter"),
        (BuiltinAction.PreviousWorkspace, "previous_workspace"),
        (BuiltinAction.NextWorkspace, "next_workspace"),
        (BuiltinAction.ToggleWorkspaceCollapse, "toggle_workspace_collapse"),
        (BuiltinAction.FocusLeftPane, "focus_left_pane"),
        (BuiltinAction.FocusRightPane, "focus_right_pane"),
        (BuiltinAction.PreviousSession, "previous_session"),
        (BuiltinAction.NextSession, "next_session"),
        (BuiltinAction.PreviousAttentionSession, "previous_attention_session"),
        (BuiltinAction.NextAttentionSession, "next_attention_session"),
        (BuiltinAction.FirstSession, "first_session"),
        (BuiltinAction.LastSession, "last_session"),
        (BuiltinAction.QuickTerminal, "quick_terminal"),
        (BuiltinAction.SessionPalette, "session_palette"),
        (BuiltinAction.CommandPalette, "command_palette"),
        (BuiltinAction.CustomCommandPalette, "custom_command_palette"),
        (BuiltinAction.ShowAttention, "show_attention"),
        (BuiltinAction.Dashboard, "dashboard"),
        (BuiltinAction.EditFlaggedSessions, "edit_flagged_sessions"),
        (BuiltinAction.EditFocusedWorkspaces, "edit_focused_workspaces"),
        (BuiltinAction.ConvertLayout, "convert_layout"),
        (BuiltinAction.RevertLayout, "revert_layout"),
        (BuiltinAction.Quit, "quit"),
    };

    private static readonly Dictionary<BuiltinAction, string> ToWire = Map.ToDictionary(p => p.Action, p => p.Wire);
    private static readonly Dictionary<string, BuiltinAction> FromWire =
        Map.ToDictionary(p => p.Wire, p => p.Action, StringComparer.Ordinal);

    /// <summary>All actions in declaration order.</summary>
    public static IReadOnlyList<BuiltinAction> All { get; } = Map.Select(p => p.Action).ToArray();

    /// <summary>The canonical raw name written after map in keymap.conf.</summary>
    public static string WireName(this BuiltinAction action) => ToWire[action];

    public static bool TryParse(string wire, out BuiltinAction action) => FromWire.TryGetValue(wire, out action);

    /// <summary>The shortcut the action ships with, or null for the keyless actions. Every shipped
    /// default is distinct (the conflict resolution relies on it).</summary>
    public static Chord? DefaultChord(this BuiltinAction action) => action switch
    {
        BuiltinAction.NewWindow => new Chord(Modifiers.Command | Modifiers.Option, "n"),
        BuiltinAction.NewWorkspace => new Chord(Modifiers.Command | Modifiers.Shift, "n"),
        BuiltinAction.NewSession => new Chord(Modifiers.Command, "n"),
        BuiltinAction.OpenDirectory => new Chord(Modifiers.Command, "o"),
        BuiltinAction.CloseSession => new Chord(Modifiers.Command, "w"),
        BuiltinAction.ReopenRecent => new Chord(Modifiers.Command | Modifiers.Shift, "t"),
        BuiltinAction.UndoClose => new Chord(Modifiers.Command, "z"),
        BuiltinAction.IncreaseFontSize => new Chord(Modifiers.Command, "+"),
        BuiltinAction.DecreaseFontSize => new Chord(Modifiers.Command, "-"),
        BuiltinAction.ResetFontSize => new Chord(Modifiers.Command, "0"),
        BuiltinAction.ToggleSplit => new Chord(Modifiers.Command, "d"),
        BuiltinAction.ToggleHorizontalSplit => new Chord(Modifiers.Command | Modifiers.Shift, "d"),
        BuiltinAction.ToggleScratch => new Chord(Modifiers.Command, "j"),
        BuiltinAction.ToggleTerminalZoom => new Chord(Modifiers.Command | Modifiers.Shift, "return"),
        BuiltinAction.ToggleOverlay => new Chord(Modifiers.Command | Modifiers.Shift, "j"),
        BuiltinAction.ToggleSearch => new Chord(Modifiers.Command, "f"),
        BuiltinAction.ToggleSidebar => new Chord(Modifiers.Command | Modifiers.Control, "s"),
        BuiltinAction.ToggleFullscreen => new Chord(Modifiers.Command | Modifiers.Control, "f"),
        BuiltinAction.ToggleFlag => new Chord(Modifiers.Command | Modifiers.Shift, "f"),
        BuiltinAction.QuickTerminal => new Chord(Modifiers.Control, "`"),
        BuiltinAction.SessionPalette => new Chord(Modifiers.Control, "p"),
        BuiltinAction.CommandPalette => new Chord(Modifiers.Control | Modifiers.Shift, "p"),
        BuiltinAction.CustomCommandPalette => new Chord(Modifiers.Control | Modifiers.Shift, "o"),
        BuiltinAction.ShowAttention => new Chord(Modifiers.Control | Modifiers.Shift, "i"),
        BuiltinAction.Dashboard => new Chord(Modifiers.Command | Modifiers.Shift, "g"),
        BuiltinAction.FocusLeftPane => new Chord(Modifiers.Command | Modifiers.Option, "left"),
        BuiltinAction.FocusRightPane => new Chord(Modifiers.Command | Modifiers.Option, "right"),
        BuiltinAction.PreviousSession => new Chord(Modifiers.Command | Modifiers.Option, "up"),
        BuiltinAction.NextSession => new Chord(Modifiers.Command | Modifiers.Option, "down"),
        BuiltinAction.PreviousAttentionSession => new Chord(Modifiers.Control | Modifiers.Option, "up"),
        BuiltinAction.NextAttentionSession => new Chord(Modifiers.Control | Modifiers.Option, "down"),
        _ => null,
    };
}
