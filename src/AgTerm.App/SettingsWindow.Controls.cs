using AgTerm.Core.Input;
using AgTerm.Core.Keymap;
using AgTerm.Core.Model;
using AgTerm.Xterm;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;

namespace AgTerm.App;

/// <summary>The rows of the Settings window and their controls. Each control registers an action that shows the current
/// value, and its handler saves only what the user changed.</summary>
internal sealed partial class SettingsWindow
{
    private static readonly TimeSpan SliderDelay = TimeSpan.FromMilliseconds(250);

    private readonly List<Action> sliderFlushes = [];
    private readonly KeybindingsController keybindings = new();
    private readonly StackPanel shortcutRows = new() { Spacing = 4 };
    private IReadOnlyList<string>? keymapDiagnostics;
    private IReadOnlyList<string>? fontFamilies;
    private Action? showDiagnostics;

    private TabPage BuildPage(string tab)
    {
        var refreshers = new List<Action>();
        var panel = new StackPanel { Spacing = 4, Margin = new Thickness(24, 16, 24, 24) };
        panel.Children.Add(new TextBlock { Text = tab, Style = AppStyle("SubtitleTextBlockStyle"), Margin = new Thickness(0, 0, 0, 8) });
        foreach (var section in SettingsEditor.Layout(tab))
        {
            if (section.Name.Length > 0) panel.Children.Add(SectionHeader(section.Name));
            foreach (var row in section.Rows) panel.Children.Add(CreateRow(row, refreshers));
        }
        if (tab == "Agent Status")
        {
            var reset = Button("Reset to defaults", "settings-status-reset");
            reset.Margin = new Thickness(0, 16, 0, 0);
            reset.Click += async (_, _) => await RunAsync(editor.ResetAgentStatusAsync);
            panel.Children.Add(reset);
        }
        if (tab == "Key Mapping") AddKeymap(panel, refreshers);
        return new TabPage(new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }, refreshers);
    }

    private FrameworkElement CreateRow(SettingRow row, List<Action> refreshers)
    {
        var controls = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        foreach (var field in row.Fields)
            controls.Children.Add(field.Control == SettingControl.Interface
                ? InterfaceControl(field, row.Elements ?? InterfaceElementSection.TitleBar, refreshers)
                : CreateControl(field, refreshers));
        var reset = new Button { Style = AppStyle("SettingsResetButtonStyle"),
            Content = new FontIcon { Glyph = "\uE7A7", FontSize = 12 } };
        Identify(reset, $"settings-{row.Fields[0].Key}-default", $"Reset {row.Label} to default");
        ToolTipService.SetToolTip(reset, "Reset to default");
        reset.Click += async (_, _) =>
        {
            FlushSliders();
            await RunAsync(async () =>
            {
                foreach (var field in row.Fields.Where(field => editor.CanReset(field.Key)).ToList())
                    await (field.Key == "followSystemAppearance"
                        ? editor.SetFollowingAsync(false, SystemDark()) : editor.SetAsync(field.Key, null));
            });
            // the button is hidden now, so the focus goes to the row's control
            if (!closed) (FocusManager.FindFirstFocusableElement(controls) as Control)?.Focus(FocusState.Programmatic);
        };
        var title = new TextBlock { Text = row.Label, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        var hint = new TextBlock { Style = AppStyle("SettingsHintTextStyle") };
        // these are as wide as the card, so they go under the title
        var wide = row.Fields[0].Control is SettingControl.Interface or SettingControl.LayoutPair;
        var card = Card(title, reset, hint, controls, wide);
        if (row.Fields[0].Parent is not null) card.Margin = new Thickness(24, 0, 0, 0);
        refreshers.Add(() =>
        {
            card.Visibility = row.Fields.Any(field => editor.IsVisible(field.Key)) ? Visibility.Visible : Visibility.Collapsed;
            if (row.Fields.Count == 1 && row.Elements is null) title.Text = editor.LabelFor(row.Fields[0]);
            reset.Visibility = row.Fields.Any(field => editor.CanReset(field.Key)) ? Visibility.Visible : Visibility.Collapsed;
            SetHint(hint, row.Fields.Select(field => editor.HintFor(field, agentResume())).FirstOrDefault(text => text is not null));
        });
        return card;
    }

    private static Border Card(TextBlock title, FrameworkElement? besideTitle, TextBlock hint, FrameworkElement control, bool wide)
    {
        var grid = new Grid { ColumnSpacing = 24 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var heading = new Grid { ColumnSpacing = 4, MinHeight = 24 };
        heading.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        heading.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        heading.Children.Add(title);
        if (besideTitle is not null)
        {
            Grid.SetColumn(besideTitle, 1);
            heading.Children.Add(besideTitle);
        }
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(heading);
        text.Children.Add(hint);
        grid.Children.Add(text);
        control.VerticalAlignment = VerticalAlignment.Center;
        if (wide)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowSpacing = 8;
            Grid.SetColumnSpan(text, 2);
            Grid.SetColumnSpan(control, 2);
            Grid.SetRow(control, 1);
        }
        else Grid.SetColumn(control, 1);
        grid.Children.Add(control);
        return new Border { Style = AppStyle("SettingsCardStyle"), Child = grid };
    }

    private FrameworkElement CreateControl(SettingField field, List<Action> refreshers)
    {
        switch (field.Control)
        {
            case SettingControl.Toggle:
                return ToggleControl(field, refreshers);
            case SettingControl.Number:
                return NumberControl(field, refreshers);
            case SettingControl.Slider:
                return SliderControl(field, refreshers);
            case SettingControl.Choice:
            case SettingControl.Font:
            case SettingControl.Theme:
                return ChoiceControl(field, refreshers);
            case SettingControl.Color:
                return ColorControl(field, refreshers);
            case SettingControl.Directory:
                return DirectoryControl(field, refreshers);
            case SettingControl.Layout:
            case SettingControl.LayoutPair:
                var own = new List<Action>();
                var control = field.Control == SettingControl.Layout
                    ? ChoiceControl(field, own) : LayoutPairControl(Id(field), own);
                refreshers.AddRange(own);
                layoutRefreshers.AddRange(own);
                return control;
            case SettingControl.Unavailable:
                return Toggle(field, editor.Draft.InheritGlobalGhosttyConfig == true, enabled: false);
            default:
                throw new ArgumentOutOfRangeException(nameof(field), field.Control, null);
        }
    }

    private static ToggleSwitch Toggle(SettingField field, bool on, bool enabled)
    {
        var toggle = new ToggleSwitch { IsOn = on, IsEnabled = enabled, OnContent = "", OffContent = "", MinWidth = 0,
            // the gap the control keeps before its text, which is empty here, and the height above the other controls'
            Margin = new Thickness(0, -4, -12, -4) };
        Identify(toggle, Id(field), field.Label);
        return toggle;
    }

    private FrameworkElement ToggleControl(SettingField field, List<Action> refreshers)
    {
        var toggle = Toggle(field, editor.ToggleValue(field.Key), editor.IsEnabled(field.Key));
        refreshers.Add(() =>
        {
            toggle.IsOn = editor.ToggleValue(field.Key);
            toggle.IsEnabled = editor.IsEnabled(field.Key);
        });
        toggle.Toggled += async (_, _) =>
        {
            var on = toggle.IsOn;
            if (Ignore(on == editor.ToggleValue(field.Key))) return;
            await RunAsync(() => field.Key == "followSystemAppearance"
                ? editor.SetFollowingAsync(on, SystemDark())
                : editor.SetToggleAsync(field.Key, on));
        };
        return toggle;
    }

    private FrameworkElement NumberControl(SettingField field, List<Action> refreshers)
    {
        var number = new NumberBox { Minimum = field.Minimum, Maximum = field.Maximum, Width = 96, SmallChange = field.Step,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact };
        Identify(number, Id(field), field.Label);
        refreshers.Add(() => number.Value = editor.NumberValue(field.Key) ?? double.NaN);
        number.ValueChanged += async (_, _) =>
        {
            var value = number.Value;
            if (Ignore(value.Equals(editor.NumberValue(field.Key) ?? double.NaN))) return;
            await RunAsync(() => editor.SetAsync(field.Key, double.IsNaN(value) ? null : value));
        };
        return number;
    }

    private FrameworkElement SliderControl(SettingField field, List<Action> refreshers)
    {
        var slider = new Slider { Minimum = field.Minimum, Maximum = field.Maximum, StepFrequency = field.Step,
            SmallChange = field.Step, LargeChange = Math.Max(field.Step, (field.Maximum - field.Minimum) / 10),
            Width = 200, IsThumbToolTipEnabled = false };
        Identify(slider, Id(field), field.Label);
        var text = new TextBlock { Style = AppStyle("SettingsSecondaryTextStyle"), VerticalAlignment = VerticalAlignment.Center };
        // a drag sends many values: only the one it stops at is saved
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = SliderDelay;
        timer.IsRepeating = false;
        double Rounded() => Math.Round(slider.Value, 2);
        async void Commit()
        {
            var value = Rounded();
            if (Ignore(value == editor.NumberValue(field.Key))) return;
            await RunAsync(() => editor.SetAsync(field.Key, value));
        }
        timer.Tick += (_, _) => Commit();
        sliderFlushes.Add(() =>
        {
            if (!timer.IsRunning) return;
            timer.Stop();
            Commit();
        });
        refreshers.Add(() =>
        {
            slider.IsEnabled = editor.IsEnabled(field.Key);
            if (timer.IsRunning) return;
            var value = editor.NumberValue(field.Key);
            slider.Value = value ?? field.Maximum;
            text.Text = field.TextFor(value);
        });
        slider.ValueChanged += (_, _) =>
        {
            if (closed || refreshing) return;
            text.Text = field.TextFor(Rounded());
            timer.Stop();
            timer.Start();
        };
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        panel.Children.Add(text);
        panel.Children.Add(slider);
        return panel;
    }

    /// <summary>Saves the slider values that still wait for the pause after a drag.</summary>
    private void FlushSliders()
    {
        foreach (var flush in sliderFlushes) flush();
    }

    private FrameworkElement ChoiceControl(SettingField field, List<Action> refreshers)
    {
        var id = Id(field);
        var isSound = field.Key is "notificationSoundName" or "blockedStatusSoundName";
        var isShape = field.Key.EndsWith("StatusShape", StringComparison.Ordinal);
        var combo = new ComboBox { Width = isShape ? 160 : field.Row is null ? 260 : 220,
            IsEditable = field.Control == SettingControl.Font, IsTextSearchEnabled = true, PlaceholderText = "Default" };
        Identify(combo, id, field.Label);
        if (isShape) combo.ItemTemplate = (DataTemplate)Application.Current.Resources["SettingsShapeTemplate"];
        else combo.DisplayMemberPath = nameof(SettingOption.Label);
        var options = new List<SettingOption>();
        Button? preview = null;
        refreshers.Add(() =>
        {
            var selected = editor.ChoiceValue(field.Key);
            var canonicalSound = isSound ? CanonicalSound(selected) : null;
            bool Matches(SettingOption choice) => isSound
                ? string.Equals(choice.Value, canonicalSound, StringComparison.OrdinalIgnoreCase)
                : choice.Value == selected;
            var current = Options(field).ToList();
            var known = current.Any(Matches);
            if (selected is not null && !known)
                current.Add(new(selected, selected + (isSound ? " (unavailable)" : " (stored)")));
            if (!current.SequenceEqual(options))
            {
                options = current;
                combo.ItemsSource = options;
            }
            combo.SelectedItem = options.FirstOrDefault(Matches);
            if (preview is not null) preview.IsEnabled = selected is not null && known;
        });
        combo.SelectionChanged += async (_, _) =>
        {
            if (combo.SelectedItem is not SettingOption choice || Ignore(choice.Value == editor.ChoiceValue(field.Key))) return;
            await RunAsync(() => editor.SetAsync(field.Key, choice.Value));
        };
        if (combo.IsEditable)
            combo.TextSubmitted += async (_, args) =>
            {
                args.Handled = true;
                var text = args.Text.Trim();
                var family = options.FirstOrDefault(choice => choice.Label == text) is { } option ? option.Value
                    : text.Length == 0 ? null : text;
                if (Ignore(family == editor.ChoiceValue(field.Key))) return;
                await RunAsync(() => editor.SetAsync(field.Key, family));
            };
        if (!isSound) return combo;
        preview = new Button { Content = new FontIcon { Glyph = "\uE768", FontSize = 14 } };
        Identify(preview, id + "-preview", "Preview " + field.Label.ToLowerInvariant());
        ToolTipService.SetToolTip(preview, "Play the sound");
        preview.Click += async (_, _) => await AttemptAsync(async () =>
        {
            if (!await notificationSounds.TryPlayAsync(editor.Value(field.Key)?.GetValue<string>(),
                NotificationSoundKind.Preview))
                throw new InvalidOperationException("Windows could not play the selected sound.");
        });
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        panel.Children.Add(preview);
        panel.Children.Add(combo);
        return panel;
    }

    private IEnumerable<SettingOption> Options(SettingField field)
    {
        if (field.Control == SettingControl.Layout)
        {
            foreach (var layout in editor.TerminalLayoutChoices(InstalledLayoutsOrEmpty()))
                yield return new(layout.Value, layout.Label);
            yield break;
        }
        if (field.Control != SettingControl.Choice)
        {
            // following Windows needs two named themes
            if (field.Control != SettingControl.Theme || editor.Draft.FollowSystemAppearance != true)
                yield return new(null, "Default");
            foreach (var name in field.Control == SettingControl.Font
                ? fontFamilies ??= InstalledFonts.MonospacedFamilies() : ThemeCatalog.Default.Names)
                yield return new(name, name);
            yield break;
        }
        var color = field.Key.EndsWith("StatusShape", StringComparison.Ordinal)
            ? ColorHex(SettingsEditor.Fields.Single(other => other.Key == field.Key[..^"Shape".Length] + "ColorHex")) : null;
        foreach (var choice in field.Choices ?? [])
            yield return color is null ? new(choice.Value, choice.Label)
                : new(choice.Value, choice.Label, StatusGlyphPresentation.Data(ShapeOf(choice.Value)), color);
        if (field.Key is "notificationSoundName" or "blockedStatusSoundName")
            foreach (var sound in soundChoices)
                yield return new(sound.Name, sound.Name + (sound.IsUserSound ? " (user)" : ""));
    }

    private static StatusShape ShapeOf(string? raw) =>
        StatusShapes.FromWire(raw ?? "") ?? StatusShape.Circle;

    /// <summary>The catalog's spelling of a stored sound: the case may differ, and the name may end with ".wav".</summary>
    private string? CanonicalSound(string? stored)
    {
        string? Find(string? name) => soundChoices.FirstOrDefault(sound =>
            string.Equals(sound.Name, name, StringComparison.OrdinalIgnoreCase))?.Name;
        return Find(stored)
            ?? (stored?.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) == true ? Find(stored[..^4]) : null)
            ?? stored;
    }

    private string ColorHex(SettingField field) => editor.Value(field.Key)?.GetValue<string>() ?? (string)field.Default!;

    private FrameworkElement ColorControl(SettingField field, List<Action> refreshers)
    {
        var id = Id(field);
        var swatch = new Border { Width = 16, Height = 16, CornerRadius = new CornerRadius(3) };
        var text = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        var face = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        face.Children.Add(swatch);
        face.Children.Add(text);
        var button = new Button { Content = face, MinWidth = 112, HorizontalContentAlignment = HorizontalAlignment.Left };
        Identify(button, id, field.Label);
        var picker = new ColorPicker { IsAlphaEnabled = false, IsAlphaSliderVisible = false, IsAlphaTextInputVisible = false };
        Identify(picker, id + "-picker", field.Label);
        var accept = Button("Use color", id + "-accept");
        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(picker);
        panel.Children.Add(accept);
        var flyout = new Flyout { Content = panel };
        button.Flyout = flyout;
        flyout.Opening += (_, _) => picker.Color = Color(ColorHex(field));
        accept.Click += async (_, _) =>
        {
            flyout.Hide();
            var picked = picker.Color;
            await RunAsync(() => editor.SetAsync(field.Key, $"#{picked.R:X2}{picked.G:X2}{picked.B:X2}"));
        };
        refreshers.Add(() =>
        {
            text.Text = ColorHex(field).ToUpperInvariant();
            swatch.Background = new SolidColorBrush(Color(text.Text));
        });
        return button;
    }

    private FrameworkElement DirectoryControl(SettingField field, List<Action> refreshers)
    {
        var id = Id(field);
        var path = new TextBlock { Style = AppStyle("SettingsSecondaryTextStyle"), MaxWidth = 300,
            TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetAutomationId(path, id);
        var choose = Button("Choose…", id + "-choose");
        choose.Click += async (_, _) =>
        {
            string? folder = null;
            await AttemptAsync(async () =>
            {
                var picker = new Windows.Storage.Pickers.FolderPicker();
                picker.FileTypeFilter.Add("*");
                WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
                folder = (await picker.PickSingleFolderAsync())?.Path;
            });
            if (folder is not null) await RunAsync(() => editor.SetAsync(field.Key, folder));
        };
        refreshers.Add(() =>
        {
            path.Text = editor.Value(field.Key)?.GetValue<string>()
                ?? (field.Key == "configDirectory" ? coordinator.StateDirectory : "Not set");
            ToolTipService.SetToolTip(path, path.Text);
        });
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        panel.Children.Add(path);
        panel.Children.Add(choose);
        return panel;
    }

    private FrameworkElement InterfaceControl(SettingField field, InterfaceElementSection section, List<Action> refreshers)
    {
        var grid = new Grid { ColumnSpacing = 24 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(250) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(250) });
        var index = 0;
        foreach (var element in InterfaceElementExtensions.SettingsOrder(section))
        {
            if (index % 2 == 0) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var label = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            // a text element has no icon but keeps the space, so the names line up
            label.Children.Add(new Border { Width = 18, Child = ElementIcon(element) });
            label.Children.Add(new TextBlock { Text = element.DisplayName() });
            var check = new CheckBox { Content = label };
            Identify(check, Id(field) + "-" + element.RawValue(), element.DisplayName());
            check.Click += async (_, _) =>
            {
                var visible = check.IsChecked == true;
                await RunAsync(() => editor.SetInterfaceVisibleAsync(element, visible));
            };
            refreshers.Add(() => check.IsChecked = !editor.Draft.IsInterfaceElementHidden(element));
            Grid.SetRow(check, index / 2);
            Grid.SetColumn(check, index % 2);
            grid.Children.Add(check);
            index++;
        }
        return grid;
    }

    private static FrameworkElement? ElementIcon(InterfaceElement element)
    {
        if (InterfaceElementIcon.Glyph(element) is { } glyph) return new FontIcon { Glyph = glyph, FontSize = 14 };
        if (InterfaceElementIcon.PathData(element) is not { } data) return null;
        return new Microsoft.UI.Xaml.Shapes.Path { Style = AppStyle("SettingsElementPathStyle"),
            Data = (Geometry)XamlBindingHelper.ConvertValue(typeof(Geometry), data) };
    }

    private FrameworkElement LayoutPairControl(string id, List<Action> refreshers)
    {
        var choice = editor.LayoutPair(InstalledLayoutsOrEmpty());
        // a change queued behind another one starts from what that one saved
        void Reread() => choice = editor.LayoutPair(InstalledLayoutsOrEmpty());
        var automatic = new RadioButton { Content = "Automatic", GroupName = id, MinWidth = 0 };
        var pair = new RadioButton { Content = "Pair", GroupName = id, MinWidth = 0 };
        Identify(automatic, id + "-automatic", "Automatic");
        Identify(pair, id + "-pair", "Pair");
        automatic.Checked += async (_, _) =>
        {
            if (Ignore(choice.IsAutomatic)) return;
            await RunAsync(() => editor.SetLayoutConversionPairAsync(choice.SelectAutomatic().ToSetting()));
        };
        // a saved value that shows as Automatic (a pair naming a missing layout, or a value of the wrong
        // shape) leaves that radio already checked, so Checked never fires for it and only a click can remove the key
        automatic.Click += async (_, _) =>
        {
            if (closed || !choice.IsAutomatic || !editor.HasStoredLayoutConversionPair) return;
            await RunAsync(() => editor.SetLayoutConversionPairAsync(null));
        };
        pair.Checked += async (_, _) =>
        {
            if (Ignore(!choice.IsAutomatic)) return;
            await RunAsync(() => editor.SetLayoutConversionPairAsync(choice.SelectPair().ToSetting()));
        };
        var first = LayoutCombo(id + "-first", "First layout", () => choice.First,
            picked => { Reread(); return choice.PickFirst(picked); });
        var second = LayoutCombo(id + "-second", "Second layout", () => choice.Second,
            picked => { Reread(); return choice.PickSecond(picked); });
        refreshers.Add(() =>
        {
            Reread();
            automatic.IsChecked = choice.IsAutomatic;
            pair.IsChecked = !choice.IsAutomatic;
            pair.IsEnabled = choice.CanChoosePair;
            Show(first, choice.First);
            Show(second, choice.Second);
        });
        void Show(ComboBox combo, string? selectedId)
        {
            combo.Visibility = choice.IsAutomatic ? Visibility.Collapsed : Visibility.Visible;
            if (combo.ItemsSource is not IReadOnlyList<KeyboardLayoutInfo> shown || !shown.SequenceEqual(choice.Options))
                combo.ItemsSource = choice.Options;
            combo.SelectedItem = choice.Options.FirstOrDefault(option => option.Id == selectedId);
        }
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16 };
        foreach (var child in new UIElement[] { automatic, pair, first, second }) panel.Children.Add(child);
        return panel;
    }

    private ComboBox LayoutCombo(string id, string label, Func<string?> current, Func<string, LayoutPairChoice> pick)
    {
        var combo = new ComboBox { Width = 190, DisplayMemberPath = nameof(KeyboardLayoutInfo.DisplayName) };
        Identify(combo, id, label);
        combo.SelectionChanged += async (_, _) =>
        {
            if (combo.SelectedItem is not KeyboardLayoutInfo picked || Ignore(picked.Id == current())) return;
            await RunAsync(() => editor.SetLayoutConversionPairAsync(pick(picked.Id).ToSetting()));
        };
        return combo;
    }

    private static IReadOnlyList<KeyboardLayoutInfo> InstalledLayoutsOrEmpty()
    {
        try { return new AgTerm.Terminal.Keyboard.WindowsKeyboardLayouts().InstalledInfo(); }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceError($"Settings window: installed keyboard layouts: {ex}");
            return [];
        }
    }

    private void AddKeymap(StackPanel panel, List<Action> refreshers)
    {
        // these two cards continue the tab's last section, "Configuration files"
        panel.Children.Add(ConfigFileCard("keymap.conf", "settings-keymap", "Reload keymap",
            async () => { await reloadKeymap(); await LoadShortcutsAsync(); }, () => keymapDiagnostics));
        panel.Children.Add(ConfigFileCard("hooks.conf", "settings-hooks", "Reload hooks",
            reloadHooks, hooksDiagnostics));
        panel.Children.Add(SectionHeader("Keyboard shortcuts"));
        var search = new AutoSuggestBox { PlaceholderText = "Search keyboard shortcuts", QueryIcon = new SymbolIcon(Symbol.Find) };
        Identify(search, "settings-shortcut-search", "Search keyboard shortcuts");
        search.TextChanged += (_, _) => { keybindings.SetQuery(search.Text); RenderShortcuts(); };
        panel.Children.Add(search);
        panel.Children.Add(shortcutRows);
        refreshers.Add(() => _ = ShowShortcutsAsync());
    }

    /// <summary>The problems found in a configuration file, and the button that reads it again. Null diagnostics mean
    /// that the file has not been read here yet.</summary>
    private Border ConfigFileCard(string file, string id, string action, Func<Task> read, Func<IReadOnlyList<string>?> diagnostics)
    {
        var result = new TextBlock { Style = AppStyle("SettingsHintTextStyle"), IsTextSelectionEnabled = true };
        AutomationProperties.SetAutomationId(result, id + "-diagnostics");
        void Show() => SetHint(result, diagnostics() is not { } lines ? null
            : lines.Count == 0 ? "No issues." : string.Join(Environment.NewLine, lines));
        var button = Button("Reload", id + "-reload");
        AutomationProperties.SetName(button, action);
        button.Click += async (_, _) => await AttemptAsync(async () => { await read(); Show(); });
        Show();
        showDiagnostics += Show;
        return Card(new TextBlock { Text = file, VerticalAlignment = VerticalAlignment.Center }, null, result, button, wide: false);
    }

    private async Task ShowShortcutsAsync()
    {
        try { await LoadShortcutsAsync(); }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceError($"Settings keymap list: {ex}");
            if (!closed) ShowError(ex);
        }
    }

    private async Task LoadShortcutsAsync()
    {
        var groups = await shortcuts();
        if (closed) return;
        keymapDiagnostics = [.. groups.Where(group => group.Name == "Diagnostics").SelectMany(group => group.Items)
            .Select(item => item.Id.Length > 0 ? $"{item.Id}: {item.Title}" : item.Title)];
        keybindings.Refresh([.. groups.Where(group => group.Name != "Diagnostics")]);
        RenderShortcuts();
        showDiagnostics?.Invoke();
    }

    private void RenderShortcuts()
    {
        shortcutRows.Children.Clear();
        if (globalHotkeyError() is { } message)
        {
            var diagnostic = new InfoBar { IsOpen = true, IsClosable = false,
                Severity = InfoBarSeverity.Error, Title = "Global hotkey unavailable", Message = message };
            Identify(diagnostic, "global-hotkey-error", "Global hotkey unavailable");
            shortcutRows.Children.Add(diagnostic);
        }
        foreach (var group in keybindings.Groups)
        {
            shortcutRows.Children.Add(new TextBlock { Text = group.Name, Style = AppStyle("SettingsSecondaryTextStyle"),
                Margin = new Thickness(0, 8, 0, 2) });
            var rows = new StackPanel { Spacing = 10 };
            foreach (var item in group.Items) rows.Children.Add(ShortcutRow(item));
            shortcutRows.Children.Add(new Border { Style = AppStyle("SettingsCardStyle"), Child = rows });
        }
        if (keybindings.Groups.Count == 0 && keybindings.Query.Length > 0)
            shortcutRows.Children.Add(new TextBlock { Text = "No shortcuts match.", Style = AppStyle("SettingsSecondaryTextStyle") });
    }

    private static Grid ShortcutRow(KeybindingRow item)
    {
        var row = new Grid { ColumnSpacing = 16 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(new TextBlock { Text = item.Title, TextWrapping = TextWrapping.Wrap });
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16 };
        Grid.SetColumn(right, 1);
        row.Children.Add(right);
        if (item.Status != "Default")
            right.Children.Add(new TextBlock { Text = item.Status, Style = AppStyle("SettingsSecondaryTextStyle"),
                MaxWidth = 280, TextWrapping = TextWrapping.Wrap });
        if (item.Shortcut.Length > 0) right.Children.Add(new TextBlock { Text = item.Shortcut });
        return row;
    }

    private static string Id(SettingField field) => "settings-" + field.Key;

    private static Style AppStyle(string key) => (Style)Application.Current.Resources[key];

    private static TextBlock SectionHeader(string text) => new() { Text = text, Style = AppStyle("BodyStrongTextBlockStyle"),
        Margin = new Thickness(0, 16, 0, 4) };

    private static void SetHint(TextBlock hint, string? text)
    {
        hint.Text = text ?? "";
        hint.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private static Button Button(string label, string id)
    {
        var button = new Button { Content = label };
        Identify(button, id, label);
        return button;
    }

    private static Windows.UI.Color Color(string hex) => AppSettings.IsHexColor(hex)
        ? ColorHelper.FromArgb(255, Convert.ToByte(hex.Substring(1, 2), 16), Convert.ToByte(hex.Substring(3, 2), 16), Convert.ToByte(hex.Substring(5, 2), 16))
        : Colors.Gray;
}

/// <summary>An entry of a Settings list. The glyph is set for a status shape.</summary>
public sealed record SettingOption(string? Value, string Label, string? GlyphData = null, string? GlyphColor = null);
