using System.Text.Json;
using System.Text.Json.Nodes;
using AgTerm.Core.Input;
using AgTerm.Core.Install;
using AgTerm.Core.Protocol;

namespace AgTerm.Core.Model;

public enum SettingControl { Toggle, Number, Slider, Choice, Font, Theme, Color, Directory, Interface, LayoutPair, Layout, Unavailable }

public sealed record SettingChoice(string? Value, string Label);

/// <summary><c>Row</c> is the title of a row that several fields share.</summary>
public sealed record SettingField(string Key, string Tab, string Section, string Label, SettingControl Control,
    object? Default = null, double Minimum = 0, double Maximum = 0, SettingChoice[]? Choices = null, string? Hint = null,
    string? Parent = null, string? Row = null, double Step = 1)
{
    public bool Editable => Control != SettingControl.Unavailable;

    /// <summary>The text beside a slider. Null is a setting with no value of its own.</summary>
    public string TextFor(double? value)
    {
        if (value is not { } number) return "Theme default";
        if (Key == "mouseScrollMultiplier") return Plain(number) + "x";
        if (Key == "sidebarBackgroundShift")
        {
            var offset = number - AppSettings.DefaultSidebarBackgroundShift;
            return offset == 0 ? "None" : offset < 0 ? $"Lighter {Plain(-offset)}" : $"Darker {Plain(offset)}";
        }
        return Maximum == 1 ? Plain(Math.Round(number * 100, MidpointRounding.AwayFromZero)) + "%" : Plain(number);

        static string Plain(double number) => number.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
    }
}

/// <summary>One card of the Settings window. <c>Elements</c> is set on a row of interface element check boxes.</summary>
public sealed record SettingRow(string Label, IReadOnlyList<SettingField> Fields, InterfaceElementSection? Elements = null);

/// <summary>A titled group of rows. The name is empty when the tab has only this group.</summary>
public sealed record SettingSection(string Name, IReadOnlyList<SettingRow> Rows);

/// <summary>UI-thread-owned editor. Failed saves retain the draft and its original merge baseline.</summary>
public sealed class SettingsEditor
{
    private readonly SettingsCoordinator coordinator;
    private SettingsSnapshot baseline;
    public AppSettings Draft { get; private set; }
    public Exception? Error { get; private set; }
    /// <summary>True when the file has the key, whatever its value: a value of the wrong shape shows as
    /// Automatic but is still there until a reset removes it.</summary>
    public bool HasStoredLayoutConversionPair => baseline.Document().ContainsKey("layoutConversionPair");
    public bool HasUnsavedChanges => !Draft.Equals(baseline.Settings);
    public static IReadOnlyList<string> Tabs { get; } =
        ["General", "Appearance", "Interface", "Notifications", "Agent Status", "Key Mapping"];

    private static readonly SettingChoice[] SoundChoices =
        [new(null, "None"), new("default", "Windows default"), new("beep", "Beep (same as Windows default)")];
    private static readonly SettingChoice[] ShapeChoices =
        [new(null, "Circle"), new("square", "Square"), new("triangle", "Triangle"),
            new("diamond", "Diamond"), new("capsule", "Capsule"), new("star", "Star")];

