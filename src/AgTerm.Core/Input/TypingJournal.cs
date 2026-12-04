namespace AgTerm.Core.Input;

/// <summary>
/// The keys the user typed into one pane, as far as the pty received them.
/// Not thread-safe: the pane calls it under its input gate.
/// </summary>
public sealed class TypingJournal
{
    public const int Cap = 1000;

    private const string DelData = "\u007f";
    private const string FocusInReport = "\u001b[I";
    private const string FocusOutReport = "\u001b[O";

    private readonly List<KeyEntry> items = [];
    private PendingKey? pending;

    public TypingJournal() => Entries = items.AsReadOnly();

    public IReadOnlyList<KeyEntry> Entries { get; }

    /// <summary>Raised by typing, Backspace and clearing; not by <see cref="ReplaceTail"/>.</summary>
    public event Action? Changed;

    /// <summary>A keydown the pane passed to xterm.</summary>
    public void Keystroke(string code, string key, bool shift, bool ctrl, bool alt, bool meta)
    {
        var plain = !ctrl && !alt && !meta;
        pending = new PendingKey(
            code,
            shift,
            Character: plain && key.Length == 1 ? key[0] : null,
            IsBackspace: plain && key == "Backspace");
    }

    /// <summary>A chunk written to the pty from the keyboard.</summary>
    public void Data(string data)
    {
        if (data is FocusInReport or FocusOutReport)
        {
            return;
        }

        var key = pending;
        pending = null;

        if (key is { Character: { } c } && data.Length == 1 && data[0] == c)
        {
            Append(new KeyEntry(key.Code, key.Shift, c));
        }
        else if (key is { IsBackspace: true } && data == DelData)
        {
            RemoveLast();
        }
        else
        {
            Clear();
        }
    }

    public void Clear()
    {
        pending = null;
        if (items.Count == 0)
        {
            return;
        }

        items.Clear();
        Changed?.Invoke();
    }

    /// <summary>Replaces the entries from index to the end; used by a conversion step.</summary>
    public void ReplaceTail(int index, IReadOnlyList<KeyEntry> entries)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(index, items.Count);

        // the caller may pass this journal's own Entries, which the removal below would empty
        var snapshot = entries.ToArray();
        items.RemoveRange(index, items.Count - index);
        items.AddRange(snapshot);
        DropOldestOverCap();
    }

    private void Append(KeyEntry entry)
    {
        items.Add(entry);
        DropOldestOverCap();
        Changed?.Invoke();
    }

    private void RemoveLast()
    {
        if (items.Count == 0)
        {
            return;
        }

        items.RemoveAt(items.Count - 1);
        Changed?.Invoke();
    }

    private void DropOldestOverCap()
    {
        if (items.Count > Cap)
        {
            items.RemoveRange(0, items.Count - Cap);
        }
    }

    private sealed record PendingKey(string Code, bool Shift, char? Character, bool IsBackspace);
}
