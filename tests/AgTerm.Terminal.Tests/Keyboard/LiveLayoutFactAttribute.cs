using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using AgTerm.Terminal.Keyboard;

namespace AgTerm.Terminal.Tests.Keyboard;

/// <summary>A fact that runs only where the Russian layout is installed or can be loaded; otherwise it is reported as skipped.</summary>
[SupportedOSPlatform("windows")]
public sealed class LiveLayoutFactAttribute : FactAttribute
{
    public LiveLayoutFactAttribute()
    {
        using var layout = TestLayoutLoader.TryLoad(TestLayoutLoader.Russian);
        if (layout is null)
        {
            Skip = "Russian keyboard layout (00000419) is not installed and cannot be loaded here.";
        }
    }
}

/// <summary>Makes a layout available to the process and unloads only what it loaded itself.</summary>
[SupportedOSPlatform("windows")]
public sealed class TestLayoutLoader : IDisposable
{
    public const string Russian = "00000419";
    private const uint KlfNoTellShell = 0x80;
    private readonly nint _loaded;

    private TestLayoutLoader(nint loaded) => _loaded = loaded;

    public static TestLayoutLoader? TryLoad(string klid)
    {
        if (IsInstalled(klid))
        {
            return new TestLayoutLoader(0);
        }
        var hkl = LoadKeyboardLayoutW(klid, KlfNoTellShell);
        return hkl == 0 ? null : new TestLayoutLoader(hkl);
    }

    public void Dispose()
    {
        if (_loaded != 0)
        {
            UnloadKeyboardLayout(_loaded);
        }
    }

    private static bool IsInstalled(string klid) =>
        InstalledLayouts.Handles().Any(h => string.Equals(h.Klid, klid, StringComparison.OrdinalIgnoreCase));

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint LoadKeyboardLayoutW(string klid, uint flags);

    [DllImport("user32.dll")]
    private static extern bool UnloadKeyboardLayout(nint hkl);
}
