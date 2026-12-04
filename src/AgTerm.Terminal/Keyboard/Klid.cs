namespace AgTerm.Terminal.Keyboard;

internal static class Klid
{
    private const uint VariantMarker = 0xF000;
    private const uint ImeMarker = 0xE000;

    /// <summary>On 64-bit Windows a handle is sign-extended; only the low 32 bits carry the layout.</summary>
    public static string FromHandle(nint hkl, Func<string, string?> layoutIdLookup) =>
        FromHkl(unchecked((uint)hkl), layoutIdLookup);

    /// <summary>layoutIdLookup maps a registry "Layout Id" (four hex digits) to the KLID that holds it, or null.</summary>
    public static string FromHkl(uint hkl, Func<string, string?> layoutIdLookup) =>
        Resolve(hkl, layoutIdLookup).Value;

    public static LayoutId Resolve(uint hkl, Func<string, string?> layoutIdLookup)
    {
        var high = hkl >> 16;
        return (high & 0xF000) switch
        {
            VariantMarker => layoutIdLookup((high & 0x0FFF).ToString("X4")) is { } klid
                ? new LayoutId(klid, true)
                : WholeHandle(hkl),
            ImeMarker => new LayoutId(hkl.ToString("X8"), true),
            _ => new LayoutId(high.ToString("X8"), true),
        };
    }

    /// <summary>An id no ordinary layout can have, so an unresolved variant never takes the place of the plain layout of its language; it is not a KLID and must not be saved.</summary>
    private static LayoutId WholeHandle(uint hkl) => new(hkl.ToString("X8"), false);
}
