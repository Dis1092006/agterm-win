using System.Runtime.Versioning;

namespace AgTerm.Terminal.Keyboard;

[SupportedOSPlatform("windows")]
internal static class InstalledLayouts
{
    /// <summary>Every input profile the system lists, in its order, IMEs and duplicates included: a restore must find the exact profile that was active.</summary>
    public static IReadOnlyList<LayoutHandle> All() =>
        LayoutList.Describe(ListHandles(), KeyboardRegistry.KlidOfLayoutId);

    /// <summary>The layouts the feature converts between: no IMEs, one per KLID, in the order the system gives them (the automatic pair choice depends on that order).</summary>
    public static IReadOnlyList<LayoutHandle> Selectable() =>
        LayoutList.Selectable(All());

    private static IEnumerable<nint> ListHandles()
    {
        var count = KeyboardNative.GetKeyboardLayoutList(0, null);
        var list = new IntPtr[count];
        var filled = KeyboardNative.GetKeyboardLayoutList(count, list);
        return list.Take(filled);
    }
}
