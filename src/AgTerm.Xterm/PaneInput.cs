namespace AgTerm.Xterm;

internal enum AtomicWrite { Nothing, Written, Failed }

/// <summary>The one ordered gate every write to a pane's pty goes through. Events are raised while the gate is held,
/// so a subscriber sees the journal changes in the same order the bytes reach the pty.</summary>
internal sealed class PaneInput
{
    private readonly Func<string, bool> _writeToPty;
    private readonly object _gate = new();

    public PaneInput(Func<string, bool> writeToPty)
    {
        _writeToPty = writeToPty;
    }

    /// <summary>One chunk xterm encoded from the keyboard.</summary>
    public void Typed(string data)
    {
        lock (_gate)
        {
            TypedWritten?.Invoke(data);
            Write(data);
        }
    }

    /// <summary>Text that does not come from the keyboard: session.type, initial input. Holds the gate for the whole text.
    /// The callback gets an Action&lt;string&gt;, the shape KeystrokeText.Write takes; the gate reads each piece's result itself.</summary>
    public void External(Action<Action<string>> writeAll)
    {
        lock (_gate)
        {
            ExternalWritten?.Invoke();
            var ptyGone = false;
            writeAll(piece =>
            {
                if (ptyGone) return;
                ptyGone = !Write(piece);
            });
        }
    }

    /// <summary>Runs compose under the gate. Null from compose: Nothing, no write and no event.
    /// Otherwise the text is written: Written when the pty took it, Failed when it did not.
    /// written runs under the same gate, right after a successful write and before any other write or Sequenced action.</summary>
    public AtomicWrite Atomic(Func<string?> compose, Action? written = null)
    {
        lock (_gate)
        {
            var text = compose();
            if (text is null) return AtomicWrite.Nothing;
            if (!Write(text)) return AtomicWrite.Failed;
            written?.Invoke();
            return AtomicWrite.Written;
        }
    }

    /// <summary>Runs an action under the gate, in order with the writes: a journal change that is not a write.</summary>
    public void Sequenced(Action action)
    {
        lock (_gate) action();
    }

    /// <summary>Raised under the gate, before the write.</summary>
    public event Action<string>? TypedWritten;

    /// <summary>Raised under the gate, once per External call, before its first write.</summary>
    public event Action? ExternalWritten;

    /// <summary>Raised under the gate when a write returned false; never for Nothing.</summary>
    public event Action? WriteFailed;

    private bool Write(string text)
    {
        if (_writeToPty(text)) return true;
        WriteFailed?.Invoke();
        return false;
    }
}
