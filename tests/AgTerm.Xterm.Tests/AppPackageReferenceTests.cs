namespace AgTerm.Xterm.Tests;

// The Microsoft.WindowsAppSDK metapackage also brings Windows ML, Windows AI, Widgets and, since 2.x, Search. A
// self-contained publish copies their files beside the exe (onnxruntime.dll, DirectML.dll and others,
// over 40 MB), the app calls none of them, and each one ships under its own license terms. The check
// reads what NuGet restored for the app, for every runtime, so a reference that comes back directly or
// through another package fails here.
public sealed class AppPackageReferenceTests
{
    private static readonly string[] ExcludedPackages =
    [
        "Microsoft.WindowsAppSDK",
        "Microsoft.WindowsAppSDK.ML",
        "Microsoft.WindowsAppSDK.AI",
        "Microsoft.WindowsAppSDK.Widgets",
        "Microsoft.WindowsAppSDK.Search",
    ];

    [Fact]
    public void The_app_restores_winui_without_windows_ml_ai_or_widgets()
    {
        var packages = AppRestore.Packages.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);

        Assert.Contains("Microsoft.WindowsAppSDK.WinUI", packages);
        Assert.Empty(packages.Intersect(ExcludedPackages, StringComparer.OrdinalIgnoreCase));
    }
}
