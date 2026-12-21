using AgTerm.Core.Model;

namespace AgTerm.Xterm;

/// <summary>
/// Keeps the page's pane backgrounds in step with the store. It remembers what the page already
/// draws, so every table sends only the panes whose background changed; null removes one.
/// Confined to the window's UI thread.
/// </summary>
public sealed class PaneBackgroundAssigner
{
    private readonly Dictionary<string, BackgroundWatermark> _sent = new(StringComparer.Ordinal);
    private PaneBackgroundTable _table = PaneBackgroundTable.Empty;

    public IReadOnlyDictionary<string, BackgroundWatermark?> Update(PaneBackgroundTable table)
    {
        ArgumentNullException.ThrowIfNull(table);
        _table = table;
        var changes = new Dictionary<string, BackgroundWatermark?>(StringComparer.Ordinal);
        foreach (var token in _sent.Keys.Where(token => !table.Panes.ContainsKey(token)).ToList())
        {
            changes[token] = null;
            _sent.Remove(token);
        }

        foreach (var (token, spec) in table.Panes)
            Send(token, spec, changes);
        return changes;
    }

    /// <summary>A pane the page just opened draws no background. A table that arrived before it
    /// went to a page that ignored the unknown pane, so the pane gets its background now.</summary>
    public IReadOnlyDictionary<string, BackgroundWatermark?> Opened(string paneToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(paneToken);
        _sent.Remove(paneToken);
        var changes = new Dictionary<string, BackgroundWatermark?>(StringComparer.Ordinal);
        if (_table.Panes.TryGetValue(paneToken, out var spec))
            Send(paneToken, spec, changes);
        return changes;
    }

    public void Closed(string paneToken) => _sent.Remove(paneToken);

    /// <summary>The page was reloaded and draws nothing.</summary>
    public void Reset()
    {
        _sent.Clear();
        _table = PaneBackgroundTable.Empty;
    }

    private void Send(string token, BackgroundWatermark spec, Dictionary<string, BackgroundWatermark?> changes)
    {
        if (_sent.TryGetValue(token, out var sent) && sent == spec)
            return;
        changes[token] = spec;
        _sent[token] = spec;
    }
}
