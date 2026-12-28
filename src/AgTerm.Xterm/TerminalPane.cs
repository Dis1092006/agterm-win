using AgTerm.Core.Input;
using AgTerm.Core.Model;
using AgTerm.Terminal;
using AgTerm.Terminal.Keyboard;

namespace AgTerm.Xterm;

/// <summary>How a pane's child spawns (argv per the §6 --command contract; a plain shell is just
/// argv = [shell]).</summary>
public sealed record TerminalPaneOptions
{
    public required IReadOnlyList<string> Argv { get; init; }

    /// <summary>The exact CreateProcessW command line; null quotes Argv (see ConPtyStartInfo).</summary>
    public string? CommandLine { get; init; }

    public string? Cwd { get; init; }

    /// <summary>Extra child environment (e.g. the terminal identity and the surface's AGTERM_* set).</summary>
    public IReadOnlyDictionary<string, string>? ExtraEnvironment { get; init; }

    /// <summary>Inherited variables to drop from the child (see TerminalIdentity).</summary>
    public IReadOnlyList<string>? RemoveEnvironment { get; init; }

    /// <summary>The pane's own theme (its workspace's), or null for the global theme.</summary>
    public TerminalTheme? Theme { get; init; }
    /// <summary>Saved VT output of this pane from the previous run, shown above the new child's
    /// output. Null = a fresh pane.</summary>
    public string? RestoredOutput { get; init; }
}

/// <summary>
/// One live terminal pane: a ConPTY child cross-wired with an xterm.js renderer.
/// Output pumps pty → xterm (marshaled to the WebView2 UI thread); keystrokes pump
/// xterm → pty; a fit-recomputed size resizes the pty. Created ON the WebView2 UI
/// thread (OpenAsync captures its SynchronizationContext for the output marshaling).
/// </summary>
public sealed class TerminalPane : IDisposable
{
    /// <summary>The dim line written between restored output and the new child's output.</summary>
    public const string RestoredBannerText = "-- saved output, new shell below --";

    /// <summary>The line written under the output of a pane held open after its child exited.</summary>
    public static string ExitedBannerText(int exitCode) =>
        $"[process exited with code {exitCode}; press any key to close]";

    /// <summary>Between the two sizes a program is given to make it paint again: ConPTY reports only
    /// the last of two sizes that arrive together.</summary>
    private static readonly TimeSpan RepaintResizeGap = TimeSpan.FromMilliseconds(100);

    private readonly SynchronizationContext _ui;
    private int _disposed;
    private int _outputStopped;
    private int _terminated;
    private readonly Task<int> _exited;
    private readonly PaneLayoutConversion _layoutConversion;
    private readonly bool _readlineMarker;

    private TerminalPane(
        XtermTerminal terminal,
        ConPtySession pty,
        TerminalOutputPump outputPump,
        TerminalHistory history,
        bool readlineMarker,
        SynchronizationContext ui,
        IKeyboardLayouts? layouts = null,
        Func<IReadOnlyList<string>?>? configuredPair = null,
        Func<string?>? lockedLayout = null)
    {
        Terminal = terminal;
        Pty = pty;
        OutputPump = outputPump;
        History = history;
        _readlineMarker = readlineMarker;
        _ui = ui;
        Input = new PaneInput(text => pty.WriteText(text));
        _layoutConversion = new PaneLayoutConversion(
            Input, layouts ?? SystemLayouts(), configuredPair ?? (() => null), lockedLayout);
        _layoutConversion.Attach(terminal);
        _exited = AwaitExitAndFlushAsync();
        terminal.DataReceived += Input.Typed;
        terminal.Resized += ResizePty;
        terminal.TitleChanged += t => TitleChanged?.Invoke(t);
        terminal.CwdChanged += c => CwdChanged?.Invoke(c);
        pty.AgentChanged += a => AgentChanged?.Invoke(a);
    }

    /// <summary>The shared page hosting this pane's renderer (show/close address it by pane id).</summary>
    public XtermPage Page => Terminal.Page;

    public XtermTerminal Terminal { get; }

    public ConPtySession Pty { get; }

    /// <summary>The ordered gate for every write to this pane's pty.</summary>
    internal PaneInput Input { get; }

    internal TerminalOutputPump OutputPump { get; }

    /// <summary>What a new page shows when the pane moves to it (ReattachAsync).</summary>
    internal TerminalHistory History { get; }

    /// <summary>The pty got a new size; for tests.</summary>
    internal event Action<int, int>? PtyResized;

    /// <summary>What the journal holds now; for tests.</summary>
    internal IReadOnlyList<KeyEntry> TypedEntries => _layoutConversion.JournalEntries;

    /// <summary>Completes with the child's exit code.</summary>
    public Task<int> Exited => _exited;

    /// <summary>OSC 0/1/2 → Session.OscTitle (host wires it).</summary>
    public event Action<string>? TitleChanged;

    /// <summary>OSC 7 / OSC 9;9, parsed → Session.CurrentCwd (host wires it).</summary>
    public event Action<string>? CwdChanged;

