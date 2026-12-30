using AgTerm.ControlServer;
using AgTerm.Core.Input;
using AgTerm.Core.Keymap;
using AgTerm.Core.Model;
using AgTerm.Core.Protocol;
using AgTerm.Terminal.Keyboard;
using AgTerm.Xterm;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Microsoft.Web.WebView2.Core;
using Microsoft.Windows.AppLifecycle;
using Microsoft.Windows.AppNotifications;

namespace AgTerm.App;

public partial class App : Application, ILiveWindowController
{
    private readonly Dictionary<Guid, MainWindow> _windows = new();
    private LiveApplicationHost? _applicationHost;
    private DispatcherQueue? _dispatcherQueue;
    private SettingsWindow? _settingsWindow;
    private QuickTerminalWindow? _quickWindow;
    private readonly TaskbarNotificationAttention _taskbarAttention =
        new(WindowsTaskbarFlash.IsApplicationForeground, WindowsTaskbarFlash.Apply);
    private IDisposable? _taskbarSettingsSubscription;
    private TerminalLayoutLock? _terminalLayoutLock;
    private readonly QuitConfirmation _quitConfirmation = new();
    private readonly TaskCompletionSource _launchReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private WindowsAppNotificationPresenter? _notificationPresenter;

    internal WindowsAppNotificationPresenter NotificationPresenter => _notificationPresenter
        ?? throw new InvalidOperationException("Notification presenter is not initialized.");

    internal void OpenSettings()
    {
        var applicationHost = _applicationHost ?? throw new InvalidOperationException("Application host is not initialized.");
        _settingsWindow ??= new SettingsWindow(
            applicationHost.Settings,
            () => _windows.Values.First().ReadSettingsShortcutsAsync(),
            async () =>
            {
                var response = await Task.Run(() => new ControlPipeClient(applicationHost.PipeName)
                    .Send(new ControlRequest { Cmd = Command.KeymapReload }));
                if (!response.Ok) throw new IOException(response.Error);
            }, () => _quickWindow?.GlobalHotkeyError,
            async () =>
            {
                var response = await applicationHost.ReloadHooksAsync();
                if (!response.Ok) throw new IOException(response.Error);
            },
            () => [.. (applicationHost.Hooks?.Diagnostics ?? [])
                .Select(d => d.Line > 0 ? $"line {d.Line}: {d.Message}" : d.Message)],
            () => applicationHost.LastAgentResumeReport);
        _settingsWindow.Closed -= OnSettingsClosed;
        _settingsWindow.Closed += OnSettingsClosed;
        _settingsWindow.Activated -= OnAttentionWindowActivated;
        _settingsWindow.Activated += OnAttentionWindowActivated;
        _settingsWindow.ShowGeneral();
    }

    private void OnSettingsClosed(object sender, WindowEventArgs args) => _settingsWindow = null;

    private static string? BundledCliDirectory()
    {
        var directory = Path.GetDirectoryName(Environment.ProcessPath);
        return !string.IsNullOrEmpty(directory) &&
            File.Exists(Path.Join(directory, AgTerm.Core.Install.CliInstall.ToolFileName))
            ? directory : null;
    }

    private MainWindow? ActiveMainWindow =>
        _applicationHost?.ActiveWindowId is { } id && _windows.TryGetValue(id, out var window) ? window : null;

    /// <summary>Hook banners come from process threads and reloads from any thread; the window map
    /// and the banner belong to the UI thread.</summary>
    private void ReportHooksNotice(LiveFailureNotice notice)
    {
        if (_dispatcherQueue?.TryEnqueue(() =>
                (ActiveMainWindow ?? _windows.Values.FirstOrDefault())?.ReportQuickFailure(notice)) != true)
            System.Diagnostics.Trace.TraceError($"Hooks notice could not be shown: {notice.Title}: {notice.Message}");
    }

