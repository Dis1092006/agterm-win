using AgTerm.Core.Model;

namespace AgTerm.Xterm;

/// <summary>The attention state of every open window at one moment. <paramref name="Indicators"/> has
/// every session, so a row that turned idle can update. <paramref name="Selectable"/> has the sessions a
/// pick may go to: their window is not under terminal zoom, the dashboard, a pick or a question.</summary>
public sealed record AttentionSnapshot(
    IReadOnlyList<AttentionEntry> Entries,
    IReadOnlyDictionary<Guid, AgentIndicator> Indicators,
    IReadOnlySet<Guid> Selectable)
{
    public static AttentionSnapshot Empty { get; } =
        new([], new Dictionary<Guid, AgentIndicator>(), new HashSet<Guid>());

    public TitleBarAttention Bell =>
        Entries.Count == 0 ? TitleBarAttention.None
        : Entries.Any(entry => entry.Indicator.Status == AgentStatus.Blocked) ? TitleBarAttention.Blocked
        : TitleBarAttention.Attention;
}

/// <summary>Keeps one window's bell and open attention palette on the state of all windows. It reads
/// once at the start and again after each change. Changes that arrive during a read share the next one,
/// and the reads never overlap, so the last snapshot posted is the newest.</summary>
public sealed class AttentionFeed : IDisposable
{
    private readonly object _gate = new();
    private readonly LiveApplicationHost _host;
    private readonly Action<Action> _post;
    private readonly Action<AttentionSnapshot> _apply;
    private bool _reading;
    private bool _changed;
    private bool _disposed;

    /// <summary><paramref name="post"/> runs an action on the UI thread.</summary>
    public AttentionFeed(LiveApplicationHost host, Action<Action> post, Action<AttentionSnapshot> apply)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(post);
        ArgumentNullException.ThrowIfNull(apply);
        _host = host;
        _post = post;
        _apply = apply;
        host.AttentionChanged += Refresh;
        Refresh();
    }

    public void Dispose()
    {
        lock (_gate) _disposed = true;
        _host.AttentionChanged -= Refresh;
    }

    // raised under a window's lock, so it only starts the read
    private void Refresh()
    {
        lock (_gate)
        {
            _changed = true;
            if (_reading || _disposed) return;
            _reading = true;
        }
        _ = Task.Run(ReadAsync);
    }

    private async Task ReadAsync()
    {
        while (true)
        {
            lock (_gate)
            {
                if (_disposed || !_changed)
                {
                    _reading = false;
                    return;
                }
                _changed = false;
            }
            var snapshot = await _host.ReadAttentionAsync().ConfigureAwait(false);
            _post(() =>
            {
                lock (_gate)
                    if (_disposed) return;
                _apply(snapshot);
            });
        }
    }
}