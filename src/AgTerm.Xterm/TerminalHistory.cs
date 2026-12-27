using System.Text;

namespace AgTerm.Xterm;

/// <summary>
/// The latest output of a pane, kept on the host side so that a new terminal page can show it after
/// the old page is gone. Over its capacity it drops the oldest output, but never cuts inside a
/// control sequence or a character, and it remembers the terminal modes the dropped output had set:
/// a program sets bracketed paste or its keyboard protocol once, at its start.
/// </summary>
internal sealed class TerminalHistory(int capacity = TerminalHistory.DefaultCapacity)
{
    /// <summary>A screen of a full-screen agent is tens of kilobytes; this keeps the screen and some
    /// scrollback at about 20 MB for 40 panes.</summary>
    public const int DefaultCapacity = 512 * 1024;

    private readonly Lock _gate = new();
    private readonly Queue<byte[]> _chunks = new();
    private readonly TerminalModeTracker _dropped = new();
    private readonly TerminalModeTracker _latest = new();
    private int _headOffset;
    private int _length;
    private bool _trimmed;

    /// <summary>Whether output was dropped, so a replay may miss parts painted long ago.</summary>
    public bool IsTrimmed
    {
        get { lock (_gate) return _trimmed; }
    }

    public bool ShowsAlternateScreen
    {
        get { lock (_gate) return _latest.AlternateScreen; }
    }

    public void Append(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty) return;
        lock (_gate)
        {
            _latest.Feed(bytes);
            _chunks.Enqueue(bytes.ToArray());
            _length += bytes.Length;
            DropOldest();
        }
    }

    /// <summary>The modes of the dropped output, then the kept output.</summary>
    public byte[] Replay()
    {
        lock (_gate)
        {
            var prologue = Encoding.ASCII.GetBytes(_dropped.Prologue());
            var replay = new byte[prologue.Length + _length];
            prologue.CopyTo(replay, 0);
            var position = prologue.Length;
            var offset = _headOffset;
            foreach (var chunk in _chunks)
            {
                chunk.AsSpan(offset).CopyTo(replay.AsSpan(position));
                position += chunk.Length - offset;
                offset = 0;
            }
            return replay;
        }
    }

    private void DropOldest()
    {
        if (_length > capacity) _trimmed = true;
        // below the capacity too: a sequence can be dropped up to the end of one chunk and end in the next
        if (!_trimmed) return;
        while (_length > 0 && (_length > capacity || !StartsCleanly()))
        {
            var head = _chunks.Peek();
            _dropped.Feed(head.AsSpan(_headOffset, 1));
            _headOffset++;
            _length--;
            if (_headOffset < head.Length) continue;
            _chunks.Dequeue();
            _headOffset = 0;
        }
    }

    private bool StartsCleanly() => _dropped.BetweenSequences && !IsUtf8Continuation(_chunks.Peek()[_headOffset]);

    private static bool IsUtf8Continuation(byte value) => (value & 0xC0) == 0x80;
}