    internal void DispatchQuickBuiltin(BuiltinAction action) => ActiveMainWindow?.ExecuteBuiltinHotkey(action);
    internal bool DispatchQuickSwitcher(SessionSwitcherKey key) => ActiveMainWindow?.HandleQuickSwitcherKey(key) ?? false;
    internal void ShowQuickKeybindings() => ActiveMainWindow?.ShowQuickKeybindings();

    public App()
    {
        InitializeComponent();
        UnhandledException += OnUnhandledException;
    }

    // the error is not marked as handled, so the app still ends and Windows still makes its report
    private void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs args)
    {
        try
        {
            CrashLog.Write(PersistenceStore.DefaultDirectory, AppIdentity.Running(typeof(App).Assembly).Version,
                args.Message, args.Exception, DateTimeOffset.Now);
        }
        catch (InvalidOperationException)
        {
            // no state directory resolves
        }
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        _dispatcherQueue = DispatcherQueue.GetForCurrentThread();
        var applicationHost = new LiveApplicationHost(new LiveApplicationHostOptions
        {
            PipeName = ControlPipeName.Resolve(),
            SocketPath = ControlPipeName.ResolveSocketPath(),
            WindowController = this,
            HookLauncher = new HookProcessRunner(() => _applicationHost!.PipeName, BundledCliDirectory()),
            BrowserDataClearer = ClearBrowserDataAsync,
        });
        _applicationHost = applicationHost;
        if (applicationHost.Hooks is { } hooks)
        {
            hooks.HookFailed += (kind, command, detail) =>
                ReportHooksNotice(HooksNotices.Failure(kind, command, detail));
            hooks.Reloaded += count =>
            {
                if (count > 0) ReportHooksNotice(HooksNotices.Diagnostics(count));
            };
        }
        _notificationPresenter = new WindowsAppNotificationPresenter(
            message => System.Diagnostics.Trace.TraceWarning(message),
            target => ObserveNotificationActivation(target));
        _terminalLayoutLock = new TerminalLayoutLock(new WindowsLayoutLockSystem(), TerminalHoldsKeyboard,
            new LayoutLockTimer(_dispatcherQueue, () => _terminalLayoutLock?.Tick()));
        FocusManager.GotFocus += OnFocusMoved;
        _taskbarSettingsSubscription = await applicationHost.Settings.SubscribeAsync((snapshot, _) =>
            RunOnUiAsync(() =>
            {
                _taskbarAttention.ApplySettings(snapshot.Settings);
                _terminalLayoutLock.SetTarget(snapshot.Settings.TerminalInputSource);
                return Task.CompletedTask;
            }, CancellationToken.None));
        _quickWindow = new QuickTerminalWindow(applicationHost, notice =>
        {
            var window = applicationHost.ActiveWindowId is { } id && _windows.TryGetValue(id, out var active)
                ? active : _windows.Values.FirstOrDefault();
            window?.ReportQuickFailure(notice);
        }, (command, selection) =>
        {
            if (applicationHost.ActiveWindowId is not { } id || !_windows.TryGetValue(id, out var window))
                throw new InvalidOperationException("No open window for the quick-terminal custom command.");
            return window.ExecuteQuickCustomCommandAsync(command, selection);
        });
        _quickWindow.Activated += OnAttentionWindowActivated;
        await _quickWindow.InitializeAsync();
        foreach (var windowId in applicationHost.LaunchWindowIds)
        {
            CreateWindow(windowId).ActivateWindow();
        }

        await Task.WhenAll(_windows.Values.Select(window => window.Ready));
        if (_quickWindow.GlobalHotkeyError is { } hotkeyError)
            _windows.Values.First().ReportQuickFailure(new("Global hotkey unavailable", hotkeyError));
        applicationHost.Start();
        _launchReady.TrySetResult();
        var activation = AppInstance.GetCurrent().GetActivatedEventArgs();
        if (activation.Kind == ExtendedActivationKind.AppNotification)
            HandleActivation(activation);
        await ShowWelcomeOnFirstLaunchAsync(applicationHost);
    }

    private async Task ShowWelcomeOnFirstLaunchAsync(LiveApplicationHost applicationHost)
    {
        try
        {
            if (await applicationHost.ClaimWelcomeAsync() && (ActiveMainWindow ?? _windows.Values.FirstOrDefault()) is { } window)
                await window.ShowWelcomeAsync();
        }
        catch (Exception ex)
        {
            // the installers stay in the Help menu; OnLaunched is async void, so a fault here would end the app
            System.Diagnostics.Trace.TraceError($"The welcome failed: {ex}");
        }
    }

    internal void HandleActivation(AppActivationArguments activation)
    {
        if (activation.Kind == ExtendedActivationKind.AppNotification &&
            activation.Data is AppNotificationActivatedEventArgs notification)
            NotificationPresenter.HandleActivation(notification);
        else
            ActivateFrontmostWindow();
    }

    private async void ObserveNotificationActivation(LiveNotificationTarget? target)
    {
        try { await RevealNotificationAsync(target); }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceError($"Notification activation failed: {ex}");
            await RunOnUiAsync(() =>
            {
                ActiveMainWindow?.ReportQuickFailure(new("Notification activation failed", ex.GetBaseException().Message));
                return Task.CompletedTask;
            }, CancellationToken.None);
        }
    }

    internal async Task RevealNotificationAsync(LiveNotificationTarget? target)
    {
        await _launchReady.Task;
        if (target is not null && _applicationHost is { } host &&
            await host.RevealNotificationAsync(target))
            return;
        ActivateFrontmostWindow();
    }

    public async Task OpenWindowAsync(Guid windowId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        MainWindow? window = null;
        try
        {
            await RunOnUiAsync(async () =>
            {
                // the quit may start after the host accepted this window: it would outlive the quit
                if (_applicationHost?.IsQuitting == true) return;
                window = CreateWindow(windowId);
                window.ActivateWindow();
                await window.Ready;
            }, CancellationToken.None);
        }
        catch
        {
            if (window is not null)
            {
                await RunOnUiAsync(
                    async () => await window.CloseFailedOpenAsync(),
                    CancellationToken.None);
            }
            throw;
        }
    }

    public Task ActivateWindowAsync(Guid windowId, CancellationToken cancellationToken) =>
        RunOnUiAsync(() =>
        {
            if (_windows.TryGetValue(windowId, out var window))
                window.ActivateWindow();
            return Task.CompletedTask;
        }, cancellationToken);

    public Task CloseWindowAsync(Guid windowId, CancellationToken cancellationToken) =>
        RunOnUiAsync(async () =>
        {
            if (_windows.TryGetValue(windowId, out var window))
                await window.RequestManagedCloseAsync().WaitAsync(cancellationToken);
            else if (_applicationHost is { } applicationHost)
                await applicationHost.CloseWindowAsync(windowId, cancellationToken);
        }, cancellationToken);

    internal Task QuitAsync(Func<string, Task<QuitAnswer>> ask) =>
        RunOnUiAsync(async () =>
        {
            if (_applicationHost is not { } host) return;
            var counts = host.OpenCounts();
            var confirmed = await _quitConfirmation.ConfirmAsync(
                host.Settings.State.Snapshot.Settings.ConfirmQuit,
                counts.Windows,
                () => ask(QuitPrompt.Message(counts.Windows, counts.Sessions)),
                () => host.Settings.UpdateCurrentAsync(
                    settings => settings with { ConfirmQuit = false }, SettingsApplyKind.Command));
            if (!confirmed) return;
            host.BeginQuit();
            await Task.WhenAll(_windows.Values.ToArray().Select(window => window.RequestManagedCloseAsync()));
        }, CancellationToken.None);

    public Task<LiveWindowPresentation?> CaptureWindowAsync(
        Guid windowId,
        CancellationToken cancellationToken) =>
        RunOnUiAsync(
            () => Task.FromResult(_windows.TryGetValue(windowId, out var window)
                ? window.CaptureWindowPresentation()
                : null),
            cancellationToken);

    public Task<int> GetDisplayCountAsync(CancellationToken cancellationToken) =>
        RunOnUiAsync(
            () => Task.FromResult(DisplayArea.FindAll().Count),
            cancellationToken);

    public Task<LiveWindowSize?> ResizeWindowAsync(
        Guid windowId,
        int width,
        int height,
        CancellationToken cancellationToken) =>
        RunOnUiAsync(
            () => Task.FromResult<LiveWindowSize?>(_windows.TryGetValue(windowId, out var window)
                ? window.ResizeWindow(width, height)
                : null),
            cancellationToken);

    public Task<LiveWindowMoveResult> MoveWindowAsync(
        Guid windowId,
        int x,
        int y,
        int? display,
        CancellationToken cancellationToken) =>
        RunOnUiAsync(
            () => Task.FromResult(_windows.TryGetValue(windowId, out var window)
                ? window.MoveWindow(x, y, display)
                : new LiveWindowMoveResult(false, 0)),
            cancellationToken);

    public Task ToggleZoomAsync(Guid windowId, CancellationToken cancellationToken) =>
        RunOnUiAsync(() =>
        {
            if (_windows.TryGetValue(windowId, out var window))
                window.ToggleWindowZoom();
            return Task.CompletedTask;
        }, cancellationToken);

    public Task ToggleFullscreenAsync(Guid windowId, CancellationToken cancellationToken) =>
        RunOnUiAsync(() =>
        {
            if (_windows.TryGetValue(windowId, out var window))
                window.ToggleWindowFullscreen();
            return Task.CompletedTask;
        }, cancellationToken);

    public Task<LiveWindowMinimizeResult> MinimizeWindowAsync(
        Guid windowId,
        ControlToggleMode mode,
        CancellationToken cancellationToken) =>
        RunOnUiAsync(
            () => Task.FromResult(_windows.TryGetValue(windowId, out var window)
                ? window.MinimizeWindow(mode)
                : new LiveWindowMinimizeResult(LiveWindowMinimizeStatus.NotOpen, false)),
            cancellationToken);

    private MainWindow CreateWindow(Guid windowId)
    {
        if (_windows.TryGetValue(windowId, out var existing))
            return existing;
        var applicationHost = _applicationHost
            ?? throw new InvalidOperationException("Application host is not initialized.");
        var window = new MainWindow(applicationHost, windowId);
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
        _windows.Add(windowId, window);
        window.Activated += OnAttentionWindowActivated;
        window.Closed += (_, _) => OnWindowClosed(windowId, hwnd);
        return window;
    }

    private void OnWindowClosed(Guid windowId, nint hwnd)
    {
        _taskbarAttention.WindowClosed(hwnd);
        _windows.Remove(windowId);
        if (_windows.Count == 0)
        {
            FocusManager.GotFocus -= OnFocusMoved;
            _terminalLayoutLock?.Stop();
            _taskbarSettingsSubscription?.Dispose();
            _taskbarAttention.Dispose();
            _settingsWindow?.Close();
            _quickWindow?.Dispose();
            _quickWindow = null;
            _notificationPresenter?.Dispose();
        }
    }

    internal Task RequestTaskbarAttentionAsync(Guid windowId) =>
        RunOnUiAsync(() =>
        {
            if (_applicationHost is { } host && _windows.TryGetValue(windowId, out var window))
            {
                // A settings change may have overtaken the queued notification delivery.
                _taskbarAttention.ApplySettings(host.Settings.State.Snapshot.Settings);
                _taskbarAttention.Request(WinRT.Interop.WindowNative.GetWindowHandle(window));
            }
            return Task.CompletedTask;
        }, CancellationToken.None);

    private bool TerminalHoldsKeyboard() =>
        _windows.Values.Any(window => window.TerminalHoldsKeyboard) || _quickWindow?.TerminalHoldsKeyboard == true;

    /// <summary>The keyboard may have moved to or from a terminal.</summary>
    internal void RefreshTerminalLayout() => _terminalLayoutLock?.RequestRefresh();

    private void OnFocusMoved(object? sender, FocusManagerGotFocusEventArgs args) => RefreshTerminalLayout();

    private void OnAttentionWindowActivated(object sender, WindowActivatedEventArgs args)
    {
        RefreshTerminalLayout();
        if (args.WindowActivationState != WindowActivationState.Deactivated)
            _taskbarAttention.Activated(WinRT.Interop.WindowNative.GetWindowHandle((Window)sender));
    }

    internal void NoteTaskbarWindowRaised(nint hwnd)
    {
        if (WindowsTaskbarFlash.IsForegroundWindow(hwnd))
            _taskbarAttention.Activated(hwnd);
        else
            _taskbarAttention.RelinquishForRaise(hwnd);
    }

    /// <summary>A second launch on the same state directory handed its activation here; AppInstance
    /// raises it on a background thread.</summary>
    internal void ActivateFrontmostWindow() =>
        _dispatcherQueue?.TryEnqueue(() =>
        {
            var window = _applicationHost?.FrontmostWindowId is { } id && _windows.TryGetValue(id, out var frontmost)
                ? frontmost
                : _windows.Values.FirstOrDefault();
            window?.ActivateWindow();
        });

    /// <summary>Empties the saved profile --persistent pages share (browser.clear). No page is open in
    /// it, so a hidden web view on the quick-terminal window opens the profile to clear it.</summary>
    private Task ClearBrowserDataAsync(Guid store) =>
        RunOnUiAsync(async () =>
        {
            var environment = await CoreWebView2Environment.CreateWithOptionsAsync(
                string.Empty, WebViewProfile.Directory(), new CoreWebView2EnvironmentOptions());
            var options = environment.CreateCoreWebView2ControllerOptions();
            options.ProfileName = HtmlPageProfile.PersistentName(store);
            options.IsInPrivateModeEnabled = false;
            var parent = CoreWebView2ControllerWindowReference.CreateFromWindowHandle(
                (ulong)WinRT.Interop.WindowNative.GetWindowHandle(_quickWindow
                    ?? throw new InvalidOperationException("The quick-terminal window is not created yet.")));
            var controller = await environment.CreateCoreWebView2ControllerAsync(parent, options);
            try
            {
                await controller.CoreWebView2.Profile.ClearBrowsingDataAsync();
            }
            finally
            {
                controller.Close();
            }
        }, CancellationToken.None);

    private Task RunOnUiAsync(Func<Task> work, CancellationToken cancellationToken) =>
        RunOnUiAsync(async () =>
        {
            await work();
            return true;
        }, cancellationToken);

    private Task<T> RunOnUiAsync<T>(Func<Task<T>> work, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var dispatcher = _dispatcherQueue
            ?? throw new InvalidOperationException("Application dispatcher is not initialized.");
        if (dispatcher.HasThreadAccess)
            return work();

        var completion = new TaskCompletionSource<T>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var registration = cancellationToken.Register(() =>
            completion.TrySetCanceled(cancellationToken));
        if (!dispatcher.TryEnqueue(async () =>
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                completion.TrySetResult(await work());
            }
            catch (Exception exception)
            {
                completion.TrySetException(exception);
            }
            finally
            {
                registration.Dispose();
            }
        }))
        {
            registration.Dispose();
            completion.TrySetException(new InvalidOperationException(
                "Failed to enqueue live window operation."));
        }
        return completion.Task;
    }
}
