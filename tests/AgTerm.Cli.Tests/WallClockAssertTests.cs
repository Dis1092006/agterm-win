using System.Text.RegularExpressions;

namespace AgTerm.Cli.Tests;

/// <summary>
/// A bound on wall-clock time in an assert passes on an idle machine and fails on a loaded CI runner. A test
/// waits for the signal that proves the behavior instead. The allowlist holds the tests whose subject is the
/// time itself, each with the reason.
/// </summary>
public sealed partial class WallClockAssertTests
{
    private static readonly string[] SkippedFolders = ["bin", "obj", "TestResults"];

    private const string OwnSamples = "tests/AgTerm.Cli.Tests/WallClockAssertTests.cs";

    private static readonly (string File, string Line, string Why)[] Allowed =
    [
        ("tests/AgTerm.Terminal.Tests/StderrCapturingProcessTests.cs",
            "Assert.True(watch.Elapsed < TimeSpan.FromSeconds(3), $\"took {watch.Elapsed}\");",
            "the exit must not wait for a 5 s background descendant; 3 s leaves room on a loaded runner"),
        ("tests/AgTerm.Xterm.Tests/XtermPageLinkLiveTests.cs",
            "Assert.InRange(json.RootElement.GetProperty(\"ms\").GetDouble(), 0, 300);",
            "link matching in linear time; a quadratic matcher takes seconds on these lines"),
        ("tests/AgTerm.Xterm.Tests/XtermPageLinkLiveTests.cs",
            "Assert.True(timer.Elapsed < TimeSpan.FromSeconds(2), string.Join(\"; \", times));",
            "ten busy shells must not delay a link click; the failure message lists each step's time"),
    ];

    [Theory]
    [InlineData("Assert.True(watch.Elapsed < TimeSpan.FromSeconds(3));")]
    [InlineData("Assert.InRange(json.RootElement.GetProperty(\"ms\").GetDouble(), 0, 300);")]
    [InlineData("Assert.True(sw.ElapsedMilliseconds < 500);")]
    [InlineData("Assert.InRange(timer.Elapsed.TotalSeconds, 0, 2);")]
    public void An_assert_on_elapsed_time_is_flagged(string line) => Assert.True(ReadsWallClock(line));

    [Theory]
    [InlineData("while (deadline.Elapsed < Budget)")]
    [InlineData("if (elapsed.Elapsed >= budget) break;")]
    [InlineData("Assert.Equal(2.5, rows[1].ElapsedSeconds);")]
    [InlineData("Assert.InRange(split.Ratio, 0.49, 0.51);")]
    [InlineData("Assert.True(pane.IsReady, $\"ready after {watch.Elapsed}\");")]
    public void A_loop_budget_or_a_data_field_is_not_flagged(string line) => Assert.False(ReadsWallClock(line));

    [Fact]
    public void Tests_bound_wall_clock_time_only_where_the_time_is_the_subject()
    {
        var repo = SkillTextTests.FindRepoRoot();
        var found = Files(Path.Combine(repo, "tests"))
            .SelectMany(file => File.ReadLines(file).Select((text, index) => (file, text: text.Trim(), line: index + 1)))
            .Where(hit => ReadsWallClock(hit.text))
            .Select(hit => (file: Path.GetRelativePath(repo, hit.file).Replace('\\', '/'), hit.text, hit.line))
            .Where(hit => hit.file != OwnSamples)
            .Where(hit => !Allowed.Any(allowed => allowed.File == hit.file && allowed.Line == hit.text))
            .Select(hit => $"{hit.file}:{hit.line}: {hit.text}")
            .ToList();

        Assert.True(found.Count == 0,
            "wait for the signal that proves the behavior instead of bounding the elapsed time:" +
            Environment.NewLine + string.Join(Environment.NewLine, found));
    }

    // an interpolated string is the failure message: elapsed time there only reports, it decides nothing
    private static bool ReadsWallClock(string line) =>
        line.Contains("Assert.", StringComparison.Ordinal) && WallClock().IsMatch(InterpolatedString().Replace(line, ""));

    [GeneratedRegex(@"\$@?""(?:[^""\\]|\\.)*""")]
    private static partial Regex InterpolatedString();

    [GeneratedRegex(@"\bElapsed(Milliseconds|Ticks)?\b|""ms""|performance\.now")]
    private static partial Regex WallClock();

    private static IEnumerable<string> Files(string directory)
    {
        foreach (var file in Directory.EnumerateFiles(directory, "*.cs")) yield return file;
        foreach (var child in Directory.EnumerateDirectories(directory))
        {
            if (SkippedFolders.Contains(Path.GetFileName(child), StringComparer.OrdinalIgnoreCase)) continue;
            foreach (var file in Files(child)) yield return file;
        }
    }
}
