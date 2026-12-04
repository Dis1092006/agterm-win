namespace AgTerm.Terminal.Keyboard;

/// <summary>
/// Layout Id to KLID. The Keyboard Layouts key lists every layout the system has, so its subkey count changes only when a layout
/// is installed on the machine: a miss rebuilds the map once when the count changed, and a missing id does not cost a scan at every call.
/// </summary>
internal sealed class LayoutIdCache(Func<int> subKeyCount, Func<IReadOnlyDictionary<string, string>> read)
{
    private readonly object gate = new();
    private IReadOnlyDictionary<string, string>? map;
    private int countAtBuild;

    public string? Find(string layoutId)
    {
        lock (gate)
        {
            if (map is null)
            {
                Rebuild();
            }
            if (map!.TryGetValue(layoutId, out var klid))
            {
                return klid;
            }
            if (subKeyCount() == countAtBuild)
            {
                return null;
            }
            Rebuild();
            return map.GetValueOrDefault(layoutId);
        }
    }

    private void Rebuild()
    {
        countAtBuild = subKeyCount();
        map = read();
    }
}