    /// <summary>In the order the window shows them: by tab, then by section, then by row.</summary>
    public static IReadOnlyList<SettingField> Fields { get; } =
    [
        new("mouseScrollMultiplier", "General", "Mouse", "Scroll speed", SettingControl.Slider, 3d, 1, 10, Step: 0.5),
        new("rightClickPaste", "General", "Mouse", "Right-click pastes", SettingControl.Toggle, true),
        new("copyOnSelect", "General", "Mouse", "Copy on select", SettingControl.Choice, "selection",
            Choices: [new(null, "Selection buffer"), new("clipboard", "Selection buffer and clipboard"), new("off", "Off")],
            Hint: "Middle-click pastes the selection buffer, or the clipboard when the selection is also copied there. Ctrl+C and right-click use the clipboard."),
        new("linkOpenMode", "General", "Mouse", "Open links in", SettingControl.Choice,
            Choices: [.. LinkOpenModes.All.Select(mode =>
                new SettingChoice(mode == LinkOpenMode.Browser ? null : mode.RawValue(), mode.DisplayName()))]),
        new("workspaceRowClickExpands", "General", "Mouse", "Click a workspace row to expand or collapse",
            SettingControl.Toggle, false),
        new("newSessionDirectory", "General", "Sessions", "New sessions open in", SettingControl.Choice, "home",
            Choices: [new(null, "Home directory"), new("currentSession", "Current session's directory"),
                new("custom", "Custom directory")]),
        new("newSessionCustomDirectory", "General", "Sessions", "Custom directory", SettingControl.Directory),
        new("newSessionPlacement", "General", "Sessions", "New sessions are added", SettingControl.Choice,
            Choices: [new(null, "At the end of the workspace"), new("afterCurrent", "After the current session")]),
        new("restoreRunningCommand", "General", "Sessions", "Restore running commands on restart", SettingControl.Toggle, false,
            Hint: "Requires an app restart. Open windows keep their current restore behavior."),
        new("resumeAgentSessions", "General", "Sessions", "Resume agent sessions after restart", SettingControl.Toggle, false,
            Hint: "Adds hooks to Claude Code, Copilot CLI and Codex, so each agent pane comes back with its session.",
            Parent: "restoreRunningCommand"),
        new("restoreScrollback", "General", "Sessions", "Restore saved pane output", SettingControl.Toggle, true),
        new("confirmCloseSession", "General", "Sessions", "Confirm before closing a session", SettingControl.Toggle, false),
        new("confirmQuit", "General", "Sessions", "Confirm before quitting", SettingControl.Toggle, true,
            Hint: "Ask before the quit action quits. Don't ask again in that dialog turns this off."),
        new("closeOnShellExit", "General", "Sessions", "Close a shell pane on exit", SettingControl.Choice, "graceful",
            Choices: [new(null, "Successful exit only"), new("always", "Always"), new("never", "Never")]),
        new("closeGraceUndoEnabled", "General", "Sessions", "Allow undo after closing sessions and workspaces",
            SettingControl.Toggle, true),
        new("flaggedViewLayout", "General", "Sessions", "Flagged view layout", SettingControl.Choice,
            Choices: [new(null, FlaggedViewLayout.Flat.DisplayName()), new("plain", FlaggedViewLayout.Plain.DisplayName()),
                new("tree", FlaggedViewLayout.Tree.DisplayName())]),
        new("inheritGlobalGhosttyConfig", "General", "Sessions", "Use my global Ghostty config", SettingControl.Unavailable,
            Hint: "Not available: Windows uses xterm.js, not Ghostty. The stored value is preserved."),
        new("fontFamily", "Appearance", "Terminal", "Terminal font", SettingControl.Font, Row: "Font"),
        new("fontSize", "Appearance", "Terminal", "Default font size", SettingControl.Number, 14d, 8, 32, Row: "Font"),
        new("cursorStyle", "Appearance", "Terminal", "Cursor", SettingControl.Choice,
            Choices: [.. CursorStyles.All.Select(style =>
                new SettingChoice(style == CursorStyle.Block ? null : style.RawValue(), style.DisplayName()))],
            Row: "Cursor"),
        new("cursorBlink", "Appearance", "Terminal", "Cursor blink", SettingControl.Choice,
            Choices: [new(null, "Program controlled"), new("true", "Blink by default"), new("false", "Steady by default")],
            Hint: "A program can still set its own shape and blink.", Row: "Cursor"),
        new("theme", "Appearance", "Terminal", "Theme", SettingControl.Theme),
        new("followSystemAppearance", "Appearance", "Terminal", "Follow Windows appearance", SettingControl.Toggle, false,
            Hint: "Use one theme in light mode and another in dark mode."),
        new("darkTheme", "Appearance", "Terminal", "Dark theme", SettingControl.Theme),
        new("toolbarMode", "Appearance", "Window", "Toolbar", SettingControl.Choice, "compact",
            Choices: [new("normal", "Normal"), new("compact", "Compact")]),
        new("backgroundOpacity", "Appearance", "Window", "Background opacity", SettingControl.Slider, 1d, 0, 1, Step: 0.01),
        new("backgroundBlur", "Appearance", "Window", "Background blur", SettingControl.Slider, 0, 0, 100,
            Hint: "Needs opacity below 100%. Any value above zero turns on Windows Acrylic, which sets the strength itself."),
        new("ignoreReduceTransparency", "Appearance", "Window", "Stay transparent when Windows effects are off",
            SettingControl.Toggle, false,
            Hint: "Keeps the background opacity, without blur, when Transparency effects are off in Windows Settings."),
        new("overlayOpacity", "Appearance", "Window", "Panel opacity", SettingControl.Slider, null, 0, 1, Step: 0.01),
        new("sidebarBackgroundShift", "Appearance", "Window", "Sidebar tint", SettingControl.Slider, 5, 0, 10),
        new("sidebarThemeStyle", "Appearance", "Window", "Workspace theme colors in sidebar", SettingControl.Choice,
            Choices: [new(null, "Off"), new("row", "Whole row"), new("label", "Name label")]),
        new("sidebarFontSize", "Appearance", "Window", "Sidebar font size", SettingControl.Number, 13d, 9, 20),
        new("interfaceFontSize", "Appearance", "Window", "Palette and switcher font size", SettingControl.Number,
            AppSettings.DefaultInterfaceFontSize, AppSettings.InterfaceFontSizeMin, AppSettings.InterfaceFontSizeMax),
        new("inactivePaneMuteStrength", "Appearance", "Window", "Inactive pane mute", SettingControl.Slider, 5, 0, 10),
        // one stored list, shown as one row of check boxes in each of the two sections
        new("hiddenInterfaceElements", "Interface", "Title bar", "Visible elements", SettingControl.Interface),
        new("sessionInfoDisplay", "Interface", "Sidebar", "Session info", SettingControl.Choice,
            Choices: [new(null, "Always"), new("flagged", "Flagged"), new("off", "Off")],
            Hint: "Where the sidebar draws the line a session sets with session info. Flagged draws it in the flagged view only. Off hides the line; the session keeps it."),
        new("autoHideSidebarInactiveWindows", "Interface", "Sidebar", "Show sidebar only in the active window",
            SettingControl.Toggle, false),
        new("quickTerminalSizePercent", "Interface", "Quick terminal", "Quick terminal size", SettingControl.Choice,
            Choices: [new(null, "Default"), .. AppSettings.QuickTerminalSizePercentChoices.Select(percent =>
                new SettingChoice(Invariant(percent), $"{Invariant(percent)}% of screen"))]),
        new("notificationsEnabled", "Notifications", "", "Show notification banners", SettingControl.Toggle, true),
        new("notificationBadgeEnabled", "Notifications", "", "Show notification badges", SettingControl.Toggle, true),
        new("dockBounce", "Notifications", "", "Flash taskbar button", SettingControl.Choice,
            Choices: [new(null, "Off"), new("once", "Once")],
            Hint: "Flashes once for a notification while agterm is in the background, including during Do Not Disturb. Does not play a sound."),
        new("notificationSoundName", "Notifications", "", "Notification sound", SettingControl.Choice,
            Choices: SoundChoices, Hint: "None is silent. Windows default and Beep use the same system alert. Add your own WAV files to the sounds folder in the state directory."),
        new("attentionButtonEnabled", "Notifications", "", "Show attention indicator", SettingControl.Toggle, false),
        new("activeStatusColorHex", "Agent Status", "Colors and shapes", "Active color", SettingControl.Color,
            AppSettings.DefaultActiveStatusColorHex, Row: "Active"),
        new("activeStatusShape", "Agent Status", "Colors and shapes", "Active shape", SettingControl.Choice, "circle",
            Choices: ShapeChoices, Row: "Active"),
        new("blockedStatusColorHex", "Agent Status", "Colors and shapes", "Blocked color", SettingControl.Color,
            AppSettings.DefaultBlockedStatusColorHex, Row: "Blocked"),
        new("blockedStatusShape", "Agent Status", "Colors and shapes", "Blocked shape", SettingControl.Choice, "circle",
            Choices: ShapeChoices, Row: "Blocked"),
        new("completedStatusColorHex", "Agent Status", "Colors and shapes", "Completed color", SettingControl.Color,
            AppSettings.DefaultCompletedStatusColorHex, Row: "Completed"),
        new("completedStatusShape", "Agent Status", "Colors and shapes", "Completed shape", SettingControl.Choice, "circle",
            Choices: ShapeChoices, Row: "Completed"),
        new("blockedStatusSoundName", "Agent Status", "Sound", "Blocked sound", SettingControl.Choice, Choices: SoundChoices,
            Hint: "Plays when a session becomes blocked. None disables this default. An explicit status sound takes priority. Add WAV files to the sounds folder in the state directory."),
        new("statusReset", "Agent Status", "Typing", "Status reset", SettingControl.Choice, "firstKey",
            Choices: [new(null, "On first key"), new("enter", "On Enter"), new("never", "Disabled")],
            Hint: "When a blocked or completed glyph clears. Escape and Ctrl+C also clear a running glyph in every mode."),
        new("attentionIncludesActive", "Agent Status", "Navigation", "Attention navigation includes active sessions",
            SettingControl.Toggle, false,
            Hint: "Next and previous attention session also stop on a running session. Auto-follow and the attention list are unchanged."),
        new("attentionNavigationAcrossWindows", "Agent Status", "Navigation", "Attention navigation crosses windows",
            SettingControl.Toggle, false,
            Hint: "The shortcuts and palette steps move to a session in another window. session go stays within one window."),
        new("autoFollowAttention", "Agent Status", "Navigation", "Auto-follow blocked sessions", SettingControl.Choice,
            Choices: [new(null, "Disabled"), new("s5", "5 sec idle"), new("s10", "10 sec idle"),
                new("s30", "30 sec idle"), new("s60", "60 sec idle"), new("m5", "5 min idle")]),
        new("autoFollowStayOnActive", "Agent Status", "Navigation", "Auto-follow away from a running session",
            SettingControl.Toggle, false, Hint: "Only applies while auto-follow is on."),
        new("layoutConversionPair", "Key Mapping", "Keyboard layout", "Retype in other layout", SettingControl.LayoutPair,
            Hint: "Pause (by default) replaces the last typed word with the same keys in the other layout: ghbdtn becomes привет. This is the pair of layouts it uses. With more than two installed layouts, Automatic picks them by the typed word."),
        new("terminalInputSource", "Key Mapping", "Keyboard layout", "Lock in terminals", SettingControl.Layout,
            Hint: "Holds this layout while a terminal has the keyboard. The layout you had returns when you move to another app, a web page or a text field. While it is on, retyping a word in the other layout changes the text but not the layout."),
        new("configDirectory", "Key Mapping", "Configuration files", "Config directory", SettingControl.Directory,
            Hint: "The directory holding keymap.conf, hooks.conf and restore-denylist.conf. Changing it reloads the first two; the restore denylist is read when the app starts."),
    ];

