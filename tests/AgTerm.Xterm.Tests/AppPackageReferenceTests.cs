namespace AgTerm.Xterm.Tests;

// The Microsoft.WindowsAppSDK metapackage also brings Windows ML, Windows AI and Widgets. A
// self-contained publish copies their files beside the exe (onnxruntime.dll, DirectML.dll and others,
// over 40 MB), the app calls none of them, and each one ships under its own license terms.
public sealed class AppPackageReferenceTests
{
    [Fact]
    public void The_app_references_the_winui_component_and_not_the_windows_app_sdk_metapackage()
    {
        var project = File.ReadAllText(Path.Combine(FindRepoRoot(), "src", "AgTerm.App", "AgTerm.App.csproj"));

        Assert.Contains("<PackageReference Include=\"Microsoft.WindowsAppSDK.WinUI\"", project, StringComparison.Ordinal);
        Assert.DoesNotContain("<PackageReference Include=\"Microsoft.WindowsAppSDK\"", project, StringComparison.Ordinal);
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
