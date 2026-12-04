using System.Runtime.Versioning;

namespace AgTerm.Terminal.Keyboard;

[SupportedOSPlatform("windows")]
internal static class InstalledLayouts
{
    /// <summary>The handles in the order the system gives them, one per KLID: the automatic pair choice depends on that order.</summary>
    public static IReadOnlyList<(nint Hkl, string Klid)> Handles() =>
        LayoutList.FirstPerKlid(ListHandles().Select(hkl => (hkl, Klid.FromHandle(hkl, KeyboardRegistry.KlidOfLayoutId))));

    private static IEnumerable<nint> ListHandles()
    {
        var count = KeyboardNative.GetKeyboardLayoutList(0, null);
        var list = new IntPtr[count];
        var filled = KeyboardNative.GetKeyboardLayoutList(count, list);
        return list.Take(filled);
    }
}
