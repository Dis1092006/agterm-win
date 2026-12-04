namespace AgTerm.Terminal.Keyboard;

internal static class InputMethods
{
    private const uint LegacyImeMarker = 0xE000;
    private const uint PrimaryLanguageMask = 0x3FF;
    private static readonly uint[] ImePrimaryLanguages = [0x04, 0x11, 0x12];

    /// <summary>
    /// ImmIsIME is not used: on Windows 10 and 11 it answers true for the US and Russian layouts too, so it cannot tell an IME.
    /// A TSF IME has an ordinary handle (0x04110411), which is why the language of the handle decides.
    /// </summary>
    public static bool IsIme(uint hkl) =>
        (hkl >> 16 & 0xF000) == LegacyImeMarker
        || ImePrimaryLanguages.Contains((hkl & 0xFFFF) & PrimaryLanguageMask);

    public static bool IsImeHandle(nint hkl) => IsIme(unchecked((uint)hkl));
}
