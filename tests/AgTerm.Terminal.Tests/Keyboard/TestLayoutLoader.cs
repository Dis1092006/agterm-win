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

    /// <summary>Skips the calling test when the layout is neither installed nor loaded by this call.</summary>
    public static TestLayoutLoader Require(string klid)
    {
        var before = InstalledLayouts.All();
        if (before.Any(h => string.Equals(h.Klid, klid, StringComparison.OrdinalIgnoreCase)))
        {
            return new TestLayoutLoader(0);
        }
        var returned = LoadKeyboardLayoutW(klid, KlfNoTellShell);
        var ours = IsLoadedByHelper(klid, returned, before.Select(h => h.Hkl).ToList(), KlidOfHandle);
        SkipTestException.If(!ours, $"Keyboard layout {klid} is not installed and was not loaded here.");
        return new TestLayoutLoader(returned);
    }

    /// <summary>LoadKeyboardLayout may hand back the system default layout when the requested one is unavailable; unloading that would remove a layout the user has.</summary>
    internal static bool IsLoadedByHelper(string requestedKlid, nint returned, IReadOnlyCollection<nint> before, Func<nint, string> klidOf) =>
        returned != 0
        && !before.Contains(returned)
        && string.Equals(klidOf(returned), requestedKlid, StringComparison.OrdinalIgnoreCase);

    public void Dispose()
    {
        if (_loaded != 0 && !UnloadKeyboardLayout(_loaded))
        {
            throw new InvalidOperationException(
                $"UnloadKeyboardLayout failed for handle 0x{unchecked((uint)_loaded):X8}; the layout stays loaded for the whole Windows session.");
        }
    }

    private static string KlidOfHandle(nint hkl) => Klid.FromHandle(hkl, KeyboardRegistry.KlidOfLayoutId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint LoadKeyboardLayoutW(string klid, uint flags);

    [DllImport("user32.dll")]
    private static extern bool UnloadKeyboardLayout(nint hkl);
}
