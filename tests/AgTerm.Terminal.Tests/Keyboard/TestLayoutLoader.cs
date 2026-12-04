using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using AgTerm.Terminal.Keyboard;

namespace AgTerm.Terminal.Tests.Keyboard;

/// <summary>Makes a layout available to the process and unloads only what it loaded itself, also when the test throws.</summary>
[SupportedOSPlatform("windows")]
public sealed class TestLayoutLoader : IDisposable
{
    public const string Russian = "00000419";
    public const string UsInternational = "00020409";
    private const uint KlfNoTellShell = 0x80;
    private readonly nint _loaded;

    private TestLayoutLoader(nint loaded) => _loaded = loaded;

    public bool LoadedByThisHelper => _loaded != 0;

    /// <summary>Skips the calling test when the layout is neither installed nor loadable here.</summary>
    public static TestLayoutLoader Require(string klid)
    {
        if (InstalledLayouts.Handles().Any(h => string.Equals(h.Klid, klid, StringComparison.OrdinalIgnoreCase)))
        {
            return new TestLayoutLoader(0);
        }
        var hkl = LoadKeyboardLayoutW(klid, KlfNoTellShell);
        SkipTestException.If(hkl == 0, $"Keyboard layout {klid} is not installed and cannot be loaded here.");
        return new TestLayoutLoader(hkl);
    }

    public void Dispose()
    {
        if (_loaded != 0)
        {
            UnloadKeyboardLayout(_loaded);
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint LoadKeyboardLayoutW(string klid, uint flags);

    [DllImport("user32.dll")]
    private static extern bool UnloadKeyboardLayout(nint hkl);
}
