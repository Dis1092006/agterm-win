using System.Runtime.InteropServices;
using AgTerm.Core.Install;
using AgTerm.Core.Keymap;
using AgTerm.Core.Model;
using AgTerm.Xterm;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.UI.ViewManagement;

namespace AgTerm.App;

/// <summary>The Settings window: the list of tabs on the left, the open tab's rows on the right. A tab's controls are
/// built once. A saved change then updates them in place, so the focus and the scroll position stay.</summary>
internal sealed partial class SettingsWindow : Window
{
    private const int WindowWidth = 980;
    private const int WindowHeight = 760;
    private const int MinimumWidth = 820;
    private const int MinimumHeight = 480;

    private readonly SettingsCoordinator coordinator;
    private readonly SettingsEditor editor;
    private readonly SoundCatalog soundCatalog;
    private readonly WindowsNotificationSound notificationSounds;
    private IReadOnlyList<CatalogSound> soundChoices = [];
    private readonly UISettings uiSettings = new();
    private readonly Grid root = new() { Background = new SolidColorBrush(Colors.Transparent) };
    private readonly AppWindow appWindow;
    private readonly TitleBarTheming titleBarTheming;
    private readonly Func<Task<IReadOnlyList<KeybindingGroup>>> shortcuts;
    private readonly Func<Task> reloadKeymap;
    private readonly Func<Task> reloadHooks;
    private readonly Func<IReadOnlyList<string>> hooksDiagnostics;
    private readonly Func<string?> globalHotkeyError;
    private readonly Func<AgentResumeReport?> agentResume;
    private readonly NavigationView navigation = new() { PaneDisplayMode = NavigationViewPaneDisplayMode.Left,
        IsPaneToggleButtonVisible = false, IsBackButtonVisible = NavigationViewBackButtonVisible.Collapsed,
        IsSettingsVisible = false, OpenPaneLength = 210 };
    private readonly NavigationViewItem reload = new() { Content = "Reload from file", SelectsOnInvoked = false,
        Icon = new FontIcon { Glyph = "\uE72C" } };
    private readonly InfoBar error = new() { Severity = InfoBarSeverity.Error, Margin = new Thickness(24, 16, 24, 0) };
    private readonly Button retry = new() { Content = "Retry unsaved changes" };
    private readonly ContentControl content = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch,
        VerticalContentAlignment = VerticalAlignment.Stretch, IsTabStop = false };
    private readonly Dictionary<string, TabPage> pages = [];
    private TabPage? page;
    /// <summary>Shows the installed layouts again in the controls that list them.</summary>
    private readonly List<Action> layoutRefreshers = [];
    private readonly SemaphoreSlim operations = new(1, 1);
    private int pending;
    private bool refreshing;
    private bool closed;

    /// <summary>A built tab and the actions that show the current values in its controls.</summary>
    private sealed record TabPage(ScrollViewer View, List<Action> Refreshers);

    public SettingsWindow(SettingsCoordinator coordinator,
        Func<Task<IReadOnlyList<KeybindingGroup>>> shortcuts, Func<Task> reloadKeymap,
        Func<string?> globalHotkeyError, Func<Task> reloadHooks, Func<IReadOnlyList<string>> hooksDiagnostics,
        Func<AgentResumeReport?> agentResume)
    {
        this.coordinator = coordinator;
        this.shortcuts = shortcuts;
        this.reloadKeymap = reloadKeymap;
        this.reloadHooks = reloadHooks;
        this.hooksDiagnostics = hooksDiagnostics;
        this.globalHotkeyError = globalHotkeyError;
        this.agentResume = agentResume;
        editor = new SettingsEditor(coordinator);
        soundCatalog = new SoundCatalog(coordinator.StateDirectory);
        notificationSounds = new WindowsNotificationSound(soundCatalog);
        Title = "Settings - agterm-win";
        SystemBackdrop = new MicaBackdrop();
        var body = new Grid();
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        body.Children.Add(error);
        Grid.SetRow(content, 1);
        body.Children.Add(content);
        navigation.Content = body;
        foreach (var name in SettingsEditor.Tabs)
        {
            var item = new NavigationViewItem { Content = name, Tag = name, Icon = new FontIcon { Glyph = TabGlyph(name) } };
            Identify(item, "settings-tab-" + name.ToLowerInvariant().Replace(' ', '-'), name);
            navigation.MenuItems.Add(item);
        }
        navigation.FooterMenuItems.Add(reload);
        navigation.SelectionChanged += (_, args) =>
        {
            if (args.SelectedItem is NavigationViewItem { Tag: string tab }) ShowTab(tab);
        };
        navigation.ItemInvoked += async (_, args) =>
        {
            if (!ReferenceEquals(args.InvokedItemContainer, reload)) return;
            FlushSliders();
            await RunAsync(editor.ReloadAsync);
        };
        retry.Click += async (_, _) => await RunAsync(editor.SaveAsync);
        error.ActionButton = retry;
        Identify(reload, "settings-reload", "Reload from file");
        Identify(retry, "settings-retry", "Retry unsaved changes");
        root.Children.Add(navigation);
        Content = root;
        coordinator.Changed += OnSettingsChanged;
        Activated += OnActivated;
        Closed += (_, _) =>
        {
            FlushSliders();
            closed = true;
            coordinator.Changed -= OnSettingsChanged;
            uiSettings.ColorValuesChanged -= OnSystemAppearanceChanged;
        };
        var handle = WinRT.Interop.WindowNative.GetWindowHandle(this);
        appWindow = AppWindow.GetFromWindowId(Microsoft.UI.Win32Interop.GetWindowIdFromWindow(handle));
        titleBarTheming = new TitleBarTheming(
            dark => appWindow.TitleBar.PreferredTheme = dark ? TitleBarTheme.Dark : TitleBarTheme.Light,
            retry => DispatcherDelay.RunLater(DispatcherQueue, () => closed, retry));
        // AppWindow takes physical pixels
        SizeToDisplay(GetDpiForWindow(handle) / 96.0);
        ApplyThemeChrome();
        uiSettings.ColorValuesChanged += OnSystemAppearanceChanged;
        ShowError();
    }

    private void SizeToDisplay(double scale)
    {
        var area = DisplayArea.GetFromWindowId(appWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        if (appWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = Math.Min((int)(MinimumWidth * scale), area.Width);
            presenter.PreferredMinimumHeight = Math.Min((int)(MinimumHeight * scale), area.Height);
        }
        appWindow.Resize(new SizeInt32(Math.Min((int)(WindowWidth * scale), area.Width),
            Math.Min((int)(WindowHeight * scale), area.Height)));
    }

    private static string TabGlyph(string tab) => tab switch
    {
        "General" => "\uE713",
        "Appearance" => "\uE790",
        "Interface" => "\uE737",
        "Notifications" => "\uEA8F",
        "Agent Status" => "\uE9D9",
        _ => "\uE765",
    };

    private async Task LoadSoundsAsync()
    {
        try
        {
            var choices = await Task.Run(() => soundCatalog.Sounds);
            if (closed) return;
            soundChoices = choices;
            RefreshPage();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceWarning($"Could not load sound choices: {ex.Message}");
            if (!closed) ShowError(ex);
        }
    }

    public void ShowGeneral()
    {
        navigation.SelectedItem = navigation.MenuItems[0];
        _ = LoadSoundsAsync();
        Activate();
        WindowForeground.Raise(WinRT.Interop.WindowNative.GetWindowHandle(this));
    }

    private void OnSettingsChanged(SettingsApplicationState state)
    {
        if (!DispatcherQueue.TryEnqueue(() =>
        {
            if (closed) return;
            if (!state.IsApplying) ApplyThemeChrome();
            if (pending > 0) return;
            editor.Observe(state);
            if (!state.IsApplying) RefreshPage();
            ShowError();
        }))
            System.Diagnostics.Trace.TraceError("Settings window could not receive the shared settings state.");
    }

    private void ShowTab(string tab)
    {
        if (closed) return;
        if (!pages.TryGetValue(tab, out var built)) pages[tab] = built = BuildPage(tab);
        page = built;
        content.Content = built.View;
        RefreshPage();
    }

    /// <summary>Shows the current values in the open page's controls. The other pages catch up when they open.</summary>
    private void RefreshPage()
    {
        if (page is not null) Refresh(page.Refreshers);
    }

    private void Refresh(List<Action> refreshers)
    {
        if (closed || pending > 0) return;
        refreshing = true;
        try { foreach (var refresh in refreshers) refresh(); }
        finally { refreshing = false; }
    }

    // a layout may have been added or removed in the Windows settings meanwhile
    private void OnActivated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState != WindowActivationState.Deactivated) Refresh(layoutRefreshers);
    }

    /// <summary>True for a control event that is not a change by the user. While a change is being saved the editor
    /// does not have the latest value yet, so <paramref name="unchanged"/> counts only when none is.</summary>
    private bool Ignore(bool unchanged) => closed || refreshing || (pending == 0 && unchanged);

    /// <summary>Runs a settings change after the ones before it. The controls stay usable, and show the saved values
    /// once the last change is done.</summary>
    private async Task RunAsync(Func<Task> operation)
    {
        pending++;
        Exception? failure = null;
        await operations.WaitAsync();
        try { await operation(); }
        catch (Exception ex) { failure = ex; System.Diagnostics.Trace.TraceError($"Settings window: {ex}"); }
        operations.Release();
        pending--;
        if (closed) return;
        if (pending == 0)
        {
            ApplyThemeChrome();
            RefreshPage();
        }
        if (failure is not null || pending == 0) ShowError(failure);
    }

    /// <summary>Runs something that saves no setting, so it does not hold back a change made meanwhile.</summary>
    private async Task AttemptAsync(Func<Task> action)
    {
        try
        {
            await action();
            if (!closed) ShowError();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceError($"Settings window: {ex}");
            if (!closed) ShowError(ex);
        }
    }

    private void ShowError(Exception? failure = null)
    {
        failure ??= editor.Error;
        error.IsOpen = failure is not null;
        // a problem with the settings themselves stays until it is solved
        error.IsClosable = editor.Error is null;
        error.Title = failure is SettingsApplyException ? "Saved, but not applied to every window" : "Settings could not be updated";
        var next = editor.HasUnsavedChanges ? "Retry, or reload from file to discard the unsaved changes."
            : editor.Error is not null ? "Fix the problem, then reload from file." : "";
        error.Message = $"{failure?.GetBaseException().Message} {next}".Trim();
        retry.Visibility = editor.HasUnsavedChanges ? Visibility.Visible : Visibility.Collapsed;
    }

    private static void Identify(DependencyObject control, string id, string label)
    {
        AutomationProperties.SetAutomationId(control, id);
        AutomationProperties.SetName(control, label);
    }

    private bool SystemDark()
    {
        var color = uiSettings.GetColorValue(UIColorType.Background);
        return TerminalTheme.IsDarkColor($"#{color.R:X2}{color.G:X2}{color.B:X2}");
    }

    private void ApplyThemeChrome()
    {
        var presentation = LiveThemeSettings.Resolve(coordinator.State.Snapshot.Settings,
            ThemeCatalog.Default, SystemDark());
        root.RequestedTheme = presentation.UseDarkChrome ? ElementTheme.Dark : ElementTheme.Light;
        titleBarTheming.Set(presentation.UseDarkChrome);
    }

    private void OnSystemAppearanceChanged(UISettings sender, object args)
    {
        if (!DispatcherQueue.TryEnqueue(() => { if (!closed) ApplyThemeChrome(); }))
            System.Diagnostics.Trace.TraceError("Settings window could not receive the Windows appearance change.");
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);
}
