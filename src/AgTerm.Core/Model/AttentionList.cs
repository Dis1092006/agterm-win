namespace AgTerm.Core.Model;

/// <summary>What the attention list needs from one non-idle session, read under its window's lock.</summary>
public sealed record AttentionRow(
    Guid SessionId, string Label, string Workspace, string Detail, AgentIndicator Indicator, DateTimeOffset? ChangedAt);

/// <summary>One open window's rows.</summary>
public sealed record AttentionWindowRows(Guid WindowId, string WindowName, IReadOnlyList<AttentionRow> Rows);

public sealed record AttentionEntry(
    Guid WindowId, Guid SessionId, string Title, string Subtitle, AgentIndicator Indicator);

/// <summary>The attention list and the bell over every open window (upstream
/// WindowLibrary.attentionAcrossWindows).</summary>
public static class AttentionList
{
    /// <summary>One list in attention order; <paramref name="windows"/> come in library order, and an
    /// equal rank and stamp keeps it. The subtitle names the window only when several are open.</summary>
    public static IReadOnlyList<AttentionEntry> Across(IReadOnlyList<AttentionWindowRows> windows) =>
        InOrder(windows.SelectMany(window => window.Rows.Select(row => (Window: window, Row: row))),
                item => item.Row.Indicator.Status, item => item.Row.ChangedAt)
            .Select(item => new AttentionEntry(
                item.Window.WindowId,
                item.Row.SessionId,
                item.Row.Label,
                (windows.Count > 1 ? $"{item.Window.WindowName} · " : "") + $"{item.Row.Workspace} · {item.Row.Detail}",
                item.Row.Indicator))
            .ToArray();

    /// <summary>Attention rank ascending (blocked, active, completed), then the newest change first. A
    /// null stamp goes last within its rank.</summary>
    internal static IEnumerable<T> InOrder<T>(
        IEnumerable<T> items, Func<T, AgentStatus> status, Func<T, DateTimeOffset?> changedAt) =>
        items.OrderBy(item => status(item).AttentionRank())
            .ThenByDescending(item => changedAt(item) ?? DateTimeOffset.MinValue);
}