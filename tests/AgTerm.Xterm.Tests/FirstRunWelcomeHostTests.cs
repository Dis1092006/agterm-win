using AgTerm.Core.Model;

namespace AgTerm.Xterm.Tests;

// Upstream 4ca62a38 (#353): the first launch on a state directory shows the welcome once.
public sealed class FirstRunWelcomeHostTests : IDisposable
{
    private readonly string _stateDir = Directory.CreateTempSubdirectory("agterm-welcome-host-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_stateDir, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private LiveApplicationHost Launch() => new(new() { StateDir = _stateDir, HomeDirectory = _stateDir });

    [Fact]
    public async Task The_first_launch_claims_the_welcome_once_and_saves_the_flag()
    {
        using (var first = Launch())
        {
            Assert.True(await first.ClaimWelcomeAsync());
            Assert.True(new SettingsStore(_stateDir).Load().WelcomeShown);
            Assert.False(await first.ClaimWelcomeAsync());
        }

        using var second = Launch();
        Assert.False(await second.ClaimWelcomeAsync());
    }

    [Fact]
    public async Task A_first_launch_that_ended_before_the_welcome_does_not_owe_it_to_the_next_one()
    {
        using (Launch()) { }

        using var second = Launch();
        Assert.False(await second.ClaimWelcomeAsync());
    }

    [Fact]
    public async Task A_state_directory_of_an_earlier_version_gets_no_welcome_and_no_flag()
    {
        new SettingsStore(_stateDir).Save(new AppSettings { FontSize = 14 });

        using var host = Launch();
        Assert.False(await host.ClaimWelcomeAsync());
        Assert.Null(new SettingsStore(_stateDir).Load().WelcomeShown);
    }

    [Fact]
    public async Task A_flag_that_cannot_be_saved_still_shows_the_welcome()
    {
        using var host = Launch();
        Directory.CreateDirectory(Path.Join(_stateDir, "settings.json"));

        Assert.True(await host.ClaimWelcomeAsync());
        Assert.False(await host.ClaimWelcomeAsync());
    }
}
