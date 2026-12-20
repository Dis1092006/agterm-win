using AgTerm.Core.Model;

namespace AgTerm.Core.Tests.Model;

/// <summary>
/// WebView2 writes a browser profile (cache, cookies, crash metrics) next to the exe unless it is
/// given a folder. Next to the exe is the publish directory, so a clean publish has to delete a
/// profile that the last run left behind, and some of its files stay memory-mapped after the app
/// exits. The profile belongs with the app's other per-user state instead.
/// </summary>
[Collection(StateDirectoryEnvironment.Collection)]
public class WebViewProfileDirectoryTests
{
    [Fact]
    public void ProfileSitsUnderTheStateDirectory()
    {
        var stateDir = Path.Combine(Path.GetTempPath(), "agterm-wv2-profile-test");

        Assert.Equal(Path.Combine(stateDir, "webview2"), WebViewProfile.DirectoryIn(stateDir));
    }

    [Fact]
    public void ProfileFollowsTheStateDirectoryOverride()
    {
        // AGTERM_STATE_DIR isolates every other stored file, so two instances pointed at different
        // state dirs must not share one browser profile either.
        var first = WebViewProfile.DirectoryIn(Path.Combine(Path.GetTempPath(), "agterm-a"));
        var second = WebViewProfile.DirectoryIn(Path.Combine(Path.GetTempPath(), "agterm-b"));

        Assert.NotEqual(first, second);
    }

    [Fact]
    public void ProfileIsNotNextToTheExecutable()
    {
        // the whole point: WebView2's own default is <exe>.WebView2 in the publish directory.
        var resolved = WebViewProfile.DirectoryIn(Path.Combine(Path.GetTempPath(), "agterm-state"));

        Assert.DoesNotContain(AppContext.BaseDirectory, resolved);
    }

    [Fact]
    public void ProfileFollowsTheStateDirectoryEnvironmentVariable()
    {
        var stateDir = Path.Combine(Path.GetTempPath(), "agterm-wv2-env-state");
        var previous = Environment.GetEnvironmentVariable("AGTERM_STATE_DIR");
        Environment.SetEnvironmentVariable("AGTERM_STATE_DIR", stateDir);
        try
        {
            Assert.Equal(Path.Combine(stateDir, "webview2"), WebViewProfile.Directory());
        }
        finally
        {
            Environment.SetEnvironmentVariable("AGTERM_STATE_DIR", previous);
        }
    }

    [Fact]
    public void ARelativeStateDirectoryResolvesAgainstTheWorkingDirectory()
    {
        // WebView2 resolves a relative user data folder against the exe; the settings file resolves
        // the same state dir against the working directory, so the profile has to as well.
        var previous = Environment.GetEnvironmentVariable("AGTERM_STATE_DIR");
        Environment.SetEnvironmentVariable("AGTERM_STATE_DIR", "agterm-wv2-relative-state");
        try
        {
            Assert.Equal(
                Path.Combine(Path.GetFullPath("agterm-wv2-relative-state"), "webview2"),
                WebViewProfile.Directory());
        }
        finally
        {
            Environment.SetEnvironmentVariable("AGTERM_STATE_DIR", previous);
        }
    }
}