    /// <summary>The sections of a tab and the rows in each, in display order.</summary>
    public static IReadOnlyList<SettingSection> Layout(string tab)
    {
        var sections = new List<SettingSection>();
        foreach (var group in Fields.Where(field => field.Tab == tab).GroupBy(field => field.Section))
        {
            var rows = new List<SettingRow>();
            if (tab == "Interface" && group.Key == "Sidebar")
                rows.Add(ElementsRow(Fields.Single(field => field.Control == SettingControl.Interface),
                    InterfaceElementSection.Sidebar));
            foreach (var row in group.GroupBy(field => field.Row ?? field.Label))
            {
                var fields = row.ToArray();
                rows.Add(fields[0].Control == SettingControl.Interface
                    ? ElementsRow(fields[0], InterfaceElementSection.TitleBar) : new SettingRow(row.Key, fields));
            }
            sections.Add(new SettingSection(group.Key, rows));
        }
        return sections;

        static SettingRow ElementsRow(SettingField field, InterfaceElementSection section) =>
            new(field.Label, [field], section);
    }

    public SettingsEditor(SettingsCoordinator coordinator)
    {
        this.coordinator = coordinator;
        baseline = coordinator.State.Snapshot;
        try { baseline = coordinator.ReadStrict(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        { Error = ex; }
        Draft = baseline.Settings;
    }

    private static string Invariant(int value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public JsonNode? Value(string key) => Document(Draft)[key]?.DeepClone();

    public string? ChoiceValue(string key) => key switch
    {
        "toolbarMode" => Draft.EffectiveToolbarMode() == ToolbarMode.Normal ? "normal" : "compact",
        "dockBounce" => Draft.TaskbarFlashEnabled() ? "once" : null,
        "autoFollowAttention" => Draft.AutoFollowTimeout() is not null ? Draft.AutoFollowAttention : null,
        "copyOnSelect" => Draft.CopyOnSelect is "clipboard" or "off" ? Draft.CopyOnSelect : null,
        "sessionInfoDisplay" => Draft.EffectiveSessionInfoDisplay == SessionInfoDisplay.Always
            ? null : Draft.EffectiveSessionInfoDisplay.RawValue(),
        "flaggedViewLayout" => Draft.EffectiveFlaggedViewLayout == FlaggedViewLayout.Flat
            ? null : Draft.EffectiveFlaggedViewLayout.RawValue(),
        "linkOpenMode" => Draft.EffectiveLinkOpenMode == LinkOpenMode.Browser
            ? null : Draft.EffectiveLinkOpenMode.RawValue(),
        "newSessionPlacement" => Draft.NewSessionsGoAfterCurrent ? "afterCurrent" : null,
        "cursorStyle" => Draft.EffectiveCursorStyle == CursorStyle.Block ? null : Draft.EffectiveCursorStyle.RawValue(),
        "cursorBlink" => Draft.CursorBlink switch { true => "true", false => "false", null => null },
        "quickTerminalSizePercent" => Draft.EffectiveQuickTerminalSizePercent is { } percent ? Invariant(percent) : null,
        // the default has one entry in the list, the one with no value
        _ => Value(key)?.GetValue<string>() is { } value && !Equals(value, Field(key).Default) ? value : null,
    };

    /// <summary>The value a number or slider shows, or null when neither the file nor the field has one.</summary>
    public double? NumberValue(string key) => Value(key)?.GetValue<double>() ?? (Field(key).Default is { } value
        ? Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture) : null);

    public bool ToggleValue(string key) => key == "autoFollowStayOnActive"
        ? Draft.AutoFollowStayOnActive != true
        : Value(key)?.GetValue<bool>() ?? Field(key).Default is true;

    public bool IsEnabled(string key) => key switch
    {
        "autoFollowStayOnActive" => Draft.AutoFollowTimeout() is not null,
        "backgroundBlur" => NumberValue("backgroundOpacity") < 1,
        _ => Fields.SingleOrDefault(field => field.Key == key)?.Parent is not { } parent || ToggleValue(parent),
    };

    /// <summary>False for a field that means nothing with the current values of the others.</summary>
    public bool IsVisible(string key) => key switch
    {
        "newSessionCustomDirectory" => Draft.NewSessionDirectory == "custom",
        "darkTheme" => Draft.FollowSystemAppearance == true,
        _ => true,
    };

    public string LabelFor(SettingField field) =>
        field.Key == "theme" && Draft.FollowSystemAppearance == true ? "Light theme" : field.Label;

    /// <summary>Whether the field holds a value other than its default, so a reset would change it.</summary>
    public bool CanReset(string key)
    {
        var field = Field(key);
        if (field.Control is SettingControl.Interface or SettingControl.LayoutPair or SettingControl.Unavailable) return false;
        // following Windows needs two named themes
        if (field.Control == SettingControl.Theme && Draft.FollowSystemAppearance == true) return false;
        if (key == "toolbarMode") return Draft.EffectiveToolbarMode() != ToolbarMode.Compact;
        if (Value(key) is not { } stored) return false;
        return field.Default switch
        {
            null => true,
            bool value => stored.GetValue<bool>() != value,
            string value => stored.GetValue<string>() != value,
            _ => stored.GetValue<double>() != Convert.ToDouble(field.Default, System.Globalization.CultureInfo.InvariantCulture),
        };
    }

    private static SettingField Field(string key) => Fields.Single(field => field.Key == key);

    /// <summary>The hint under a field. Resume agent sessions says when its parent is off, and otherwise shows what
    /// the hooks did last time, once there is a report and the setting is on.</summary>
    public string? HintFor(SettingField field, AgentResumeReport? resume)
    {
        if (field.Key != "resumeAgentSessions") return field.Hint;
        if (!IsEnabled(field.Key)) return "Turn on Restore running commands on restart first.";
        return resume is not null && ToggleValue(field.Key) ? resume.Describe() : field.Hint;
    }

    public Task SetToggleAsync(string key, bool value) =>
        SetAsync(key, key == "autoFollowStayOnActive" ? !value : value);

    public async Task SetAsync(string key, object? value)
    {
        try
        {
            var field = Fields.Single(field => field.Key == key && field.Editable);
            Validate(field, value);
            if (field.Control == SettingControl.Theme && Draft.FollowSystemAppearance == true && value is null)
                throw new ArgumentException("Choose a named theme while following Windows appearance.");
            if (field.Control is SettingControl.Number or SettingControl.Slider && field.Default is int && value is not null)
                value = Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture);
            // the picker's values are strings, the stored field is a number
            if (key == "quickTerminalSizePercent" && value is string percent)
                value = int.Parse(percent, System.Globalization.CultureInfo.InvariantCulture);
            if (key == "cursorBlink" && value is string blink) value = blink == "true";
            var document = Document(Draft);
            if (value is null || Equals(value, field.Default)) document.Remove(key);
            else document[key] = JsonSerializer.SerializeToNode(value, ControlJson.Options);
            if (key == "toolbarMode") document.Remove("compactToolbar");
            Draft = ControlJson.Deserialize<AppSettings>(document.ToJsonString())!;
            await SaveAsync();
        }
        catch (Exception ex) { Error = ex; throw; }
    }

    public Task SetFollowingAsync(bool follow, bool systemDark) => ChangeAsync(settings =>
    {
        if (follow)
        {
            var light = string.IsNullOrEmpty(settings.Theme) ? "Builtin Light" : settings.Theme;
            return settings with { Theme = light, DarkTheme = settings.DarkTheme ?? light, FollowSystemAppearance = true };
        }
        return settings with { Theme = settings.FollowSystemAppearance == true && systemDark
                ? settings.DarkTheme ?? settings.Theme : settings.Theme,
            DarkTheme = null, FollowSystemAppearance = null };
    });

    /// <summary>An element hidden by default is toggled in shownInterfaceElements, written sorted and
    /// dropped when empty, as upstream SettingsModel.setInterfaceElementVisible; any other element is
    /// toggled in hiddenInterfaceElements.</summary>
    public Task SetInterfaceVisibleAsync(InterfaceElement element, bool visible) => ChangeAsync(settings =>
    {
        if (element.HiddenByDefault())
        {
            var shown = (settings.ShownInterfaceElements ?? []).Where(name => name != element.RawValue()).ToList();
            if (visible) shown.Add(element.RawValue());
            shown.Sort(StringComparer.Ordinal);
            return settings with { ShownInterfaceElements = shown.Count == 0 ? null : shown };
        }
        var hidden = (settings.HiddenInterfaceElements ?? []).Where(name => name != element.RawValue()).ToList();
        if (!visible) hidden.Add(element.RawValue());
        return settings with { HiddenInterfaceElements = hidden.Count == 0 ? null : hidden };
    });

    /// <summary>The choices of the terminalInputSource row. A saved layout keeps its spelling, so it matches
    /// <see cref="ChoiceValue"/>, and stays in the list when it is not installed.</summary>
    public IReadOnlyList<SettingChoice> TerminalLayoutChoices(IReadOnlyList<KeyboardLayoutInfo> installed)
    {
        var saved = Draft.TerminalInputSource;
        bool IsSaved(KeyboardLayoutInfo layout) => string.Equals(layout.Id, saved, StringComparison.OrdinalIgnoreCase);
        List<SettingChoice> choices = [new(null, "Off"),
            .. installed.Select(layout => new SettingChoice(IsSaved(layout) ? saved : layout.Id, layout.DisplayName))];
        if (saved is not null && !installed.Any(IsSaved)) choices.Add(new(saved, saved + " (unavailable)"));
        return choices;
    }

    public LayoutPairChoice LayoutPair(IReadOnlyList<KeyboardLayoutInfo> installed) =>
        new(Draft.LayoutConversionPair, installed);

    /// <summary>Null is Automatic: the key is dropped from the file.</summary>
    public Task SetLayoutConversionPairAsync(IReadOnlyList<string>? pair) =>
        ChangeAsync(settings => settings with { LayoutConversionPair = pair },
            reset: pair is null ? ["layoutConversionPair"] : null);

    public Task ResetAgentStatusAsync() => ChangeAsync(settings => settings with
    {
        ActiveStatusColorHex = null, BlockedStatusColorHex = null, CompletedStatusColorHex = null,
        ActiveStatusShape = null, BlockedStatusShape = null, CompletedStatusShape = null, BlockedStatusSoundName = null,
        StatusReset = null,
    });

    private async Task ChangeAsync(Func<AppSettings, AppSettings> change, IReadOnlyCollection<string>? reset = null)
    {
        Draft = change(Draft);
        await SaveAsync(reset);
    }

    public Task SaveAsync() => SaveAsync(null);

    private async Task SaveAsync(IReadOnlyCollection<string>? reset)
    {
        try
        {
            var draft = Draft;
            baseline = await coordinator.UpdateAsync(baseline, _ => draft, reset: reset);
            Draft = baseline.Settings;
            Error = null;
        }
        catch (SettingsApplyException ex)
        {
            baseline = ex.Snapshot;
            Draft = baseline.Settings;
            Error = ex;
            throw;
        }
        catch (Exception ex) { Error = ex; throw; }
    }

    public async Task ReloadAsync()
    {
        try
        {
            baseline = await coordinator.ReloadAsync();
            Draft = baseline.Settings;
            Error = null;
        }
        catch (Exception ex) { Error = ex; throw; }
    }

    public void Observe(SettingsApplicationState state)
    {
        if (!HasUnsavedChanges && !state.IsApplying)
        {
            baseline = state.Snapshot;
            Draft = baseline.Settings;
            Error = state.Error;
        }
    }

    private static JsonObject Document(AppSettings settings) => JsonNode.Parse(ControlJson.Serialize(settings))!.AsObject();

    private static void Validate(SettingField field, object? value)
    {
        if (value is null) return;
        var valid = field.Control switch
        {
            SettingControl.Toggle => value is bool,
            SettingControl.Number or SettingControl.Slider => double.TryParse(Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture),
                System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var number)
                && double.IsFinite(number) && number >= field.Minimum && number <= field.Maximum
                && (field.Default is not int || number == Math.Truncate(number)),
            SettingControl.Color => value is string color && AppSettings.IsHexColor(color),
            SettingControl.Choice when field.Key is "notificationSoundName" or "blockedStatusSoundName" =>
                value is string sound && !string.IsNullOrEmpty(sound),
            SettingControl.Choice => value is string choice && (Equals(choice, field.Default) || field.Choices!.Any(option => option.Value == choice)),
            SettingControl.Font or SettingControl.Theme or SettingControl.Layout => value is string name && !string.IsNullOrWhiteSpace(name),
            SettingControl.Directory => value is string path && Path.IsPathFullyQualified(path) && Directory.Exists(path),
            _ => false,
        };
        if (!valid) throw new ArgumentException($"Invalid value for {field.Label}.");
    }
}
