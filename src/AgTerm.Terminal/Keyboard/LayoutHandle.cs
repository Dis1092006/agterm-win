namespace AgTerm.Terminal.Keyboard;

/// <summary>IsKlid is false for an id made from the handle itself because the registry has no KLID for it: such an id is used inside the process and never offered for saving.</summary>
internal readonly record struct LayoutHandle(nint Hkl, string Klid, bool IsKlid = true)
{
    /// <summary>The exact input profile: the handle's low 32 bits as eight hex digits.</summary>
    public string Profile => ProfileOf(Hkl);

    public static string ProfileOf(nint hkl) => unchecked((uint)hkl).ToString("X8");
}
