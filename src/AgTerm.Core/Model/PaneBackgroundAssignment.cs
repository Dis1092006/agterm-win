namespace AgTerm.Core.Model;

/// <summary>
/// The background every session pane draws: pane token to that pane's effective background (its own
/// override, else the session default). Only the
/// main, split and scratch panes are listed, as upstream: an overlay and the quick terminal have no
/// session background. A pane without a background is not listed. Compared by value, because the
/// window skips a selection snapshot equal to the last one.
/// </summary>
public sealed class PaneBackgroundTable : IEquatable<PaneBackgroundTable>
{
    public static PaneBackgroundTable Empty { get; } =
        new(new Dictionary<string, BackgroundWatermark>(StringComparer.Ordinal));

    public PaneBackgroundTable(IReadOnlyDictionary<string, BackgroundWatermark> panes)
    {
        ArgumentNullException.ThrowIfNull(panes);
        Panes = panes;
    }

    public IReadOnlyDictionary<string, BackgroundWatermark> Panes { get; }

    public bool Equals(PaneBackgroundTable? other) =>
        other is not null
        && Panes.Count == other.Panes.Count
        && Panes.All(pane => other.Panes.TryGetValue(pane.Key, out var spec) && spec == pane.Value);

    public override bool Equals(object? obj) => Equals(obj as PaneBackgroundTable);

    public override int GetHashCode() => Panes.Count;
}

public static class PaneBackgroundAssignment
{
    public static PaneBackgroundTable For(AppStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        var panes = new Dictionary<string, BackgroundWatermark>(StringComparer.Ordinal);
        foreach (var session in store.Workspaces.SelectMany(workspace => workspace.Sessions))
        {
            foreach (var (surface, pane) in new[]
            {
                (session.Surface, StatusPane.Left),
                (session.SplitSurface, StatusPane.Right),
                (session.ScratchSurface, StatusPane.Scratch),
            })
            {
                if (surface?.PaneToken is { Length: > 0 } token && session.EffectiveBackground(pane) is { } spec)
                    panes[token] = spec;
            }
        }

        return new PaneBackgroundTable(panes);
    }
}
