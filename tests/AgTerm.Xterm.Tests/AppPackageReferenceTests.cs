using System.Diagnostics;
using System.Text.Json;

namespace AgTerm.Xterm.Tests;

// The Microsoft.WindowsAppSDK metapackage also brings Windows ML, Windows AI, Widgets and, since 2.x, Search. A
// self-contained publish copies their files beside the exe (onnxruntime.dll, DirectML.dll and others,
// over 40 MB), the app calls none of them, and each one ships under its own license terms. The check
// reads what NuGet restored for the app, for every runtime, so a reference that comes back directly or
// through another package fails here.
public sealed class AppPackageReferenceTests
{
    private static readonly TimeSpan RestoreTimeout = TimeSpan.FromMinutes(5);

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
        var packages = RestoredAppPackages();

        Assert.Contains("Microsoft.WindowsAppSDK.WinUI", packages);
        Assert.Empty(packages.Intersect(ExcludedPackages, StringComparer.OrdinalIgnoreCase));
    }

    private static HashSet<string> RestoredAppPackages()
    {
        // this test project does not reference AgTerm.App, so the restore runs here: a fresh checkout has no
        // assets file, and one left by another branch would describe that branch
        var root = FindRepoRoot();
        var dotnet = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet";
        var (exit, output) = Run(root, dotnet, "restore", Path.Combine("src", "AgTerm.App", "AgTerm.App.csproj"), "-p:Platform=x64");
        Assert.True(exit == 0, output);

        var assets = Path.Combine(root, "artifacts", "obj", "AgTerm.App", "project.assets.json");
        using var document = JsonDocument.Parse(File.ReadAllText(assets));
        return document.RootElement.GetProperty("libraries").EnumerateObject()
            .Select(library => library.Name.Split('/')[0])
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private static (int Exit, string Output) Run(string directory, string program, params string[] args)
    {
        var info = new ProcessStartInfo(program)
        {
            WorkingDirectory = directory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        using var process = Process.Start(info)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(RestoreTimeout))
        {
            process.Kill(entireProcessTree: true);
            Assert.Fail($"{program} {string.Join(' ', args)} did not exit in {RestoreTimeout.TotalSeconds} s");
        }
        return (process.ExitCode, stdout.Result + stderr.Result);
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
