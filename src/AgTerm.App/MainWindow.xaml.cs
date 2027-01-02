using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using AgTerm.Core.Install;
using AgTerm.Core.Keymap;
using AgTerm.Core.Model;
using AgTerm.Core.Protocol;
using AgTerm.ControlServer;
using AgTerm.Terminal;
using AgTerm.Xterm;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.Web.WebView2.Core;
using Windows.Graphics;
using Windows.UI;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;
using Windows.UI.ViewManagement;

namespace AgTerm.App;

/// <summary>
/// The phase-4 window: the LIVE control host (named-pipe control plane over a real AppStore) with
/// ONE WebView2 hosting every session's xterm.js pane (bridge v2) — the selected session's pane is
/// shown, the rest stay mounted in the shared page (keep-alive, like upstream). All control/host
/// logic lives in AgTerm.Xterm / AgTerm.ControlServer and is covered by tests; this shell owns
/// only WinUI wiring.
///
/// Threading: the host is constructed and disposed OFF the UI thread — realization blocks its
/// calling thread while the pane is created on the UI thread, so those calls must never run there.
/// </summary>
public sealed partial class MainWindow : Window
{
    private readonly LiveApplicationHost _applicationHost;
    private readonly Guid _windowId;
    private readonly Dictionary<string, XtermPaneSurface> _surfaces = new(); // UI-thread confined; keyed by pane token
    private readonly AppWindow _appWindow;
    private readonly TitleBarTheming _titleBarTheming;
    private readonly FullscreenController _fullscreen;
    private readonly TitleBarReveal _titleBarReveal;
    private readonly DispatcherTimer _activationClickReleaseTimer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private bool _activationClickInProgress;
    private bool _activationShieldCaptured;
    private readonly WindowFrameStore _frames = new();
    private readonly WindowFrameTracker _frameTracker = new();
    private RectInt32? _shownFrame;
    private readonly CancellationTokenSource _bootstrapCancellation = new();
    private CancellationTokenSource? _notificationBannerCancellation;
    private readonly TaskCompletionSource<LiveControlHost> _hostReady =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<object?> _closedCompletion =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private CancellationTokenSource _pageAttemptCancellation = new();
    private readonly TerminalPageLifecycle<XtermPage> _pageLifecycle;
    private Task<XtermPage> _pageTask;
    private bool _pageBooted;
    private readonly FailureNoticeGate _failureNotices = new(); // UI-thread confined, like the banner
    private readonly TerminalLayoutCoordinator _layoutCoordinator; // UI-thread confined
    private readonly WindowCloseCoordinator _closeCoordinator;
    private readonly PaletteTransitionCoordinator _paletteTransitions = new();
    private readonly ContentDialogCoordinator _contentDialogs = new();
    private readonly CustomCommandProcessRunner _customCommandRunner;
    private readonly HotkeyGenerationRegistry _hotkeyStates = new();
    private readonly SemaphoreSlim _hotkeyManifestGate = new(1, 1);
    private readonly SettingsStore _settingsStore;
    private readonly SettingsReloadCoordinator _settingsReloadCoordinator;
    private readonly SemaphoreSlim _settingsSubscriptionGate = new(1, 1);
    private IDisposable? _settingsSubscription;
    private readonly ThemeCatalog _themeCatalog = ThemeCatalog.Default;
    private readonly UISettings _uiSettings = new();
    private readonly AccessibilitySettings _accessibilitySettings = new();
    private LiveThemePresentation _chromePresentation;
    private AppSettings _chromeSettings;
    private readonly WindowsAppNotificationPresenter _notificationPresenter;
    private LiveNotificationTarget? _notificationBannerTarget;
    private readonly WindowsNotificationSound _notificationSounds;
    private readonly SemaphoreSlim _themeApplyGate = new(1, 1);
    private AppSettings _settings; // UI-thread confined
    // what the titles show: the dashboard, or a session's title (null: no session, an empty window)
    private bool _dashboardTitle;
    private string? _sessionTitle;
    // the window's user-set name (null for an auto "window N" name), from window.rename
    private string? _customWindowName;
    // zoom and the dashboard strip the title bar and hide the sidebar (ApplyModalChrome); UI-thread confined
    private ModalChromeMode _modalChrome = ModalChromeMode.None;
    private bool _sidebarVisible = true;
    private bool _sidebarToggleShown = true;
    // what the title bar buttons draw, from the latest sidebar snapshot
    private TitleBarState _titleBarState = TitleBarState.Empty;
    private readonly AttentionFeed _attentionFeed;
    private AttentionSnapshot _attention = AttentionSnapshot.Empty; // UI-thread confined
    // the armed keymap, for the shortcut each chrome button's tooltip names
    private Keymap _keymap = Keymap.Empty;
    private IReadOnlyList<KeymapDiagnostic> _keymapDiagnostics = [];
    private Task _keymapReloadApplication = Task.CompletedTask;
    private Action<Keymap>? _keymapReloadHandler;
    private HotkeyManifest? _keybindingsManifest;
    private readonly PaletteAutoFollowLease _keybindingsAutoFollow = new();
    // the Ctrl-Tab switcher; the page's switch flag mirrors IsActive once a key has been handled
    private readonly SessionSwitcher _switcher = new();
    private RendererSettingsSnapshot _rendererSettings; // UI-thread confined
    private bool _systemDark; // UI-thread confined
    private readonly TerminalAskNavigator _terminalAsks = new TerminalAskNavigator(); // UI-thread confined
    private string? _focusedAskId; // UI-thread confined
    private (Guid SessionId, string AskId, AskDraft Draft)? _pendingAskDraft; // UI-thread confined
    private bool _askDraftWriterRunning; // UI-thread confined
    private TerminalHudPlacement? _presentedHud; // UI-thread confined
    // the pages of the window's overlay slots; null until the host is up
    private HtmlOverlayRegistry? _htmlPages; // UI-thread confined
    private Task<CoreWebView2Environment>? _htmlPageEnvironment; // UI-thread confined
    private HtmlOverlay? _shownHtmlOverlay; // UI-thread confined
    private Dictionary<Guid, PlacedPanePage> _shownPanePages = []; // UI-thread confined
    private IReadOnlyList<PaneRect> _paneRects = []; // UI-thread confined
    private bool _sessionBackdropMuted; // what the terminal page was told last; UI-thread confined
    private readonly HashSet<Guid> _wiredHtmlPages = []; // UI-thread confined
    private readonly Dictionary<Guid, WinRtHtmlPageView> _htmlPageViews = []; // UI-thread confined
    private HtmlPageKeyboardHook? _pageKeyboard; // UI-thread confined
    private LiveControlHost? _host;
    private SidebarController? _sidebar;
    private KeymapEditOverlay? _keymapEditOverlay;
    private KeymapEditOverlay? _hooksEditOverlay;
    private WindowCommandRouter? _commandRouter; // UI-thread confined
    private string? _hotkeySourcePaneId; // the page pane that received the chord being executed
    private LiveSelectionSnapshot _selection = new(null, null); // UI-thread confined
    private SidebarSnapshot? _latestSidebarSnapshot; // UI-thread confined
    private string? _acceptedPaneId; // UI-thread confined
    private Guid? _selectedSessionId; // UI-thread confined
    private long _layoutGeneration; // UI-thread confined
    private long _searchPresentationGeneration; // UI-thread confined
    private AppWindowPresenterKind _restorePresenterKind = AppWindowPresenterKind.Default;
    private bool _draggingDivider;
    private bool _closeWithoutShutdown;
    private Guid? _pendingCloseId;
    private readonly PaletteAutoFollowLease _paletteAutoFollow = new();
    private string? _shownPickId;
    private string? _shownAskId;
    private bool _windowIsActive;
    private bool _sidebarRenaming;
    private bool _sidebarPopupOpen;
    private bool _recentSessionsOpen;
    private bool _customCommandsOpen;
    private bool _appMenuOpen;
    private readonly MenuItemRuns<Microsoft.UI.Xaml.Controls.Primitives.FlyoutBase> _menuItemRuns = new();
    private bool _editingText;
    private int _nativeDialogs;
    private readonly DeferredTerminalFocus _terminalFocus = new();
    private WindowPaletteMode? _openPaletteMode;
    private readonly ThemePalettePreview _themePreview;
    private readonly ThemePalettePreview _workspaceThemePreview;
    // the workspace the theme palette is open for; null unless the palette is in WorkspaceTheme mode
    private Guid? _workspaceThemeTarget;
    // the workspace the icon palette is open for; null while it is closed
    private Guid? _workspaceIconTarget;
    private readonly PaneThemeAssigner _paneThemes;
    private readonly PaneBackgroundAssigner _paneBackgrounds = new();
    // the selected workspace's theme background; null while the global theme's background applies
    private string? _terminalBackground;

    private sealed record StartupState(
        LiveSelectionSnapshot Selection,
        IReadOnlyList<XtermPaneSurface> CommittedSurfaces);

    public MainWindow(LiveApplicationHost applicationHost, Guid windowId)
    {
        _applicationHost = applicationHost;
        _customCommandRunner = new CustomCommandProcessRunner(usage: _applicationHost.CustomCommandUsage);
        _windowId = windowId;
        _settingsStore = new SettingsStore();
        _settings = _applicationHost.Settings.State.Snapshot.Settings;
        _systemDark = IsSystemAppearanceDark();
        var initialTheme = LiveThemeSettings.Resolve(Shown(_settings), _themeCatalog, _systemDark);
        _rendererSettings = initialTheme.RendererSettings;
        _paneThemes = new PaneThemeAssigner(_themeCatalog.Resolve);

        InitializeComponent();
        Sidebar.RenameStateChanged += editing =>
        {
            _sidebarRenaming = editing;
            RefreshUiAutoFollowSuppression();
        };
        Sidebar.PopupStateChanged += open =>
        {
            _sidebarPopupOpen = open;
            RefreshUiAutoFollowSuppression();
        };
        Sidebar.NativeDialogStateChanged += open =>
        {
            _nativeDialogs += open ? 1 : -1;
            RefreshUiAutoFollowSuppression();
        };
        RecentSessionsFlyout.Closed += (_, _) =>
        {
            _recentSessionsOpen = false;
            RefreshUiAutoFollowSuppression();
        };
        CustomCommandsFlyout.Closed += (_, _) =>
        {
            _customCommandsOpen = false;
            RefreshUiAutoFollowSuppression();
        };
        AppMenuFlyout.Closed += (_, _) =>
        {
            _appMenuOpen = false;
            RefreshUiAutoFollowSuppression();
        };
        ReturnFocusOnDismiss(AppMenuFlyout, AppMenuButton);
        ReturnFocusOnDismiss(RecentSessionsFlyout, RecentSessionsButton);
        ReturnFocusOnDismiss(CustomCommandsFlyout, CustomCommandsButton);
        Content.GettingFocus += (_, args) =>
        {
            _editingText = args.NewFocusedElement is TextBox or PasswordBox or RichEditBox;
            RefreshUiAutoFollowSuppression();
        };
        _activationClickReleaseTimer.Tick += (_, _) => RefreshActivationShield();
        RefreshActivationShield();
        InstallCommandLineToolItem.Text = InstallerCommands.InstallCommandLineTool;
        InstallAgentSkillItem.Text = InstallerCommands.InstallAgentSkill;
        InstallAgentStatusHooksItem.Text = InstallerCommands.InstallAgentStatusHooks;
        ApplyInterfaceElements(_settings);
        _switcher.Changed += OnSwitcherChanged;
        _notificationPresenter = ((App)Application.Current).NotificationPresenter;
        _notificationSounds = new WindowsNotificationSound(new SoundCatalog(_applicationHost.Settings.StateDirectory),
            new NotificationSuppression(new WindowsNotificationSuppressionSources()));
        ApplyOverlayPanelBackground(_settings);
        if (ThemeCatalogFailureNotice.From(_themeCatalog.Errors) is { } themeFilesFailure)
            ShowFailure(themeFilesFailure);
        _uiSettings.ColorValuesChanged += OnSystemColorValuesChanged;
        _uiSettings.AdvancedEffectsEnabledChanged += OnAdvancedEffectsEnabledChanged;
        var themePreviewScheduler = new DispatcherThemePreviewScheduler(
            DispatcherQueue,
            task => ObserveTaskFault(task, "Theme preview failed"));
        _themePreview = new ThemePalettePreview(themePreviewScheduler, ShowThemePreviewAsync, ShowSavedThemeAsync);
        // its own debounce, so one palette's cancel never drops the other's pending show
        var workspaceThemePreviewScheduler = new DispatcherThemePreviewScheduler(
            DispatcherQueue,
            task => ObserveTaskFault(task, "Workspace theme preview failed"));
        _workspaceThemePreview = new ThemePalettePreview(
            workspaceThemePreviewScheduler,
            ShowWorkspaceThemePreviewAsync,
            ShowSavedWorkspaceThemesAsync);
        PaletteOverlay.SelectionChanged += OnPaletteSelectionChanged;
        // the display mode is set by a visual state and the width by a drag, so the properties are watched
        ShellSplitView.RegisterPropertyChangedCallback(SplitView.IsPaneOpenProperty, OnSidebarPlacementChanged);
        ShellSplitView.RegisterPropertyChangedCallback(SplitView.DisplayModeProperty, OnSidebarPlacementChanged);
        ShellSplitView.RegisterPropertyChangedCallback(SplitView.OpenPaneLengthProperty, OnSidebarPlacementChanged);
        OnSidebarPlacementChanged(ShellSplitView, SplitView.OpenPaneLengthProperty);
        PaletteOverlay.ItemAccepted += item => ObserveTaskFault(
            HandlePaletteItemAcceptedAsync(item),
            "Palette item acceptance failed");
        PaletteOverlay.Cancelled += () => ObserveTaskFault(HandlePaletteCancelledAsync(), "Palette cancellation failed");
        IconPaletteOverlay.SelectionChanged += OnIconPaletteSelectionChanged;
        IconPaletteOverlay.Accepted += iconName => ObserveTaskFault(
            HandleIconPaletteAcceptedAsync(iconName),
            "Icon palette acceptance failed");
        IconPaletteOverlay.Cancelled += () => ObserveTaskFault(
            _paletteTransitions.RunAsync(() => FinishPaletteCloseAsync()),
            "Icon palette cancellation failed");
        KeybindingsOverlay.CloseRequested += () => ObserveTaskFault(
            _paletteTransitions.RunAsync(() => CloseKeybindingsAsync()), "Keyboard shortcuts close failed");
        AskOverlay.Answered += (askId, index) => ObserveTaskFault(HandleAskAnsweredAsync(askId, index), "Ask answer failed");
        AskOverlay.Escaped += askId => ObserveTaskFault(HandleAskEscapedAsync(askId), "Ask dismissal failed");
        AskOverlay.DraftChanged += (askId, draft) => _host?.Host.Actions.Pick.UpdateAskDraft(askId, saved => saved.CopyFrom(draft));
        _contentDialogs.DialogClosed += FocusModalAfterContentDialog;
        TerminalView.SizeChanged += OnTerminalViewSizeChanged;
        _settingsReloadCoordinator = new SettingsReloadCoordinator(
            load: cancellationToken => Task.Run(() => _settingsStore.ReadStrict().Settings, cancellationToken),
            runOnUi: work =>
            {
                if (!DispatcherQueue.TryEnqueue(() => work()))
                    throw new InvalidOperationException("Failed to enqueue settings reload.");
            },
            apply: settings => ApplySettingsAsync(settings),
            error: ReportSettingsReloadFailure);
        _applicationHost.Settings.Changed += OnSettingsChanged;
        _attentionFeed = new AttentionFeed(_applicationHost,
            action => DispatcherQueue.TryEnqueue(() => action()), ApplyAttention);
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        _titleBarReveal = new TitleBarReveal(() => IsMinimized, ShowTitleBar, LayOutTitleBar);
        AppTitleBar.Loaded += (_, _) =>
        {
            ApplyInterfaceElements(_settings);
            ApplyShortcutHints();
            _titleBarReveal.Loaded();
        };
        AppTitleBar.PaneToggleRequested += (_, _) =>
        {
            var router = _commandRouter;
            if (router is null)
                return;

            ObserveTaskFault(
                router.ExecuteAsync(BuiltinAction.ToggleSidebar),
                "Title bar toggle sidebar failed");
        };
        var nativeWindowId = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(
            WinRT.Interop.WindowNative.GetWindowHandle(this));
        _appWindow = AppWindow.GetFromWindowId(nativeWindowId);
        _titleBarTheming = new TitleBarTheming(ApplyTitleBarTheme,
            retry => DispatcherDelay.RunLater(DispatcherQueue, () => _closedCompletion.Task.IsCompleted, retry));
        ApplyChromeColors(initialTheme, _settings);
        ApplyAppIcon();
        _fullscreen = new FullscreenController(ApplyFullscreen, PresentFullscreenChrome);
        _appWindow.Changed += OnAppWindowChanged;
        RestoreWindowFrame();
        Activated += OnWindowActivated;
        _pageLifecycle = new TerminalPageLifecycle<XtermPage>(
            BootPageAsync, TimeSpan.FromSeconds(12), ReportPageInitializationFailure,
            () => ObserveTaskFault(ShowLateTerminalPageAsync(), "Late terminal page failed"));
        _pageTask = _pageLifecycle.Current;
        _layoutCoordinator = new TerminalLayoutCoordinator(async layout =>
        {
            var page = await _pageTask;
            return await page.ApplyLayoutAsync(layout);
        });
        _layoutCoordinator.LayoutAccepted += (_, layout) =>
        {
            _modalChrome = ModalWindowChrome.ModeOf(layout);
            ApplyModalChrome();
            switch (layout)
            {
                case TerminalLayout.Single single:
                    ApplyAcceptedBaseLayout(single, single.PaneId);
                    break;
                case TerminalLayout.Zoomed zoomed:
                    ApplyAcceptedBaseLayout(zoomed, zoomed.PaneId);
                    break;
                case TerminalLayout.Dashboard dashboard:
                    SetAcceptedPane(dashboard.Cells
                        .First(cell => cell.ControlRef == dashboard.HighlightedControlRef)
                        .PaneId);
                    ShowDashboardTitle();
                    AppTitleBar.Subtitle = string.Empty;
                    break;
                case TerminalLayout.Split split:
                    ApplyAcceptedBaseLayout(split, split.FocusedPaneId);
                    break;
                case TerminalLayout.Layered layered:
                    if (layered.BaseLayout is TerminalLayout.Empty)
                    {
                        SetAcceptedPane(layered.Layer.PaneId);
                        FocusActiveTerminal();
                        ShowSessionTitle(null);
                        AppTitleBar.Subtitle = string.Empty;
                    }
                    else
                    {
                        ApplyAcceptedBaseLayout(layered.BaseLayout, layered.Layer.PaneId);
                    }
                    break;
                case TerminalLayout.Empty:
                    SetAcceptedPane(null);
                    ShowSessionTitle(_selection.IsPage ? _selection.DisplayName : null);
                    AppTitleBar.Subtitle = string.Empty;
                    break;
            }
        };
        _closeCoordinator = new WindowCloseCoordinator(
            ShutdownForCloseAsync,
            work =>
            {
                if (!DispatcherQueue.TryEnqueue(() => work()))
                    throw new InvalidOperationException("Failed to enqueue final window close.");
            },
            Close,
            ex => System.Diagnostics.Debug.WriteLine($"Window shutdown failed: {ex}"));
        _appWindow.Closing += OnAppWindowClosing;
        Closed += (_, _) =>
        {
            _closedCompletion.TrySetResult(null);
            _appWindow.Closing -= OnAppWindowClosing;
            _appWindow.Changed -= OnAppWindowChanged;
            Activated -= OnWindowActivated;
            _activationClickReleaseTimer.Stop();
            _pageKeyboard?.Dispose();
            _uiSettings.ColorValuesChanged -= OnSystemColorValuesChanged;
            _uiSettings.AdvancedEffectsEnabledChanged -= OnAdvancedEffectsEnabledChanged;
            PaletteOverlay.SelectionChanged -= OnPaletteSelectionChanged;
            _themePreview.Abandon();
            _workspaceThemePreview.Abandon();
            _bootstrapCancellation.Cancel();
            _pageAttemptCancellation.Cancel();
            _pageAttemptCancellation.Dispose();
            _notificationBannerCancellation?.Cancel();
            _notificationBannerCancellation?.Dispose();
            _contentDialogs.Dispose();
            _settingsReloadCoordinator.Dispose();
            _settingsSubscription?.Dispose();
            _keymapEditOverlay?.Dispose();
            _hooksEditOverlay?.Dispose();
            _applicationHost.Settings.Changed -= OnSettingsChanged;
            _attentionFeed.Dispose();
            _layoutCoordinator.Dispose();
            ObserveTaskFault(
                Task.Run(() => _host?.Dispose()),
                "Window closed disposal failed");
        };
        ObserveTaskFault(StartHostAsync(), "StartHostAsync failed");
    }

    internal Task Ready => _hostReady.Task;

    internal Guid WindowId => _windowId;

    internal void ActivateWindow()
    {
        RestoreIfMinimized();
        Activate();
        WindowForeground.Raise(WinRT.Interop.WindowNative.GetWindowHandle(this));
        ((App)Application.Current).NoteTaskbarWindowRaised(
            WinRT.Interop.WindowNative.GetWindowHandle(this));
    }

    // SetForegroundWindow leaves a minimized window in the taskbar
    private void RestoreIfMinimized()
    {
        if (_appWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter)
            presenter.Restore(activateWindow: true);
    }

