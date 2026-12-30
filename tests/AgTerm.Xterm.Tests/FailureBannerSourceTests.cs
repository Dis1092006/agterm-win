namespace AgTerm.Xterm.Tests;

// MainWindow is a WinUI type the test project does not compile, so these tests pin in its source that
// a terminal which starts after its failure closes the banner (FailureNoticeGate decides when).
public sealed class FailureBannerSourceTests
{
    [Fact]
    public void A_started_terminal_tells_the_gate_and_closes_the_banner_when_the_gate_says_so()
    {
        var source = Source("MainWindow.xaml.cs");
        var realized = Between(source, "host.SurfaceRealized += (request, surface) =>", "host.PaneFocusRequested +=");
        var started = Between(source, "private void CloseFailureBannerOnStart(LiveTerminalKey terminal)", "\n    }");
        var show = Between(source, "private void ShowRemainingFailure(LiveFailureNotice? remaining)", "\n    }");

        Assert.Contains("DispatcherQueue.TryEnqueue(() => CloseFailureBannerOnStart(new LiveTerminalKey(sessionId, request.Kind)))",
            realized, StringComparison.Ordinal);
        Assert.Contains("if (_failureNotices.Started(terminal, out var remaining))", started, StringComparison.Ordinal);
        Assert.Contains("ShowRemainingFailure(remaining);", started, StringComparison.Ordinal);
        Assert.Contains("FailureBanner.IsOpen = false;", show, StringComparison.Ordinal);
        Assert.Contains("FailureBanner.Message = remaining.Message;", show, StringComparison.Ordinal);
    }

    [Fact]
    public void Each_sidebar_snapshot_drops_the_failures_of_closed_sessions()
    {
        var source = Source("MainWindow.xaml.cs");
        var drop = Between(source, "private void DropFailuresOfClosedSessions(SidebarSnapshot snapshot)", "\n    }");

        Assert.Contains("DropFailuresOfClosedSessions(snapshot);", Between(source, "private void ApplyChrome(SidebarSnapshot snapshot)", "\n    }"),
            StringComparison.Ordinal);
        Assert.Contains("_failureNotices.KeepSessions(snapshot.SurfaceStatuses.Keys.ToHashSet(), out var remaining)", drop, StringComparison.Ordinal);
        Assert.Contains("ShowRemainingFailure(remaining);", drop, StringComparison.Ordinal);
    }

    [Fact]
    public void A_banner_the_user_closes_forgets_the_terminals_it_showed()
    {
        Assert.Contains("CloseButtonClick=\"OnFailureBannerCloseButtonClick\"", Between(Source("MainWindow.xaml"), "<InfoBar x:Name=\"FailureBanner\"", ">"),
            StringComparison.Ordinal);
        Assert.Contains("_failureNotices.Dismissed();",
            Between(Source("MainWindow.xaml.cs"), "private void OnFailureBannerCloseButtonClick(", "\n    }"), StringComparison.Ordinal);
    }

    private static string Between(string source, string start, string end)
    {
        var from = source.IndexOf(start, StringComparison.Ordinal);
        Assert.True(from >= 0, $"{start} not found");
        var to = source.IndexOf(end, from + start.Length, StringComparison.Ordinal);
        Assert.True(to >= 0, $"{end} not found after {start}");
        return source[from..to];
    }

    private static string Source(string appFile)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AgTerm.slnx"))) dir = dir.Parent;
        var root = dir?.FullName ?? throw new InvalidOperationException("repo root not found");
        return File.ReadAllText(Path.Combine(root, "src", "AgTerm.App", appFile));
    }
}
