using System.Runtime.Versioning;
using Microsoft.Win32;

namespace AgTerm.Terminal.Keyboard;

/// <summary>Reads HKLM Keyboard Layouts. A missing key or value is an absent answer, not an error.</summary>
[SupportedOSPlatform("windows")]
internal static class KeyboardRegistry
{
    private const string LayoutsKey = @"SYSTEM\CurrentControlSet\Control\Keyboard Layouts";

    private static readonly LayoutIdCache KlidByLayoutId = new(SubKeyCount, ReadKlidByLayoutId);

    public static string? KlidOfLayoutId(string layoutId) => KlidByLayoutId.Find(layoutId);

    public static string? Value(string klid, string name)
    {
        using var layout = Registry.LocalMachine.OpenSubKey($@"{LayoutsKey}\{klid}");
        return layout?.GetValue(name) as string;
    }

    private static int SubKeyCount()
    {
        using var layouts = Registry.LocalMachine.OpenSubKey(LayoutsKey);
        return layouts?.SubKeyCount ?? 0;
    }

    private static IReadOnlyDictionary<string, string> ReadKlidByLayoutId()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using var layouts = Registry.LocalMachine.OpenSubKey(LayoutsKey);
        foreach (var klid in layouts?.GetSubKeyNames() ?? [])
        {
            using var layout = layouts!.OpenSubKey(klid);
            if (layout?.GetValue("Layout Id") is string layoutId)
            {
                map.TryAdd(layoutId, klid.ToUpperInvariant());
            }
        }
        return map;
    }
}