    /// <summary>The agent CLI currently running on this pane's console (host wires it).</summary>
    public SessionAgent? CurrentAgent => Pty.CurrentAgent;

    /// <summary>Live agent CLI detection → Session.Agent / SplitAgent (host wires it).</summary>
    public event Action<SessionAgent?>? AgentChanged;

    /// <summary>Open a renderer pane on the (already booted) shared page, then spawn the child at
    /// the pane's fitted size. Must run on the WebView2 UI thread.</summary>
    public static async Task<TerminalPane> OpenAsync(
        XtermPage page,
        string paneId,
        TerminalPaneOptions options,
        CancellationToken cancellationToken = default,
        IKeyboardLayouts? layouts = null,
        Func<IReadOnlyList<string>?>? configuredPair = null,
        Func<string?>? lockedLayout = null)
    {
        var ui = SynchronizationContext.Current
            ?? throw new InvalidOperationException("TerminalPane.OpenAsync requires the WebView2 UI thread");

        cancellationToken.ThrowIfCancellationRequested();

        XtermTerminal? terminal = null;
        TerminalPane? pane = null;
        ConPtySession? pty = null;
        TerminalOutputPump? outputPump = null;
        var openTearingDown = false;

        try
        {
            var readlineMarker = ShellIntegration.ReportsReadline(options.Argv);
            var history = new TerminalHistory();
            terminal = await page.OpenTerminalAsync(paneId, theme: options.Theme, readlineMarker: readlineMarker);
            // CreateProcessW starts a child without a directory in the app's own
            terminal.SetStartDirectory(options.Cwd ?? Environment.CurrentDirectory);

            cancellationToken.ThrowIfCancellationRequested();

            var restored = !string.IsNullOrEmpty(options.RestoredOutput);
            if (restored)
            {
                // posted before any pty output, so the page renders it first
                RecordAndFeed(terminal, history, System.Text.Encoding.UTF8.GetBytes(
                    options.RestoredOutput + "\x1b[0m\r\n\x1b[2m" + RestoredBannerText + "\x1b[0m\r\n"));
            }
            outputPump = new TerminalOutputPump(
                new TerminalOutputPumpOptions(),
                chunk => PostBatchToUiAndFeedAsync(ui, terminal, history, chunk, () => pane is { IsOutputStopped: true }));

            pty = ConPtySession.Start(new ConPtyStartInfo
            {
                Argv = options.Argv,
                CommandLine = options.CommandLine,
                Cwd = options.Cwd,
                ExtraEnvironment = options.ExtraEnvironment,
                RemoveEnvironment = options.RemoveEnvironment,
                // ConPTY would otherwise clear the screen with the restored output on it; its
                // cursor-position request is answered by xterm.js through DataReceived
                InheritCursor = restored,
                Cols = terminal.Cols > 0 ? terminal.Cols : 80,
                Rows = terminal.Rows > 0 ? terminal.Rows : 24,
                OnOutput = chunk =>
                {
                    try
                    {
                        outputPump.WriteAsync(chunk).AsTask().GetAwaiter().GetResult();
                    }
                    catch (OperationCanceledException) when (openTearingDown || pane is { IsOutputStopped: true })
                    {
                    }
                    catch (ObjectDisposedException) when (openTearingDown || pane is { IsOutputStopped: true })
                    {
                    }
                },
            });
            pane = new TerminalPane(
                terminal, pty, outputPump, history, readlineMarker, ui, layouts, configuredPair, lockedLayout);

            cancellationToken.ThrowIfCancellationRequested();
            return pane;
        }
        catch (Exception)
        {
            openTearingDown = true;

            if (pane is not null)
            {
                pane.Dispose();
            }
            else
            {
                outputPump?.Dispose();
                pty?.Dispose();
            }

            if (terminal is not null)
            {
                await ClosePaneBestEffortAsync(page, paneId);
            }

            throw;
        }
    }

    /// <summary>Moves the running pane to a new page after its page died: the child, the pane id and
    /// every subscriber of this pane and its terminal stay. The new page shows the recorded output.
    /// Must run on the WebView2 UI thread.</summary>
    internal async Task ReattachAsync(XtermPage page, double fontSize, TerminalTheme? theme)
    {
        await page.AdoptTerminalAsync(Terminal, fontSize, theme, _readlineMarker);
        if (IsOutputStopped)
        {
            // torn down meanwhile: the teardown may have closed the pane on the old page only
            await page.ClosePaneAsync(Terminal.PaneId);
            return;
        }

        // output reaches the history and the page on this thread, so none falls between the two calls
        Terminal.MoveTo(page);
        Terminal.Replay(History.Replay());
        if (History is { IsTrimmed: true, ShowsAlternateScreen: true }) await RequestRepaintAsync();
    }

    /// <summary>A full-screen program paints its whole screen once and then only what changes, so
    /// after that first paint was dropped only the program can restore it. It does on a resize.</summary>
    private async Task RequestRepaintAsync()
    {
        if (Terminal.Rows < 2) return;
        ResizePty(Terminal.Cols, Terminal.Rows - 1);
        await Task.Delay(RepaintResizeGap);
        ResizePty(Terminal.Cols, Terminal.Rows);
    }

