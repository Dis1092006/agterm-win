using System.Diagnostics;
using System.Text.Json;

namespace AgTerm.Xterm.Tests;

/// <summary>What NuGet restores for the app: the package names and versions in its assets file and the folder
/// they were restored into.</summary>
internal static class AppRestore
{
    private static readonly TimeSpan RestoreTimeout = TimeSpan.FromMinutes(5);
    private static readonly Lazy<RestoredApp> Restored = new(Restore);

    public static string RepoRoot { get; } = FindRepoRoot();

    /// <summary>Package name to version, for every library the app restores.</summary>
    public static IReadOnlyDictionary<string, string> Packages => Restored.Value.Packages;

    /// <summary>The folder of a restored package in the NuGet cache, as NuGet lays it out: lower-case name, then version.</summary>
    public static string PackageFolder(string name) =>
        Path.Combine(Restored.Value.PackagesRoot, name.ToLowerInvariant(), Packages[name].ToLowerInvariant());

    private sealed record RestoredApp(IReadOnlyDictionary<string, string> Packages, string PackagesRoot);

    private static RestoredApp Restore()
    {
        // this test project does not reference AgTerm.App, so the restore runs here: a fresh checkout has no
        // assets file, and one left by another branch would describe that branch
        var dotnet = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet";
        // a reused MSBuild node outlives the restore and holds the redirected output open, so reading it to
        // the end waited for the node's idle timeout, about 15 minutes
        var (exit, output) = Run(RepoRoot, dotnet, "restore", Path.Combine("src", "AgTerm.App", "AgTerm.App.csproj"), "-p:Platform=x64", "--disable-build-servers");
        Assert.True(exit == 0, output);

        var assets = Path.Combine(RepoRoot, "artifacts", "obj", "AgTerm.App", "project.assets.json");
        using var document = JsonDocument.Parse(File.ReadAllText(assets));
        var packages = document.RootElement.GetProperty("libraries").EnumerateObject()
            .Select(library => library.Name.Split('/'))
            .ToDictionary(parts => parts[0], parts => parts[1], StringComparer.OrdinalIgnoreCase);
        var packagesRoot = document.RootElement.GetProperty("project").GetProperty("restore").GetProperty("packagesPath").GetString()!;
        return new RestoredApp(packages, packagesRoot);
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
