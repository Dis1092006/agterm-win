using System.Collections.ObjectModel;
using AgTerm.Core.Keymap;

namespace AgTerm.App;

public sealed class WindowCommandHandler
{
    public WindowCommandHandler(Func<bool> canExecute, Func<Task> executeAsync)
    {
        CanExecute = canExecute ?? throw new ArgumentNullException(nameof(canExecute));
        ExecuteAsync = executeAsync ?? throw new ArgumentNullException(nameof(executeAsync));
    }

    public Func<bool> CanExecute { get; }

    public Func<Task> ExecuteAsync { get; }

    /// <summary>For an action the window answers by taking the chord and doing nothing: its work runs
    /// somewhere else, so the key must not reach the terminal or fall through to another action.</summary>
    public static WindowCommandHandler Handled { get; } = new(() => true, () => Task.CompletedTask);
}

public readonly record struct WindowCommandState(bool Implemented, bool CanExecute);

public sealed class WindowCommandRouter
{
    public static IReadOnlyDictionary<BuiltinAction, bool> ActionImplementations { get; } =
        new ReadOnlyDictionary<BuiltinAction, bool>(new Dictionary<BuiltinAction, bool>
        {
            [BuiltinAction.NewWindow] = true,
            [BuiltinAction.RenameWindow] = true,
            [BuiltinAction.DeleteWindow] = true,
            [BuiltinAction.PreviousWindow] = true,
            [BuiltinAction.NextWindow] = true,
            [BuiltinAction.NewWorkspace] = true,
            [BuiltinAction.RenameWorkspace] = true,
            [BuiltinAction.DeleteWorkspace] = true,
            [BuiltinAction.NewSession] = true,
            [BuiltinAction.NewRootSession] = true,
            [BuiltinAction.OpenDirectory] = true,
            [BuiltinAction.RenameSession] = true,
            [BuiltinAction.DuplicateSession] = true,
            [BuiltinAction.NewCompanion] = true,
            [BuiltinAction.DuplicateCompanion] = true,
            [BuiltinAction.CloseSession] = true,
            [BuiltinAction.ReopenRecent] = true,
            [BuiltinAction.UndoClose] = true,
            [BuiltinAction.ClearStatus] = true,
            [BuiltinAction.IncreaseFontSize] = true,
            [BuiltinAction.DecreaseFontSize] = true,
            [BuiltinAction.ResetFontSize] = true,
            [BuiltinAction.ToggleSplit] = true,
            [BuiltinAction.ToggleHorizontalSplit] = true,
            [BuiltinAction.ToggleScratch] = true,
            [BuiltinAction.ToggleTerminalZoom] = true,
            [BuiltinAction.ToggleOverlay] = true,
            [BuiltinAction.ToggleSearch] = true,
            [BuiltinAction.ToggleSidebar] = true,
            [BuiltinAction.SelectTheme] = true,
            [BuiltinAction.ToggleFullscreen] = true,
            [BuiltinAction.ToggleFlaggedView] = true,
            [BuiltinAction.ToggleFlag] = true,
            [BuiltinAction.FocusWorkspace] = true,
            [BuiltinAction.ToggleWorkspaceFilter] = true,
            [BuiltinAction.PreviousWorkspace] = true,
            [BuiltinAction.NextWorkspace] = true,
            [BuiltinAction.ToggleWorkspaceCollapse] = true,
            [BuiltinAction.FocusLeftPane] = true,
            [BuiltinAction.FocusRightPane] = true,
            [BuiltinAction.PreviousSession] = true,
            [BuiltinAction.NextSession] = true,
            [BuiltinAction.PreviousAttentionSession] = true,
            [BuiltinAction.NextAttentionSession] = true,
            [BuiltinAction.FirstSession] = true,
            [BuiltinAction.LastSession] = true,
            [BuiltinAction.QuickTerminal] = true,
            [BuiltinAction.SessionPalette] = true,
            [BuiltinAction.CommandPalette] = true,
            [BuiltinAction.CustomCommandPalette] = true,
            [BuiltinAction.ShowAttention] = true,
            [BuiltinAction.Dashboard] = true,
            [BuiltinAction.EditFlaggedSessions] = true,
            [BuiltinAction.EditFocusedWorkspaces] = true,
            [BuiltinAction.ConvertLayout] = true,
            [BuiltinAction.RevertLayout] = true,
            [BuiltinAction.Quit] = true,
        });

