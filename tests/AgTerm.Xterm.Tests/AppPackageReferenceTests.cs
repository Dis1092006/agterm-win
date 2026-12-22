using System.Text.Json;

namespace AgTerm.Xterm.Tests;

// The Microsoft.WindowsAppSDK metapackage also brings Windows ML, Windows AI and Widgets. A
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
    ];

    [Fact]
    public void The_app_restores_winui_without_windows_ml_ai_or_widgets()
    {
        var packages = RestoredAppPackages();

        Assert.Contains("Microsoft.WindowsAppSDK.WinUI", packages);
        Assert.Empty(packages.Intersect(ExcludedPackages, StringComparer.OrdinalIgnoreCase));
    }

    private static HashSet<string> RestoredAppPackages()
    {
        // the solution build restores AgTerm.App, and CI builds it before the tests run
        var assets = Path.Combine(FindRepoRoot(), "artifacts", "obj", "AgTerm.App", "project.assets.json");
        Assert.True(File.Exists(assets), $"{assets} is missing: build AgTerm.slnx or src/AgTerm.App first");

        using var document = JsonDocument.Parse(File.ReadAllText(assets));
        return document.RootElement.GetProperty("libraries").EnumerateObject()
            .Select(library => library.Name.Split('/')[0])
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private static string FindRepoRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "AgTerm.slnx")))
                return directory.FullName;
        }
        throw new InvalidOperationException("Repository root not found");
    }
}
