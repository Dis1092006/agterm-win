using AgTerm.Core.Keymap;
using AgTerm.Core.Model;
using AgTerm.Xterm;

namespace AgTerm.App;

public sealed record WindowPaletteAcceptanceResult(bool RestoreTerminalFocus);

public static class WindowPaletteAcceptance
{
    public static async Task<WindowPaletteAcceptanceResult> AcceptAsync(
        WindowPaletteMode mode,
        PaletteItemViewModel item,
        Func<Guid, CancellationToken, Task<bool>> selectSessionAsync,
        Func<BuiltinAction, CancellationToken, Task<bool>> executeActionAsync,
        Func<Guid, CancellationToken, Task> executeCustomCommandAsync,
        Func<string?, CancellationToken, Task> setThemeAsync,
        CancellationToken cancellationToken = default,
        Func<string, CancellationToken, Task>? executeInstallerCommandAsync = null,
        Func<PaletteAppCommand, CancellationToken, Task>? executeAppCommandAsync = null,
        bool uiActionsEnabled = true,
        Func<TintColor?, CancellationToken, Task>? executeTintAsync = null,
        Func<Guid, Guid, CancellationToken, Task<bool>>? selectAttentionAsync = null)
    {
        // upstream runPaletteCommand and the row actions at 7df70fe: while zoom or the dashboard is
        // modal only the zoom toggle row runs; theme rows are not gated
        if (!uiActionsEnabled && mode != WindowPaletteMode.Themes &&
            !(mode == WindowPaletteMode.Commands &&
              WindowPaletteProjection.ParseAction(item.Id) == BuiltinAction.ToggleTerminalZoom))
        {
            return new(true);
        }

        switch (mode)
        {
            case WindowPaletteMode.Attention:
                if (item.WindowId is { } windowId && selectAttentionAsync is not null &&
                    WindowPaletteProjection.ParseSessionId(item.Id) is { } attentionId)
                {
                    var moved = await selectAttentionAsync(windowId, attentionId, cancellationToken);
                    return new(!moved);
                }
                break;
            case WindowPaletteMode.Sessions:
                if (WindowPaletteProjection.ParseSessionId(item.Id) is { } sessionId)
                {
                    var selectionChanged = await selectSessionAsync(sessionId, cancellationToken);
                    return new(!selectionChanged);
                }
                break;
            case WindowPaletteMode.Commands:
                if (WindowPaletteProjection.ParseAction(item.Id) is { } action)
                {
                    var executed = await executeActionAsync(action, cancellationToken);
                    return new(!executed || WindowPaletteActions.ShouldRestoreTerminalFocus(action));
                }
                if (WindowPaletteProjection.ParseInstallerCommand(item.Id) is { } installerId &&
                    executeInstallerCommandAsync is not null)
                {
                    await executeInstallerCommandAsync(installerId, cancellationToken);
                }
                else if (WindowPaletteProjection.ParseAppCommand(item.Id) is { } appCommand &&
                         executeAppCommandAsync is not null)
                {
                    await executeAppCommandAsync(appCommand, cancellationToken);
                }
                else if (WindowPaletteProjection.TryParseTint(item.Id, out var tint) &&
                         executeTintAsync is not null)
                {
                    await executeTintAsync(tint, cancellationToken);
                }
                break;
            case WindowPaletteMode.CustomCommands:
                if (WindowPaletteProjection.ParseCustomCommandId(item.Id) is { } commandId)
                    await executeCustomCommandAsync(commandId, cancellationToken);
                break;
            case WindowPaletteMode.Themes:
                if (WindowPaletteProjection.TryParseThemeName(item.Id, out var themeName))
                    await setThemeAsync(themeName, cancellationToken);
                break;
        }

        return new(true);
    }
}

public static class WindowPaletteActions
{
    public static bool SelectSession(AppStore store, Guid sessionId)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (store.SessionWithId(sessionId) is null)
            return false;

        var changed = store.SelectedSessionId != sessionId;
        store.NoteUserActivity();
        store.SelectSession(sessionId);
        return changed;
    }

    /// <summary>A "Tint Session" row. The target is the session selected when the row runs, not when
    /// the palette opened (upstream tintItems reads the selection in its action).</summary>
    public static void TintSelectedSession(AppStore store, TintColor? color)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (store.SelectedSessionId is { } sessionId)
            store.SetTintColor(color, [sessionId]);
    }

    /// <summary>An editor row (upstream a2552826). It reads the live state when it runs, so a change made
    /// elsewhere while the editor is open is not undone. The focus row never turns the filter on. A row
    /// whose session or workspace is gone does nothing.</summary>
    public static bool ToggleMembership(AppStore store, WindowPaletteMode mode, string itemId)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (!Guid.TryParseExact(itemId, "D", out var id))
            return false;
        switch (mode)
        {
            case WindowPaletteMode.FlaggedEditor when store.SessionWithId(id) is { } session:
                store.SetFlag(!session.Flagged, id);
                return true;
            case WindowPaletteMode.FocusEditor when store.Workspaces.Any(workspace => workspace.Id == id):
                store.SetFocusMembership(id, !store.FocusedWorkspaceIds.Contains(id));
                return true;
            default:
                return false;
        }
    }

    public static bool ShouldRestoreTerminalFocus(BuiltinAction action) => action is not (
        BuiltinAction.RenameSession or
        BuiltinAction.RenameWorkspace or
        BuiltinAction.ToggleSearch or
        BuiltinAction.ShowAttention or
        BuiltinAction.SelectTheme or
        BuiltinAction.FocusLeftPane or
        BuiltinAction.FocusRightPane or
        BuiltinAction.EditFlaggedSessions or
        BuiltinAction.EditFocusedWorkspaces);

    public static string? CustomCommandPaneId(
        LiveSelectionSnapshot selection,
        CustomCommandSource source,
        string? firedPaneId)
    {
        if (source == CustomCommandSource.Hotkey &&
            firedPaneId is not null &&
            (firedPaneId == selection.MainPaneId ||
             firedPaneId == selection.SplitPaneId ||
             firedPaneId == selection.ScratchPaneId ||
             (selection.OverlayVisible && firedPaneId == selection.OverlayPaneId)))
        {
            return firedPaneId;
        }

        return selection.SplitFocused && !string.IsNullOrWhiteSpace(selection.SplitPaneId)
            ? selection.SplitPaneId
            : selection.MainPaneId;
    }
}