    private void ResizePty(int cols, int rows)
    {
        Pty.Resize(cols, rows);
        PtyResized?.Invoke(cols, rows);
    }

    private static void RecordAndFeed(XtermTerminal terminal, TerminalHistory history, ReadOnlyMemory<byte> output)
    {
        history.Append(output.Span, terminal.Cols, terminal.Rows);
        try
        {
            terminal.FeedOutput(output);
        }
        catch (Exception)
        {
            // The page's process died. A failure here would stop the output pump, and the child would
            // then block on its next write; the history shows this output on the next page.
        }
    }

    private static IKeyboardLayouts SystemLayouts() =>
        OperatingSystem.IsWindows()
            ? new WindowsKeyboardLayouts()
            : throw new PlatformNotSupportedException("A terminal pane runs on a ConPTY, which only Windows has.");

    /// <summary>Marshal work onto the WebView2 UI thread (all XtermTerminal calls are thread-affine
    /// there). Callers off the UI thread may block on the returned task; blocking ON the UI thread
    /// would deadlock its own queue.</summary>
    public Task<T> RunOnUiAsync<T>(Func<Task<T>> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _ui.Post(async void (_) =>
        {
            try
            {
                done.TrySetResult(await work());
            }
            catch (Exception ex)
            {
                done.TrySetException(ex);
            }
        }, null);
        return done.Task;
    }

    /// <summary>Writes the exit banner and completes on the next keystroke the pane passes to xterm.
    /// Mouse input, focus reports and terminal replies are not keystrokes and do not complete it.</summary>
    public async Task ShowExitAndWaitForKeystrokeAsync(int exitCode)
    {
        var pressed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnKeystroke(StatusKeystroke _) => pressed.TrySetResult();
        Terminal.UserKeystroke += OnKeystroke;
        try
        {
            await RunOnUiAsync<object?>(() =>
            {
                RecordAndFeed(Terminal, History, System.Text.Encoding.UTF8.GetBytes(
                    "\x1b[0m\r\n\x1b[2m" + ExitedBannerText(exitCode) + "\x1b[0m\r\n"));
                return Task.FromResult<object?>(null);
            }).ConfigureAwait(false);
            await pressed.Task.ConfigureAwait(false);
        }
        finally
        {
            Terminal.UserKeystroke -= OnKeystroke;
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        StopOutput();
        Terminate();
    }

    internal bool IsDisposed => Volatile.Read(ref _disposed) != 0;

    internal bool IsOutputStopped => Volatile.Read(ref _outputStopped) != 0;

    internal void StopOutput()
    {
        if (Interlocked.Exchange(ref _outputStopped, 1) != 0)
        {
            return;
        }

        OutputPump.Dispose();
    }

    internal void Terminate()
    {
        if (Interlocked.Exchange(ref _terminated, 1) != 0)
        {
            return;
        }

        Pty.Dispose();
    }

    /// <summary>Kills the child without waiting for it. Terminate still runs later to close the
    /// pseudoconsole and the pipes.</summary>
    internal void Kill() => Pty.Kill();

    private async Task<int> AwaitExitAndFlushAsync()
    {
        var exitCode = await Pty.Exited.ConfigureAwait(false);
        _layoutConversion.ProcessExited();
        await Pty.OutputCompleted.ConfigureAwait(false);

        try
        {
            await OutputPump.CompleteAsync().ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (IsOutputStopped)
        {
        }
        catch (ObjectDisposedException) when (IsOutputStopped)
        {
        }

        return exitCode;
    }

    private static Task PostBatchToUiAndFeedAsync(
        SynchronizationContext ui,
        XtermTerminal terminal,
        TerminalHistory history,
        ReadOnlyMemory<byte> chunk,
        Func<bool> isOutputStopped)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        try
        {
            ui.Post(static state =>
            {
                var callbackState = (OutputFeedCallbackState)state!;
                try
                {
                    if (!callbackState.IsOutputStopped())
                    {
                        RecordAndFeed(callbackState.Terminal, callbackState.History, callbackState.Chunk);
                    }

                    callbackState.Done.TrySetResult();
                }
                catch (Exception ex)
                {
                    callbackState.Done.TrySetException(ex);
                }
                }, new OutputFeedCallbackState(terminal, history, chunk, isOutputStopped, done));
        }
        catch (Exception ex)
        {
            done.TrySetException(ex);
        }

        return done.Task;
    }

    private sealed record OutputFeedCallbackState(
        XtermTerminal Terminal,
        TerminalHistory History,
        ReadOnlyMemory<byte> Chunk,
        Func<bool> IsOutputStopped,
        TaskCompletionSource Done);

    private static async Task ClosePaneBestEffortAsync(XtermPage page, string paneId)
    {
        try
        {
            await page.ClosePaneAsync(paneId);
        }
        catch (Exception)
        {
        }
    }
}