    private bool IsMinimized =>
        _appWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized };

    internal Task RequestManagedCloseAsync()
    {
        _closeCoordinator.ShouldCancelClose();
        return _closedCompletion.Task;
    }

    internal Task CloseFailedOpenAsync()
    {
        _closeWithoutShutdown = true;
        Close();
        return _closedCompletion.Task;
    }

    internal LiveWindowPresentation CaptureWindowPresentation()
    {
        var position = _appWindow.Position;
        var size = _appWindow.Size;
        var frame = new RectInt32(position.X, position.Y, size.Width, size.Height);
        // a minimized window sits at -32000; report the frame it comes back to
        var minimized = IsMinimized;
        if (minimized && _shownFrame is { } shown)
            frame = shown;
        var displays = DisplayArea.FindAll();
        var currentDisplay = minimized
            ? DisplayArea.GetFromRect(frame, DisplayAreaFallback.Nearest)
            : DisplayArea.GetFromWindowId(_appWindow.Id, DisplayAreaFallback.Primary);
        var displayIndex = Enumerable.Range(0, displays.Count)
            .FirstOrDefault(index => displays[index].DisplayId.Equals(currentDisplay.DisplayId));
        var scale = DisplayScale(currentDisplay);
        var displayBounds = currentDisplay.OuterBounds;
        return new LiveWindowPresentation(
            LiveWindowGeometry.Capture(
                frame.X,
                frame.Y,
                frame.Width,
                frame.Height,
                displayIndex,
                DisplayMetrics(displayBounds, scale)),
            Fullscreen: _appWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen,
            Zoomed: _appWindow.Presenter is OverlappedPresenter presenter
                && presenter.State == OverlappedPresenterState.Maximized,
            Minimized: IsMinimized);
    }

    /// <summary>Minimizes to the taskbar or restores without activating. Windows has no minimize for a
    /// full screen presenter, so that answers FullScreen, after the already-in-state check.</summary>
    internal LiveWindowMinimizeResult MinimizeWindow(ControlToggleMode mode)
    {
        var minimized = IsMinimized;
        var desired = mode.DesiredValue(minimized);
        if (desired == minimized)
            return new LiveWindowMinimizeResult(LiveWindowMinimizeStatus.Applied, desired);
        if (_appWindow.Presenter is not OverlappedPresenter presenter)
            return new LiveWindowMinimizeResult(LiveWindowMinimizeStatus.FullScreen, desired);
        if (desired)
            presenter.Minimize();
        else
            presenter.Restore(activateWindow: false);
        return new LiveWindowMinimizeResult(LiveWindowMinimizeStatus.Applied, desired);
    }

    internal LiveWindowSize ResizeWindow(int width, int height)
    {
        var display = DisplayArea.GetFromWindowId(_appWindow.Id, DisplayAreaFallback.Primary);
        var scale = DisplayScale(display);
        var maximumWidth = Math.Max(1, LiveWindowGeometry.ToPoints(display.WorkArea.Width, scale));
        var maximumHeight = Math.Max(1, LiveWindowGeometry.ToPoints(display.WorkArea.Height, scale));
        var minimumWidth = Math.Min(320, maximumWidth);
        var minimumHeight = Math.Min(240, maximumHeight);
        _appWindow.Resize(new SizeInt32(
            LiveWindowGeometry.ToPixels(Math.Clamp(width, minimumWidth, maximumWidth), scale),
            LiveWindowGeometry.ToPixels(Math.Clamp(height, minimumHeight, maximumHeight), scale)));
        // read the frame back, rounded the way window.list geometry is
        var applied = _appWindow.Size;
        return new LiveWindowSize(
            LiveWindowGeometry.ToPoints(applied.Width, scale),
            LiveWindowGeometry.ToPoints(applied.Height, scale));
    }

    internal LiveWindowMoveResult MoveWindow(int x, int y, int? display)
    {
        var displays = DisplayArea.FindAll();
        var currentDisplay = DisplayArea.GetFromWindowId(
            _appWindow.Id,
            DisplayAreaFallback.Primary);
        var currentIndex = Enumerable.Range(0, displays.Count)
            .FirstOrDefault(index => displays[index].DisplayId.Equals(currentDisplay.DisplayId));
        var targetIndex = display ?? currentIndex;
        if (targetIndex < 0 || targetIndex >= displays.Count)
            return new LiveWindowMoveResult(false, displays.Count);

        var target = displays[targetIndex];
        var scale = DisplayScale(target);
        var displayBounds = target.OuterBounds;
        var position = LiveWindowGeometry.ClampMove(
            x,
            y,
            _appWindow.Size.Width,
            _appWindow.Size.Height,
            DisplayMetrics(displayBounds, scale));
        _appWindow.Move(new PointInt32(position.X, position.Y));
        return new LiveWindowMoveResult(true, displays.Count);
    }

    internal void ToggleWindowZoom()
    {
        if (_appWindow.Presenter is not OverlappedPresenter presenter)
            return;
        if (presenter.State == OverlappedPresenterState.Maximized)
            presenter.Restore();
        else
            presenter.Maximize();
    }

    internal void ToggleWindowFullscreen() => _fullscreen.Toggle();

    private static LiveDisplayMetrics DisplayMetrics(RectInt32 bounds, double scale) =>
        new(bounds.X, bounds.Y, bounds.Width, bounds.Height, scale);

    // runs before the first Activate, so the window never shows at the default place first
    private void RestoreWindowFrame()
    {
        if (_frames.Load(_windowId) is { } saved)
        {
            var displays = DisplayArea.FindAll();
            var primaryId = DisplayArea.Primary.DisplayId;
            var frameDisplays = Enumerable.Range(0, displays.Count)
                .Select(index => new FrameDisplay(
                    PixelRectOf(displays[index].OuterBounds),
                    PixelRectOf(displays[index].WorkArea),
                    DisplayScale(displays[index])))
                .ToArray();
            var primaryIndex = Enumerable.Range(0, displays.Count)
                .FirstOrDefault(index => displays[index].DisplayId.Equals(primaryId));
            var bounds = WindowFrameRestore.Constrain(saved.Bounds, frameDisplays, primaryIndex);
            MoveAndResizeOnTargetDisplay(new RectInt32(bounds.X, bounds.Y, bounds.Width, bounds.Height));
            if (saved.Maximized && _appWindow.Presenter is OverlappedPresenter presenter)
                presenter.Maximize();
        }
        ObserveWindowFrame();
    }

    // the window is created on the primary display; moving it to a display with another scale makes
    // Windows rescale it to keep its size in points, so the saved pixels go on again once it is there
    private void MoveAndResizeOnTargetDisplay(RectInt32 bounds)
    {
        _appWindow.MoveAndResize(bounds);
        if (_appWindow.Size.Width != bounds.Width || _appWindow.Size.Height != bounds.Height)
            _appWindow.MoveAndResize(bounds);
    }

    private void ObserveWindowFrame()
    {
        var state = _appWindow.Presenter switch
        {
            OverlappedPresenter { State: OverlappedPresenterState.Maximized } => WindowShowState.Maximized,
            OverlappedPresenter { State: OverlappedPresenterState.Minimized } => WindowShowState.Minimized,
            OverlappedPresenter => WindowShowState.Normal,
            _ => WindowShowState.FullScreen,
        };
        var position = _appWindow.Position;
        var size = _appWindow.Size;
        if (state != WindowShowState.Minimized)
            _shownFrame = new RectInt32(position.X, position.Y, size.Width, size.Height);
        _frameTracker.Observe(state, new PixelRect(position.X, position.Y, size.Width, size.Height));
    }

    // a frame that cannot be written only costs the default placement on the next open
    private void SaveWindowFrame()
    {
        if (_frameTracker.Frame is not { } frame)
            return;
        try
        {
            _frames.Save(_windowId, frame);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning($"Window frame save failed: {ex.Message}");
        }
    }

    private static PixelRect PixelRectOf(RectInt32 rect) => new(rect.X, rect.Y, rect.Width, rect.Height);

    private static double DisplayScale(DisplayArea display)
    {
        var bounds = display.OuterBounds;
        var monitor = NativeMethods.MonitorFromPoint(
            new NativePoint(
                bounds.X + bounds.Width / 2,
                bounds.Y + bounds.Height / 2),
            NativeMethods.MonitorDefaultToNearest);
        if (monitor != IntPtr.Zero
            && NativeMethods.GetDpiForMonitor(
                monitor,
                MonitorDpiType.Effective,
                out var dpiX,
                out _) >= 0
            && dpiX > 0)
        {
            return dpiX / 96d;
        }
        return 1;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct NativePoint(int x, int y)
    {
        public readonly int X = x;
        public readonly int Y = y;
    }

    private enum MonitorDpiType
    {
        Effective = 0,
    }

    private static class NativeMethods
    {
        [DllImport("user32.dll")]
        internal static extern short GetAsyncKeyState(int key);

        internal const uint MonitorDefaultToNearest = 2;

        [DllImport("user32.dll")]
        internal static extern IntPtr MonitorFromPoint(
            NativePoint point,
            uint flags);

        [DllImport("shcore.dll")]
        internal static extern int GetDpiForMonitor(
            IntPtr monitor,
            MonitorDpiType dpiType,
            out uint dpiX,
            out uint dpiY);
    }

    private void OnWindowActivated(object sender, WindowActivatedEventArgs args)
    {
        var wasActive = _windowIsActive;
        _windowIsActive = args.WindowActivationState != WindowActivationState.Deactivated;
        if (_windowIsActive && !wasActive)
            _activationClickInProgress = new[] { 1, 2, 4 }.Any(key => (NativeMethods.GetAsyncKeyState(key) & 0x8000) != 0);
        RefreshActivationShield();
        // the Ctrl release may land in another window, so a switch never outlives the focus
        if (!_windowIsActive)
            _switcher.Cancel();
        RefreshPageKeyboard();
        if (args.WindowActivationState == WindowActivationState.Deactivated)
            return;
        PaletteOverlay.NoteActivation();
        IconPaletteOverlay.NoteActivation();

        ObserveTaskFault(_applicationHost.ReportActivatedAsync(_windowId), "Window activation failed");
        if (PaletteOverlay.IsOpen)
            PaletteOverlay.FocusQuery();
        if (IconPaletteOverlay.IsOpen)
            IconPaletteOverlay.FocusFilter();
        if (AskOverlay.IsOpen)
            AskOverlay.FocusPanel();
        if (KeybindingsOverlay.IsOpen)
            KeybindingsOverlay.FocusQuery();
        RestorePendingTerminalFocus();
    }

    private void RefreshActivationShield()
    {
        // Keep the activating gesture off WebView2 while the sidebar changes the terminal bounds.
        if (_activationClickInProgress && !_activationShieldCaptured
            && new[] { 1, 2, 4 }.All(key => (NativeMethods.GetAsyncKeyState(key) & 0x8000) == 0))
            _activationClickInProgress = false;
        ActivationShield.Visibility = _settings.AutoHideSidebarInactiveWindows == true
            && (!_windowIsActive || _activationClickInProgress) ? Visibility.Visible : Visibility.Collapsed;
        if (_windowIsActive && _activationClickInProgress && !_activationShieldCaptured)
            _activationClickReleaseTimer.Start();
        else
            _activationClickReleaseTimer.Stop();
    }

    private void OnActivationShieldWheelChanged(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        e.Handled = true;
        var point = e.GetCurrentPoint(TerminalView);
        if (_windowIsActive || point.Properties.IsHorizontalMouseWheel
            || TerminalView.ActualWidth <= 0 || TerminalView.ActualHeight <= 0
            || !_pageTask.IsCompletedSuccessfully)
            return;
        ObserveTaskFault(_pageTask.Result.ScrollInactiveAtAsync(
            point.Position.X / TerminalView.ActualWidth,
            point.Position.Y / TerminalView.ActualHeight,
            point.Properties.MouseWheelDelta), "Inactive terminal scroll failed");
    }

    private void OnActivationShieldPressed(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        e.Handled = true;
        _activationShieldCaptured = ActivationShield.CapturePointer(e.Pointer);
    }

    private void OnActivationShieldReleased(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        e.Handled = true;
        _activationShieldCaptured = false;
        _activationClickInProgress = false;
        ActivationShield.ReleasePointerCapture(e.Pointer);
        RefreshActivationShield();
    }

    private void OnAppWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_closeWithoutShutdown)
        {
            args.Cancel = false;
            return;
        }
        args.Cancel = _closeCoordinator.ShouldCancelClose();
    }

    private void ApplyAppIcon()
    {
        var icon = WindowAppIcon.For(WinRT.Interop.WindowNative.GetWindowHandle(this));
        if (icon != IntPtr.Zero)
            _appWindow.SetIcon(Microsoft.UI.Win32Interop.GetIconIdFromIcon(icon));
    }

    private void OnAppWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (args.DidPositionChange || args.DidSizeChange || args.DidPresenterChange)
            ObserveWindowFrame();
        _titleBarReveal.WindowChanged();
        if (!args.DidPresenterChange)
            return;

        _fullscreen.Synchronize(sender.Presenter.Kind == AppWindowPresenterKind.FullScreen);
    }

    private async Task ShutdownForCloseAsync()
    {
        SaveWindowFrame();
        _bootstrapCancellation.Cancel();
        await _applicationHost.CloseWindowAsync(_windowId).ConfigureAwait(false);
    }

    /// <summary>Boot the window's single terminal page: one WebView2, one terminal.html, N panes.</summary>
    private async Task<XtermPage> BootPageAsync()
    {
        var attemptToken = _pageAttemptCancellation.Token;
        if (_pageBooted)
        {
            var oldView = TerminalView;
            if (oldView.CoreWebView2 is { } oldCore)
                oldCore.ProcessFailed -= OnCoreWebView2ProcessFailed;
            oldView.SizeChanged -= OnTerminalViewSizeChanged;
            var replacement = new WebView2();
            TerminalView = replacement;
            TerminalContent.Children[0] = replacement;
            replacement.SizeChanged += OnTerminalViewSizeChanged;
            oldView.Close();
        }
        _pageBooted = true;
        var view = TerminalView;
        // Without an environment WebView2 writes its profile to <exe>.WebView2, which in a published
        // build is the publish directory: see AgTerm.Core.Model.WebViewProfile.
        var environment = await CoreWebView2Environment.CreateWithOptionsAsync(
            browserExecutableFolder: string.Empty,
            userDataFolder: WebViewProfile.Directory(),
            options: new CoreWebView2EnvironmentOptions());
        attemptToken.ThrowIfCancellationRequested();
        await view.EnsureCoreWebView2Async(environment);
        if (!ReferenceEquals(view, TerminalView))
            throw new OperationCanceledException("The terminal page was replaced during initialization.");
        // Ctrl+wheel would scale the whole page, every pane of the window at once, and the font
        // commands would then work inside the scaled page; the font size has its own commands
        view.CoreWebView2.Settings.IsZoomControlEnabled = false;
        // In the search field and in a question the page leaves these keys to the browser: F5 and
        // Ctrl+R would reload the page and lose every pane, F12 would open DevTools
        view.CoreWebView2.Settings.AreBrowserAcceleratorKeysEnabled = false;
        // A process death AFTER this point leaves the CoreWebView2 object alive but dead, so every
        // later pane open throws. Init failure itself is reported by
        // ReportPageInitializationFailureAsync instead.
        view.CoreWebView2.ProcessFailed += OnCoreWebView2ProcessFailed;
        var page = new XtermPage(new WinRtScriptHost(view.CoreWebView2));
        await page.InitializeAsync().WaitAsync(attemptToken);
        if (!ReferenceEquals(view, TerminalView))
            throw new OperationCanceledException("The terminal page was replaced during initialization.");
        page.PasteRequested += OnPagePasteRequested;
        page.CopyRequested += OnPageCopyRequested;
        page.SelectionCopied += OnPageSelectionCopied;
        page.SelectionPasteRequested += OnPageSelectionPasteRequested;
        page.SplitResized += OnPageSplitResized;
        page.PaneFocusChanged += OnPagePaneFocusChanged;
        page.SearchUpdated += OnPageSearchUpdated;
        page.SearchResultsChanged += OnPageSearchResultsChanged;
        page.SearchClosed += OnPageSearchClosed;
        page.DashboardHighlighted += OnPageDashboardHighlighted;
        page.DashboardActivated += OnPageDashboardActivated;
        page.DashboardClosed += OnPageDashboardClosed;
        page.AskIntentReceived += OnPageAskIntentReceived;
        page.AskFocusChanged += OnPageAskFocusChanged;
        page.AskDraftReceived += OnPageAskDraftReceived;
        page.HudLinkRequested += OnPageHudLinkRequested;
        page.TerminalLinkRequested += (paneId, target, allowPathFallback, browser) => ObserveTaskFault(
            OpenTerminalLinkAsync(paneId, target, allowPathFallback, browser, page.PaneCwd(paneId)),
            "Open terminal link failed");
        page.HudMetricsReceived += OnPageHudMetricsReceived;
        page.PaneRectsReceived += OnPagePaneRectsReceived;
        page.TextFieldFocusChanged += () => DispatcherQueue.TryEnqueue(((App)Application.Current).RefreshTerminalLayout);
        page.KeyboardShortcutsRequested += () => DispatcherQueue.TryEnqueue(() => ObserveTaskFault(
            ToggleKeybindingsAsync(), "Keyboard shortcuts failed"));
        page.BuiltinHotkeyPressed += hit => DispatcherQueue.TryEnqueue(() =>
            HandleChord(hit.Chord, hit.Generation, hit.PaneId));
        page.BuiltinSequencePressed += hit => DispatcherQueue.TryEnqueue(() => HandleSequence(hit));
        page.SwitcherKeyPressed += key => DispatcherQueue.TryEnqueue(() => HandleSwitcherKey(key));
        page.CustomCommandPressed += hit => DispatcherQueue.TryEnqueue(() => ObserveTaskFault(
            ExecuteCustomCommandAsync(CustomCommandExecutionRequest.FromHotkey(hit)),
            $"Custom command {hit.CommandId} failed"));
        ApplyComposition(_rendererSettings);
        await page.ApplyRendererSettingsAsync(_rendererSettings);
        return page;
    }

    private async Task OpenTerminalLinkAsync(
        string paneId, string target, bool allowPathFallback, bool browser, string? paneCwd)
    {
        try
        {
            var cwd = _host is { } linkHost && LinkPolicy.IsRelativeSpelling(target)
                ? await linkHost.LinkCwdAsync(paneId, paneCwd)
                : null;
            // a picture or markdown path shows over the clicked pane's session; a refused one is revealed.
            // A web link shows there too in an overlay link mode, unless Ctrl+Shift asked for the browser
            var notice = await Task.Run(() => new TerminalLinkOpener().OpenAsync(target, allowPathFallback,
                path => _host is { } host ? host.ShowImageLinkAsync(paneId, path) : Task.FromResult(false),
                path => _host is { } host ? host.ShowMarkdownLinkAsync(paneId, path) : Task.FromResult(false),
                browser ? null : (string url) => _host is { } host ? host.ShowWebLinkAsync(paneId, url) : Task.FromResult(false),
                cwd));
            if (notice is not null)
                QueueFailureNotice(notice);
        }
        catch (Exception ex)
        {
            QueueFailureNotice(new LiveFailureNotice("Open terminal link failed", ex.GetBaseException().Message));
            throw;
        }
    }

    private void OnTerminalViewSizeChanged(object sender, SizeChangedEventArgs args) =>
        ObserveTaskFault(UpdateAskAnchorAsync(), "Ask anchor update failed");

    /// <summary>
    /// A WebView2 process died. Only some kinds take the page down with them; the decision lives
    /// in AgTerm.Xterm.WebViewProcessFailure so it is testable without a browser.
    /// </summary>
    private void OnCoreWebView2ProcessFailed(
        CoreWebView2 sender,
        CoreWebView2ProcessFailedEventArgs args)
    {
        if (WebViewProcessFailure.Notice(args.ProcessFailedKind.ToString()) is not { } notice)
            return;

        System.Diagnostics.Trace.TraceError(
            $"WebView2 process failed ({args.ProcessFailedKind}); the terminal page is unusable.");
        QueueFatalFailureNotice(notice);
    }

    private void ReportPageInitializationFailure(Exception ex)
    {
        if (_bootstrapCancellation.IsCancellationRequested)
            return;
        Trace.TraceError($"Terminal page initialization failed: {ex}");
        QueueFatalFailureNotice(new LiveFailureNotice(
            "Terminal view failed to initialize",
            ex is TimeoutException
                ? "The terminal page did not become ready. Reload the terminal view to try again."
                : $"{ex.GetBaseException().Message} Reload the terminal view to try again. If this continues, install or repair the Microsoft Edge WebView2 Runtime."));
    }

    private void OnReloadTerminalViewClick(object sender, RoutedEventArgs args) =>
        ObserveTaskFault(ReloadTerminalViewAsync(), "Terminal view reload failed");

    private async Task ReloadTerminalViewAsync()
    {
        ReloadTerminalViewButton.IsEnabled = false;
        FailureBanner.IsOpen = false;
        _failureNotices.Reset();
        try
        {
            _pageAttemptCancellation.Cancel();
            _pageAttemptCancellation.Dispose();
            _pageAttemptCancellation = new CancellationTokenSource();
            var reload = _pageLifecycle.ReloadAsync();
            _pageTask = _pageLifecycle.Current;
            try
            {
                await reload;
            }
            catch (Exception)
            {
                // the lifecycle has reported it, and a late page may already have replaced this attempt
                return;
            }

            await PopulateTerminalPageAsync(await _hostReady.Task);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !_bootstrapCancellation.IsCancellationRequested)
        {
            ReportPopulateFailure(ex);
        }
        finally
        {
            ReloadTerminalViewButton.IsEnabled = true;
        }
    }

    /// <summary>The page became ready after its start was reported as failed, so the sessions that failed
    /// with it start now.</summary>
    private async Task ShowLateTerminalPageAsync()
    {
        var latePage = _pageLifecycle.Current;
        try
        {
            // _pageTask changes only after the host has started: a session that opened on the late page
            // during the start would then be reattached to the page it is already on
            var host = await _hostReady.Task;
            if (_bootstrapCancellation.IsCancellationRequested || !ReferenceEquals(latePage, _pageLifecycle.Current))
                return;
            _pageTask = latePage;
            FailureBanner.IsOpen = false;
            _failureNotices.Reset();
            await PopulateTerminalPageAsync(host);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !_bootstrapCancellation.IsCancellationRequested)
        {
            ReportPopulateFailure(ex);
        }
    }

    private async Task PopulateTerminalPageAsync(LiveControlHost host)
    {
        _paneThemes.Update(PaneThemeTable.Empty, true);
        _paneBackgrounds.Reset();
        // a new terminal page starts unmuted
        _sessionBackdropMuted = false;
        PresentSessionBackdrop(_selection);
        PresentPaneThemes(_selection);
        await host.ReloadSurfacesAsync(ReattachSurfaceAsync, _bootstrapCancellation.Token);
        if (_settingsSubscription is null)
            await SubscribeToSettingsAsync(host);
        SubmitLayout();
        SubmitSearchPresentation(new LiveSelectionSnapshot(null, null), _selection);
        ObserveTaskFault(RefreshInterceptChordsAsync(), "Refresh intercept chords failed");
    }

    private void ReportPopulateFailure(Exception ex)
    {
        // Page-start failures are reported by the lifecycle; the host may fail independently.
        if (!_pageTask.IsCompletedSuccessfully)
            return;
        Trace.TraceError($"Terminal surface reload failed: {ex}");
        QueueFatalFailureNotice(new LiveFailureNotice("Terminal view failed to reload", ex.Message));
    }

    private async Task StartHostAsync()
    {
        // constructed off the UI thread: the bootstrap realizes the restored/default selected
        // session, which blocks the constructing thread on UI-thread pane creation
        LiveControlHost host;
        try
        {
            host = await Task.Run(() => _applicationHost.AttachWindow(
                _windowId,
                new LiveControlHostOptions
                {
                    OpenSurface = OpenSurfaceAsync,
                    ReadClipboard = ReadClipboardText,
                    BaseFontSize = _rendererSettings.FontSize,
                    ConfigDir = _settings.ConfigDirectory,
                    ConfigReload = OnConfigReload,
                    AvailableThemes = _themeCatalog.Names,
                    InitialTheme = LiveThemeSettings.From(_settings),
                    NotificationSettings = _settings,
                    RestoreRunningCommand = _settings.RestoreRunningCommand == true,
                    FailureReported = QueueFailureNotice,
                    Log = message => System.Diagnostics.Trace.TraceWarning(message),
                    IsUiThread = () => DispatcherQueue.HasThreadAccess,
                    HasTerminalKeyboardFocus = () => _windowIsActive && IsTerminalFocused()
                        && WindowsTaskbarFlash.IsForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)),
                    BootstrapCancellationToken = _bootstrapCancellation.Token,
                    // Null when the scripts are absent from the layout: shells then spawn bare,
                    // which works but never reports a cwd (PLATFORM-NOTES).
                    ShellIntegrationDirectory = ShellIntegration.ResolveScriptDirectory(),
                }));
        }
        catch (Exception ex)
        {
            _hostReady.TrySetException(ex);
            throw;
        }

        _host = host;
        _hostReady.TrySetResult(host);
        RefreshUiAutoFollowSuppression();
        WireHtmlOverlays(host);
        host.AutoFollowed += sessionId => DispatcherQueue.TryEnqueue(() =>
            ObserveTaskFault(RevealAutoFollowedAsync(sessionId), "Auto-follow pane reveal failed"));
        host.StoreCoordinator.SelectionSnapshotChanged += snapshot =>
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                if (snapshot == _selection)
                    return;

                var previousSelection = _selection;
                _selection = snapshot;
                // every snapshot carries a fresh copy of the page, so a change to nothing but the page
                // leaves the rest of the window as it is
                if ((snapshot with { HtmlOverlay = null, PanePages = null })
                    == (previousSelection with { HtmlOverlay = null, PanePages = null }))
                {
                    PresentHtmlOverlay(snapshot);
                    return;
                }
                ObserveTaskFault(ApplyQuickInputOwnershipAsync(snapshot.QuickHoldsKey), "Quick input ownership failed");
                RefreshTitleBarActions(_settings);
                // upstream cancels a switch when the dashboard takes the keyboard
                if (snapshot.DashboardOpen) _switcher.Cancel();
                PresentPaneThemes(snapshot);
                // a split toggle or a divider drag moves the pane a question is anchored to
                ObserveTaskFault(UpdateAskAnchorAsync(), "Ask anchor update failed");
                _selectedSessionId = snapshot.SessionId;
                SubmitLayout();
                SubmitSearchPresentation(previousSelection, snapshot);
                PresentTerminalAsk(snapshot.TerminalAsk);
                PresentHud(snapshot.Hud);
                PresentHtmlOverlay(snapshot);
            });
        };

        host.SurfaceRealized += (request, surface) =>
        {
            if (request.Kind is LiveSurfaceKind.Main or LiveSurfaceKind.Split or LiveSurfaceKind.Scratch
                or LiveSurfaceKind.Overlay or LiveSurfaceKind.OverlayLeft or LiveSurfaceKind.OverlayRight)
            {
                DispatcherQueue.TryEnqueue(() => MountSurface(surface));
            }
            if (request.SessionId is { } sessionId)
                DispatcherQueue.TryEnqueue(() => CloseFailureBannerOnStart(new LiveTerminalKey(sessionId, request.Kind)));
        };
        host.PaneFocusRequested += paneId =>
        {
            if (_bootstrapCancellation.IsCancellationRequested)
                return;
            DispatcherQueue.TryEnqueue(() =>
            {
                if (!_bootstrapCancellation.IsCancellationRequested)
                    FocusTerminal(paneId);
            });
        };
        host.ZoomActiveChanged += _ => DispatcherQueue.TryEnqueue(() =>
            ObserveTaskFault(RefreshInterceptChordsAsync(), "Refresh intercept chords failed"));
        host.ThemeUpdateRequested += change =>
            ObserveTaskFault(ApplyLiveThemeWithFailureAsync(change), "Theme apply failed");
        host.FlaggedLayoutChangeRequested += layout =>
            ObserveTaskFault(SaveFlaggedLayoutWithFailureAsync(layout), "Flagged layout save failed");
        host.HtmlZoomChangeRequested += zoom =>
            ObserveTaskFault(SaveHtmlZoomWithFailureAsync(zoom), "Html zoom save failed");
        host.LinkOpenModeChangeRequested += mode =>
            ObserveTaskFault(SaveLinkOpenModeWithFailureAsync(mode), "Link open mode save failed");
        host.AttentionRequested += () => ObserveTaskFault(
            ((App)Application.Current).RequestTaskbarAttentionAsync(_windowId), "Taskbar attention failed");
        host.NotificationRequested += notification => DispatcherQueue.TryEnqueue(() =>
            ObserveTaskFault(ShowNotificationAsync(notification), "Notification delivery failed"));
        host.SessionNotificationsCleared += sessionId => DispatcherQueue.TryEnqueue(() =>
            ObserveTaskFault(ClearNotificationSessionAsync(sessionId), "Notification removal failed"));
        host.StatusNotificationRequested += soundName => DispatcherQueue.TryEnqueue(() =>
            PlayNotificationSound(soundName, "session.status"));

        var startup = await host.StoreCoordinator.ReadAsync(store =>
        {
            var selectedSessionId = store.SelectedSessionId;
            string? selectedDisplayName = null;
            string? selectedWorkspaceName = null;
            if (selectedSessionId is { } selectedId)
            {
                selectedDisplayName = store.SessionWithId(selectedId)?.DisplayName;
                selectedWorkspaceName = store.WorkspaceForSession(selectedId)?.Name;
            }
            var selectedSession = selectedSessionId is { } selectedIdForLayout
                ? store.SessionWithId(selectedIdForLayout)
                : null;
            var selection = new LiveSelectionSnapshot(
                selectedSessionId,
                selectedDisplayName,
                selectedWorkspaceName,
                selectedSession?.Surface?.PaneToken,
                selectedSession?.SplitSurface?.PaneToken,
                selectedSession?.IsSplit ?? false,
                selectedSession?.SplitFocused ?? false,
                selectedSession?.SplitRatio,
                selectedSession?.ScratchSurface?.PaneToken,
                selectedSession?.ScratchActive ?? false,
                selectedSession?.OverlaySurface?.PaneToken,
                selectedSession?.OverlayVisible ?? false,
                selectedSession?.OverlaySizePercent,
                selectedSession?.OverlayBackgroundColor,
                selectedSession?.SearchSurface?.PaneToken,
                selectedSession?.SearchActive ?? false,
                selectedSession?.SearchNeedle ?? "",
                selectedSession?.SearchDisplayText ?? "",
                selectedSession?.SearchTotal,
                selectedSession?.SearchSelected,
                host.Host.Actions.Quick.Surface?.PaneToken,
                host.Host.Actions.Quick.Visible,
                PaneThemes: PaneThemeAssignment.For(store),
                PaneBackgrounds: PaneBackgroundAssignment.For(store),
                SplitAxis: selectedSession?.SplitAxis,
                OverlayWidth: selectedSession?.OverlayPoints.Width,
                OverlayHeight: selectedSession?.OverlayPoints.Height,
                IsPage: selectedSession?.Content == SessionContent.Page);

            var committedSurfaces = store.Workspaces
                .SelectMany(workspace => workspace.Sessions)
                .SelectMany(session => new[]
                {
                    session.Surface,
                    session.SplitSurface,
                    session.ScratchSurface,
                    session.OverlaySurface,
                })
                .OfType<XtermPaneSurface>()
                .ToList();
            return new StartupState(
                selection,
                committedSurfaces);
        });

        DispatcherQueue.TryEnqueue(() =>
        {
            _selection = startup.Selection;
            PresentPaneThemes(startup.Selection);
            _selectedSessionId = startup.Selection.SessionId;
            foreach (var surface in startup.CommittedSurfaces)
                MountSurface(surface);
            SubmitLayout();
            SubmitSearchPresentation(new LiveSelectionSnapshot(null, null), startup.Selection);
        });

        var sidebar = new SidebarController(
            host.StoreCoordinator,
            runOnUi: work => DispatcherQueue.TryEnqueue(() => work()),
            log: message => System.Diagnostics.Debug.WriteLine(message),
            confirm: ConfirmSidebarActionAsync,
            // read on the UI thread at each new session, so a config.reload applies at once
            settings: () => _settings);
        _sidebar = sidebar;
        _keymapEditOverlay = new KeymapEditOverlay(
            host.StoreCoordinator,
            () => _applicationHost.ReloadKeymapAsync(),
            (context, ex) => System.Diagnostics.Debug.WriteLine($"{context}: {ex}"),
            BeepHiddenOverlayRefusal);
        _hooksEditOverlay = new KeymapEditOverlay(
            host.StoreCoordinator,
            () => ReloadHooksReportingAsync(),
            (context, ex) => System.Diagnostics.Debug.WriteLine($"{context}: {ex}"),
            BeepHiddenOverlayRefusal);

        void BeepHiddenOverlayRefusal() => _ = _notificationSounds.TryPlayAsync("default");

        static WindowCommandHandler Sync(Func<bool> canExecute, Action execute)
        {
            return new WindowCommandHandler(canExecute, () =>
            {
                execute();
                return Task.CompletedTask;
            });
        }

        static WindowCommandHandler Async(Func<bool> canExecute, Func<Task> executeAsync)
        {
            return new WindowCommandHandler(canExecute, executeAsync);
        }

        bool HasSelectedSession() => _selectedSessionId is not null;

        var duplicateAsCompanion = new DuplicateAsCompanionCommand(
            host.StoreCoordinator, host.Host.Actions, QueueFailureNotice);

        bool HasSelectedTerminal() => HasSelectedSession() && !_selection.IsPage;

        bool HasOtherOpenWindow() => _applicationHost.Windows.Count(window => window.IsOpen) > 1;

        _commandRouter = new WindowCommandRouter(new Dictionary<BuiltinAction, WindowCommandHandler>
        {
            [BuiltinAction.NewWindow] = Async(
                () => !_applicationHost.IsQuitting,
                async () => EnsureWindowCommandSucceeded(await _applicationHost.CreateWindowAsync())),
            [BuiltinAction.RenameWindow] = Async(
                () => true,
                RenameCurrentWindowAsync),
            [BuiltinAction.DeleteWindow] = Async(
                () => _applicationHost.Windows.Count > 1,
                DeleteCurrentWindowAsync),
            [BuiltinAction.PreviousWindow] = Async(
                HasOtherOpenWindow,
                () => _applicationHost.StepWindowAsync(_windowId, WorkspaceNavigation.Previous)),
            [BuiltinAction.NextWindow] = Async(
                HasOtherOpenWindow,
                () => _applicationHost.StepWindowAsync(_windowId, WorkspaceNavigation.Next)),
            [BuiltinAction.NewWorkspace] = Sync(() => true, () => sidebar.NewWorkspace()),
            [BuiltinAction.RenameWorkspace] = Sync(
                () => _latestSidebarSnapshot is { RendersWorkspaceRows: true, CurrentWorkspaceId: not null },
                Sidebar.BeginRenameCurrentWorkspace),
            [BuiltinAction.DeleteWorkspace] = Async(
                () => _latestSidebarSnapshot is { CanRemoveWorkspace: true, CurrentWorkspaceId: not null },
                async () =>
                {
                    var currentWorkspaceId = _latestSidebarSnapshot?.CurrentWorkspaceId;
                    if (currentWorkspaceId is null)
                        return;

                    await sidebar.DeleteWorkspaceAsync(
                        currentWorkspaceId.Value, CurrentSidebarCloseOptions().GraceUndo);
                }),
            [BuiltinAction.NewSession] = Sync(() => true, () => sidebar.NewSessionInActiveWorkspace()),
            [BuiltinAction.NewRootSession] = Sync(() => true, () => sidebar.NewSessionInRoot()),
            [BuiltinAction.OpenDirectory] = Async(() => true, OpenDirectoryIntoActiveAsync),
            [BuiltinAction.RenameSession] = Sync(HasSelectedSession, Sidebar.BeginRenameSelected),
            [BuiltinAction.DuplicateSession] = Sync(HasSelectedSession, sidebar.DuplicateActiveSession),
            [BuiltinAction.NewCompanion] = Sync(HasSelectedSession, sidebar.NewActiveCompanion),
            [BuiltinAction.DuplicateCompanion] = Async(
                HasSelectedTerminal,
                () => _selection.SessionId is { } selectedSessionId
                    ? duplicateAsCompanion.ExecuteAsync(selectedSessionId)
                    : Task.CompletedTask),
            [BuiltinAction.CloseSession] = Async(
                () => true,
                () => new CloseSessionShortcut(host.StoreCoordinator, host.Host.Actions).ExecuteAsync(
                    selectedSessionId => sidebar.CloseSessionsAsync(
                        new[] { selectedSessionId }, CurrentSidebarCloseOptions()),
                    EscapeFocusedTerminalAsk,
                    FocusActiveTerminal)),
            [BuiltinAction.ReopenRecent] = Async(
                () => true,
                async () => _ = await _applicationHost.ReopenLatestRecentClosedAsync(_windowId)),
            [BuiltinAction.UndoClose] = Sync(() => true, sidebar.UndoClose),
            [BuiltinAction.ClearStatus] = Sync(HasSelectedSession, sidebar.ClearActiveStatus),
            [BuiltinAction.IncreaseFontSize] = Async(HasSelectedSession, () => host.PerformFontActionAsync("increase_font_size:1", _hotkeySourcePaneId)),
            [BuiltinAction.DecreaseFontSize] = Async(HasSelectedSession, () => host.PerformFontActionAsync("decrease_font_size:1", _hotkeySourcePaneId)),
            [BuiltinAction.ResetFontSize] = Async(HasSelectedSession, () => host.PerformFontActionAsync("reset_font_size", _hotkeySourcePaneId)),
            [BuiltinAction.ToggleSidebar] = Sync(() => true, sidebar.ToggleSidebarVisible),
            [BuiltinAction.ToggleSplit] = Async(
                HasSelectedTerminal,
                () =>
                {
                    if (_selection.SessionId is not { } selectedSessionId)
                        return Task.CompletedTask;

                    return host.StoreCoordinator.MutateAsync(store => store.ToggleSplit(selectedSessionId, SplitAxis.LeftRight));
                }),
            [BuiltinAction.ToggleHorizontalSplit] = Async(
                HasSelectedTerminal,
                () =>
                {
                    if (_selection.SessionId is not { } selectedSessionId)
                        return Task.CompletedTask;

                    return host.StoreCoordinator.MutateAsync(store => store.ToggleSplit(selectedSessionId, SplitAxis.TopBottom));
                }),
            [BuiltinAction.ToggleScratch] = Async(
                HasSelectedTerminal,
                () =>
                {
                    if (_selection.SessionId is not { } selectedSessionId)
                        return Task.CompletedTask;

                    return host.StoreCoordinator.MutateAsync(store => store.ToggleScratch(selectedSessionId));
                }),
            [BuiltinAction.ToggleTerminalZoom] = Async(
                () => true,
                () => host.ToggleTerminalZoomAsync()),
            // upstream 7f450d17: listed only while the session has an overlay, shown or hidden; the page of
            // a page companion is the session itself, so it does not hide
            [BuiltinAction.ToggleOverlay] = Async(
                () => _selection.OverlayActive && !_selection.IsPage,
                () =>
                {
                    if (_selection.SessionId is not { } selectedSessionId)
                        return Task.CompletedTask;

                    return host.StoreCoordinator.MutateAsync(store => store.ToggleOverlaysHidden(selectedSessionId, null));
                }),
            [BuiltinAction.ToggleSearch] = Async(
                HasSelectedTerminal,
                () =>
                {
                    if (_selection.SessionId is not { } selectedSessionId)
                        return Task.CompletedTask;

                    return host.StoreCoordinator.MutateAsync(store =>
                    {
                        if (store.SessionWithId(selectedSessionId)?.SearchActive == true)
                            store.CloseSearch(selectedSessionId);
                        else
                            store.OpenSearch(selectedSessionId);
                    });
                }),
            [BuiltinAction.QuickTerminal] = Async(
                () => true,
                () => _applicationHost.ToggleQuickAsync()),
            [BuiltinAction.SessionPalette] = Async(
                () => true,
                () => ToggleWindowPaletteAsync(WindowPaletteMode.Sessions)),
            [BuiltinAction.CommandPalette] = Async(
                () => true,
                () => ToggleWindowPaletteAsync(WindowPaletteMode.Commands)),
            [BuiltinAction.CustomCommandPalette] = Async(
                () => true,
                () => ToggleWindowPaletteAsync(WindowPaletteMode.CustomCommands)),
            [BuiltinAction.ShowAttention] = Async(
                () => true,
                () => ToggleWindowPaletteAsync(WindowPaletteMode.Attention)),
            [BuiltinAction.Dashboard] = Async(
                () => true,
                () => host.ToggleDashboardAsync()),
            [BuiltinAction.SelectTheme] = Async(
                () => true,
                () => ToggleWindowPaletteAsync(WindowPaletteMode.Themes)),
            // upstream hasSessions and hasCurrentWorkspace (a2552826)
            [BuiltinAction.EditFlaggedSessions] = Async(
                () => _latestSidebarSnapshot?.Workspaces.Any(workspace => workspace.SessionCount > 0) == true,
                () => ToggleWindowPaletteAsync(WindowPaletteMode.FlaggedEditor)),
            [BuiltinAction.EditFocusedWorkspaces] = Async(
                () => _latestSidebarSnapshot?.CurrentWorkspaceId is not null,
                () => ToggleWindowPaletteAsync(WindowPaletteMode.FocusEditor)),
            // a step needs the screen text of the key press, which only the page's layoutStep carries
            [BuiltinAction.ConvertLayout] = WindowCommandHandler.Handled,
            [BuiltinAction.RevertLayout] = WindowCommandHandler.Handled,
            // no quit question over another dialog
            [BuiltinAction.Quit] = Async(
                () => !_contentDialogs.IsBusy,
                () => ((App)Application.Current).QuitAsync(AskQuitAsync)),
            [BuiltinAction.ToggleFullscreen] = Sync(
                () => true,
                _fullscreen.Toggle),
            [BuiltinAction.FocusLeftPane] = Async(
                () => !string.IsNullOrWhiteSpace(_selection.MainPaneId) && !string.IsNullOrWhiteSpace(_selection.SplitPaneId),
                () =>
                {
                    var targetPaneId = _selection.MainPaneId;
                    if (string.IsNullOrWhiteSpace(targetPaneId))
                        return Task.CompletedTask;

                    FocusTerminal(targetPaneId);
                    return host.ApplyPaneFocusAsync(targetPaneId);
                }),
            [BuiltinAction.FocusRightPane] = Async(
                () => !string.IsNullOrWhiteSpace(_selection.SplitPaneId),
                () =>
                {
                    var targetPaneId = _selection.SplitPaneId;
                    if (string.IsNullOrWhiteSpace(targetPaneId))
                        return Task.CompletedTask;

                    FocusTerminal(targetPaneId);
                    return host.ApplyPaneFocusAsync(targetPaneId);
                }),
            [BuiltinAction.ToggleFlaggedView] = Sync(() => true, sidebar.ToggleFlaggedView),
            [BuiltinAction.ToggleFlag] = Sync(HasSelectedSession, sidebar.ToggleActiveFlag),
            [BuiltinAction.FocusWorkspace] = Sync(HasSelectedSession, sidebar.FocusActiveWorkspaceToggle),
            [BuiltinAction.ToggleWorkspaceFilter] = Sync(() => true, sidebar.ToggleWorkspaceFilter),
            [BuiltinAction.PreviousWorkspace] = Sync(
                () => _latestSidebarSnapshot?.CanStepWorkspaces == true,
                () => sidebar.NavigateWorkspace(WorkspaceNavigation.Previous)),
            [BuiltinAction.NextWorkspace] = Sync(
                () => _latestSidebarSnapshot?.CanStepWorkspaces == true,
                () => sidebar.NavigateWorkspace(WorkspaceNavigation.Next)),
            [BuiltinAction.ToggleWorkspaceCollapse] = Sync(
                () => _latestSidebarSnapshot is { RendersWorkspaceRows: true, CurrentWorkspaceId: not null },
                sidebar.ToggleCurrentWorkspaceCollapse),
            [BuiltinAction.PreviousSession] = Sync(() => true, () => sidebar.Navigate(SessionNavigation.Previous)),
            [BuiltinAction.NextSession] = Sync(() => true, () => sidebar.Navigate(SessionNavigation.Next)),
            [BuiltinAction.PreviousAttentionSession] = Async(() => true, () => _applicationHost.StepAttentionAsync(_windowId, forward: false)),
            [BuiltinAction.NextAttentionSession] = Async(() => true, () => _applicationHost.StepAttentionAsync(_windowId, forward: true)),
            [BuiltinAction.FirstSession] = Sync(() => true, () => sidebar.Navigate(SessionNavigation.First)),
            [BuiltinAction.LastSession] = Sync(() => true, () => sidebar.Navigate(SessionNavigation.Last)),
        },
        // upstream uiActionsEnabled: zoom and the dashboard disable the window's UI actions
        action => ModalActionGate.Allows(action, host.ZoomActive, _selection.DashboardOpen));

        DispatcherQueue.TryEnqueue(() =>
        {
            Sidebar.Attach(sidebar, _settings, this, _themeCatalog);
            Sidebar.RowActivated += FocusActiveTerminal;
            Sidebar.WorkspaceThemeRequested += workspaceId => ObserveTaskFault(
                _paletteTransitions.RunAsync(() => OpenWorkspaceThemePaletteAsync(workspaceId)),
                "Workspace theme palette failed to open");
            Sidebar.DuplicateAsCompanionRequested += sessionId => ObserveTaskFault(
                duplicateAsCompanion.ExecuteAsync(sessionId), "Duplicate as Companion failed");
            Sidebar.WorkspaceIconRequested += workspaceId => ObserveTaskFault(
                _paletteTransitions.RunAsync(() => OpenWorkspaceIconPaletteAsync(workspaceId)),
                "Workspace icon palette failed to open");
            // upstream runs the link through the keymap path, so the gates apply as for the chord
            Sidebar.EditFlaggedSessionsRequested += () =>
            {
                if (_commandRouter is { } router)
                    ObserveTaskFault(router.ExecuteAsync(BuiltinAction.EditFlaggedSessions), "Edit flagged sessions failed");
            };
            sidebar.SnapshotChanged += ApplyChrome;
            sidebar.Start();
        });
        // Wired here, not in ArmHotkeysAsync: a failed WebView2 page must not leave a pending pick unseen.
        // Changed fires on the control dispatch thread, maybe under host locks, and can arrive out of order:
        // only enqueue here, and SyncModalAsync re-reads Pick.Pending and Pick.PendingAsk when it runs on the UI thread.
        _customWindowName = TitleBarText.CustomWindowName(host.Host.WindowName);
        RefreshTitles(_settings);
        host.Host.Renamed += name => DispatcherQueue.TryEnqueue(() =>
        {
            _customWindowName = TitleBarText.CustomWindowName(name);
            RefreshTitles(_settings);
        });
        host.Host.Actions.Pick.Changed += () => DispatcherQueue.TryEnqueue(() => ObserveTaskFault(
            _paletteTransitions.RunAsync(SyncModalAsync),
            "Modal presentation failed"));
        PaletteOverlay.CancelChord = IsCloseSessionChord;
        IconPaletteOverlay.CancelChord = IsCloseSessionChord;
        AskOverlay.CancelChord = IsCloseSessionChord;
        ObserveTaskFault(_paletteTransitions.RunAsync(SyncModalAsync), "Modal presentation failed");
        try
        {
            await SubscribeToSettingsAsync(host);
        }
        catch (Exception ex)
        {
            if (!_bootstrapCancellation.IsCancellationRequested)
                ReportSettingsReloadFailure(ex);
            throw;
        }
    }

    private async Task SubscribeToSettingsAsync(LiveControlHost host)
    {
        await _settingsSubscriptionGate.WaitAsync(_bootstrapCancellation.Token);
        try
        {
            if (_settingsSubscription is not null) return;
            await ArmHotkeysAsync(host);
            _settingsSubscription = await _applicationHost.Settings.SubscribeAsync(
                async (snapshot, kind) =>
                {
                    if (_bootstrapCancellation.IsCancellationRequested) return;
                    try
                    {
                        await host.ApplySettingsAsync(snapshot);
                        if (Volatile.Read(ref _keymapReloadApplication).IsFaulted)
                            await host.StoreCoordinator.MutateAsync(_ => host.Host.Actions.ReloadKeymap());
                        await Volatile.Read(ref _keymapReloadApplication);
                        await _settingsReloadCoordinator.RunOnUiAsync(
                            () => ApplySettingsAsync(snapshot.Settings, kind));
                    }
                    catch (OperationCanceledException) when (_bootstrapCancellation.IsCancellationRequested) { }
                },
                _bootstrapCancellation.Token);
        }
        finally { _settingsSubscriptionGate.Release(); }
    }

    private async Task RenameCurrentWindowAsync()
    {
        await _contentDialogs.RunAsync(async () =>
        {
            var currentName = _applicationHost.Windows
                .First(window => window.Id == _windowId)
                .Name;
            var input = new TextBox { Text = currentName };
            var dialog = new ContentDialog
            {
                XamlRoot = Content.XamlRoot,
                Title = "Rename window",
                PrimaryButtonText = "Rename",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Primary,
                Content = input,
            };
            dialog.Opened += (_, _) =>
            {
                input.Focus(FocusState.Programmatic);
                input.SelectAll();
            };
            if (await ShowDialogAsync(dialog) == ContentDialogResult.Primary)
                EnsureWindowCommandSucceeded(_applicationHost.RenameWindow(_windowId, input.Text));

            return true;
        });
    }

    private async Task DeleteCurrentWindowAsync()
    {
        var name = _applicationHost.Windows.First(window => window.Id == _windowId).Name;
        await SidebarConfirmationRequest.DeleteWindowAsync(
            name,
            _applicationHost.SessionCount(_windowId),
            request =>
            {
                // the chord can come from the quick terminal while this window is behind other windows
                ActivateWindow();
                return ConfirmSidebarActionAsync(request);
            },
            () => DeleteThisWindowAsync());
    }

    private async Task DeleteThisWindowAsync() =>
        EnsureWindowCommandSucceeded(await _applicationHost.DeleteWindowAsync(_windowId));

    private async Task<ContentDialogResult> ShowDialogAsync(ContentDialog dialog)
    {
        // a ContentDialog opens in a popup and does not inherit RootGrid's theme on its own
        dialog.RequestedTheme = RootGrid.RequestedTheme;
        // tunnelling, so a repeat never reaches the focused button or the dialog's own Enter handling
        dialog.PreviewKeyDown += (_, e) =>
        {
            if (DialogKeys.IgnoresKey((int)e.Key, e.KeyStatus.WasKeyDown))
                e.Handled = true;
        };
        _nativeDialogs++;
        RefreshUiAutoFollowSuppression();
        try { return await dialog.ShowAsync(); }
        finally
        {
            _nativeDialogs--;
            _editingText = false;
            RefreshUiAutoFollowSuppression();
        }
    }

    private SidebarCloseOptions CurrentSidebarCloseOptions() => new(
        _settings.ConfirmCloseSession == true,
        _settings.CloseGraceUndoEnabled ?? true);

    private Task<QuitAnswer> AskQuitAsync(string message) => _contentDialogs.RunAsync(async () =>
    {
        // the quit chord can come from the quick terminal while this window is behind other windows
        ActivateWindow();
        var dontAskAgain = new CheckBox { Content = QuitPrompt.DontAskAgain };
        var content = new StackPanel { Spacing = 12 };
        content.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap });
        content.Children.Add(dontAskAgain);
        var dialog = new ContentDialog
        {
            XamlRoot = Content.XamlRoot,
            Title = QuitPrompt.Title,
            Content = content,
            PrimaryButtonText = "Quit",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
        };
        // a window closed under its dialog must still answer, or no later quit would ask or quit
        void CancelWithTheWindow(object sender, WindowEventArgs args) => dialog.Hide();
        Closed += CancelWithTheWindow;
        try
        {
            var quit = await ShowDialogAsync(dialog) == ContentDialogResult.Primary;
            return new QuitAnswer(quit, dontAskAgain.IsChecked == true);
        }
        finally { Closed -= CancelWithTheWindow; }
    });

    private async Task<bool> ConfirmSidebarActionAsync(SidebarConfirmationRequest request)
    {
        return await _contentDialogs.RunAsync(async () =>
        {
            var dialog = new ContentDialog
            {
                XamlRoot = Content.XamlRoot,
                Title = request.Title,
                Content = request.Message,
                PrimaryButtonText = request.PrimaryButtonText,
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Primary,
            };
            return await ShowDialogAsync(dialog) == ContentDialogResult.Primary;
        });
    }

    // a closing ContentDialog gives focus back to the element it took it from, not to a question or a
    // pick that arrived while the dialog was open
    private void FocusModalAfterContentDialog()
    {
        if (!_windowIsActive)
            return;
        if (AskOverlay.IsOpen)
            AskOverlay.FocusPanel();
        else if (PaletteOverlay.IsOpen)
            PaletteOverlay.FocusQuery();
        else if (IconPaletteOverlay.IsOpen)
            IconPaletteOverlay.FocusFilter();
    }

    private static void EnsureWindowCommandSucceeded(ControlResponse response)
    {
        if (!response.Ok)
            throw new InvalidOperationException(response.Error ?? "Window command failed.");
    }

    /// <summary>Window-level chrome from a sidebar snapshot: column width and visibility.</summary>
    private void ApplyChrome(SidebarSnapshot snapshot)
    {
        _latestSidebarSnapshot = snapshot;
        DropFailuresOfClosedSessions(snapshot);
        ApplyPendingClose(snapshot.PendingClose);
        ApplyTitleBarState(snapshot.TitleBar);
        ApplySidebarChrome(snapshot);
        ApplyOpenEditor(snapshot);
    }

    /// <summary>An open membership editor follows the store: a row run from it, the sidebar, a hotkey or
    /// the socket all redraw its marks and its filter line.</summary>
    private void ApplyOpenEditor(SidebarSnapshot snapshot)
    {
        if (!PaletteOverlay.IsOpen || _shownPickId is not null ||
            _openPaletteMode is not { } mode || mode is not (WindowPaletteMode.FlaggedEditor or WindowPaletteMode.FocusEditor))
        {
            return;
        }

        PaletteOverlay.RefreshMarks(mode == WindowPaletteMode.FlaggedEditor
            ? snapshot.FlaggedSessionIds
            : snapshot.FocusMemberIds);
        PaletteOverlay.SetHint(WindowPaletteProjection.EditorHint(mode, snapshot.FocusEnabled, snapshot.Mode));
    }

    private void ApplyPendingClose(PendingCloseSummary? pendingClose)
    {
        _pendingCloseId = pendingClose?.Id;
        CloseUndoBanner.IsOpen = pendingClose is not null;
        if (pendingClose is null) return;

        CloseUndoBanner.Title = pendingClose.Kind switch
        {
            PendingCloseKind.Session => "Session closed",
            PendingCloseKind.Sessions => "Sessions closed",
            PendingCloseKind.Workspace => "Workspace closed",
            _ => "Item closed",
        };
        CloseUndoBanner.Message = pendingClose.Title;
    }

    private void OnUndoCloseClick(object sender, RoutedEventArgs e)
    {
        if (_pendingCloseId is not { } pendingCloseId || _sidebar is not { } sidebar) return;
        sidebar.UndoClose(pendingCloseId);
    }

    private void ApplySidebarChrome(SidebarSnapshot snapshot)
    {
        var width = Math.Clamp(snapshot.SidebarWidth, AppStore.SidebarWidthMin, AppStore.SidebarWidthMax);
        if (!_draggingDivider)
        {
            SidebarColumn.Width = new GridLength(width);
            ShellSplitView.OpenPaneLength = width;
        }

        _sidebarVisible = snapshot.SidebarVisible;
        ApplyModalChrome();
    }

    // full screen hides the title bar row; the sidebar keeps following sidebarVisible
    private void PresentFullscreenChrome(bool isFullscreen) => _titleBarReveal.SetFullscreen(isFullscreen);

    private void ShowTitleBar(bool visible)
    {
        var titleBar = visible ? Visibility.Visible : Visibility.Collapsed;
        AppTitleBar.Visibility = titleBar;
        TitleBarHairline.Visibility = titleBar;
    }

    // the parts of the title bar's template are there only after this layout
    private void LayOutTitleBar()
    {
        AppTitleBar.UpdateLayout();
        ApplyInterfaceElements(_settings);
        ApplyShortcutHints();
    }

    private void ApplyFullscreen(bool enabled)
    {
        if (enabled)
        {
            _restorePresenterKind = _appWindow.Presenter.Kind;
            _frameTracker.EnteringFullScreen();
            try
            {
                _appWindow.SetPresenter(AppWindowPresenterKind.FullScreen);
            }
            catch
            {
                _frameTracker.FullScreenCancelled();
                throw;
            }
        }
        else
        {
            var restoreKind = _restorePresenterKind == AppWindowPresenterKind.FullScreen
                ? AppWindowPresenterKind.Default
                : _restorePresenterKind;
            _appWindow.SetPresenter(restoreKind);
        }
    }

    /// <summary>Applies title/subtitle from a Single/Split base layout and updates the accepted
    /// pane id — for a Layered layout, the base still owns the chrome and the layer owns focus.</summary>
    private void ApplyAcceptedBaseLayout(TerminalLayout baseLayout, string paneId)
    {
        var title = baseLayout switch
        {
            TerminalLayout.Single single => single.Title,
            TerminalLayout.Zoomed zoomed => zoomed.Title ?? string.Empty,
            TerminalLayout.Split split => split.Title ?? string.Empty,
            _ => throw new ArgumentOutOfRangeException(nameof(baseLayout), baseLayout, "Base layout must be single, split, or zoomed."),
        };

        ShowSessionTitle(title);

        if (_acceptedPaneId != paneId)
        {
            SetAcceptedPane(paneId);
            // a click on a pane page focuses its pane; the page keeps the keys it took
            if (!PanePageHoldsFocus(paneId))
                FocusActiveTerminal();
        }
    }

    private bool PanePageHoldsFocus(string paneId) =>
        HtmlOverlayPanel.FocusedPage(FocusedElement()) is { } id
        && _shownPanePages.TryGetValue(id, out var placed) && placed.Page.PaneId == paneId;

    private void SetAcceptedPane(string? paneId)
    {
        _acceptedPaneId = paneId;
        _applicationHost.ReportAcceptedPane(_windowId, paneId);
    }

    /// <summary>Keyboard focus never lives in the sidebar (upstream): after a row gesture, return
    /// it to the visible terminal pane, or to the page of a page companion, which has no pane.</summary>
    private void FocusActiveTerminal()
    {
        if (ShownRowPage is { } page)
        {
            FocusRowPage(page);
        }
        else if (_acceptedPaneId is { Length: > 0 } paneId)
        {
            FocusTerminal(paneId);
        }
    }

    /// <summary>The page on screen that is the selected row itself: a page companion's.</summary>
    private Guid? ShownRowPage =>
        _selection.IsPage && _shownHtmlOverlay is { } page && HtmlOverlayPanel.ShownPage == page.Id ? page.Id : null;

    private void FocusRowPage(Guid page) => RequestKeyboard(() => HtmlOverlayPanel.FocusPage(page));

    private void FocusTerminal(string paneId)
    {
        if (!RequestKeyboard(() => TerminalView.Focus(FocusState.Programmatic))) return;
        if (_surfaces.TryGetValue(paneId, out var surface))
        {
            ObserveTaskFault(
                surface.Pane.Terminal.FocusAsync(),
                "Focus active terminal failed");
        }
    }

    /// <summary>Runs focus now, or when the window becomes active, unless something modal has the
    /// keyboard. Returns whether focus ran.</summary>
    private bool RequestKeyboard(Action focus)
    {
        if (_applicationHost.Quick.HoldsKey) return false;
        if (AskOverlay.IsOpen)
        {
            // keys in the WebView2 would reach the shell and the page's chords while the question is modal
            if (_windowIsActive)
                AskOverlay.FocusPanel();
            return false;
        }
        // the palette is modal for the keyboard; its close returns focus to the accepted pane
        if (AnyPaletteOpen || KeybindingsOverlay.IsOpen)
            return false;
        var ran = false;
        _terminalFocus.Request(_windowIsActive, () =>
            {
                focus();
                ran = true;
            },
            modalOpen: UiAutoFollowSuppressed
                || !WindowsTaskbarFlash.IsForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)));
        return ran;
    }

    // MARK: - sidebar divider drag (persist on release, clamp 160…560 in the controller)

    private void OnDividerPressed(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        _draggingDivider = true;
        SidebarDivider.CapturePointer(e.Pointer);
    }

    private void OnDividerMoved(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (!_draggingDivider) return;
        var x = e.GetCurrentPoint(ShellSplitView).Position.X;
        var width = Math.Clamp(x, AppStore.SidebarWidthMin, AppStore.SidebarWidthMax);
        SidebarColumn.Width = new GridLength(width);
        ShellSplitView.OpenPaneLength = width;
    }

    private void OnDividerReleased(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (!_draggingDivider) return;
        _draggingDivider = false;
        SidebarDivider.ReleasePointerCapture(e.Pointer);
        _sidebar?.SetSidebarWidth(SidebarColumn.Width.Value);
    }

    // MARK: - hotkeys (keymap → HotkeyRouter → the same store/controller paths as the socket)

    /// <summary>Load keymap.conf, arm the router, and push the interception table into the page
    /// (in-terminal presses come back as chord messages). keymap.reload re-arms both.</summary>
    private async Task ArmHotkeysAsync(LiveControlHost host)
    {
        async Task ArmAsync(Keymap keymap, IReadOnlyList<KeymapDiagnostic> diagnostics)
        {
            foreach (var diagnostic in WindowCommandRouter.EffectiveWindowsChordDiagnostics(keymap))
                System.Diagnostics.Trace.TraceWarning($"keymap: {diagnostic.Message}");
            // read at every keymap.reload: Reload Terminal View replaces the page
            await PublishHotkeyManifestAsync(await _pageTask, keymap, diagnostics);
        }
        var initialKeymap = host.Host.Actions.LoadKeymap();
        await ArmAsync(initialKeymap, host.Host.Actions.KeymapDiagnostics);
        host.Host.Actions.CustomCommandRunner = (store, sessionId, command) => RunCustomCommandFromPipe(host, store, sessionId, command);
        if (_keymapReloadHandler is not null)
            host.Host.Actions.KeymapReloaded -= _keymapReloadHandler;
        _keymapReloadHandler = keymap =>
        {
            var diagnostics = host.Host.Actions.KeymapDiagnostics;
            var application = _settingsReloadCoordinator.RunOnUiAsync(() => ArmAsync(keymap, diagnostics));
            Volatile.Write(ref _keymapReloadApplication, application);
            ObserveTaskFault(application, "Set reloaded hotkey manifest failed");
        };
        host.Host.Actions.KeymapReloaded += _keymapReloadHandler;
    }

    /// <summary>Makes the palette match the window's pick: show a newly pending pick, close one that was
    /// answered or cancelled elsewhere. It reads the controller every time, so a pick resolved before
    /// the UI got to it is never shown.</summary>
    private async Task SyncPickAsync()
    {
        if (_host is not { } host)
            return;
        var pending = host.Host.Actions.Pick.Pending;
        if (pending is null)
        {
            if (_shownPickId is null)
                return;
            _shownPickId = null;
            PaletteOverlay.Close();
            await FinishPaletteCloseAsync(restoreFocus: false);
            RestoreFocusAfterPick();
            return;
        }
        if (_shownPickId == pending.Id)
            return;
        await CloseKeybindingsAsync(restoreFocus: false);
        if (AnyPaletteOpen)
        {
            ClosePalette();
            await FinishPaletteCloseAsync(restoreFocus: false);
        }
        await _paletteAutoFollow.AcquireAsync(() =>
            host.StoreCoordinator.MutateAsync(store => store.SuppressAutoFollow()));
        _shownPickId = pending.Id;
        _terminalFocus.Cancel();
        PaletteOverlay.Open(PickPalette.Placeholder(pending), PickPalette.Items(pending), PickPalette.Options(pending), takeFocus: _windowIsActive);
        PaletteOverlay.RefreshIndicators(_titleBarState.SessionIndicators, _settings, liveSessions: false);
    }

    /// <summary>The shown modal syncs first: its close releases the auto-follow lease and restores
    /// focus, which must not happen after the other modal has opened in the same pass.</summary>
    private async Task SyncModalAsync()
    {
        if (_shownAskId is not null)
        {
            await SyncAskAsync();
            await SyncPickAsync();
        }
        else
        {
            await SyncPickAsync();
            await SyncAskAsync();
        }
    }

    /// <summary>Makes the dialog match the window's GUI question: show a new one, close one that was
    /// answered or cancelled elsewhere. It reads the controller every time, as SyncPickAsync does.</summary>
    private async Task SyncAskAsync()
    {
        if (_host is not { } host)
            return;
        var pending = host.Host.Actions.Pick.PendingAsk;
        if (pending is null)
        {
            if (_shownAskId is null)
                return;
            _shownAskId = null;
            AskOverlay.Close();
            await FinishPaletteCloseAsync(restoreFocus: false);
            RestoreFocusAfterPick();
            return;
        }
        if (_shownAskId == pending.Id)
            return;
        await CloseKeybindingsAsync(restoreFocus: false);
        if (AnyPaletteOpen)
        {
            ClosePalette();
            await FinishPaletteCloseAsync(restoreFocus: false);
        }
        await _paletteAutoFollow.AcquireAsync(() =>
            host.StoreCoordinator.MutateAsync(store => store.SuppressAutoFollow()));
        _shownAskId = pending.Id;
        _terminalFocus.Cancel();
        AskOverlay.Open(pending, host.Host.Actions.Pick.AskDraft, _rendererSettings.FontSize, takeFocus: _windowIsActive);
        await UpdateAskAnchorAsync();
    }

    private async Task UpdateAskAnchorAsync()
    {
        if (!AskOverlay.IsOpen || _host is not { } host || host.Host.Actions.Pick.PendingAsk is not { } ask)
            return;
        OverlayPane? pane;
        try
        {
            pane = await CurrentAskPaneRoleAsync(host, ask.Anchor);
        }
        catch (Exception ex) when (ex is ObjectDisposedException or OperationCanceledException)
        {
            // the window is closing: its close cancels the question, so there is nothing to place
            return;
        }
        if (!AskOverlay.IsOpen || host.Host.Actions.Pick.PendingAsk?.Id != ask.Id)
            return;
        // bounds and split state are read together, after the await, so they describe the same moment
        var bounds = TerminalView.TransformToVisual(AskOverlay)
            .TransformBounds(new Windows.Foundation.Rect(0, 0, TerminalView.ActualWidth, TerminalView.ActualHeight));
        var area = new AskRect(bounds.X, bounds.Y, bounds.Width, bounds.Height);
        AskOverlay.SetAnchor(pane is { } role
            ? AskAnchorGeometry.Pane(area, role, _selection.IsSplit, _selection.SplitRatio ?? AppStore.SplitRatioDefault)
            : area);
    }

    // the anchor's role at open time goes stale: closing the left pane promotes the right one, and
    // the question stays up over the surviving pane, which then fills the whole area
    private static Task<OverlayPane?> CurrentAskPaneRoleAsync(LiveControlHost host, AskAnchor? anchor)
    {
        if (anchor is not { PaneIdentity: { } identity })
            return Task.FromResult<OverlayPane?>(null);
        return host.StoreCoordinator.ReadAsync(store => store.SessionWithId(anchor.SessionId)?.PaneRole(identity));
    }

    private async Task HandleAskAnsweredAsync(string askId, int index)
    {
        if (_shownAskId != askId || _host is not { } host || host.Host.Actions.Pick.PendingAsk?.Id != askId)
            return;
        _shownAskId = null;
        AskOverlay.Close();
        host.Host.Actions.Pick.AnswerAsk(askId, index);
        await _paletteTransitions.RunAsync(() => FinishPaletteCloseAsync(restoreFocus: false));
        RestoreFocusAfterPick();
    }

    private async Task HandleAskEscapedAsync(string askId)
    {
        if (_shownAskId != askId || _host is not { } host || host.Host.Actions.Pick.PendingAsk?.Id != askId)
            return;
        _shownAskId = null;
        AskOverlay.Close();
        host.Host.Actions.Pick.EscapeAsk(askId);
        await _paletteTransitions.RunAsync(() => FinishPaletteCloseAsync(restoreFocus: false));
        RestoreFocusAfterPick();
    }

    private void PresentTerminalAsk(TerminalAskPlacement? placement)
    {
        var view = _terminalAsks.Present(placement);
        if (view is null) _focusedAskId = null;
        ObserveTaskFault(ApplyTerminalAskAsync(view), "Apply terminal ask failed");
    }

    private async Task ApplyTerminalAskAsync(TerminalAskView? view)
    {
        if (view is not null && KeybindingsOverlay.IsOpen)
            await _paletteTransitions.RunAsync(() => CloseKeybindingsAsync());
        var page = await _pageTask;
        await page.ApplyAskAsync(view);
    }

    private void OnPageAskIntentReceived(string askId, AskIntent intent) =>
        DispatcherQueue.TryEnqueue(() => ObserveTaskFault(
            HandleTerminalAskIntentAsync(askId, intent),
            "Terminal ask intent failed"));

    private void OnPageAskFocusChanged(string? askId) =>
        DispatcherQueue.TryEnqueue(() => _focusedAskId = askId);

    // The navigator keeps the draft the answer reads. The store copy is for a dialog shown again
    // after a session switch; separate MutateAsync calls are not ordered, so one writer sends the
    // latest snapshot at a time. An edit of a list's free-form row can select it, so the list redraws.
    private void OnPageAskDraftReceived(string askId, string text) =>
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!_terminalAsks.UpdateDraft(askId, text) || _terminalAsks.DraftSnapshot() is not { } draft)
                return;
            SaveTerminalAskDraft(askId, draft);
            if (_terminalAsks.ListRedraw() is { } view)
                ObserveTaskFault(ApplyTerminalAskAsync(view), "Apply terminal ask failed");
        });

    private void SaveTerminalAskDraft(string askId, AskDraft draft)
    {
        if (_terminalAsks.CurrentSessionId is not { } sessionId)
            return;
        _pendingAskDraft = (sessionId, askId, draft);
        if (!_askDraftWriterRunning)
            ObserveTaskFault(WriteAskDraftsAsync(), "Ask draft write failed");
    }

    private async Task WriteAskDraftsAsync()
    {
        _askDraftWriterRunning = true;
        try
        {
            while (_pendingAskDraft is { } draft && _host is { } host)
            {
                _pendingAskDraft = null;
                await host.StoreCoordinator.MutateAsync(store =>
                    store.UpdateAskDraft(draft.SessionId, draft.AskId, saved => saved.CopyFrom(draft.Draft)));
            }
        }
        finally
        {
            _askDraftWriterRunning = false;
        }
    }

    private void OnPageHudLinkRequested(string url) =>
        ObserveTaskFault(Task.Run(() => OpenHudLink(url)), "Open hud link failed");

    /// <summary>The page reports only the URL under the pointer and runs program-controlled text, so
    /// the policy decides again here. A file link is shown in Explorer the way the sidebar reveals a
    /// directory; it is never opened, since opening a file can run it.</summary>
    private static void OpenHudLink(string url)
    {
        switch (HudLinkPolicy.ActionFor(url))
        {
            case HudLinkAction.Open open:
                Process.Start(new ProcessStartInfo(open.Url) { UseShellExecute = true })?.Dispose();
                break;
            case HudLinkAction.Reveal reveal:
                Process.Start(WindowsExplorer.StartInfo(HudLinkPolicy.ExplorerSelectArguments(reveal.Path)))?.Dispose();
                break;
        }
    }

    private async Task HandleTerminalAskIntentAsync(string askId, AskIntent intent)
    {
        switch (_terminalAsks.Apply(askId, intent))
        {
            case TerminalAskResolution.Redraw redraw:
                await ApplyTerminalAskAsync(redraw.View);
                break;
            case TerminalAskResolution.Drafted drafted:
                SaveTerminalAskDraft(askId, drafted.Draft);
                await ApplyTerminalAskAsync(drafted.View);
                break;
            case TerminalAskResolution.Resolve resolve when _host is { } host:
                // the store raises AsksChanged, and the republished snapshot clears the page
                await host.StoreCoordinator.MutateAsync(store => store.ResolveAsk(resolve.SessionId, resolve.AskId, resolve.Result));
                break;
        }
    }

    /// <summary>Upstream's Command-W dismisses the question that owns input; one drawn but not
    /// focused, or hidden, leaves the chord to close the session.</summary>
    private bool EscapeFocusedTerminalAsk()
    {
        if (_focusedAskId is not { } askId || _terminalAsks.CurrentAskId != askId)
            return false;
        ObserveTaskFault(HandleTerminalAskIntentAsync(askId, new AskIntent.Cancel()), "Terminal ask dismissal failed");
        return true;
    }

    // MARK: - HTML overlay pages

    /// <summary>Keeps the host's display scale at this window's, which a picture's natural size is
    /// measured at (upstream backingScale, #844).</summary>
    private void TrackDisplayScale(LiveControlHost host)
    {
        void Attach(XamlRoot root)
        {
            host.Host.Actions.DisplayScale = root.RasterizationScale;
            root.Changed += (sender, _) => host.Host.Actions.DisplayScale = sender.RasterizationScale;
        }

        if (Content?.XamlRoot is { } ready)
        {
            Attach(ready);
            return;
        }
        void OnLoaded(object sender, RoutedEventArgs args)
        {
            RootGrid.Loaded -= OnLoaded;
            if (Content?.XamlRoot is { } root)
                Attach(root);
        }
        RootGrid.Loaded += OnLoaded;
    }

    private void WireHtmlOverlays(LiveControlHost host)
    {
        var registry = new HtmlOverlayRegistry(host.HtmlPages, new AppHtmlBrowser(() => Content?.XamlRoot, _contentDialogs),
            background => HtmlPageTheme.From(_rendererSettings, background));
        registry.Bridge.Window = _windowId.ToString("D").ToUpperInvariant();
        registry.Bridge.Dispatch = _applicationHost.DispatchPageRequestAsync;
        _htmlPages = registry;
        TrackDisplayScale(host);
        // a page made before the next settings apply opens at the saved zoom
        ObserveTaskFault(registry.SetZoomAsync(_settings.EffectiveHtmlOverlayZoom), "Html zoom apply failed");
        host.HtmlOverlayReleased += id => DispatcherQueue.TryEnqueue(() => ReleaseHtmlPage(id));
        // the reload event, not the snapshot, gives a page its new revision: a snapshot taken before
        // the reload can arrive after it and would load the old target again
        host.HtmlOverlayReloaded += page => DispatcherQueue.TryEnqueue(() => registry.Apply(page));
        host.HtmlOverlayNavigator = (id, navigation) =>
        {
            var done = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (!DispatcherQueue.TryEnqueue(() =>
                {
                    try { done.SetResult(registry.Navigate(id, navigation)); }
                    catch (Exception e) { done.SetException(e); }
                }))
                done.SetResult(OverlayHtmlError.NotRealized);
            return done.Task;
        };
        // a strip click hands the keys back to the terminal: the page takes them only when clicked. The page
        // of a page companion keeps them, since its row has no terminal
        HtmlOverlayPanel.NavigateRequested += (id, navigation) =>
        {
            registry.Navigate(id, navigation);
            FocusActiveTerminal();
        };
        HtmlOverlayPanel.CopyLinkRequested += id =>
        {
            registry.CopyLink(id);
            FocusActiveTerminal();
        };
        HtmlOverlayPanel.ReloadRequested += id =>
        {
            ObserveTaskFault(host.StoreCoordinator.MutateAsync(store =>
            {
                if (store.HtmlOverlaySlot(id) is { } slot)
                    store.ReloadHtmlOverlay(slot.Session.Id, slot.Pane, HtmlReloadTarget.Current);
            }), "HTML page reload failed");
            FocusActiveTerminal();
        };
        HtmlOverlayPanel.HideRequested += id =>
        {
            ObserveTaskFault(host.StoreCoordinator.MutateAsync(store => store.HideHtmlOverlay(id)), "HTML page hide failed");
            FocusActiveTerminal();
        };
        HtmlOverlayPanel.CloseRequested += id =>
        {
            // a page companion is its page, so it closes as its row does, with the confirmation and the undo
            if (_selection.IsPage && _selection.HtmlOverlay?.Id == id && _selection.SessionId is { } companion
                && _sidebar is { } sidebar)
                ObserveTaskFault(sidebar.CloseSessionsAsync([companion], CurrentSidebarCloseOptions()), "Page companion close failed");
            else
                ObserveTaskFault(host.StoreCoordinator.MutateAsync(store => store.CloseHtmlOverlay(id)), "HTML page close failed");
            FocusActiveTerminal();
        };
        HtmlOverlayPanel.StripPressed += FocusActiveTerminal;
        _pageKeyboard = new HtmlPageKeyboardHook(WinRT.Interop.WindowNative.GetWindowHandle(this), IsPageAppChord,
            () => _switcher.IsActive, OnPageKey);
        HtmlOverlayPanel.PageFocusChanged += () => DispatcherQueue.TryEnqueue(() =>
        {
            RefreshPageKeyboard();
            // upstream HtmlOverlayPage webView.onFocus: a page on a pane focuses the pane it covers
            if (HtmlOverlayPanel.FocusedPage(FocusedElement()) is { } id && _shownPanePages.ContainsKey(id))
                ObserveTaskFault(host.StoreCoordinator.MutateAsync(store => store.FocusHtmlOverlayPane(id)),
                                 "Pane page focus failed");
        });
    }

    /// <summary>The page's keys reach the window only through the hook, and only while a page has them.</summary>
    private void RefreshPageKeyboard()
    {
        if (_pageKeyboard is not { } hook) return;
        if (_windowIsActive && HtmlOverlayPanel.HoldsFocus(FocusedElement()))
            hook.Install();
        else
            hook.Uninstall();
    }

    // runs inside the hook: the same built-in chords the window takes outside the terminal, no custom commands
    private bool IsPageAppChord(PhysicalChord physical)
    {
        if (AskOverlay.IsOpen || KeybindingsOverlay.IsOpen || _hotkeyStates.Active is not { } state) return false;
        return SettingsShortcuts.Opens(state.Keymap, physical)
               || (state.Router.Handle(physical) is { } action && !HtmlPageKeyFilter.StaysWithPage(action, physical)
                   && _commandRouter?.CanExecute(action) == true);
    }

    // runs inside the hook, so the work waits for the dispatcher
    private void OnPageKey(HtmlPageKey key) => DispatcherQueue.TryEnqueue(() =>
    {
        switch (key.Command)
        {
            case HtmlPageKeyCommand.Chord when key.Chord is { } chord:
                HandleChord(chord);
                break;
            case HtmlPageKeyCommand.SwitcherTab:
                HandleSwitcherKey(SessionSwitcherKey.Tab);
                break;
            case HtmlPageKeyCommand.SwitcherReverseTab:
                HandleSwitcherKey(SessionSwitcherKey.ReverseTab);
                break;
            case HtmlPageKeyCommand.SwitcherEscape:
                HandleSwitcherKey(SessionSwitcherKey.Escape);
                break;
            case HtmlPageKeyCommand.SwitcherControlReleased:
                HandleSwitcherKey(SessionSwitcherKey.ControlReleased);
                break;
            case HtmlPageKeyCommand.KeyboardShortcuts:
                NoteUserActivity();
                ObserveTaskFault(ToggleKeybindingsAsync(), "Keyboard shortcuts failed");
                break;
        }
        if (!key.PageInput) return;
        NoteUserActivity();
        if ((HtmlOverlayPanel.FocusedPage(FocusedElement()) ?? HtmlOverlayPanel.ShownPage) is { } id
            && _htmlPageViews.TryGetValue(id, out var view))
            view.NoteKeyInput();
    });

    /// <summary>Shows the selected session's pages: the page in its overlay slot, unless the dashboard or
    /// a zoomed pane covers the slot, and the pages on its panes. A page over a terminal never takes the
    /// keyboard by itself; a click in it does. The page of a page companion takes it when it shows.</summary>
    private void PresentHtmlOverlay(LiveSelectionSnapshot snapshot)
    {
        if (_htmlPages is not { } registry) return;
        PresentSessionBackdrop(snapshot);
        var focused = HtmlOverlayPanel.FocusedPage(FocusedElement());
        var previous = HtmlOverlayPanel.ShownPage;
        var overlay = snapshot.HtmlOverlay is { } page && snapshot.OverlayVisible && !snapshot.DashboardOpen
                      && snapshot.ZoomPaneId is null
            ? page
            : null;
        _shownHtmlOverlay = overlay;
        if (previous is { } old && old != overlay?.Id) registry.Existing(old)?.SetOnScreen(false);
        if (overlay is null)
        {
            HtmlOverlayPanel.Conceal();
        }
        else
        {
            var live = registry.Existing(overlay.Id);
            HtmlOverlayPanel.Present(overlay.Id, HtmlStrip(overlay, live),
                HtmlPageTheme.From(_rendererSettings, snapshot.OverlayBackgroundColor), snapshot.OverlaySizePercent,
                new OverlayPointSize(snapshot.OverlayWidth, snapshot.OverlayHeight), overlay.Chrome,
                canHide: !snapshot.IsPage);
            if (live is not null)
                live.SetOnScreen(true);
            else
                ObserveTaskFault(RealizeHtmlPageAsync(registry, overlay, snapshot.OverlayBackgroundColor, pane: false),
                    "HTML page failed to open");
        }
        PresentPanePages(registry, snapshot);
        if (focused is { } focusedPage && !HtmlOverlayPanel.IsOnScreen(focusedPage)) FocusActiveTerminal();
        // a page that is still opening gets the keyboard from RealizeHtmlPageAsync
        else if (ShownRowPage is { } rowPage && rowPage != previous)
            FocusActiveTerminal();
    }

    // the window draws a floating session page, so the terminal page has to be told to mute under it
    private void PresentSessionBackdrop(LiveSelectionSnapshot snapshot)
    {
        var muted = HtmlPanePagePlacement.MutesBackdrop(snapshot);
        if (muted == _sessionBackdropMuted) return;
        _sessionBackdropMuted = muted;
        ObserveTaskFault(SendSessionBackdropAsync(muted), "Session backdrop apply failed");
    }

    private async Task SendSessionBackdropAsync(bool muted)
    {
        var page = await _pageTask;
        await page.SetSessionBackdropAsync(muted);
    }

    /// <summary>Shows each page on a pane over the pane the terminal page last reported for it.</summary>
    private void PresentPanePages(HtmlOverlayRegistry registry, LiveSelectionSnapshot snapshot)
    {
        var placed = HtmlPanePagePlacement.For(snapshot, _paneRects);
        var previous = _shownPanePages;
        _shownPanePages = placed.ToDictionary(item => item.Page.Page.Id);
        foreach (var id in previous.Keys)
            if (!_shownPanePages.ContainsKey(id)) registry.Existing(id)?.SetOnScreen(false);
        HtmlOverlayPanel.PresentPanes([.. placed.Select(item => new PaneFrameRequest(
            item.Page.Page.Id,
            HtmlStrip(item.Page.Page, registry.Existing(item.Page.Page.Id)),
            HtmlPageTheme.From(_rendererSettings, item.Page.BackgroundColor),
            item.Rect,
            item.Dimmed ? _rendererSettings.InactivePaneMuteOpacity : 0))]);
        foreach (var item in placed)
        {
            if (registry.Existing(item.Page.Page.Id) is { } live)
                live.SetOnScreen(true);
            else
                ObserveTaskFault(RealizeHtmlPageAsync(registry, item.Page.Page, item.Page.BackgroundColor, pane: true),
                    "HTML page failed to open");
        }
    }

    // the terminal page reports the panes after it lays them out, so a page follows its pane
    private void OnPagePaneRectsReceived(IReadOnlyList<PaneRect> rects)
    {
        _paneRects = rects;
        if (_htmlPages is not { } registry) return;
        var focused = HtmlOverlayPanel.FocusedPage(FocusedElement());
        PresentPanePages(registry, _selection);
        if (focused is { } page && !HtmlOverlayPanel.IsOnScreen(page)) FocusActiveTerminal();
    }

    private async Task RealizeHtmlPageAsync(HtmlOverlayRegistry registry, HtmlOverlay overlay, string? background,
                                            bool pane)
    {
        var page = await registry.RealizeAsync(overlay, async () =>
        {
            var profile = HtmlPageProfile.For(overlay, _applicationHost.PersistentBrowser.Identifier);
            _htmlPageEnvironment ??= CoreWebView2Environment.CreateWithOptionsAsync(
                string.Empty, WebViewProfile.Directory(), new CoreWebView2EnvironmentOptions()).AsTask();
            var environment = await _htmlPageEnvironment;
            var control = HtmlOverlayPanel.AddControl(overlay.Id, HtmlPageTheme.From(_rendererSettings, background),
                                                      opaque: overlay.Source is HtmlSource.Url, pane);
            try
            {
                var view = await WinRtHtmlPageView.CreateAsync(control, environment, profile);
                _htmlPageViews[overlay.Id] = view;
                return view;
            }
            catch
            {
                HtmlOverlayPanel.RemoveControl(overlay.Id);
                throw;
            }
        }, background);
        if (page.IsClosed)
        {
            _htmlPageViews.Remove(page.Id);
            HtmlOverlayPanel.RemoveControl(page.Id);
            return;
        }
        if (!_wiredHtmlPages.Add(page.Id)) return;
        page.Changed += () => UpdateHtmlStrip(page);
        page.SetOnScreen(HtmlOverlayPanel.IsOnScreen(page.Id));
        UpdateHtmlStrip(page);
        if (ShownRowPage == page.Id)
            FocusActiveTerminal();
    }

    // the shown overlay's copy gives the strip its target; the live page gives its load state
    private void UpdateHtmlStrip(HtmlOverlayPage page)
    {
        if (_shownHtmlOverlay is { } shown && shown.Id == page.Id && HtmlOverlayPanel.ShownPage == page.Id)
            HtmlOverlayPanel.Update(page.Id, HtmlStrip(shown, page));
        else if (_shownPanePages.TryGetValue(page.Id, out var placed))
            HtmlOverlayPanel.Update(page.Id, HtmlStrip(placed.Page.Page, page));
    }

    private void ReleaseHtmlPage(Guid id)
    {
        var focused = HtmlOverlayPanel.HoldsFocus(FocusedElement());
        _htmlPages?.Release(id);
        _wiredHtmlPages.Remove(id);
        _htmlPageViews.Remove(id);
        _shownPanePages.Remove(id);
        HtmlOverlayPanel.RemoveControl(id);
        if (HtmlOverlayPanel.ShownPage == id) HtmlOverlayPanel.Conceal();
        if (focused && !HtmlOverlayPanel.HoldsFocus(FocusedElement())) FocusActiveTerminal();
        RefreshPageKeyboard();
    }

    // the live page's report is newer than the snapshot's copy of the overlay
    private static HtmlOverlayStrip HtmlStrip(HtmlOverlay overlay, HtmlOverlayPage? page) => page is null
        ? HtmlOverlayStrip.From(overlay, overlay.LoadState, overlay.LoadError, overlay.Current)
        : HtmlOverlayStrip.From(overlay, page.LoadState, page.LoadError, page.Current);

    private object? FocusedElement() =>
        Content?.XamlRoot is { } root ? Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(root) : null;

    private void PresentHud(TerminalHudPlacement? placement)
    {
        // the store republishes the snapshot for search, focus and layout changes that leave the panel as it is
        if (placement == _presentedHud)
            return;
        _presentedHud = placement;
        var view = placement is { } shown ? TerminalHudViews.From(shown) : null;
        ObserveTaskFault(ApplyHudAsync(view), "Apply hud failed");
    }

    private async Task ApplyHudAsync(TerminalHudView? view)
    {
        var page = await _pageTask;
        await page.ApplyHudAsync(view);
    }

    private void OnPageHudMetricsReceived(string paneId, HudSessionMetrics metrics, HudRect? singlePane) =>
        ObserveTaskFault(ApplyHudMetricsAsync(paneId, metrics, singlePane), "Hud metrics update failed");

    private async Task ApplyHudMetricsAsync(string paneId, HudSessionMetrics metrics, HudRect? singlePane)
    {
        // the page measures on its first layout, which can come before the host is attached, and it
        // does not post the same values again
        var host = await _hostReady.Task;
        await host.ApplyHudMetricsAsync(paneId, metrics, singlePane);
    }

    private void RestoreFocusAfterPick()
    {
        // a picker answered in a background window must not pull focus away from the user's foreground app
        _terminalFocus.Request(_windowIsActive, FocusActiveTerminal);
    }

    private bool IsCloseSessionChord(VirtualKey key) =>
        (_shownPickId is not null || _shownAskId is not null)
        && PhysicalFromKey(key) is { } physical
        && _hotkeyStates.Active.Router.Handle(physical) == BuiltinAction.CloseSession;

    private async Task RefreshInterceptChordsAsync()
    {
        var page = await _pageTask;
        await PublishHotkeyManifestAsync(page, keymap: null);
    }

    /// <param name="keymap">The keymap to publish, or null for the active one. A refresh passes null: a keymap
    /// read before the gate could be older than one a keymap.reload commits while the refresh waits.</param>
    private async Task PublishHotkeyManifestAsync(
        XtermPage page, Keymap? keymap, IReadOnlyList<KeymapDiagnostic>? diagnostics = null)
    {
        await _hotkeyManifestGate.WaitAsync();
        keymap ??= _hotkeyStates.Active.Keymap;
        var pending = _hotkeyStates.Prepare(keymap);
        try
        {
            var manifest = pending.Router.CreateManifest(
                pending.Generation,
                action => WindowCommandRouter.ActionImplementations.TryGetValue(action, out var implemented) &&
                    implemented);
            manifest = SettingsShortcuts.AddToManifest(keymap, manifest);
            // a chord whose action zoom disables reaches the zoomed terminal (upstream disabled menu items)
            var zoomPassthroughSingles = pending.Router.InterceptChords
                .Where(chord => pending.Router.Handle(chord) is { } action && ModalActionGate.PassesThroughInZoom(action))
                .ToArray();
            var dashboardPassthroughSingles = ModalActionGate.DashboardPassthroughChords(
                pending.Router, keymap, manifest);
            if (await page.SetHotkeyManifestAsync(
                    manifest,
                    zoomPassthroughSingles,
                    dashboardPassthroughSingles))
            {
                _hotkeyStates.Commit(pending.Generation);
                _keymap = keymap;
                if (diagnostics is not null)
                    _keymapDiagnostics = diagnostics;
                _keybindingsManifest = manifest;
                ApplyShortcutHints();
                if (KeybindingsOverlay.IsOpen)
                    KeybindingsOverlay.Refresh(CurrentKeybindingGroups());
            }
            else
                _hotkeyStates.Reject(pending.Generation);
        }
        catch
        {
            _hotkeyStates.Reject(pending.Generation);
            throw;
        }
        finally
        {
            _hotkeyManifestGate.Release();
        }
    }

    private void OnRootKeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        if (AskOverlay.IsOpen || KeybindingsOverlay.IsOpen) return;
        if (PhysicalFromKey(e.Key) is not { } physical) return;
        // A focused plain-text control (e.g. the sidebar's inline rename box) must receive every
        // keystroke as text; letting single-letter chords (e.g. "n", "r") pre-empt it here would
        // silently eat characters before they ever reach the TextBox. The palette's query box is the
        // exception, but not for a pick: upstream keeps a pending pick modal for window actions.
        if (IsTextInputFocused() &&
            !(AnyPaletteOpen && _shownPickId is null && PaletteKeys.PassesToWindow(physical)))
            return;
        if (HandleChord(physical)) e.Handled = true;
    }

    // The window's root ScrollViewer takes the focus on a pointer release that reaches it unhandled,
    // so a click on an empty part of the title bar moved the keyboard focus out of the terminal.
    private void OnRootPointerReleased(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        NoteUserActivity();
        e.Handled = true;
    }

    // MARK: - Ctrl-Tab session switcher

    // the terminal page reports these keys itself; the window's own key events cover the rest of the
    // window (the sidebar, the title bar), before XAML takes Ctrl+Tab for focus navigation
    private void OnRootPreviewKeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        if (IsTerminalFocused()) return;
        NoteUserActivity();
        if (e.Key == VirtualKey.F1 && IsKeyDown(VirtualKey.Control) && IsKeyDown(VirtualKey.Shift)
            && !IsKeyDown(VirtualKey.Menu))
        {
            e.Handled = true;
            ObserveTaskFault(ToggleKeybindingsAsync(), "Keyboard shortcuts failed");
            return;
        }
        if (KeybindingsOverlay.IsOpen) return;
        if (e.Key == VirtualKey.Tab && IsKeyDown(VirtualKey.Control))
        {
            HandleSwitcherKey(IsKeyDown(VirtualKey.Shift) ? SessionSwitcherKey.ReverseTab : SessionSwitcherKey.Tab);
            e.Handled = true;
        }
        else if (e.Key == VirtualKey.Escape && _switcher.IsActive)
        {
            HandleSwitcherKey(SessionSwitcherKey.Escape);
            e.Handled = true;
        }
    }

    private void OnRootPreviewKeyUp(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        if (_switcher.IsActive && e.Key is VirtualKey.Control or VirtualKey.LeftControl or VirtualKey.RightControl)
            HandleSwitcherKey(SessionSwitcherKey.ControlReleased);
    }

    private void HandleSwitcherKey(SessionSwitcherKey key)
    {
        NoteUserActivity();
        switch (key)
        {
            case SessionSwitcherKey.Tab or SessionSwitcherKey.ReverseTab:
                _switcher.Tab(key == SessionSwitcherKey.ReverseTab, CanSwitchSessions(), () => _titleBarState.SwitcherSessions);
                break;
            case SessionSwitcherKey.Escape:
                _switcher.Escape();
                break;
            case SessionSwitcherKey.ControlReleased:
                if (_switcher.ControlReleased(CanSwitchSessions()) is { } sessionId)
                    ObserveTaskFault(SelectRecentSessionAsync(sessionId), "Session switch failed");
                break;
        }
        SyncPageSwitcher();
    }

    internal bool HandleQuickSwitcherKey(SessionSwitcherKey key)
    {
        HandleSwitcherKey(key);
        return _switcher.IsActive;
    }

    internal void ShowQuickKeybindings()
    {
        ActivateWindow();
        ObserveTaskFault(ToggleKeybindingsAsync(), "Keyboard shortcuts failed");
    }

    // upstream canSwitch (uiActionsEnabled): not while a palette, a question, zoom or the dashboard has the keys
    private bool CanSwitchSessions() =>
        !AnyPaletteOpen && !AskOverlay.IsOpen && !KeybindingsOverlay.IsOpen && UiActionsEnabled();

    private bool UiActionsEnabled() =>
        ModalActionGate.UiActionsEnabled(_host?.ZoomActive == true, _selection.DashboardOpen);

    // the page assumes a switch from its own Ctrl+Tab; tell it when none began or one ended here
    private void SyncPageSwitcher()
    {
        if (_pageTask.IsCompletedSuccessfully)
            ObserveTaskFault(_pageTask.Result.SetSwitcherActiveAsync(_switcher.IsActive), "Switcher sync failed");
    }

    private void OnSwitcherChanged()
    {
        RefreshUiAutoFollowSuppression();
        if (_switcher.IsActive)
            SwitcherOverlay.Show(_switcher.Candidates, _switcher.Index, _settings);
        else
            SwitcherOverlay.Hide();
    }

    // a page in the overlay slot is a WebView2 too, and the terminal's keys are not its keys
    private bool IsTerminalFocused() => ReferenceEquals(FocusedElement(), TerminalView);

    internal bool TerminalHoldsKeyboard => _windowIsActive && IsTerminalFocused()
        && _pageTask is { IsCompletedSuccessfully: true, Result.TextFieldHasFocus: false };

    private static bool IsKeyDown(VirtualKey key) =>
        Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(key)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

    private bool IsTextInputFocused() =>
        Content?.XamlRoot is { } root &&
        Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(root) is TextBox or PasswordBox or RichEditBox;

    private bool UiAutoFollowSuppressed =>
        _sidebarRenaming || _sidebarPopupOpen || _recentSessionsOpen || _customCommandsOpen || _appMenuOpen || _editingText
        || _nativeDialogs != 0 || _switcher.IsActive;

    private void RefreshUiAutoFollowSuppression()
    {
        if (_host is { } host && !_bootstrapCancellation.IsCancellationRequested)
            ObserveTaskFault(host.SetUiAutoFollowSuppressedAsync(UiAutoFollowSuppressed,
                _bootstrapCancellation.Token), "Auto-follow suppression failed");
        if (!UiAutoFollowSuppressed)
            DispatcherQueue.TryEnqueue(RestorePendingTerminalFocus);
    }

    private void RestorePendingTerminalFocus()
    {
        if (!_windowIsActive || UiAutoFollowSuppressed || _applicationHost.Quick.HoldsKey
            || _bootstrapCancellation.IsCancellationRequested) return;
        if (!WindowsTaskbarFlash.IsForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(this))) return;
        _terminalFocus.Activated(modalOpen: AnyPaletteOpen || AskOverlay.IsOpen || KeybindingsOverlay.IsOpen, FocusActiveTerminal);
    }

    private void NoteUserActivity()
    {
        if (_host is { } host && !_bootstrapCancellation.IsCancellationRequested)
            ObserveTaskFault(host.NoteUserActivityAsync(_bootstrapCancellation.Token), "User activity update failed");
    }

    private async Task RevealAutoFollowedAsync(Guid sessionId)
    {
        if (_host is not { } host || !_windowIsActive || UiAutoFollowSuppressed
            || _bootstrapCancellation.IsCancellationRequested) return;
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        var paneId = await host.RevealAutoFollowedAsync(sessionId,
            () => WindowsTaskbarFlash.IsForegroundWindow(hwnd), _bootstrapCancellation.Token);
        if (paneId is not null && _acceptedPaneId == paneId && _selection.SessionId == sessionId
            && _windowIsActive && !UiAutoFollowSuppressed && WindowsTaskbarFlash.IsForegroundWindow(hwnd))
            FocusTerminal(paneId);
    }

    /// <summary>A WinUI key event as a keymap-space physical chord (null = not hotkey material).</summary>
    private static PhysicalChord? PhysicalFromKey(VirtualKey key)
    {
        static bool Down(VirtualKey k) =>
            Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(k)
                .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        var name = WindowsVirtualKeyNames.KeyName((int)key);
        if (name is null) return null;
        return new PhysicalChord(Down(VirtualKey.Control), Down(VirtualKey.Menu),
            Down(VirtualKey.Shift), name);
    }

    /// <summary>Dispatch a physical chord through the router to the same mutators the control
    /// socket drives. Returns whether an action fired.</summary>
    private bool HandleChord(PhysicalChord physical, long? generation = null, string? sourcePaneId = null)
    {
        if (AskOverlay.IsOpen || KeybindingsOverlay.IsOpen)
            return false;
        NoteUserActivity();
        var hotkeyState = generation is { } value
            ? _hotkeyStates.Resolve(value)
            : _hotkeyStates.Active;
        if (hotkeyState is not null && SettingsShortcuts.Opens(hotkeyState.Keymap, physical))
        {
            OpenSettings();
            return true;
        }
        if (hotkeyState?.Router.Handle(physical) is not { } action)
            return false;

        return ExecuteBuiltinHotkey(action, sourcePaneId);
    }

    /// <summary>Run the built-in action of a leader sequence the page matched.</summary>
    private void HandleSequence(BuiltinSequenceEvent hit)
    {
        if (_hotkeyStates.Resolve(hit.Generation) is null || !BuiltinActions.TryParse(hit.Action, out var action))
            return;
        NoteUserActivity();
        ExecuteBuiltinHotkey(action, hit.PaneId);
    }

    internal bool ExecuteBuiltinHotkey(BuiltinAction action, string? sourcePaneId = null)
    {
        if (AskOverlay.IsOpen || KeybindingsOverlay.IsOpen)
            return false;
        var router = _commandRouter;
        if (router is null || !router.CanExecute(action))
            return false;

        Task execution;
        if (AnyPaletteOpen && _shownPickId is null && PaletteKeys.ClosesPaletteFirst(action))
        {
            execution = ClosePaletteThenExecuteAsync(router, action);
        }
        else
        {
            // The handlers read the pane synchronously, before their first await.
            _hotkeySourcePaneId = sourcePaneId;
            try { execution = router.ExecuteAsync(action); }
            finally { _hotkeySourcePaneId = null; }
        }
        ObserveTaskFault(execution, $"Hotkey action {action} failed");
        return true;
    }

    private async Task ClosePaletteThenExecuteAsync(WindowCommandRouter router, BuiltinAction action)
    {
        await _paletteTransitions.RunAsync(async () =>
        {
            if (!AnyPaletteOpen)
                return;
            ClosePalette();
            await FinishPaletteCloseAsync();
        });
        await router.ExecuteAsync(action);
    }

    private async Task OpenDirectoryIntoActiveAsync()
    {
        var picker = new Windows.Storage.Pickers.FolderPicker();
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker,
            WinRT.Interop.WindowNative.GetWindowHandle(this));
        _nativeDialogs++;
        RefreshUiAutoFollowSuppression();
        try
        {
            if (await picker.PickSingleFolderAsync() is { } folder)
                _sidebar?.NewSessionInActiveWorkspace(folder.Path);
        }
        finally
        {
            _nativeDialogs--;
            RefreshUiAutoFollowSuppression();
        }
    }

    private void OnSettingsClick(object sender, RoutedEventArgs args) => OpenSettings();

    private void OpenSettings() => ((App)Application.Current).OpenSettings();

    internal async Task<IReadOnlyList<KeybindingGroup>> ReadSettingsShortcutsAsync()
    {
        var host = await _hostReady.Task;
        return await host.StoreCoordinator.ReadAsync(_ => KeybindingsCatalog.Create(
            host.Host.Actions.LoadKeymap(), host.Host.Actions.KeymapDiagnostics));
    }

    private async Task OpenPaletteAsync(
        WindowPaletteMode mode,
        IReadOnlyDictionary<BuiltinAction, WindowCommandState> states,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(states);

        var host = await _hostReady.Task.WaitAsync(cancellationToken);
        if (host.Host.Actions.Pick.ModalPending)
            return;
        var keymap = _hotkeyStates.Active.Keymap;
        var currentTheme = LiveThemeSettings.Resolve(
            _settings,
            _themeCatalog,
            _systemDark).Theme?.Name;
        var followsSystemAppearance = LiveThemeSettings.From(_settings).Sync;
        var snapshot = await host.StoreCoordinator.ReadAsync(
            store => host.Host.Actions.Zoom.Target is null && mode != WindowPaletteMode.Attention
                ? WindowPaletteProjection.Create(
                    mode,
                    store,
                    keymap,
                    action => states[action],
                    _themeCatalog,
                    currentTheme,
                    followsSystemAppearance)
                : null,
            cancellationToken);
        if (mode == WindowPaletteMode.Attention && host.Host.Actions.Zoom.Target is null)
            snapshot = WindowPaletteProjection.Attention(await _applicationHost.ReadAttentionAsync(cancellationToken));
        if (snapshot is null)
            return;

        await PresentPaletteAsync(host, snapshot, workspaceThemeTarget: null, cancellationToken);
    }

    private async Task PresentPaletteAsync(
        LiveControlHost host,
        WindowPaletteSnapshot snapshot,
        Guid? workspaceThemeTarget,
        CancellationToken cancellationToken)
    {
        await CloseKeybindingsAsync(restoreFocus: false);
        if (IconPaletteOverlay.IsOpen)
        {
            IconPaletteOverlay.Close();
            await FinishPaletteCloseAsync(restoreFocus: false);
        }
        await _paletteAutoFollow.AcquireAsync(() =>
            host.StoreCoordinator.MutateAsync(
                store => store.SuppressAutoFollow(),
                cancellationToken));
        try
        {
            // opening another palette over a theme palette replaces it without a close
            await CancelThemePreviewAsync();
            _openPaletteMode = snapshot.Mode;
            _workspaceThemeTarget = workspaceThemeTarget;
            ThemePreviewFor(snapshot.Mode)?.Begin();
            PaletteOverlay.Open(
                snapshot.Placeholder,
                snapshot.Items,
                new PaletteOpenOptions
                {
                    PreserveInputOrderForEmptyQuery = snapshot.PreserveInputOrderForEmptyQuery,
                    InitialSelectionId = snapshot.InitialSelectionId,
                    Dimmed = snapshot.Dimmed,
                    KeepsOpenOnAccept = snapshot.KeepsOpenOnAccept,
                    Hint = snapshot.Hint,
                });
            PaletteOverlay.RefreshIndicators(_titleBarState.SessionIndicators, _settings, liveSessions: false);
            // a change the feed applied between the read and the open would otherwise be lost
            RefreshAttentionPalette();
        }
        catch
        {
            _themePreview.Abandon();
            _workspaceThemePreview.Abandon();
            await _paletteAutoFollow.ReleaseAsync(() =>
                host.StoreCoordinator.MutateAsync(
                    store => store.ResumeAutoFollow(),
                    CancellationToken.None));
            throw;
        }
    }

    /// <summary>The workspace's session goes on screen first, so the preview is visible; a
    /// workspace without sessions opens with nothing to preview, and a pick still saves.</summary>
    private async Task OpenWorkspaceThemePaletteAsync(Guid workspaceId)
    {
        var host = await _hostReady.Task;
        if (host.Host.Actions.Pick.ModalPending)
            return;
        var snapshot = await host.StoreCoordinator.ReadAsync(store =>
            host.Host.Actions.Zoom.Target is null && store.Workspaces.Find(w => w.Id == workspaceId) is { IsRoot: false } workspace
                ? WindowPaletteProjection.WorkspaceThemes(_themeCatalog, workspace.Name, workspace.ThemeName)
                : null);
        if (snapshot is null)
            return;

        await host.StoreCoordinator.MutateAsync(store =>
        {
            if (WorkspaceThemeTarget.SessionToSelect(store, workspaceId) is { } sessionId)
                WindowPaletteActions.SelectSession(store, sessionId);
        });
        await PresentPaletteAsync(host, snapshot, workspaceId, CancellationToken.None);
        CloseWorkspacePalettesWithoutWorkspace();
    }

    private sealed record WorkspaceIconOpening(string? CurrentIcon);

    private async Task OpenWorkspaceIconPaletteAsync(Guid workspaceId)
    {
        var host = await _hostReady.Task;
        if (host.Host.Actions.Pick.ModalPending)
            return;
        var opening = await host.StoreCoordinator.ReadAsync(store =>
            host.Host.Actions.Zoom.Target is null && store.Workspaces.Find(w => w.Id == workspaceId) is { IsRoot: false } workspace
                ? new WorkspaceIconOpening(workspace.IconName)
                : null);
        if (opening is null)
            return;

        await CloseKeybindingsAsync(restoreFocus: false);
        if (AnyPaletteOpen)
        {
            ClosePalette();
            await FinishPaletteCloseAsync(restoreFocus: false);
        }
        await _paletteAutoFollow.AcquireAsync(() =>
            host.StoreCoordinator.MutateAsync(store => store.SuppressAutoFollow()));
        try
        {
            _workspaceIconTarget = workspaceId;
            IconPaletteOverlay.Open(opening.CurrentIcon);
        }
        catch
        {
            _workspaceIconTarget = null;
            await _paletteAutoFollow.ReleaseAsync(() =>
                host.StoreCoordinator.MutateAsync(store => store.ResumeAutoFollow(), CancellationToken.None));
            throw;
        }
        CloseWorkspacePalettesWithoutWorkspace();
    }

    private void OnIconPaletteSelectionChanged(IconPaletteCell? cell)
    {
        if (_workspaceIconTarget is not { } workspaceId)
            return;
        if (cell is null)
        {
            Sidebar.EndWorkspaceIconPreview();
            return;
        }

        var iconName = cell.Name;
        Sidebar.PreviewWorkspaceIcon(workspaceId, iconName);
    }

    /// <summary>The preview stays on the row until the save answers, so the row never shows the old
    /// icon in between.</summary>
    private async Task HandleIconPaletteAcceptedAsync(string? iconName)
    {
        Guid? target = null;
        await _paletteTransitions.RunAsync(async () =>
        {
            target = _workspaceIconTarget;
            await FinishPaletteCloseAsync(restoreFocus: false, endIconPreview: false);
        });

        try
        {
            var saved = target is { } workspaceId && await SaveWorkspaceIconAsync(workspaceId, iconName);
            if (!saved)
                Sidebar.EndWorkspaceIconPreview();
        }
        catch
        {
            Sidebar.EndWorkspaceIconPreview();
            throw;
        }
        finally
        {
            FocusActiveTerminal();
        }
    }

    private async Task<bool> SaveWorkspaceIconAsync(Guid workspaceId, string? iconName)
    {
        var response = await _applicationHost.SetWorkspaceIconAsync(_windowId, workspaceId, iconName);
        if (response.Ok)
        {
            Sidebar.WorkspaceIconSaved(workspaceId, iconName);
            return true;
        }

        ShowFailure(new LiveFailureNotice("Icon could not be applied", response.Error ?? "workspace.icon failed"));
        return false;
    }

    private async Task CloseWorkspaceIconPaletteAsync(Guid workspaceId)
    {
        // the close was queued for this workspace; by now a palette for another one may be open
        if (_workspaceIconTarget != workspaceId || !IconPaletteOverlay.IsOpen)
            return;
        IconPaletteOverlay.Close();
        await FinishPaletteCloseAsync();
    }

    private async Task CloseWorkspaceThemePaletteAsync(Guid workspaceId)
    {
        // the close was queued for this workspace; by now a palette for another one may be open
        if (_openPaletteMode != WindowPaletteMode.WorkspaceTheme ||
            _workspaceThemeTarget != workspaceId ||
            _paneThemes.HasWorkspace(workspaceId))
        {
            return;
        }
        PaletteOverlay.Close();
        await FinishPaletteCloseAsync();
    }

    private Task ToggleWindowPaletteAsync(WindowPaletteMode mode) =>
        _paletteTransitions.RunAsync(() => ToggleWindowPaletteCoreAsync(mode));

    private async Task ToggleWindowPaletteCoreAsync(WindowPaletteMode mode)
    {
        if (PaletteOverlay.IsOpen && _openPaletteMode == mode)
        {
            PaletteOverlay.Close();
            await FinishPaletteCloseAsync();
            return;
        }

        var router = _commandRouter;
        if (router is null)
            return;

        var states = BuiltinActions.All.ToDictionary(action => action, router.GetState);
        await OpenPaletteAsync(mode, states);
    }

    private bool AnyPaletteOpen => PaletteOverlay.IsOpen || IconPaletteOverlay.IsOpen;

    private void ClosePalette()
    {
        PaletteOverlay.Close();
        IconPaletteOverlay.Close();
    }

    private async Task FinishPaletteCloseAsync(bool restoreFocus = true, bool endIconPreview = true)
    {
        if (endIconPreview)
            Sidebar.EndWorkspaceIconPreview();
        _workspaceIconTarget = null;
        await CancelThemePreviewAsync();
        if (_host is { } host)
        {
            await _paletteAutoFollow.ReleaseAsync(() =>
                host.StoreCoordinator.MutateAsync(store => store.ResumeAutoFollow()));
        }

        _openPaletteMode = null;
        _workspaceThemeTarget = null;
        if (restoreFocus)
            FocusActiveTerminal();
    }

    /// <summary>A failed restore of the saved look must not skip the cleanup after it: the
    /// auto-follow lease release, or showing a pending pick or ask an agent waits on. CancelAsync
    /// ends a preview before its first await, so the preview is over even when this throws.</summary>
    private async Task CancelThemePreviewAsync()
    {
        foreach (var preview in new[] { _themePreview, _workspaceThemePreview })
        {
            try
            {
                await preview.CancelAsync();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceError(
                    $"Theme preview restore failed: {ex.GetBaseException().Message}");
            }
        }
    }

    private async Task HandlePaletteCancelledAsync()
    {
        if (_shownPickId is { } pickId && _host is { } host)
        {
            _shownPickId = null;
            host.Host.Actions.Pick.Cancel(pickId);
            await _paletteTransitions.RunAsync(() => FinishPaletteCloseAsync(restoreFocus: false));
            RestoreFocusAfterPick();
            return;
        }
        await _paletteTransitions.RunAsync(() => FinishPaletteCloseAsync());
    }

    private async Task HandlePaletteItemAcceptedAsync(PaletteItemViewModel item)
    {
        if (_shownPickId is { } pickId && _host is { } pickHost)
        {
            _shownPickId = null;
            pickHost.Host.Actions.Pick.Resolve(pickId, PickPalette.Outcome(item));
            await _paletteTransitions.RunAsync(() => FinishPaletteCloseAsync(restoreFocus: false));
            RestoreFocusAfterPick();
            return;
        }

        // an editor row toggles in place; the palette stays open and redraws from the next snapshot
        if (PaletteOverlay.IsOpen && _openPaletteMode is { } editorMode &&
            editorMode is WindowPaletteMode.FlaggedEditor or WindowPaletteMode.FocusEditor)
        {
            if (UiActionsEnabled() && _host is { } editorHost)
            {
                await editorHost.StoreCoordinator.MutateAsync(
                    store => WindowPaletteActions.ToggleMembership(store, editorMode, item.Id));
            }
            return;
        }

        WindowPaletteMode? mode = null;
        Task? themeCommit = null;
        await _paletteTransitions.RunAsync(async () =>
        {
            mode = _openPaletteMode;
            if (ThemePreviewFor(mode) is { } preview &&
                WindowPaletteProjection.TryParseThemeName(item.Id, out var themeName) &&
                ThemeSaveFor(mode, themeName) is { } save)
            {
                themeCommit = preview.CommitAsync(themeName, save);
            }
            await FinishPaletteCloseAsync(restoreFocus: false);
        });

        if (themeCommit is not null)
        {
            try
            {
                await themeCommit;
            }
            finally
            {
                FocusActiveTerminal();
            }
            return;
        }

        var result = await WindowPaletteAcceptance.AcceptAsync(
            mode ?? (WindowPaletteMode)(-1),
            item,
            async (sessionId, cancellationToken) =>
            {
                if (_host is not { } sessionHost)
                    return false;

                var selectionChanged = false;
                await sessionHost.StoreCoordinator.MutateAsync(
                    store => selectionChanged = WindowPaletteActions.SelectSession(store, sessionId),
                    cancellationToken);
                return selectionChanged;
            },
            (action, _) => _commandRouter is { } router
                ? router.ExecuteAsync(action)
                : Task.FromResult(false),
            (commandId, cancellationToken) => ExecuteCustomCommandAsync(
                new CustomCommandExecutionRequest(commandId, CustomCommandSource.Palette),
                cancellationToken),
            (themeName, cancellationToken) => SavePaletteThemeAsync(themeName, cancellationToken),
            executeInstallerCommandAsync: (installerId, _) => RunInstallerAsync(installerId),
            executeAppCommandAsync: ExecutePaletteAppCommandAsync,
            uiActionsEnabled: UiActionsEnabled(),
            executeTintAsync: (color, cancellationToken) => _host is { } tintHost
                ? tintHost.StoreCoordinator.MutateAsync(
                    store => WindowPaletteActions.TintSelectedSession(store, color),
                    cancellationToken)
                : Task.CompletedTask,
            selectAttentionAsync: SelectAttentionAsync);

        if (result.RestoreTerminalFocus)
            FocusActiveTerminal();
    }

    /// <summary>Returns whether this window now shows another session, which takes the focus itself. After
    /// a pick in another window the focus of this one waits for its next activation.</summary>
    private async Task<bool> SelectAttentionAsync(Guid windowId, Guid sessionId, CancellationToken cancellationToken)
    {
        var before = _selection.SessionId;
        try
        {
            var landing = await _applicationHost.SelectAttentionAsync(_windowId, windowId, sessionId, cancellationToken);
            return landing is not null && windowId == _windowId && before != sessionId;
        }
        catch
        {
            FocusActiveTerminal();
            throw;
        }
    }

    /// <summary>The palette rows with no builtin action (upstream PaletteCatalog PaletteCommand).</summary>
    private async Task ExecutePaletteAppCommandAsync(PaletteAppCommand command, CancellationToken cancellationToken)
    {
        if (_host is not { } host)
            return;

        switch (command)
        {
            case PaletteAppCommand.EditKeymap:
                if (_keymapEditOverlay is { } editor)
                {
                    var keymapPath = host.Host.Actions.KeymapPath;
                    await editor.OpenAsync(
                        keymapPath,
                        ConfigEditor.Command(Path.GetFileName(keymapPath)),
                        cancellationToken);
                }
                break;
            case PaletteAppCommand.ReloadKeymap:
                ReportPaletteReload("Keymap could not be reloaded",
                    await _applicationHost.ReloadKeymapAsync(cancellationToken));
                break;
            case PaletteAppCommand.EditHooks:
                if (_hooksEditOverlay is { } hooksEditor && _applicationHost.Hooks is { } hooks)
                {
                    hooks.EnsureStarter();
                    var hooksPath = hooks.Path;
                    await hooksEditor.OpenAsync(
                        hooksPath,
                        ConfigEditor.Command(Path.GetFileName(hooksPath)),
                        cancellationToken);
                }
                break;
            case PaletteAppCommand.ReloadHooks:
                await ReloadHooksReportingAsync(cancellationToken);
                break;
            case PaletteAppCommand.ReloadConfig:
                ReportPaletteReload("Config could not be reloaded",
                    await _applicationHost.ReloadConfigAsync(cancellationToken));
                break;
            case PaletteAppCommand.ClearFlagged:
                _sidebar?.RequestClearFlags();
                break;
            case PaletteAppCommand.ClearFocus:
                _sidebar?.ClearFocus();
                break;
            case PaletteAppCommand.AddWorkspaceToFocus:
                _sidebar?.AddActiveWorkspaceToFocus();
                break;
            case PaletteAppCommand.ExpandWorkspaces:
                await host.StoreCoordinator.MutateAsync(store => store.ExpandAllWorkspaces(), cancellationToken);
                break;
            case PaletteAppCommand.CollapseWorkspaces:
                await host.StoreCoordinator.MutateAsync(store => store.CollapseOtherWorkspaces(), cancellationToken);
                break;
            case PaletteAppCommand.CloseSplit:
                // upstream closeSplit carries toggleSplit's cover rungs: behind a full overlay this
                // does nothing, behind the scratch it dismisses the scratch first, so the teardown of a
                // live shell is a second press with the panes in view
                var closeNow = false;
                await host.StoreCoordinator.MutateAsync(store =>
                {
                    if (store.ActiveSession is not { HasSplit: true } session || session.FullOverlayVisible)
                        return;
                    if (session.ScratchActive)
                        store.ToggleScratch(session.Id);
                    else
                        closeNow = true;
                }, cancellationToken);
                if (closeNow)
                    host.Host.Actions.CloseSessionSplit("active", null);
                break;
            case PaletteAppCommand.SwapPanes:
                ReportPaletteReload("Panes could not be swapped",
                    await host.Host.Actions.SwapSessionPanes("active", null));
                break;
        }
    }

    private void ReportPaletteReload(string title, ControlResponse response)
    {
        if (!response.Ok)
            QueueFailureNotice(new LiveFailureNotice(title, response.Error ?? "reload failed"));
    }

    /// <summary>Reloads hooks.conf; the diagnostics banner comes from HooksController.Reloaded, which
    /// App shows for every reload path (upstream notifyHooksDiagnostics).</summary>
    private async Task ReloadHooksReportingAsync(CancellationToken cancellationToken = default) =>
        ReportPaletteReload("Hooks could not be reloaded",
            await _applicationHost.ReloadHooksAsync(cancellationToken));

    private async Task<bool> SavePaletteThemeAsync(string? themeName, CancellationToken cancellationToken)
    {
        var saved = LiveThemeSettings.From(_settings);
        ControlArgs args;
        try
        {
            args = ThemePaletteSlot.ArgsFor(themeName, saved, _systemDark);
        }
        catch (ArgumentNullException)
        {
            // a settings reload can turn following on while the palette is open, after it listed
            // "Default terminal"; the dark slot cannot hold that row
            ShowFailure(new LiveFailureNotice(
                "Theme could not be applied",
                "Default terminal is not available while following the Windows appearance"));
            return false;
        }

        var response = await _applicationHost.SetThemeAsync(args, cancellationToken);
        if (response.Ok)
            return true;

        ShowFailure(new LiveFailureNotice(
            "Theme could not be applied",
            response.Error ?? "theme.set failed"));
        return false;
    }

    internal async Task ExecuteQuickCustomCommandAsync(CustomCommand command, string selection)
    {
        var host = await _hostReady.Task;
        var invocation = await host.StoreCoordinator.ReadAsync(store => CustomCommandInvocationResolver.Resolve(
            store,
            new Keymap(new Dictionary<BuiltinAction, Chord>(), [command]),
            new CustomCommandExecutionRequest(command.Id, CustomCommandSource.Hotkey,
                HotkeyGeneration: 0, Selection: selection),
            new CustomCommandWindowContext(host.Host.WindowId, host.Host.WindowName, host.PipeName, 0)));
        if (invocation is null)
            throw new InvalidOperationException($"Custom command '{command.Name}' needs an active session.");
        await Task.Run(() => StartCustomCommand(invocation));
    }

    private async Task ExecuteCustomCommandAsync(
        CustomCommandExecutionRequest request,
        CancellationToken cancellationToken = default)
    {
        var hotkeyState = request.Source == CustomCommandSource.Hotkey &&
            request.HotkeyGeneration is { } generation
                ? _hotkeyStates.Resolve(generation)
                : _hotkeyStates.Active;
        if (hotkeyState is null)
            return;

        var paneId = WindowPaletteActions.CustomCommandPaneId(
            _selection,
            request.Source,
            request.PaneId);
        var selection = string.Empty;
        if (paneId is not null && _surfaces.TryGetValue(paneId, out var surface))
            selection = await surface.Pane.Terminal.GetSelectionAsync() ?? string.Empty;

        var host = await _hostReady.Task.WaitAsync(cancellationToken);
        var window = new CustomCommandWindowContext(
            host.Host.WindowId,
            host.Host.WindowName,
            host.PipeName,
            hotkeyState.Generation);
        var immutableRequest = request with { PaneId = paneId, Selection = selection };
        var invocation = await host.StoreCoordinator.ReadAsync(
            store => CustomCommandInvocationResolver.Resolve(
                store,
                hotkeyState.Keymap,
                immutableRequest,
                window),
            cancellationToken);
        if (invocation is not null)
            await Task.Run(() => StartCustomCommand(invocation), cancellationToken);
    }

    /// <summary>keymap.run, called inside the host gate on the dispatch thread. The selection read is
    /// a bounded UI round-trip, like session.copy's: a UI thread waiting for the gate delays it up to
    /// the surface's UI budget, and the command then runs with an empty selection. Everything else
    /// here must not wait on another thread: the store coordinator takes this same gate.</summary>
    private string? RunCustomCommandFromPipe(
        LiveControlHost host, AppStore store, Guid sessionId, CustomCommand command)
    {
        // The command comes from the actions' last load, which the window arms a moment later, so the
        // resolver gets a keymap holding just that command; a palette request ignores the generation.
        var session = store.SessionWithId(sessionId);
        var invocation = session is null
            ? null
            : CustomCommandInvocationResolver.Resolve(
                store,
                new Keymap(new Dictionary<BuiltinAction, Chord>(), [command]),
                new CustomCommandExecutionRequest(
                    command.Id,
                    CustomCommandSource.Palette,
                    Selection: PaneSelection(session),
                    SessionId: sessionId),
                new CustomCommandWindowContext(
                    host.Host.WindowId, host.Host.WindowName, host.PipeName, HotkeyGeneration: 0));
        if (invocation is null)
            return "session is no longer available";
        return StartCustomCommand(invocation);
    }

    // ActiveSurface is the focused primary-or-split pane, the one the resolver reports as AGT_PANE;
    // a promoted split survivor sits in the primary slot, so it needs no special case.
    private static string PaneSelection(Session session) =>
        (session.ActiveSurface as IHeadlessSurface)?.SelectedText ?? string.Empty;

    /// <summary>Starts the process on the calling thread; returns null once it runs, else the reason
    /// it did not, which has also been queued as an InfoBar.</summary>
    private string? StartCustomCommand(CustomCommandInvocation invocation)
    {
        CustomCommandProcessHandle handle;
        try
        {
            handle = _customCommandRunner.Start(invocation);
        }
        catch (Exception ex) when (ex is CustomCommandNotStartedException or Win32Exception)
        {
            QueueFailureNotice(CustomCommandFailureNotice.NotStarted(invocation.Name, ex.Message), fatal: false);
            ObserveTaskFault(
                OpenFailurePanelAsync(invocation, CustomCommandFailureReporter.ForNotStarted(invocation, ex.Message)),
                $"Custom command '{invocation.Name}' failure panel failed");
            return ex.Message;
        }
        ObserveTaskFault(handle.Exited, $"Custom command '{invocation.Name}' exit wait failed");
        ObserveTaskFault(
            OpenFailurePanelAfterExitAsync(invocation, handle),
            $"Custom command '{invocation.Name}' failure panel failed");
        return null;
    }

    private async Task OpenFailurePanelAfterExitAsync(CustomCommandInvocation invocation, CustomCommandProcessHandle handle)
    {
        var exit = await handle.Finished.ConfigureAwait(false);
        await OpenFailurePanelAsync(invocation, CustomCommandFailureReporter.ForExit(invocation, exit)).ConfigureAwait(false);
    }

    /// <summary>Opens on a pool thread because the caller may hold the host gate, which the store
    /// coordinator takes from its own thread.</summary>
    private Task OpenFailurePanelAsync(CustomCommandInvocation invocation, CustomCommandFailurePanel? panel)
    {
        if (panel is null || _host is not { } host)
            return Task.CompletedTask;
        return Task.Run(() => host.StoreCoordinator.MutateAsync(_ =>
        {
            var result = host.Host.Actions.OpenCommandFailureHud(panel.SessionId, panel.Spec, panel.Pane);
            if (result.Response.Error is { } refusal)
                System.Diagnostics.Debug.WriteLine($"Custom command '{invocation.Name}' failure panel not shown: {refusal}");
            else if (result.Fallback is { } fallback)
                System.Diagnostics.Debug.WriteLine($"Custom command '{invocation.Name}' failure panel moved to the whole session: {fallback}");
        }));
    }

    /// <summary>The UI half of surface realization: open a pane on the shared page for the session
    /// and drop the handle when its shell exits. Called from the host's dispatch thread.</summary>
    private Task<IHeadlessSurface> OpenSurfaceAsync(SurfaceOpenRequest request, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
            return Task.FromCanceled<IHeadlessSurface>(cancellationToken);
        if (request.Kind is LiveSurfaceKind.Main or LiveSurfaceKind.Split or LiveSurfaceKind.Scratch
                or LiveSurfaceKind.Overlay or LiveSurfaceKind.OverlayLeft or LiveSurfaceKind.OverlayRight
            && request.SessionId is null)
            return Task.FromException<IHeadlessSurface>(
            new InvalidOperationException("Main, split, scratch, and overlay surfaces require a session id."));

        var done = new TaskCompletionSource<IHeadlessSurface>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!DispatcherQueue.TryEnqueue(async () =>
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();

                var page = await _pageTask;
                cancellationToken.ThrowIfCancellationRequested();

                var surface = await XtermPaneSurface.OpenAsync(
                    page,
                    request.Options,
                    cancellationToken,
                    _paneThemes.Resolve(request.Options.ThemeName));

                if (cancellationToken.IsCancellationRequested)
                {
                    surface.Teardown();
                    done.TrySetCanceled(cancellationToken);
                    return;
                }

                done.TrySetResult(surface);
                if (surface.PaneToken is { Length: > 0 } openedToken)
                {
                    SendPaneThemeChanges(_paneThemes.Opened(openedToken, request.Options.ThemeName));
                    SendPaneBackgrounds(_paneBackgrounds.Opened(openedToken));
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                done.TrySetCanceled(cancellationToken);
            }
            catch (Exception ex)
            {
                done.TrySetException(ex);
            }
        }))
        {
            if (cancellationToken.IsCancellationRequested)
                done.TrySetCanceled(cancellationToken);
            else
                done.TrySetException(new InvalidOperationException("Failed to enqueue surface open on the UI thread."));
        }

        return done.Task;
    }

    /// <summary>Moves a pane whose process outlived the old page to the current page. The layout is sent
    /// after each pane, so the selected session, which comes first, shows before the others are done.</summary>
    private Task ReattachSurfaceAsync(IReattachableSurface surface, string? themeName)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!DispatcherQueue.TryEnqueue(async () =>
        {
            try
            {
                await surface.ReattachAsync(await _pageTask, _paneThemes.Resolve(themeName));
                if (surface.PaneToken is { Length: > 0 } token)
                {
                    SendPaneThemeChanges(_paneThemes.Opened(token, themeName));
                    SendPaneBackgrounds(_paneBackgrounds.Opened(token));
                }
                SubmitLayout();
                done.TrySetResult();
            }
            catch (Exception ex)
            {
                done.TrySetException(ex);
            }
        }))
        {
            done.TrySetException(new InvalidOperationException("Failed to enqueue surface reattach on the UI thread."));
        }

        return done.Task;
    }

    private void MountSurface(XtermPaneSurface surface)
    {
        if (string.IsNullOrWhiteSpace(surface.PaneToken))
            return;

        var paneToken = surface.PaneToken;
        if (_surfaces.TryGetValue(paneToken, out var current) && ReferenceEquals(current, surface))
            return;

        _surfaces[paneToken] = surface;
        SubmitLayout();
        ObserveTaskFault(
            UnmountOnShutdownAsync(paneToken, surface),
            $"Unmount on shutdown failed for pane {paneToken}");
    }

    private void SubmitLayout()
    {
        var generation = ++_layoutGeneration;
        _layoutCoordinator.Submit(_selection.ToTerminalLayout(generation));
    }

    private void SubmitSearchPresentation(
        LiveSelectionSnapshot previous,
        LiveSelectionSnapshot current)
    {
        var generation = ++_searchPresentationGeneration;
        ObserveTaskFault(
            ApplySearchPresentationAsync(generation, previous, current),
            "Apply search presentation failed");
    }

    private async Task ApplySearchPresentationAsync(
        long generation,
        LiveSelectionSnapshot previous,
        LiveSelectionSnapshot current)
    {
        var page = await _pageTask;
        if (generation != _searchPresentationGeneration)
            return;

        switch (SearchPresentationTransition.Resolve(previous, current, _acceptedPaneId))
        {
            case SearchPresentationTransition.Show show:
                await page.ApplySearchAsync(
                    show.PaneId,
                    show.Needle,
                    show.DisplayText,
                    show.Selected,
                    show.FocusInput);
                break;
            case SearchPresentationTransition.Hide hide:
                await page.HideSearchAsync(hide.ClearOwnerPaneId, hide.RestorePaneId);
                break;
        }
    }

    private async Task UnmountOnShutdownAsync(string paneToken, XtermPaneSurface surface)
    {
        await surface.ShutdownStarted;
        DispatcherQueue.TryEnqueue(() =>
        {
            // the surface's Teardown (host close path) removes the page pane; here we only drop
            // the window's token ownership
            if (_surfaces.TryGetValue(paneToken, out var current) && ReferenceEquals(current, surface))
            {
                _surfaces.Remove(paneToken);
                _paneThemes.Closed(paneToken);
                _paneBackgrounds.Closed(paneToken);
            }
        });
    }

    private async Task<string?> ReadClipboardTextOnUiAsync()
    {
        try
        {
            var content = Clipboard.GetContent();
            return content.Contains(StandardDataFormats.Text)
                ? await content.GetTextAsync()
                : null;
        }
        catch (Exception)
        {
            return null; // an unreadable clipboard pastes nothing, upstream-style
        }
    }

    /// <summary>Sync clipboard read for session.paste, called on the host's dispatch thread —
    /// marshals to the UI thread and waits, bounded.</summary>
    private string? ReadClipboardText()
    {
        if (DispatcherQueue.HasThreadAccess)
            return null; // UI callers use the asynchronous right-click path below.

        var done = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!DispatcherQueue.TryEnqueue(async () =>
        {
            done.TrySetResult(await ReadClipboardTextOnUiAsync());
        }))
            return null;
        try
        {
            return done.Task.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>A pane asked for a copy. The page cannot write the clipboard itself: the browser
    /// API refuses without a user gesture, and a key event the engine dispatched is not one.</summary>
    private void OnPageCopyRequested(string paneToken, string text)
    {
        if (!_surfaces.ContainsKey(paneToken) || string.IsNullOrEmpty(text))
        {
            return;
        }

        try
        {
            var package = new DataPackage { RequestedOperation = DataPackageOperation.Copy };
            package.SetText(text);
            Clipboard.SetContent(package);
        }
        catch (Exception)
        {
            // a clipboard another process holds open copies nothing, as the read side does
        }
    }

    private void OnPagePasteRequested(string paneToken)
    {
        if (!_surfaces.TryGetValue(paneToken, out var surface))
        {
            return;
        }

        ObserveTaskFault(
            PasteIntoSurfaceAsync(surface),
            "Right-click paste failed");
    }

    private void OnPageSelectionCopied(string paneToken, string text)
    {
        if (_surfaces.ContainsKey(paneToken)
            && _applicationHost.SelectionBuffer.Store(text, _settings.EffectiveCopyOnSelect()))
            OnPageCopyRequested(paneToken, text);
    }

    private void OnPageSelectionPasteRequested(string paneToken, bool bracketed)
    {
        if (!_surfaces.TryGetValue(paneToken, out var surface))
        {
            return;
        }

        ObserveTaskFault(
            _applicationHost.SelectionBuffer.PasteAsync(
                _settings.EffectiveCopyOnSelect(),
                bracketed,
                ReadClipboardTextOnUiAsync,
                text => _contentDialogs.RunAsync(async () =>
                {
                    var dialog = PasteConfirmationDialog.Create(Content.XamlRoot, text, bracketed);
                    return await ShowDialogAsync(dialog) == ContentDialogResult.Primary;
                }),
                text => surface.Pane.Terminal.PasteAsync(text)),
            "Middle-click paste failed");
    }

    private void OnPageSplitResized(string leftPaneId, string rightPaneId, double ratio)
    {
        if (_host is not { } host)
        {
            return;
        }

        ObserveTaskFault(
            host.ApplySplitRatioAsync(leftPaneId, rightPaneId, ratio),
            "Split ratio persistence failed");
    }

    private void OnPagePaneFocusChanged(string paneId)
    {
        if (_host is not { } host)
        {
            return;
        }
        if (!_windowIsActive
            || !WindowsTaskbarFlash.IsForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)))
            return;

        ObserveTaskFault(
            host.ApplyPaneFocusAsync(paneId),
            "Pane focus persistence failed");
    }

    private void OnPageSearchUpdated(string paneId, string needle, int count, int? selected)
    {
        if (_host is not { } host)
            return;

        ObserveTaskFault(
            host.StoreCoordinator.MutateAsync(store =>
            {
                var owner = store.Workspaces
                    .SelectMany(workspace => workspace.Sessions)
                    .FirstOrDefault(session => session.SearchSurface?.PaneToken == paneId);
                if (owner is not null)
                    store.UpdateSearch(owner.Id, paneId, needle, count, selected);
            }),
            "Search update failed");
    }

    private void OnPageSearchResultsChanged(string paneId, string needle, int count)
    {
        if (_host is not { } host)
            return;

        ObserveTaskFault(
            host.ApplySearchTotalAsync(paneId, needle, count),
            "Search total update failed");
    }

    private void OnPageSearchClosed(string paneId)
    {
        if (_host is not { } host)
            return;

        ObserveTaskFault(
            host.StoreCoordinator.MutateAsync(store =>
            {
                var owner = store.Workspaces
                    .SelectMany(workspace => workspace.Sessions)
                    .FirstOrDefault(session => session.SearchSurface?.PaneToken == paneId);
                if (owner is not null)
                    store.CloseSearch(owner.Id, paneId);
            }),
            "Search close failed");
    }

    private void OnPageDashboardHighlighted(string controlRef)
    {
        if (_host is { } host)
        {
            ObserveTaskFault(
                host.HighlightDashboardMemberAsync(controlRef),
                "Dashboard highlight failed");
        }
    }

    private void OnPageDashboardActivated(string controlRef)
    {
        if (_host is { } host)
        {
            ObserveTaskFault(
                host.ActivateDashboardMemberAsync(controlRef),
                "Dashboard activation failed");
        }
    }

    private void OnPageDashboardClosed()
    {
        if (_host is { } host)
        {
            ObserveTaskFault(
                host.CloseDashboardAsync(),
                "Dashboard close failed");
        }
    }

    private async Task PasteIntoSurfaceAsync(XtermPaneSurface surface)
    {
        var text = await ReadClipboardTextOnUiAsync();
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        await surface.Pane.Terminal.PasteAsync(text);
    }

    private int OnConfigReload()
    {
        ObserveTaskFault(_applicationHost.Settings.ReloadAsync(), "Settings reload failed");
        return 0;
    }

    private async Task ApplySettingsAsync(AppSettings settings, SettingsApplyKind kind = SettingsApplyKind.Reload)
    {
        await _themeApplyGate.WaitAsync();
        try
        {
            var preservePaneFontSizes = kind is SettingsApplyKind.Startup or SettingsApplyKind.Theme or SettingsApplyKind.Command;
            var presentation = LiveThemeSettings.Resolve(
                Shown(settings), _themeCatalog, _systemDark, preservePaneFontSizes);

            if (_host is { } host)
            {
                host.SetNotificationSettings(settings);
                // Upstream's explicit config reload clears per-session zoom even when the configured
                // base font is unchanged; only automatic appearance flips preserve zoom.
                if (!preservePaneFontSizes)
                    await host.ApplyBaseFontSizeAsync(presentation.RendererSettings.FontSize);
            }

            await ApplyThemePresentationAsync(settings, presentation);
        }
        finally
        {
            _themeApplyGate.Release();
        }
    }

    private async Task ApplyLiveThemeAsync(HeadlessThemeUpdate change)
    {
        await _applicationHost.Settings.UpdateCurrentAsync(
            settings => LiveThemeSettings.ApplyChange(settings, change), SettingsApplyKind.Theme);
    }

    private async Task ApplyLiveThemeWithFailureAsync(HeadlessThemeUpdate change)
    {
        try
        {
            await ApplyLiveThemeAsync(change);
        }
        catch (Exception ex)
        {
            QueueFailureNotice(new LiveFailureNotice(
                "Theme could not be applied",
                ex.GetBaseException().Message));
            throw;
        }
    }

    private async Task SaveFlaggedLayoutWithFailureAsync(FlaggedViewLayout layout)
    {
        try
        {
            await _applicationHost.Settings.UpdateCurrentAsync(
                settings => layout.WriteTo(settings), SettingsApplyKind.Command);
        }
        catch (Exception ex)
        {
            QueueFailureNotice(new LiveFailureNotice(
                "Flagged view layout could not be saved",
                ex.GetBaseException().Message));
            throw;
        }
    }

    private async Task SaveLinkOpenModeWithFailureAsync(LinkOpenMode mode)
    {
        try
        {
            await _applicationHost.Settings.UpdateCurrentAsync(
                settings => mode.WriteTo(settings), SettingsApplyKind.Command);
        }
        catch (Exception ex)
        {
            QueueFailureNotice(new LiveFailureNotice(
                "Link open mode could not be saved",
                ex.GetBaseException().Message));
            throw;
        }
    }

    private async Task SaveHtmlZoomWithFailureAsync(double zoom)
    {
        try
        {
            await _applicationHost.Settings.UpdateCurrentAsync(
                settings => settings with { HtmlOverlayZoom = zoom == 1 ? null : zoom }, SettingsApplyKind.Command);
        }
        catch (Exception ex)
        {
            QueueFailureNotice(new LiveFailureNotice(
                "Page zoom could not be saved",
                ex.GetBaseException().Message));
            throw;
        }
    }

    private async Task ApplySystemAppearanceAsync()
    {
        await _themeApplyGate.WaitAsync();
        try
        {
            var systemDark = IsSystemAppearanceDark();
            if (systemDark == _systemDark)
                return;

            _systemDark = systemDark;
            var presentation = LiveThemeSettings.Resolve(
                Shown(_settings),
                _themeCatalog,
                _systemDark,
                preservePaneFontSizes: true);
            await ApplyThemePresentationAsync(_settings, presentation);
        }
        finally
        {
            _themeApplyGate.Release();
        }
    }

    private AppSettings Shown(AppSettings settings) =>
        settings.ForTransparencyEffects(_uiSettings.AdvancedEffectsEnabled);

    private async Task ApplyTransparencyEffectsAsync()
    {
        await _themeApplyGate.WaitAsync();
        try
        {
            await ApplyThemePresentationAsync(_settings, LiveThemeSettings.Resolve(
                Shown(_settings), _themeCatalog, _systemDark, preservePaneFontSizes: true));
        }
        finally
        {
            _themeApplyGate.Release();
        }
    }

    // upstream WindowContentView.shows(_:) for the chrome this window draws: the sidebar toggle, and
    // the session and window names in the title bar text
    private void ApplyInterfaceElements(AppSettings settings)
    {
        _sidebarToggleShown = !settings.IsInterfaceElementHidden(InterfaceElement.SidebarToggle);
        ApplyModalChrome();
        RefreshTitles(settings);
        RefreshTitleBarActions(settings);
    }

    // upstream zoomTitlebar / dashboardTitlebar and the zoom layer over the sidebar. The title bar row
    // stays for the caption buttons and dragging; sidebarVisible is left as it is and comes back on exit
    private void ApplyModalChrome()
    {
        var chrome = ModalWindowChrome.Present(_modalChrome, _sidebarToggleShown, _sidebarVisible);
        AppTitleBar.IsPaneToggleButtonVisible = chrome.PaneToggleVisible;
        TitleBarActions.Visibility = VisibleIf(chrome.TitleBarActionsVisible);
        TerminalZoomExitButton.Visibility = VisibleIf(chrome.ZoomExitVisible);
        DashboardExitButton.Visibility = VisibleIf(chrome.DashboardExitVisible);
        ShellSplitView.IsPaneOpen = chrome.SidebarPaneOpen;
        if (!chrome.TitleBarActionsVisible)
            AppMenuFlyout.Hide();
    }

    private void OnTerminalZoomExitClick(object sender, RoutedEventArgs e)
    {
        if (_host is { } host)
            ObserveTaskFault(host.ExitTerminalZoomAsync(), "Terminal zoom exit failed");
        FocusActiveTerminal();
    }

    // the same close as Esc on the dashboard page
    private void OnDashboardExitClick(object sender, RoutedEventArgs e) => OnPageDashboardClosed();

    private void ApplyTitleBarState(TitleBarState state)
    {
        _titleBarState = state;
        _switcher.RefreshIndicators(state.SessionIndicators);
        PaletteOverlay.RefreshIndicators(state.SessionIndicators, _settings,
            _openPaletteMode is WindowPaletteMode.Sessions or WindowPaletteMode.FlaggedEditor
                && _shownPickId is null);
        RefreshRecentSessionIndicators(_settings);
        RefreshTitles(_settings);
        RefreshTitleBarActions(_settings);
    }

    private void ApplyAttention(AttentionSnapshot attention)
    {
        _attention = attention;
        RefreshAttentionPalette();
        RefreshTitleBarActions(_settings);
    }

    private void RefreshAttentionPalette()
    {
        if (_openPaletteMode != WindowPaletteMode.Attention || _shownPickId is not null)
            return;
        PaletteOverlay.RefreshIndicators(_attention.Indicators, _settings, liveSessions: true);
        PaletteOverlay.RefreshEnabled(_attention.Selectable);
    }

    // upstream titlebarTrailingActions: each button gated by its interface element, the bell by its own
    // attentionButtonEnabled setting (off by default), a divider only between two full groups
    private void RefreshTitleBarActions(AppSettings settings)
    {
        var state = _titleBarState;
        var showRecent = !settings.IsInterfaceElementHidden(InterfaceElement.RecentSessions);
        var showAttention = settings.AttentionButtonEnabled == true;
        var showScratch = !settings.IsInterfaceElementHidden(InterfaceElement.Scratch);
        var showSplit = !settings.IsInterfaceElementHidden(InterfaceElement.Split);
        var showOverlay = !settings.IsInterfaceElementHidden(InterfaceElement.OverlayToggle);
        HtmlOverlayPanel.HideShown = showOverlay;
        var showDashboard = !settings.IsInterfaceElementHidden(InterfaceElement.Dashboard);
        var showQuick = !settings.IsInterfaceElementHidden(InterfaceElement.QuickTerminal);
        var showCustom = !settings.IsInterfaceElementHidden(InterfaceElement.CustomCommands);
        var dividers = InterfaceElementExtensions.TitlebarGroupDividers(
            (showRecent ? 1 : 0) + (showAttention ? 1 : 0),
            (showScratch ? 1 : 0) + (showSplit ? 1 : 0) + (showOverlay ? 1 : 0),
            (showDashboard ? 1 : 0) + (showQuick ? 1 : 0) + (showCustom ? 1 : 0));

        RecentSessionsButton.Visibility = VisibleIf(showRecent);
        RecentSessionsButton.IsEnabled = state.RecentSessions.Count > 0;

        AttentionButton.Visibility = VisibleIf(showAttention);
        var bell = _attention.Bell;
        AttentionButton.IsEnabled = bell != TitleBarAttention.None;
        ToolTipService.SetToolTip(AttentionButton, WindowsShortcutText.Hint(
            bell == TitleBarAttention.None ? "No sessions need attention" : "Show sessions that need attention",
            _keymap, BuiltinAction.ShowAttention));
        if (bell == TitleBarAttention.Blocked)
            AttentionGlyph.Foreground = BrushFromHex(settings.EffectiveStatusColorHex(AgentStatus.Blocked, null));
        else
            AttentionGlyph.ClearValue(IconElement.ForegroundProperty);

        DividerAfterA.Visibility = VisibleIf(dividers.AfterA);

        ScratchButton.Visibility = VisibleIf(showScratch);
        ScratchButton.IsEnabled = state.HasActiveTerminal;
        ScratchFill.Visibility = VisibleIf(state.ScratchActive);
        ToolTipService.SetToolTip(ScratchButton, WindowsShortcutText.Hint(
            state.ScratchActive ? "Hide scratch terminal" : "Show scratch terminal",
            _keymap, BuiltinAction.ToggleScratch));

        SplitButton.Visibility = VisibleIf(showSplit);
        SplitButton.IsEnabled = state.HasActiveTerminal;
        var horizontalSplit = state.SplitAxis == SplitAxis.TopBottom;
        SplitLeftFill.Visibility = VisibleIf(!horizontalSplit && state.Split is TitleBarSplit.Both or TitleBarSplit.Left);
        SplitRightFill.Visibility = VisibleIf(!horizontalSplit && state.Split is TitleBarSplit.Both or TitleBarSplit.Right);
        SplitTopFill.Visibility = VisibleIf(horizontalSplit && state.Split is TitleBarSplit.Both or TitleBarSplit.Left);
        SplitBottomFill.Visibility = VisibleIf(horizontalSplit && state.Split is TitleBarSplit.Both or TitleBarSplit.Right);
        SplitOutlineVertical.Visibility = VisibleIf(!horizontalSplit);
        SplitOutlineHorizontal.Visibility = VisibleIf(horizontalSplit);
        ToolTipService.SetToolTip(SplitButton, WindowsShortcutText.Hint(
            state.Split switch
            {
                TitleBarSplit.Both => "Hide split",
                TitleBarSplit.None => "Split right",
                _ => "Show split",
            },
            _keymap, SplitToggleAction(state)));

        OverlayButton.Visibility = VisibleIf(showOverlay);
        OverlayButton.IsEnabled = state.Overlay != TitleBarOverlay.None;
        OverlaySlash.Visibility = VisibleIf(state.Overlay == TitleBarOverlay.Hidden);
        ToolTipService.SetToolTip(OverlayButton, WindowsShortcutText.Hint(
            state.Overlay == TitleBarOverlay.Shown ? "Hide Overlays" : "Show Overlays",
            _keymap, BuiltinAction.ToggleOverlay));

        DividerAfterB.Visibility = VisibleIf(dividers.AfterB);

        DashboardButton.Visibility = VisibleIf(showDashboard);
        DashboardButton.IsEnabled = state.HasActiveSession;
        ShowOpen(DashboardButton, DashboardOpenIndicator, _selection.DashboardOpen);
        ToolTipService.SetToolTip(DashboardButton, WindowsShortcutText.Hint("Dashboard", _keymap, BuiltinAction.Dashboard));
        QuickTerminalButton.Visibility = VisibleIf(showQuick);
        ShowOpen(QuickTerminalButton, QuickTerminalOpenIndicator, _selection.QuickVisible);
        ToolTipService.SetToolTip(QuickTerminalButton, WindowsShortcutText.Hint("Quick Terminal", _keymap, BuiltinAction.QuickTerminal));
        CustomCommandsButton.Visibility = VisibleIf(showCustom);
        CustomCommandsButton.IsEnabled = _keymap.Commands.Count > 0 && state.HasActiveSession;
        // upstream closes the popover once the button turns disabled under it
        if (!CustomCommandsButton.IsEnabled || !showCustom)
            CustomCommandsFlyout.Hide();
        ToolTipService.SetToolTip(CustomCommandsButton,
            WindowsShortcutText.Hint("Custom commands", _keymap, BuiltinAction.CustomCommandPalette));
        ToolTipService.SetToolTip(TerminalZoomExitButton,
            WindowsShortcutText.Hint("Exit Terminal Zoom", _keymap, BuiltinAction.ToggleTerminalZoom));
    }

    // upstream helpHint: re-applied whenever the keymap is armed or reloaded, and once the title bar
    // has realized its own pane-toggle button (a template part, so it is found by name)
    private void ApplyShortcutHints()
    {
        Sidebar.ApplyKeymap(_keymap);
        RefreshTitleBarActions(_settings);
        ApplyAppMenuChords();
        if (FindDescendant(AppTitleBar, "PART_PaneToggleButton") is { } paneToggle)
            ToolTipService.SetToolTip(paneToggle, WindowsShortcutText.Hint("Toggle Sidebar", _keymap, BuiltinAction.ToggleSidebar));
    }

    private void ApplyAppMenuChords()
    {
        ShowChord(NewWindowMenuItem, BuiltinAction.NewWindow);
        ShowChord(RenameWindowMenuItem, BuiltinAction.RenameWindow);
        ShowChord(DeleteWindowMenuItem, BuiltinAction.DeleteWindow);
        ShowChord(QuitMenuItem, BuiltinAction.Quit);
    }

    private void ShowChord(MenuFlyoutItem item, BuiltinAction action) =>
        item.KeyboardAcceleratorTextOverride = WindowsShortcutText.For(_keymap, action) ?? string.Empty;

    private void OnAppMenuFlyoutOpening(object? sender, object e)
    {
        _appMenuOpen = true;
        RefreshUiAutoFollowSuppression();
        EnableFromRouter(NewWindowMenuItem, BuiltinAction.NewWindow);
        EnableFromRouter(RenameWindowMenuItem, BuiltinAction.RenameWindow);
        EnableFromRouter(DeleteWindowMenuItem, BuiltinAction.DeleteWindow);
        EnableFromRouter(QuitMenuItem, BuiltinAction.Quit);
        RebuildOpenWindowMenu();
    }

    private void EnableFromRouter(MenuFlyoutItem item, BuiltinAction action) =>
        item.IsEnabled = _commandRouter?.CanExecute(action) == true;

    private void RebuildOpenWindowMenu()
    {
        OpenWindowMenu.Items.Clear();
        OpenWindowMenu.IsEnabled = UiActionsEnabled();
        foreach (var entry in _applicationHost.Windows)
        {
            var item = new MenuFlyoutItem { Text = entry.Name, Icon = OpenWindowCheck(entry.IsOpen) };
            AutomationProperties.SetAutomationId(item, "open-window-row");
            AutomationProperties.SetItemStatus(item, entry.IsOpen ? "Open" : string.Empty);
            var windowId = entry.Id;
            item.Click += (_, _) => RunFromAppMenu(() => SelectWindowFromMenuAsync(windowId), "Open window failed");
            OpenWindowMenu.Items.Add(item);
        }
    }

    private static FontIcon? OpenWindowCheck(bool open) => open ? new FontIcon { Glyph = "\uE73E" } : null;

    // WinUI hands the focus back to the button when a menu is dismissed; an item that moved it elsewhere,
    // or a dialog it opened, keeps it, and an item still running focuses its own target when it is done
    private void ReturnFocusOnDismiss(Microsoft.UI.Xaml.Controls.Primitives.FlyoutBase flyout, Control button) =>
        flyout.Closed += (_, _) => DispatcherQueue.TryEnqueue(() =>
        {
            if (!_bootstrapCancellation.IsCancellationRequested && !_menuItemRuns.AnyRunning(flyout)
                && ReferenceEquals(FocusedElement(), button))
                FocusActiveTerminal();
        });

    private async Task SelectWindowFromMenuAsync(Guid windowId)
    {
        if (!UiActionsEnabled())
            return;
        EnsureWindowCommandSucceeded(await _applicationHost.SelectWindowAsync(windowId));
    }

    private void RunAppMenuAction(BuiltinAction action) =>
        RunFromAppMenu(() => _commandRouter is { } router ? router.ExecuteAsync(action) : Task.CompletedTask,
            $"App menu {action} failed");

    private void RunFromAppMenu(Func<Task> item, string failure) =>
        ObserveTaskFault(_menuItemRuns.RunAsync(AppMenuFlyout, () => RunFromAppMenuAsync(item)), failure);

    // a question or the keymap overlay can open over the wire under the open menu, and the chord path
    // refuses then; a dialog gives the focus back to the menu button, so the item returns it to the
    // terminal the way the other title-bar menus do
    private async Task RunFromAppMenuAsync(Func<Task> item)
    {
        if (AnyPaletteOpen || AskOverlay.IsOpen || KeybindingsOverlay.IsOpen)
            return;
        await item();
        FocusActiveTerminal();
    }

    private static FrameworkElement? FindDescendant(DependencyObject root, string name)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is FrameworkElement { Name: var childName } element && childName == name)
                return element;
            if (FindDescendant(child, name) is { } found)
                return found;
        }
        return null;
    }

    // a Windows extension: upstream's dashboard and quick-terminal buttons draw no open state
    private static void ShowOpen(Button button, FrameworkElement indicator, bool open)
    {
        indicator.Visibility = VisibleIf(open);
        AutomationProperties.SetItemStatus(button, open ? "Open" : string.Empty);
    }

    private static Visibility VisibleIf(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;

    private static SolidColorBrush BrushFromHex(string hex) =>
        new(Color.FromArgb(0xFF,
            Convert.ToByte(hex.Substring(1, 2), 16),
            Convert.ToByte(hex.Substring(3, 2), 16),
            Convert.ToByte(hex.Substring(5, 2), 16)));

    // the same router the hotkeys use, so a button and its chord behave the same
    private void ExecuteTitleBarAction(BuiltinAction action)
    {
        if (_commandRouter is not { } router)
            return;
        ObserveTaskFault(router.ExecuteAsync(action), $"Title bar {action} failed");
    }

    private void OnAttentionClick(object sender, RoutedEventArgs e) => ExecuteTitleBarAction(BuiltinAction.ShowAttention);

    private void OnScratchClick(object sender, RoutedEventArgs e) => ExecuteTitleBarAction(BuiltinAction.ToggleScratch);

    private void OnSplitClick(object sender, RoutedEventArgs e) => ExecuteTitleBarAction(SplitToggleAction(_titleBarState));

    private void OnOverlayClick(object sender, RoutedEventArgs e) => ExecuteTitleBarAction(BuiltinAction.ToggleOverlay);

    // upstream splitButton: the click and the tooltip's shortcut follow the session's split axis
    private static BuiltinAction SplitToggleAction(TitleBarState state) =>
        state.SplitAxis == SplitAxis.TopBottom ? BuiltinAction.ToggleHorizontalSplit : BuiltinAction.ToggleSplit;

    private void OnDashboardClick(object sender, RoutedEventArgs e) => ExecuteTitleBarAction(BuiltinAction.Dashboard);

    private void OnQuickTerminalClick(object sender, RoutedEventArgs e) => ExecuteTitleBarAction(BuiltinAction.QuickTerminal);

    private void OnNewWindowClick(object sender, RoutedEventArgs e) => RunAppMenuAction(BuiltinAction.NewWindow);

    private void OnRenameWindowClick(object sender, RoutedEventArgs e) => RunAppMenuAction(BuiltinAction.RenameWindow);

    private void OnDeleteWindowClick(object sender, RoutedEventArgs e) => RunAppMenuAction(BuiltinAction.DeleteWindow);

    private void OnQuitClick(object sender, RoutedEventArgs e) => RunAppMenuAction(BuiltinAction.Quit);

    private void OnInstallCommandLineToolClick(object sender, RoutedEventArgs e) =>
        RunFromAppMenu(() => RunInstallerAsync(InstallerCommands.InstallCommandLineToolId), "Install command line tool failed");

    private void OnKeyboardShortcutsClick(object sender, RoutedEventArgs e) =>
        ObserveTaskFault(ToggleKeybindingsAsync(), "Keyboard shortcuts failed");

    private Task ToggleKeybindingsAsync() => _paletteTransitions.RunAsync(async () =>
    {
        if (KeybindingsOverlay.IsOpen)
        {
            await CloseKeybindingsAsync();
            return;
        }
        if (_host is not { } host || AskOverlay.IsOpen ||
            host.Host.Actions.Pick.Pending is not null || host.Host.Actions.Pick.PendingAsk is not null ||
            _terminalAsks.CurrentAskId is not null)
            return;
        if (AnyPaletteOpen)
        {
            ClosePalette();
            await FinishPaletteCloseAsync(restoreFocus: false);
        }
        await _keybindingsAutoFollow.AcquireAsync(() =>
            host.StoreCoordinator.MutateAsync(store => store.SuppressAutoFollow()));
        try
        {
            if (host.Host.Actions.Pick.Pending is not null || host.Host.Actions.Pick.PendingAsk is not null ||
                _terminalAsks.CurrentAskId is not null)
            {
                await _keybindingsAutoFollow.ReleaseAsync(() =>
                    host.StoreCoordinator.MutateAsync(store => store.ResumeAutoFollow()));
                return;
            }
            _terminalFocus.Cancel();
            _switcher.Cancel();
            KeybindingsOverlay.Open(CurrentKeybindingGroups());
        }
        catch
        {
            KeybindingsOverlay.Close();
            await _keybindingsAutoFollow.ReleaseAsync(() =>
                host.StoreCoordinator.MutateAsync(store => store.ResumeAutoFollow()));
            throw;
        }
    });

    private IReadOnlyList<KeybindingGroup> CurrentKeybindingGroups() =>
        KeybindingsCatalog.Create(_hotkeyStates.Active.Keymap,
            _keymapDiagnostics.Concat(WindowCommandRouter.EffectiveWindowsChordDiagnostics(_hotkeyStates.Active.Keymap)).ToArray(),
            _keybindingsManifest);

    private async Task CloseKeybindingsAsync(bool restoreFocus = true)
    {
        if (!KeybindingsOverlay.IsOpen)
            return;
        KeybindingsOverlay.Close();
        if (_host is { } host)
            await _keybindingsAutoFollow.ReleaseAsync(() =>
                host.StoreCoordinator.MutateAsync(store => store.ResumeAutoFollow()));
        if (restoreFocus)
            FocusActiveTerminal();
    }

    private void OnInstallAgentSkillClick(object sender, RoutedEventArgs e) =>
        RunFromAppMenu(() => RunInstallerAsync(InstallerCommands.InstallAgentSkillId), "Install agent skill failed");

    private void OnInstallAgentStatusHooksClick(object sender, RoutedEventArgs e) =>
        RunFromAppMenu(() => RunInstallerAsync(InstallerCommands.InstallAgentStatusHooksId), "Install agent status hooks failed");

    private void OnAboutClick(object sender, RoutedEventArgs e) =>
        RunFromAppMenu(ShowAboutAsync, "About failed");

    private Task ShowAboutAsync() => _contentDialogs.RunAsync(async () =>
    {
        var dialog = await AboutDialog.CreateAsync(Content.XamlRoot, RootGrid.RequestedTheme == ElementTheme.Dark);
        await ShowDialogAsync(dialog);
        return true;
    });

    /// <summary>The welcome of the first launch, then the installers left checked, each with its own result.</summary>
    internal async Task ShowWelcomeAsync()
    {
        var installerIds = await _contentDialogs.RunAsync(async () =>
        {
            var dialog = WelcomeDialog.Create(Content.XamlRoot);
            return await ShowDialogAsync(dialog) == ContentDialogResult.Primary ? WelcomeDialog.Checked(dialog) : [];
        });
        foreach (var installerId in installerIds)
            await RunInstallerAsync(installerId);
        if (!AnyPaletteOpen && !AskOverlay.IsOpen && !KeybindingsOverlay.IsOpen)
            FocusActiveTerminal();
    }

    /// <summary>Runs an installer off the UI thread, since the Path change broadcast can wait on other
    /// windows, and shows the result like upstream's alert.</summary>
    private async Task RunInstallerAsync(string installerId)
    {
        var outcome = await Task.Run(() => installerId switch
        {
            InstallerCommands.InstallCommandLineToolId =>
                InstallerActions.InstallCommandLineTool(Environment.ProcessPath, WindowsUserPathEnvironment.CreateDefault()),
            InstallerCommands.InstallAgentSkillId =>
                InstallerActions.InstallAgentSkill(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)),
            InstallerCommands.InstallAgentStatusHooksId =>
                InstallerActions.InstallAgentStatusHooks(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Environment.ProcessPath,
                    openCodeVersion: null, ChooseOpenCodeVersion),
            _ => throw new ArgumentOutOfRangeException(nameof(installerId), installerId, null),
        });
        await _contentDialogs.RunAsync(async () =>
        {
            var dialog = new ContentDialog
            {
                XamlRoot = Content.XamlRoot,
                Title = outcome.Title,
                Content = new TextBlock
                {
                    Text = outcome.Message,
                    TextWrapping = TextWrapping.Wrap,
                    IsTextSelectionEnabled = true,
                },
                CloseButtonText = "OK",
                DefaultButton = ContentDialogButton.Close,
            };
            await ShowDialogAsync(dialog);
            return true;
        });
    }

    /// <summary>Called by the installer on its own thread, which waits here for the answer.</summary>
    private OpenCodeChoice ChooseOpenCodeVersion()
    {
        var answer = new TaskCompletionSource<OpenCodeChoice>(TaskCreationOptions.RunContinuationsAsynchronously);
        var asked = DispatcherQueue.TryEnqueue(async () =>
        {
            try
            {
                answer.TrySetResult(await _contentDialogs.RunAsync(AskOpenCodeVersionAsync));
            }
            catch (Exception ex)
            {
                Trace.TraceError($"The OpenCode version dialog failed: {ex}");
                answer.TrySetResult(OpenCodeChoice.Skip);
            }
        });
        return asked ? answer.Task.GetAwaiter().GetResult() : OpenCodeChoice.Skip;
    }

    private async Task<OpenCodeChoice> AskOpenCodeVersionAsync()
    {
        var dialog = new ContentDialog
        {
            XamlRoot = Content.XamlRoot,
            Title = "Choose OpenCode Version",
            Content = new TextBlock
            {
                Text = "Could not determine the OpenCode version (opencode --version). " +
                    "Choose the version you use, or skip OpenCode and install the other hooks.",
                TextWrapping = TextWrapping.Wrap,
            },
            PrimaryButtonText = "OpenCode v1",
            SecondaryButtonText = "OpenCode v2",
            CloseButtonText = "Skip OpenCode",
            DefaultButton = ContentDialogButton.Close,
        };
        return await ShowDialogAsync(dialog) switch
        {
            ContentDialogResult.Primary => OpenCodeChoice.Version1,
            ContentDialogResult.Secondary => OpenCodeChoice.Version2,
            _ => OpenCodeChoice.Skip,
        };
    }

    // upstream's recent-sessions popover as a menu: the MRU other sessions, rebuilt each time it opens
    private void OnRecentSessionsFlyoutOpening(object? sender, object e)
    {
        _recentSessionsOpen = true;
        RefreshUiAutoFollowSuppression();
        RecentSessionsFlyout.Items.Clear();
        var metrics = new InterfaceMetrics(_settings.EffectiveInterfaceFontSize);
        foreach (var recent in _titleBarState.RecentSessions)
        {
            var indicator = recent.Indicator;
            var row = new PaletteItemViewModel(recent.Id.ToString("D"), recent.Title, recent.Subtitle,
                status: indicator.Status, statusColor: indicator.Color, statusShape: indicator.Shape);
            row.RefreshIndicator(indicator, _settings);
            var item = new MenuFlyoutItem
            {
                Text = $"{recent.Title} — {recent.Subtitle}",
                Tag = row,
                Style = (Style)RootGrid.Resources["RecentSessionItemStyle"],
                FontSize = metrics.Base,
                MinHeight = metrics.Scaled(36),
            };
            item.SetBinding(Microsoft.UI.Xaml.Automation.AutomationProperties.NameProperty,
                new Microsoft.UI.Xaml.Data.Binding { Source = row, Path = new PropertyPath(nameof(row.AutomationName)) });
            var sessionId = recent.Id;
            item.Click += (_, _) => ObserveTaskFault(_menuItemRuns.RunAsync(RecentSessionsFlyout, () => SelectRecentSessionAsync(sessionId)), "Recent session select failed");
            RecentSessionsFlyout.Items.Add(item);
        }
    }

    // upstream's custom commands popover as a menu: the keymap's commands with their chords, the most-used
    // ones first past five, rebuilt each time it opens so it reads the latest counts
    private void OnCustomCommandsFlyoutOpening(object? sender, object e)
    {
        _customCommandsOpen = true;
        RefreshUiAutoFollowSuppression();
        CustomCommandsFlyout.Items.Clear();
        var groups = CustomCommandMenuGroups.From(_keymap.Commands, _applicationHost.CustomCommandUsage.Load());
        foreach (var command in groups.Leading)
            CustomCommandsFlyout.Items.Add(CustomCommandMenuItem(command, "custom-command-top-row"));
        if (groups.Leading.Count > 0)
            CustomCommandsFlyout.Items.Add(new MenuFlyoutSeparator());
        foreach (var command in groups.Rest)
            CustomCommandsFlyout.Items.Add(CustomCommandMenuItem(command, "custom-command-row"));
    }

    private MenuFlyoutItem CustomCommandMenuItem(CustomCommand command, string automationId)
    {
        var metrics = new InterfaceMetrics(_settings.EffectiveInterfaceFontSize);
        var item = new MenuFlyoutItem
        {
            Text = command.Name,
            KeyboardAcceleratorTextOverride = command.Shortcut,
            FontSize = metrics.Base,
        };
        // the default template draws the chord in this style, whatever the font size of the item is
        item.Resources["CaptionTextBlockStyle"] = new Style(typeof(TextBlock))
        {
            BasedOn = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
            Setters = { new Setter(TextBlock.FontSizeProperty, metrics.Shortcut) },
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(item, automationId);
        var commandId = command.Id;
        item.Click += (_, _) => ObserveTaskFault(_menuItemRuns.RunAsync(CustomCommandsFlyout, () => RunCustomCommandFromMenuAsync(commandId)), "Custom command failed");
        return item;
    }

    // upstream runFromPopover: note activity, run the command the palette's way, focus the terminal
    private async Task RunCustomCommandFromMenuAsync(Guid commandId)
    {
        NoteUserActivity();
        await ExecuteCustomCommandAsync(new CustomCommandExecutionRequest(commandId, CustomCommandSource.Palette));
        FocusActiveTerminal();
    }

    private void RefreshRecentSessionIndicators(AppSettings settings)
    {
        foreach (var item in RecentSessionsFlyout.Items.OfType<MenuFlyoutItem>())
            if (item.Tag is PaletteItemViewModel row && Guid.TryParseExact(row.Id, "D", out var id))
                row.RefreshIndicator(_titleBarState.SessionIndicators.GetValueOrDefault(id), settings);
    }

    // upstream selectRecent: note activity, select, focus — the palette's session path
    private async Task SelectRecentSessionAsync(Guid sessionId)
    {
        if (_host is not { } host)
            return;
        await host.StoreCoordinator.MutateAsync(store => WindowPaletteActions.SelectSession(store, sessionId));
        FocusActiveTerminal();
    }

    private void ShowSessionTitle(string? session)
    {
        _dashboardTitle = false;
        _sessionTitle = session;
        RefreshTitles(_settings);
    }

    private void ShowDashboardTitle()
    {
        _dashboardTitle = true;
        RefreshTitles(_settings);
    }

    // upstream titleText and windowTitle: the title bar is gated by the interface elements, the OS
    // window title never is; an empty window shows the product name where upstream shows "Agterm"
    private void RefreshTitles(AppSettings settings)
    {
        if (_dashboardTitle)
        {
            var dashboard = TitleBarText.Dashboard(_customWindowName);
            Title = ProductIdentity.WindowTitle(dashboard);
            ApplyToolbarMode(settings, dashboard);
            return;
        }
        Title = TitleBarText.OsTitle(_sessionTitle, _customWindowName);
        ApplyToolbarMode(settings, TitleBarText.Visible(_titleBarState.WorkspaceName,
            _sessionTitle ?? ProductIdentity.Name, _customWindowName, _titleBarState.Context, settings));
    }

    // The caption goes into ToolbarTitle and AppTitleBar.Title stays empty: since Windows App SDK 2.x the
    // TitleBar control copies a non-empty Title into AppWindow.Title, on every change and again when its
    // template applies or the window widens, which replaced the OS title that Alt+Tab and the taskbar show.
    private void ApplyToolbarMode(AppSettings settings, string caption)
    {
        var normal = settings.EffectiveToolbarMode() == ToolbarMode.Normal;
        var height = TitleBarText.ToolbarHeight(settings);
        AppTitleBar.Resources["TitleBarExpandedHeight"] = height;
        AppTitleBar.Resources["TitleBarContentHorizontalAlignment"] = HorizontalAlignment.Left;
        AppTitleBar.Height = height;
        // The template's expanded height may already have been resolved before a live settings edit.
        if (FindDescendant(AppTitleBar, "PART_LayoutRoot") is { } layoutRoot)
            layoutRoot.Height = height;
        ToolbarTitle.Text = caption;
        // Title used to name the bar for screen readers; AutomationProperties.Name does not reach AppWindow.Title
        AutomationProperties.SetName(AppTitleBar, caption);
        // the compact bar used the TitleBar's own caption style before, so it keeps that look
        ToolbarTitle.FontSize = normal ? 13 : 12;
        ToolbarTitle.FontWeight = normal ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
        ToolbarSubtitle.Text = TitleBarText.Subtitle(
            _dashboardTitle ? null : _titleBarState.SubtitleDetail,
            _dashboardTitle ? null : _titleBarState.Context, settings);
        ToolbarSubtitle.Visibility = string.IsNullOrEmpty(ToolbarSubtitle.Text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private async Task ApplyThemePresentationAsync(
        AppSettings settings,
        LiveThemePresentation presentation)
    {
        await ShowThemePresentationAsync(settings, presentation);
        _settings = settings;
        PaletteOverlay.RefreshIndicators(_titleBarState.SessionIndicators, settings, liveSessions: false);
        RefreshRecentSessionIndicators(settings);
        OnSwitcherChanged();
        RefreshActivationShield();
        _rendererSettings = presentation.RendererSettings;
        PresentHtmlOverlay(_selection);
        if (_htmlPages is { } pages)
        {
            await pages.RefreshThemesAsync();
            await pages.SetZoomAsync(settings.EffectiveHtmlOverlayZoom);
        }
    }

    /// <summary>Changes only what the window shows. The palette preview calls this directly, so the
    /// window's saved settings stay what a cancel shows again.</summary>
    private async Task ShowThemePresentationAsync(
        AppSettings settings,
        LiveThemePresentation presentation)
    {
        var page = await _pageTask;
        await page.ApplyRendererSettingsAsync(presentation.RendererSettings);
        Sidebar.ApplySettings(settings);
        PaletteOverlay.SetMetrics(new InterfaceMetrics(settings.EffectiveInterfaceFontSize));
        ApplyInterfaceElements(settings);
        ApplyComposition(presentation.RendererSettings);
        ApplyChromeColors(presentation, settings);
        ApplyOverlayPanelBackground(settings);
    }

    private async Task ShowThemePreviewAsync(string? themeName, Func<bool> isCurrent)
    {
        await _themeApplyGate.WaitAsync();
        try
        {
            if (!isCurrent())
                return;
            await ShowThemePresentationAsync(
                _settings,
                LiveThemeSettings.Preview(Shown(_settings), _themeCatalog, themeName));
        }
        finally
        {
            _themeApplyGate.Release();
        }
    }

    private async Task ShowSavedThemeAsync()
    {
        await _themeApplyGate.WaitAsync();
        try
        {
            await ShowThemePresentationAsync(
                _settings,
                LiveThemeSettings.Resolve(Shown(_settings), _themeCatalog, _systemDark, preservePaneFontSizes: true));
        }
        finally
        {
            _themeApplyGate.Release();
        }
    }

    private Task ShowWorkspaceThemePreviewAsync(string? themeName, Func<bool> isCurrent)
    {
        if (isCurrent() && _workspaceThemeTarget is { } workspaceId)
        {
            SendPaneThemeChanges(_paneThemes.Preview(workspaceId, themeName));
            Sidebar.PreviewWorkspaceTheme(workspaceId, themeName);
        }

        return Task.CompletedTask;
    }

    private Task ShowSavedWorkspaceThemesAsync()
    {
        SendPaneThemeChanges(_paneThemes.EndPreview());
        Sidebar.EndWorkspaceThemePreview();
        return Task.CompletedTask;
    }

    private async Task<bool> SaveWorkspaceThemeAsync(Guid workspaceId, string? themeName)
    {
        var tableVersion = _paneThemes.TableVersion;
        var response = await _applicationHost.SetWorkspaceThemeAsync(_windowId, workspaceId, themeName);
        if (response.Ok)
        {
            SendPaneThemeChanges(_paneThemes.Saved(workspaceId, themeName, tableVersion));
            Sidebar.WorkspaceThemeSaved(workspaceId, themeName);
            return true;
        }

        ShowFailure(new LiveFailureNotice(
            "Theme could not be applied",
            response.Error ?? "workspace.theme failed"));
        return false;
    }

    private ThemePalettePreview? ThemePreviewFor(WindowPaletteMode? mode) => mode switch
    {
        WindowPaletteMode.Themes => _themePreview,
        WindowPaletteMode.WorkspaceTheme => _workspaceThemePreview,
        _ => null,
    };

    private Func<Task<bool>>? ThemeSaveFor(WindowPaletteMode? mode, string? themeName) => mode switch
    {
        WindowPaletteMode.Themes => () => SavePaletteThemeAsync(themeName, CancellationToken.None),
        WindowPaletteMode.WorkspaceTheme when _workspaceThemeTarget is { } workspaceId =>
            () => SaveWorkspaceThemeAsync(workspaceId, themeName),
        _ => null,
    };

    private void OnPaletteSelectionChanged(PaletteItemViewModel? item)
    {
        if (ThemePreviewFor(_openPaletteMode) is { } preview &&
            item is not null &&
            WindowPaletteProjection.TryParseThemeName(item.Id, out var themeName))
        {
            preview.Select(themeName);
        }
    }

    private void ApplyOverlayPanelBackground(AppSettings settings)
    {
        Brush? background = null;
        if (settings.EffectiveOverlayOpacity(_uiSettings.AdvancedEffectsEnabled) is { } opacity)
        {
            var brush = (SolidColorBrush)RootGrid.Resources["OverlayOpaqueBackgroundBrush"];
            brush.Opacity = opacity;
            background = brush;
        }
        KeybindingsOverlay.SetPanelBackground(background);
        PaletteOverlay.SetPanelBackground(background);
        IconPaletteOverlay.SetPanelBackground(background);
        SwitcherOverlay.SetPanelBackground(background);
        AskOverlay.SetPanelBackground(background);
    }

    // The overlays span the window so a click on the title bar still closes them, but the scrim
    // starts below the title bar, as upstream WindowContentView places its overlay layer.
    private void OnShellSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var inset = RootGrid.RowDefinitions[0].ActualHeight;
        PaletteOverlay.SetScrimTopInset(inset);
        IconPaletteOverlay.SetScrimTopInset(inset);
        KeybindingsOverlay.SetScrimTopInset(inset);
    }

    // the panels sit in the middle of the terminal area, not of the window (upstream 6b74787a)
    private void OnSidebarPlacementChanged(DependencyObject sender, DependencyProperty property)
    {
        var inset = PaletteLayout.TerminalAreaInset(ShellSplitView.IsPaneOpen,
            ShellSplitView.DisplayMode == SplitViewDisplayMode.Inline, ShellSplitView.OpenPaneLength);
        PaletteOverlay.SetTerminalAreaInset(inset);
        IconPaletteOverlay.SetTerminalAreaInset(inset);
        SwitcherOverlay.SetTerminalAreaInset(inset);
    }

    private void OnAdvancedEffectsEnabledChanged(UISettings sender, object args)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_closedCompletion.Task.IsCompleted)
                return;
            // the panels change at once, the window after the page has the new colors
            ApplyOverlayPanelBackground(_settings);
            ObserveTaskFault(ApplyTransparencyEffectsAsync(), "Transparency effects apply failed");
        });
    }

    private void OnSystemColorValuesChanged(UISettings sender, object args)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!_closedCompletion.Task.IsCompleted)
            {
                ApplyAppIcon();
                // a high contrast switch changes the system colors too
                ApplyChromeColors(_chromePresentation, _chromeSettings);
            }
            ObserveTaskFault(ApplySystemAppearanceAsync(), "System theme apply failed");
        });
    }

    private bool IsSystemAppearanceDark()
    {
        var background = _uiSettings.GetColorValue(UIColorType.Background);
        var luminance = 0.299 * background.R / 255.0
            + 0.587 * background.G / 255.0
            + 0.114 * background.B / 255.0;
        return luminance < 0.5;
    }

    /// <summary>Paints the title bar and the sidebar in the global theme, as upstream
    /// WindowContentView: the terminal background behind them, the terminal foreground for text,
    /// glyphs and lines. High contrast takes the system window colors instead.</summary>
    [MemberNotNull(nameof(_chromePresentation), nameof(_chromeSettings))]
    private void ApplyChromeColors(LiveThemePresentation presentation, AppSettings settings)
    {
        _chromePresentation = presentation;
        _chromeSettings = settings;
        var palette = _accessibilitySettings.HighContrast
            ? ChromePalette.HighContrast(
                ToChromeColor(_uiSettings.UIElementColor(UIElementType.Window)),
                ToChromeColor(_uiSettings.UIElementColor(UIElementType.WindowText)))
            : ChromePalette.From(presentation, settings);
        RootGrid.RequestedTheme = palette.UseDarkChrome ? ElementTheme.Dark : ElementTheme.Light;
        SetChromeBrush("ChromeBackgroundBrush", palette.Background);
        SetChromeBrush("ChromeForegroundBrush", palette.Foreground);
        SetChromeBrush("ChromeSecondaryBrush", palette.Secondary);
        SetChromeBrush("ChromeHairlineBrush", palette.Hairline);
        SetChromeBrush("ChromeGroupDividerBrush", palette.GroupDivider);
        Sidebar.ApplyChrome(palette);
        _titleBarTheming.Set(palette.UseDarkChrome);
    }

    private void ApplyTitleBarTheme(bool dark)
    {
        _appWindow.TitleBar.PreferredTheme = dark ? TitleBarTheme.Dark : TitleBarTheme.Light;
        _appWindow.TitleBar.ButtonBackgroundColor = Colors.Transparent;
        _appWindow.TitleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
    }

    private void SetChromeBrush(string key, ChromeColor color) =>
        ((SolidColorBrush)RootGrid.Resources[key]).Color = Color.FromArgb(color.A, color.R, color.G, color.B);

    private static ChromeColor ToChromeColor(Color color) => new(color.A, color.R, color.G, color.B);

    private async Task ShowNotificationAsync(LiveBannerNotification notification)
    {
        var shown = await _notificationPresenter.TryShowAsync(notification);
        if (NotificationAudioPolicy.PlayFromApp(notification.SoundName, shown))
            PlayNotificationSound(notification.SoundName, "notify");
        if (shown)
            return;

        NotificationBanner.Title = string.IsNullOrWhiteSpace(notification.Title)
            ? ProductIdentity.Name
            : notification.Title;
        NotificationBanner.Message = notification.Body;
        _notificationBannerTarget = notification.Target;
        NotificationBanner.ActionButton = null;
        if (notification.Target is { } target)
        {
            var button = new HyperlinkButton { Content = "Open session" };
            button.Click += (_, _) => ObserveTaskFault(
                ((App)Application.Current).RevealNotificationAsync(target), "Notification activation failed");
            NotificationBanner.ActionButton = button;
        }
        NotificationBanner.IsOpen = true;

        _notificationBannerCancellation?.Cancel();
        _notificationBannerCancellation?.Dispose();
        var cancellation = new CancellationTokenSource();
        _notificationBannerCancellation = cancellation;
        ObserveTaskFault(
            CloseNotificationBannerAsync(cancellation),
            "Notification banner close failed");
    }

    private async Task ClearNotificationSessionAsync(Guid sessionId)
    {
        if (_notificationBannerTarget?.SessionId == sessionId)
        {
            _notificationBannerCancellation?.Cancel();
            NotificationBanner.IsOpen = false;
            NotificationBanner.ActionButton = null;
            _notificationBannerTarget = null;
        }
        await _notificationPresenter.ClearSessionAsync(sessionId);
    }

    private void ReportSettingsReloadFailure(Exception exception)
    {
        var message = exception.GetBaseException().Message;
        System.Diagnostics.Trace.TraceError($"Settings reload failed: {message}");
        QueueFailureNotice(new LiveFailureNotice("Config reload failed", message));
    }

    private void OnSettingsChanged(SettingsApplicationState state)
    {
        if (state.Error is { } error)
            ReportSettingsReloadFailure(error);
    }

    internal void ReportQuickFailure(LiveFailureNotice notice) => QueueFailureNotice(notice);

    private async Task ApplyQuickInputOwnershipAsync(bool ownsInput)
    {
        var page = await _pageTask;
        await page.SetExternalInputOwnerAsync(ownsInput);
    }

    private void QueueFailureNotice(LiveFailureNotice notice) =>
        QueueFailureNotice(notice, fatal: false);

    /// <summary>A notice that leaves the window unusable: it claims the banner and nothing that
    /// follows displaces it (the per-session spawn failures it causes would otherwise bury it).</summary>
    private void QueueFatalFailureNotice(LiveFailureNotice notice) =>
        QueueFailureNotice(notice, fatal: true);

    private void QueueFailureNotice(LiveFailureNotice notice, bool fatal)
    {
        if (DispatcherQueue.HasThreadAccess)
        {
            ShowFailure(notice, fatal);
            return;
        }

        if (!DispatcherQueue.TryEnqueue(() => ShowFailure(notice, fatal)))
            System.Diagnostics.Trace.TraceError($"Failure notice could not be shown: {notice.Title}: {notice.Message}");
    }

    // On a slow start a terminal times out and starts on a later try; its failure is then no longer true.
    private void CloseFailureBannerOnStart(LiveTerminalKey terminal)
    {
        if (_failureNotices.Started(terminal, out var remaining))
            ShowRemainingFailure(remaining);
    }

    // a closed session's failure is no longer true, and must not come back when a newer one clears
    private void DropFailuresOfClosedSessions(SidebarSnapshot snapshot)
    {
        if (_failureNotices.KeepSessions(snapshot.SurfaceStatuses.Keys.ToHashSet(), out var remaining))
            ShowRemainingFailure(remaining);
    }

    private void ShowRemainingFailure(LiveFailureNotice? remaining)
    {
        if (remaining is null)
        {
            FailureBanner.IsOpen = false;
            return;
        }
        FailureBanner.Title = remaining.Title;
        FailureBanner.Message = remaining.Message;
    }

    private void OnFailureBannerCloseButtonClick(InfoBar sender, object args)
    {
        _failureNotices.Dismissed();
    }

    private void ShowFailure(LiveFailureNotice notice) => ShowFailure(notice, fatal: false);

    private void ShowFailure(LiveFailureNotice notice, bool fatal)
    {
        if (!_failureNotices.ShouldShow(notice, fatal))
            return;

        FailureBanner.Title = notice.Title;
        FailureBanner.Message = notice.Message;
        ReloadTerminalViewButton.Visibility = fatal ? Visibility.Visible : Visibility.Collapsed;
        FailureBanner.IsOpen = true;
    }

    private async Task CloseNotificationBannerAsync(CancellationTokenSource cancellation)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(6), cancellation.Token);
            if (!ReferenceEquals(_notificationBannerCancellation, cancellation))
                return;

            NotificationBanner.IsOpen = false;
            _notificationBannerCancellation = null;
            cancellation.Dispose();
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
    }

    private void PlayNotificationSound(string? soundName, string source)
    {
        if (string.IsNullOrEmpty(soundName))
            return;
        ObserveTaskFault(_notificationSounds.TryPlayAsync(soundName,
            source == "notify" ? NotificationSoundKind.Notify : NotificationSoundKind.Status),
            $"Sound playback failed for {source}");
    }

    private void ApplyComposition(RendererSettingsSnapshot snapshot)
    {
        var translucent = snapshot.BackgroundOpacity < 1.0;
        TerminalView.DefaultBackgroundColor = translucent
            ? Color.FromArgb(0x00, 0x00, 0x00, 0x00)
            : ParseHexColor(_terminalBackground ?? snapshot.BackgroundColor, Color.FromArgb(0xFF, 0x0C, 0x0C, 0x0C));

        if (!translucent)
        {
            if (SystemBackdrop is not MicaBackdrop)
                SystemBackdrop = new MicaBackdrop();
            return;
        }

        if (snapshot.BackgroundBlur > 0)
        {
            if (SystemBackdrop is not DesktopAcrylicBackdrop)
                SystemBackdrop = new DesktopAcrylicBackdrop();
        }
        else if (SystemBackdrop is not null)
        {
            SystemBackdrop = null;
        }
    }

    private void PresentPaneThemes(LiveSelectionSnapshot selection)
    {
        SendPaneThemeChanges(_paneThemes.Update(
            selection.PaneThemes ?? PaneThemeTable.Empty,
            PaneThemeAssigner.UsesGlobalBackground(selection)));
        SendPaneBackgrounds(_paneBackgrounds.Update(selection.PaneBackgrounds ?? PaneBackgroundTable.Empty));
        CloseWorkspacePalettesWithoutWorkspace();
    }

    /// <summary>Runs on each selection snapshot and once a workspace palette is open: the snapshot that
    /// drops the workspace can arrive while the palette opens, before the window records its target.</summary>
    private void CloseWorkspacePalettesWithoutWorkspace()
    {
        if (_openPaletteMode == WindowPaletteMode.WorkspaceTheme &&
            _workspaceThemeTarget is { } workspaceId &&
            !_paneThemes.HasWorkspace(workspaceId))
        {
            ObserveTaskFault(
                _paletteTransitions.RunAsync(() => CloseWorkspaceThemePaletteAsync(workspaceId)),
                "Workspace theme palette close failed");
        }
        if (IconPaletteOverlay.IsOpen &&
            _workspaceIconTarget is { } iconWorkspaceId &&
            !_paneThemes.HasWorkspace(iconWorkspaceId))
        {
            ObserveTaskFault(
                _paletteTransitions.RunAsync(() => CloseWorkspaceIconPaletteAsync(iconWorkspaceId)),
                "Workspace icon palette close failed");
        }
    }

    private void SendPaneBackgrounds(IReadOnlyDictionary<string, BackgroundWatermark?> changes)
    {
        if (changes.Count == 0)
            return;
        ObserveTaskFault(SendPaneBackgroundsAsync(changes), "Pane background apply failed");
    }

    private async Task SendPaneBackgroundsAsync(IReadOnlyDictionary<string, BackgroundWatermark?> changes)
    {
        var page = await _pageTask;
        await page.ApplyPaneBackgroundsAsync(changes);
    }

    private void SendPaneThemeChanges(PaneThemeChanges changes)
    {
        if (changes.IsEmpty)
            return;
        if (changes.BackgroundChanged)
        {
            _terminalBackground = changes.Background;
            ApplyComposition(_rendererSettings);
        }
        ObserveTaskFault(SendPaneThemeChangesAsync(changes), "Pane theme apply failed");
    }

    private async Task SendPaneThemeChangesAsync(PaneThemeChanges changes)
    {
        var page = await _pageTask;
        // the page applies scripts in the order they are issued, so issue both before awaiting
        // either: an await between them lets a later call's background land before this one's
        var pending = new List<Task>(2);
        if (changes.Panes.Count > 0)
            pending.Add(page.ApplyPaneThemesAsync(changes.Panes));
        if (changes.BackgroundChanged)
            pending.Add(page.SetTerminalBackgroundAsync(changes.Background));
        await Task.WhenAll(pending);
    }

    private static Color ParseHexColor(string hex, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(hex))
        {
            return fallback;
        }

        var trimmed = hex.Trim();
        if (trimmed.Length == 7 && trimmed[0] == '#')
        {
            if (TryHexByte(trimmed.AsSpan(1, 2), out var r) &&
                TryHexByte(trimmed.AsSpan(3, 2), out var g) &&
                TryHexByte(trimmed.AsSpan(5, 2), out var b))
            {
                return Color.FromArgb(0xFF, r, g, b);
            }
        }

        return fallback;
    }

    private static bool TryHexByte(ReadOnlySpan<char> hex, out byte value) =>
        byte.TryParse(hex, System.Globalization.NumberStyles.HexNumber,
            System.Globalization.CultureInfo.InvariantCulture, out value);

    private static void ObserveTaskFault(Task task, string context)
    {
        if (task.IsCompleted)
        {
            if (task.IsFaulted && task.Exception is { } ex)
                System.Diagnostics.Debug.WriteLine($"{context}: {ex.GetBaseException().Message}");
            return;
        }

        _ = task.ContinueWith(
            static (completedTask, state) =>
            {
                if (completedTask.IsFaulted && completedTask.Exception is { } ex)
                {
                    var message = (string)state!;
                    System.Diagnostics.Debug.WriteLine($"{message}: {ex.GetBaseException().Message}");
                }
            },
            context,
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }
}
