namespace AgTerm.Xterm.Tests;

// licenses\ holds copies of the license files of the Microsoft packages the zip redistributes. A package
// update can change its terms while the copy stays old, so the copies are compared with the packages the
// app restores today.
public sealed class RuntimeLicenseTests
{
    [Theory]
    [InlineData("Microsoft.WindowsAppSDK.WinUI", "license.txt", "windows-app-sdk-license.txt")]
    [InlineData("Microsoft.WindowsAppSDK.WinUI", "NOTICE.txt", "windows-app-sdk-winui-NOTICE.txt")]
    [InlineData("Microsoft.WindowsAppSDK.Base", "license.txt", "windows-app-sdk-license.txt")]
    [InlineData("Microsoft.WindowsAppSDK.Base", "NOTICE.txt", "windows-app-sdk-base-NOTICE.txt")]
    [InlineData("Microsoft.WindowsAppSDK.Foundation", "license.txt", "windows-app-sdk-license.txt")]
    [InlineData("Microsoft.WindowsAppSDK.InteractiveExperiences", "license.txt", "windows-app-sdk-license.txt")]
    [InlineData("Microsoft.Web.WebView2", "LICENSE.txt", "webview2-LICENSE.txt")]
    [InlineData("Microsoft.Web.WebView2", "NOTICE.txt", "webview2-NOTICE.txt")]
    public void Copied_licenses_match_the_restored_packages(string package, string packageFile, string copy)
    {
        var restored = File.ReadAllBytes(Path.Combine(AppRestore.PackageFolder(package), packageFile));
        var copied = File.ReadAllBytes(Path.Combine(AppRestore.RepoRoot, "licenses", copy));

        Assert.True(restored.AsSpan().SequenceEqual(copied),
            $"licenses/{copy} differs from {packageFile} of {package} {AppRestore.Packages[package]}");
    }
}
