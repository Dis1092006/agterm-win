using System.Runtime.Versioning;
using Microsoft.Win32;

namespace AgTerm.Terminal.Keyboard;

/// <summary>Reads HKLM Keyboard Layouts. A missing key or value is an absent answer, not an error.</summary>
[SupportedOSPlatform("windows")]
internal static class KeyboardRegistry
{
    private const string LayoutsKey = @"SYSTEM\CurrentControlSet\Control\Keyboard Layouts";

    public static string? KlidOfLayoutId(string layoutId)
    {
        using var layouts = Registry.LocalMachine.OpenSubKey(LayoutsKey);
        if (layouts is null)
        {
            return null;
        }
        foreach (var klid in layouts.GetSubKeyNames())
        {
            using var layout = layouts.OpenSubKey(klid);
            if (string.Equals(layout?.GetValue("Layout Id") as string, layoutId, StringComparison.OrdinalIgnoreCase))
            {
                return klid.ToUpperInvariant();
            }
        }
        return null;
    }

    public static string? Value(string klid, string name)
    {
        using var layout = Registry.LocalMachine.OpenSubKey($@"{LayoutsKey}\{klid}");
        return layout?.GetValue(name) as string;
    }
}
