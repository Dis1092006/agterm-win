using AgTerm.Core.Install;
using AgTerm.Core.Keymap;
using AgTerm.Core.Model;
using AgTerm.Xterm;

namespace AgTerm.App;

public enum WindowPaletteMode
{
    Sessions,
    Commands,
    CustomCommands,
    Attention,
    Themes,
    WorkspaceTheme,
    FlaggedEditor,
    FocusEditor,
}

public sealed record WindowPaletteSnapshot(
    WindowPaletteMode Mode,
    string Placeholder,
    IReadOnlyList<PaletteItemViewModel> Items,
    bool PreserveInputOrderForEmptyQuery = false,
    string? InitialSelectionId = null,
    string? Hint = null)
{
    // Windows-only: a theme preview shows the real window colors, so the theme palettes open
    // without the scrim the other palettes use.
    public bool Dimmed => Mode is not (WindowPaletteMode.Themes or WindowPaletteMode.WorkspaceTheme);

    public bool KeepsOpenOnAccept => Mode is WindowPaletteMode.FlaggedEditor or WindowPaletteMode.FocusEditor;
}

public static class WindowPaletteProjection
{
    private static readonly HashSet<BuiltinAction> PaletteLaunchers =
    [
        BuiltinAction.SessionPalette,
        BuiltinAction.CommandPalette,
        BuiltinAction.CustomCommandPalette,
    ];

    // a layout step needs the screen text of a key press, so it has no palette row
    private static readonly HashSet<BuiltinAction> ChordOnlyActions =
    [
        BuiltinAction.ConvertLayout,
        BuiltinAction.RevertLayout,
    ];

    public static WindowPaletteSnapshot Create(
        WindowPaletteMode mode,
        AppStore store,
        Keymap keymap,
        Func<BuiltinAction, WindowCommandState> stateProvider,
        ThemeCatalog? themeCatalog = null,
        string? currentTheme = null,
        bool followsSystemAppearance = false)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(keymap);
        ArgumentNullException.ThrowIfNull(stateProvider);

