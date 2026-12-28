using AgTerm.Core.Input;

namespace AgTerm.Xterm;

/// <summary>
/// One pane's typing journal and layout conversion. Everything that touches them runs under the pane's input gate,
/// so a journal change is ordered with the bytes that reach the pty.
/// </summary>
internal sealed class PaneLayoutConversion
{
    private readonly PaneInput _input;
    private readonly IKeyboardLayouts _layouts;
    private readonly Func<IReadOnlyList<string>?> _configuredPair;
    private readonly Func<string?> _lockedLayout;
    private readonly TypingJournal _journal = new();
    private readonly LayoutConversion _conversion;

    public PaneLayoutConversion(PaneInput input, IKeyboardLayouts layouts, Func<IReadOnlyList<string>?> configuredPair,
        Func<string?>? lockedLayout = null)
    {
        _input = input;
        _layouts = layouts;
        _configuredPair = configuredPair;
        _lockedLayout = lockedLayout ?? (() => null);
        _conversion = new LayoutConversion(_journal);
        input.TypedWritten += _journal.Data;
        input.ExternalWritten += _journal.Clear;
        input.WriteFailed += _journal.Clear;
    }

    public IReadOnlyList<KeyEntry> JournalEntries
    {
        get
        {
            KeyEntry[] entries = [];
            _input.Sequenced(() => entries = [.. _journal.Entries]);
            return entries;
        }
    }

    public void Attach(XtermTerminal terminal)
    {
        terminal.KeyTyped += KeyTyped;
        terminal.Pasted += Pasted;
        terminal.BufferChanged += BufferChanged;
        terminal.LayoutStepRequested += (step, line) => RunStep(step, line);
    }

    public void KeyTyped(string code, string key, bool shift, bool ctrl, bool alt, bool meta) =>
        _input.Sequenced(() => _journal.Keystroke(code, key, shift, ctrl, alt, meta));

    /// <summary>Clear also drops the pending key, so a key that produced no data cannot explain a pasted character.</summary>
    public void Pasted() => _input.Sequenced(_journal.Clear);

    /// <summary>A step runs on either screen, since Claude Code in fullscreen draws its prompt on the alternate one; the
    /// screen check keeps it out of vim's normal mode. Text typed on one screen never converts on the other.</summary>
    public void BufferChanged(bool alternate) => _input.Sequenced(_journal.Clear);

    public void ProcessExited() => _input.Sequenced(_journal.Clear);

    public AtomicWrite RunStep(LayoutStep step, LineSnapshot line)
    {
        LayoutStepResult? result = null;
        return _input.Atomic(
            () =>
            {
                result = _conversion.Step(step, line, _layouts.Installed(), _configuredPair(), _layouts.Active());
                return result?.ToPtyInput();
            },
            () => SwitchLayout(result!));
    }

    private void SwitchLayout(LayoutStepResult result)
    {
        // the lock would switch the layout straight back
        if (LayoutIsLocked()) return;

        if (result.ActivateLayoutId is { } id)
        {
            // true only says the request was handled: the next read shows whether the layout changed, and the
            // conversion confirms the switch only when that read is the layout it asked for
            if (_layouts.Activate(id) && _layouts.Active() is { } now)
            {
                _conversion.SwitchConfirmed(now);
            }
        }

        if (result.RestoreProfile is { } profile)
        {
            _layouts.ActivateProfile(profile);
        }
    }

    private bool LayoutIsLocked() => _lockedLayout() is { } id
        && _layouts.Installed().Any(layout => string.Equals(layout.Id, id, StringComparison.OrdinalIgnoreCase));
}
