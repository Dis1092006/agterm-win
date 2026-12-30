using AgTerm.Core.Model;

namespace AgTerm.Core.Tests.Model;

public class CrashLogTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 30, 9, 45, 8, TimeSpan.FromHours(-6));

    [Fact]
    public void Each_error_is_appended_with_its_time_and_version()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;

        CrashLog.Write(dir, "0.2.36", "first message", new InvalidOperationException("first detail"), Now);
        CrashLog.Write(dir, "0.2.36", "second message", null, Now.AddMinutes(1));

        var text = File.ReadAllText(Path.Combine(dir, "crash.log"));
        Assert.Contains("2026-12-30T09:45:08", text, StringComparison.Ordinal);
        Assert.Contains("0.2.36", text, StringComparison.Ordinal);
        Assert.Contains("first message", text, StringComparison.Ordinal);
        Assert.Contains("first detail", text, StringComparison.Ordinal);
        Assert.Contains("second message", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_log_over_the_limit_starts_again()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var path = Path.Combine(dir, "crash.log");
        File.WriteAllText(path, new string('x', CrashLog.MaxBytes + 1));

        CrashLog.Write(dir, "0.2.36", "new message", null, Now);

        var text = File.ReadAllText(path);
        Assert.Contains("new message", text, StringComparison.Ordinal);
        Assert.DoesNotContain("xxx", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_directory_that_cannot_be_written_does_not_throw()
    {
        var file = Path.Combine(Directory.CreateTempSubdirectory().FullName, "file");
        File.WriteAllText(file, "");

        CrashLog.Write(Path.Combine(file, "sub"), "0.2.36", "message", null, Now);
    }
}