        return mode switch
        {
            WindowPaletteMode.Sessions => new(
                mode,
                "Go to session…",
                SessionItems(store.ListOrdered(store.NavigableSessions), store),
                PreserveInputOrderForEmptyQuery: true),
            WindowPaletteMode.Commands => new(
                mode,
                "Run an action…",
                CommandItems(store, keymap, stateProvider)),
            WindowPaletteMode.CustomCommands => new(
                mode,
                "Run a custom command…",
                CustomCommandItems(keymap)),
            WindowPaletteMode.Themes => new(
                mode,
                "Select a theme…",
                ThemeItems(themeCatalog ?? ThemeCatalog.Default, currentTheme, followsSystemAppearance),
                InitialSelectionId: ThemeItemId(currentTheme)),
            WindowPaletteMode.FlaggedEditor => new(
                mode,
                "Flag or unflag sessions…",
                FlaggedEditorItems(store),
                PreserveInputOrderForEmptyQuery: true,
                Hint: EditorHint(mode, store.FocusEnabled, store.SidebarMode)),
            WindowPaletteMode.FocusEditor => new(
                mode,
                "Add or remove focused workspaces…",
                FocusEditorItems(store),
                PreserveInputOrderForEmptyQuery: true,
                Hint: EditorHint(mode, store.FocusEnabled, store.SidebarMode)),
            _ => throw new ArgumentOutOfRangeException(nameof(mode)),
        };
    }

    /// <summary>The footer of a membership editor (upstream editorHint, a2552826). The focus editor adds
    /// the filter state, and notes that the flagged view does not apply it.</summary>
    public static string? EditorHint(WindowPaletteMode mode, bool focusEnabled, SidebarMode sidebarMode)
    {
        const string hint = "Return toggles · Esc closes · Changes apply immediately";
        return mode switch
        {
            WindowPaletteMode.FlaggedEditor => hint,
            WindowPaletteMode.FocusEditor =>
                $"{hint}\nFilter {(focusEnabled ? "on" : "off")}{(sidebarMode == SidebarMode.Flagged ? ", applies in tree view" : "")}",
            _ => null,
        };
    }

    public static Guid? ParseSessionId(string itemId) =>
        Guid.TryParseExact(itemId, "D", out var id) ? id : null;

    public static BuiltinAction? ParseAction(string itemId) =>
        BuiltinActions.TryParse(itemId, out var action) ? action : null;

    /// <summary>The installer items of the Help menu. They are app commands, not builtin actions, so
    /// keymaps and the control protocol do not see them.</summary>
    public static string? ParseInstallerCommand(string itemId) => itemId switch
    {
        InstallerCommands.InstallCommandLineToolId or InstallerCommands.InstallAgentSkillId
            or InstallerCommands.InstallAgentStatusHooksId => itemId,
        _ => null,
    };

    public static PaletteAppCommand? ParseAppCommand(string itemId) => PaletteAppCommands.Parse(itemId);

    public static Guid? ParseCustomCommandId(string itemId)
    {
        const string prefix = "custom-";
        return itemId.StartsWith(prefix, StringComparison.Ordinal) &&
            Guid.TryParseExact(itemId[prefix.Length..], "D", out var id)
                ? id
                : null;
    }

    /// <summary>Reads a "Tint Session" row id (upstream tintItems: tint-&lt;color&gt;, tint-none). A
    /// parsed none comes back as a null color.</summary>
    public static bool TryParseTint(string itemId, out TintColor? color)
    {
        const string prefix = "tint-";
        color = null;
        if (!itemId.StartsWith(prefix, StringComparison.Ordinal))
            return false;
        var name = itemId[prefix.Length..];
        if (name == "none")
            return true;
        if (!TintColors.TryParse(name, out var parsed))
            return false;
        color = parsed;
        return true;
    }

    public static string ThemeItemId(string? themeName) =>
        themeName is null ? "theme:__default__" : $"theme:{themeName}";

    public static bool TryParseThemeName(string itemId, out string? name)
    {
        const string prefix = "theme:";
        const string defaultId = "theme:__default__";
        if (itemId == defaultId)
        {
            name = null;
            return true;
        }

        if (itemId.StartsWith(prefix, StringComparison.Ordinal) && itemId.Length > prefix.Length)
        {
            name = itemId[prefix.Length..];
            return true;
        }

        name = null;
        return false;
    }

    /// <summary>The attention palette lists every open window (upstream #596), so it comes from the
    /// application host's snapshot, not from one store.</summary>
    public static WindowPaletteSnapshot Attention(AttentionSnapshot attention)
    {
        ArgumentNullException.ThrowIfNull(attention);
        return new(
            WindowPaletteMode.Attention,
            "Go to a session that needs attention…",
            attention.Entries.Select(entry => new PaletteItemViewModel(
                entry.SessionId.ToString("D"),
                entry.Title,
                entry.Subtitle,
                status: entry.Indicator.Status,
                statusColor: entry.Indicator.Color,
                statusShape: entry.Indicator.Shape)
            {
                WindowId = entry.WindowId,
                IsEnabled = attention.Selectable.Contains(entry.SessionId),
            }).ToArray(),
            PreserveInputOrderForEmptyQuery: true);
    }

    /// <summary>The workspace row's Theme… palette. The current row is the one on screen, so a
    /// stored name the catalog lacks opens on the global row, which is what that workspace shows.</summary>
    public static WindowPaletteSnapshot WorkspaceThemes(
        ThemeCatalog catalog,
        string workspaceName,
        string? currentTheme)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        var shown = currentTheme is not null && catalog.Resolve(currentTheme) is not null ? currentTheme : null;
        var items = new List<PaletteItemViewModel>
        {
            new(ThemeItemId(null), "Use global theme", badge: shown is null ? "Current" : null),
        };
        items.AddRange(catalog.Names.Select(name => new PaletteItemViewModel(
            ThemeItemId(name),
            name,
            badge: name == shown ? "Current" : null)));
        return new(
            WindowPaletteMode.WorkspaceTheme,
            $"Select a theme for {workspaceName}…",
            items,
            PreserveInputOrderForEmptyQuery: true,
            InitialSelectionId: ThemeItemId(shown));
    }

    private static IReadOnlyList<PaletteItemViewModel> SessionItems(
        IReadOnlyList<Session> sessions,
        AppStore store) =>
        sessions.Select(session =>
        {
            var workspaceName = store.WorkspaceForSession(session.Id)?.Label ?? string.Empty;
            var indicator = session.AgentIndicator;
            return new PaletteItemViewModel(
                session.Id.ToString("D"),
                store.ListLabel(session),
                $"{workspaceName} · {session.SubtitleDetail}",
                status: indicator.Status,
                statusColor: indicator.Color,
                statusShape: indicator.Shape);
        }).ToArray();

    // every session, tree order; the focus filter and the flagged view hide none of them
    private static IReadOnlyList<PaletteItemViewModel> FlaggedEditorItems(AppStore store) =>
        store.Workspaces.SelectMany(workspace => workspace.Sessions.Select(session =>
        {
            var indicator = session.AgentIndicator;
            return new PaletteItemViewModel(
                session.Id.ToString("D"),
                store.ListLabel(session),
                workspace.Label,
                status: indicator.Status,
                statusColor: indicator.Color,
                statusShape: indicator.Shape,
                mark: PaletteMark.Flag,
                markOn: session.Flagged);
        })).ToArray();

    private static IReadOnlyList<PaletteItemViewModel> FocusEditorItems(AppStore store) =>
        store.Workspaces.Select(workspace => new PaletteItemViewModel(
            workspace.Id.ToString("D"),
            workspace.Label,
            workspace.Sessions.Count == 1 ? "1 session" : $"{workspace.Sessions.Count} sessions",
            mark: PaletteMark.Focus,
            markOn: store.FocusedWorkspaceIds.Contains(workspace.Id))).ToArray();

    private static IReadOnlyList<PaletteItemViewModel> CommandItems(
        AppStore store,
        Keymap keymap,
        Func<BuiltinAction, WindowCommandState> stateProvider) =>
        BuiltinActions.All
            .Where(action => !PaletteLaunchers.Contains(action) && !ChordOnlyActions.Contains(action))
            // nothing marked means nothing to apply the filter to
            .Where(action => action != BuiltinAction.ToggleWorkspaceFilter || store.FocusedWorkspaceIds.Count > 0)
            // upstream hasSessions and hasCurrentWorkspace (a2552826)
            .Where(action => action != BuiltinAction.EditFlaggedSessions || store.Workspaces.Any(w => w.Sessions.Count > 0))
            .Where(action => action != BuiltinAction.EditFocusedWorkspaces || store.CurrentWorkspaceId is not null)
            .Where(action => stateProvider(action) is { Implemented: true, CanExecute: true })
            .Select(action => new PaletteItemViewModel(
                action.WireName(),
                CommandTitle(action, store),
                shortcut: keymap.GlyphHint(action)))
            .Concat(PaletteAppCommands.All
                .Where(command => PaletteAppCommands.IsVisible(command, store))
                .Select(command => new PaletteItemViewModel(
                    PaletteAppCommands.Id(command),
                    PaletteAppCommands.Title(command))))
            .Concat(
            [
                new PaletteItemViewModel(InstallerCommands.InstallCommandLineToolId, InstallerCommands.InstallCommandLineTool),
                new PaletteItemViewModel(InstallerCommands.InstallAgentSkillId, InstallerCommands.InstallAgentSkill),
                new PaletteItemViewModel(InstallerCommands.InstallAgentStatusHooksId, InstallerCommands.InstallAgentStatusHooks),
            ])
            .Concat(TintItems(store))
            .ToArray();

    // upstream tintItems (f3fea57b): the colors, then None, offered only with a selected session
    private static IEnumerable<PaletteItemViewModel> TintItems(AppStore store) =>
        store.SelectedSessionId is null
            ? []
            : Enum.GetValues<TintColor>()
                .Select(color => (Name: TintColors.Wire(color), Title: color.ToString()))
                .Append((Name: "none", Title: "None"))
                .Select(tint => new PaletteItemViewModel($"tint-{tint.Name}", $"Tint Session: {tint.Title}"));

    private static IReadOnlyList<PaletteItemViewModel> CustomCommandItems(Keymap keymap) =>
        keymap.Commands.Select(command => new PaletteItemViewModel(
            $"custom-{command.Id:D}",
            command.Name,
            shortcut: string.IsNullOrWhiteSpace(command.Shortcut) ? null : command.Shortcut))
        .ToArray();

    private static IReadOnlyList<PaletteItemViewModel> ThemeItems(
        ThemeCatalog catalog,
        string? currentTheme,
        bool followsSystemAppearance)
    {
        var items = new List<PaletteItemViewModel>();
        // a pair of light and dark themes needs two named themes (upstream AppActions+Palette.swift)
        if (!followsSystemAppearance)
        {
            items.Add(new(
                ThemeItemId(null),
                "Default terminal",
                badge: currentTheme is null ? "Current" : null));
        }

        items.AddRange(catalog.Names.Select(name => new PaletteItemViewModel(
            ThemeItemId(name),
            name,
            badge: name == currentTheme ? "Current" : null)));
        return items;
    }

    private static string CommandTitle(BuiltinAction action, AppStore store) => action switch
    {
        BuiltinAction.ToggleFlaggedView => store.SidebarMode == SidebarMode.Flagged
            ? "Show All Sessions"
            : "Show Flagged Sessions",
        BuiltinAction.ToggleFlag => store.ActiveSession?.Flagged == true
            ? "Unflag Session"
            : "Flag Session",
        BuiltinAction.ToggleWorkspaceCollapse =>
            store.Workspaces.FirstOrDefault(workspace => workspace.Id == store.CurrentWorkspaceId) is { } current &&
            !store.IsWorkspaceOpenInSidebar(current)
                ? "Expand Workspace"
                : "Collapse Workspace",
        BuiltinAction.FocusLeftPane => store.ActiveSession?.SplitAxis == SplitAxis.TopBottom
            ? "Focus Top Pane"
            : "Focus Left Pane",
        BuiltinAction.FocusRightPane => store.ActiveSession?.SplitAxis == SplitAxis.TopBottom
            ? "Focus Bottom Pane"
            : "Focus Right Pane",
        _ => KeybindingsCatalog.TitleFor(action),
    };
}