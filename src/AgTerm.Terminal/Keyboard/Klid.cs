namespace AgTerm.Terminal.Keyboard;

internal static class Klid
{
    private const uint VariantMarker = 0xF000;

    /// <summary>On 64-bit Windows a handle is sign-extended; only the low 32 bits carry the layout.</summary>
    public static string FromHandle(nint hkl, Func<string, string?> layoutIdLookup) =>
        FromHkl(unchecked((uint)hkl), layoutIdLookup);

    /// <summary>layoutIdLookup maps a registry "Layout Id" (four hex digits) to the KLID that holds it, or null.</summary>
    public static string FromHkl(uint hkl, Func<string, string?> layoutIdLookup)
    {
        var high = hkl >> 16;
        if ((high & 0xF000) != VariantMarker)
        {
            return Ordinary(high);
        }
        var layoutId = (high & 0x0FFF).ToString("X4");
        return layoutIdLookup(layoutId) ?? Ordinary(hkl & 0xFFFF);
    }

    private static string Ordinary(uint layout) => layout.ToString("X8");
}
