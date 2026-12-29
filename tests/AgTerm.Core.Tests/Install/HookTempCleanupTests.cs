using AgTerm.Core.Install;

namespace AgTerm.Core.Tests.Install;

public sealed class HookTempCleanupTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 29, 12, 0, 0, DateTimeKind.Utc);
    private readonly string _temp = Directory.CreateTempSubdirectory("agterm-hook-temp-").FullName;

    public void Dispose() => Directory.Delete(_temp, recursive: true);

    private string Make(string name, TimeSpan age, string? file = "stderr.txt")
    {
        var path = Directory.CreateDirectory(Path.Join(_temp, name)).FullName;
        if (file is not null) File.WriteAllText(Path.Join(path, file), "");
        Directory.SetLastWriteTimeUtc(path, Now - age);
        return path;
    }

    [Theory]
    [InlineData("agterm-status-2821-16091-1", "stderr.txt")]
    [InlineData("agterm-resume-5-32724-20", "stderr.txt")]
    [InlineData("agterm-resume-5533-31028-1", null)]
    public void A_directory_an_ended_hook_left_is_removed(string name, string? file)
    {
        var left = Make(name, TimeSpan.FromHours(2), file);

        HookTempCleanup.Run(_temp, Now);

        Assert.False(Directory.Exists(left));
    }

    [Fact]
    public void A_directory_of_a_hook_that_may_still_run_stays()
    {
        var fresh = Make("agterm-status-1-2-1", TimeSpan.FromMinutes(5));

        HookTempCleanup.Run(_temp, Now);

        Assert.True(File.Exists(Path.Join(fresh, "stderr.txt")));
    }

    [Theory]
    [InlineData("agterm-status-sound-1-2-1", "stderr.txt")]
    [InlineData("agterm-status-1-2", "stderr.txt")]
    [InlineData("agterm-status-1-2-1", "notes.txt")]
    public void A_directory_no_hook_made_stays(string name, string file)
    {
        var other = Make(name, TimeSpan.FromDays(3), file);

        HookTempCleanup.Run(_temp, Now);

        Assert.True(File.Exists(Path.Join(other, file)));
    }

    [Fact]
    public void A_file_in_use_does_not_stop_the_rest()
    {
        var held = Make("agterm-status-1-1-1", TimeSpan.FromHours(2));
        var left = Make("agterm-status-2-2-1", TimeSpan.FromHours(2));
        using (new FileStream(Path.Join(held, "stderr.txt"), FileMode.Open, FileAccess.Read, FileShare.None))
            HookTempCleanup.Run(_temp, Now);

        Assert.True(Directory.Exists(held));
        Assert.False(Directory.Exists(left));
    }

    [Fact]
    public void A_missing_temp_directory_is_ignored() =>
        HookTempCleanup.Run(Path.Join(_temp, "missing"), Now);
}