    private static readonly HashSet<BuiltinAction> ImplementedActions = ActionImplementations
        .Where(pair => pair.Value)
        .Select(pair => pair.Key)
        .ToHashSet();

    public static IReadOnlyList<PhysicalChord> ImplementedInterceptChords(
        HotkeyRouter hotkeys,
        Func<BuiltinAction, bool>? canExecute = null)
    {
        ArgumentNullException.ThrowIfNull(hotkeys);

        var result = new List<PhysicalChord>();
        var seen = new HashSet<PhysicalChord>();

        foreach (var chord in hotkeys.InterceptChords)
        {
            var winner = hotkeys.Handle(chord);
            if (winner is null)
            {
                continue;
            }

            if (ActionImplementations.TryGetValue(winner.Value, out var implemented) &&
                implemented &&
                (canExecute?.Invoke(winner.Value) ?? true) &&
                seen.Add(chord))
            {
                result.Add(chord);
            }
        }

        return result;
    }

    public static IReadOnlyList<KeymapDiagnostic> EffectiveWindowsChordDiagnostics(Keymap keymap) =>
        WindowsChordShadowing.Diagnostics(keymap);

    private readonly IReadOnlyDictionary<BuiltinAction, WindowCommandHandler> handlers;

    public WindowCommandRouter(
        IReadOnlyDictionary<BuiltinAction, WindowCommandHandler> handlers,
        Func<BuiltinAction, bool>? gate = null)
    {
        ArgumentNullException.ThrowIfNull(handlers);

        var copy = new Dictionary<BuiltinAction, WindowCommandHandler>(handlers.Count);
        foreach (var pair in handlers)
        {
            if (pair.Value is null)
            {
                throw new ArgumentException("Handlers cannot contain null values.", nameof(handlers));
            }

            copy[pair.Key] = pair.Value;
        }

        if (!copy.Keys.ToHashSet().SetEquals(ImplementedActions))
        {
            throw new ArgumentException("Handlers must contain exactly the implemented builtin actions.", nameof(handlers));
        }

        this.handlers = new ReadOnlyDictionary<BuiltinAction, WindowCommandHandler>(copy);
        this.gate = gate;
    }

    private readonly Func<BuiltinAction, bool>? gate;

    public WindowCommandState GetState(BuiltinAction action)
    {
        if (!ActionImplementations.TryGetValue(action, out var implemented) || !implemented)
        {
            return new WindowCommandState(Implemented: false, CanExecute: false);
        }

        var handler = handlers[action];
        return new WindowCommandState(
            Implemented: true,
            CanExecute: (gate?.Invoke(action) ?? true) && handler.CanExecute());
    }

    public bool CanExecute(BuiltinAction action)
    {
        return GetState(action).CanExecute;
    }

    public async Task<bool> ExecuteAsync(BuiltinAction action)
    {
        if (!CanExecute(action))
        {
            return false;
        }

        await handlers[action].ExecuteAsync().ConfigureAwait(false);
        return true;
    }

    public Task<bool> ExecuteChordAsync(HotkeyRouter hotkeys, PhysicalChord physical)
    {
        ArgumentNullException.ThrowIfNull(hotkeys);

        var action = hotkeys.Handle(physical);
        if (action is null)
        {
            return Task.FromResult(false);
        }

        return ExecuteAsync(action.Value);
    }
}
