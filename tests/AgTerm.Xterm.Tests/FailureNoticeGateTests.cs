using AgTerm.Xterm;

namespace AgTerm.Xterm.Tests;

/// <summary>
/// One InfoBar shows every failure, so the last notice wins. When the renderer dies, each session
/// then reports its own spawn failure and would bury the real cause. The gate keeps the fatal
/// notice on screen.
/// </summary>
public sealed class FailureNoticeGateTests
{
    private static readonly LiveFailureNotice RendererDied =
        new("Terminal rendering process stopped", "The terminal view is no longer running.");

    private static readonly LiveFailureNotice SurfaceFailed =
        new("Terminal failed to start", "WebView2 unavailable");

    [Fact]
    public void An_ordinary_notice_is_shown()
    {
        var gate = new FailureNoticeGate();

        Assert.True(gate.ShouldShow(SurfaceFailed));
    }

    [Fact]
    public void Ordinary_notices_keep_replacing_each_other()
    {
        var gate = new FailureNoticeGate();

        Assert.True(gate.ShouldShow(SurfaceFailed));
        Assert.True(gate.ShouldShow(new LiveFailureNotice("Config reload failed", "bad keymap")));
    }

    [Fact]
    public void A_surface_failure_after_a_fatal_notice_is_suppressed()
    {
        var gate = new FailureNoticeGate();

        Assert.True(gate.ShouldShow(RendererDied, fatal: true));
        Assert.False(gate.ShouldShow(SurfaceFailed));
    }

    [Fact]
    public void Every_later_surface_failure_stays_suppressed()
    {
        var gate = new FailureNoticeGate();
        gate.ShouldShow(RendererDied, fatal: true);

        // One per restored session: all of them report the same dead page.
        Assert.False(gate.ShouldShow(SurfaceFailed));
        Assert.False(gate.ShouldShow(SurfaceFailed));
        Assert.False(gate.ShouldShow(SurfaceFailed));
    }

    [Fact]
    public void A_repeated_fatal_notice_is_suppressed_once_it_is_already_shown()
    {
        var gate = new FailureNoticeGate();

        Assert.True(gate.ShouldShow(RendererDied, fatal: true));
        // WebView2 can raise ProcessFailed more than once; the banner already says this.
        Assert.False(gate.ShouldShow(RendererDied, fatal: true));
    }

    [Fact]
    public void Reload_allows_a_new_failure_after_the_previous_page_is_replaced()
    {
        var gate = new FailureNoticeGate();
        gate.ShouldShow(RendererDied, fatal: true);

        gate.Reset();

        Assert.True(gate.ShouldShow(SurfaceFailed));
        Assert.True(gate.ShouldShow(RendererDied, fatal: true));
    }

    private static readonly LiveTerminalKey First = new(Guid.NewGuid(), LiveSurfaceKind.Main);
    private static readonly LiveTerminalKey Second = new(Guid.NewGuid(), LiveSurfaceKind.Main);

    private static LiveFailureNotice FailedToStart(LiveTerminalKey terminal) =>
        new("Terminal failed to start", "Terminal surface realization timed out after 00:00:15.", terminal);

    private static LiveFailureNotice ShellMissing(LiveTerminalKey terminal) =>
        new("Terminal failed to start", "shell missing", terminal);

    // A slow start: a terminal times out, then starts on a later try, and the banner is no longer true.
    [Fact]
    public void A_terminal_that_starts_after_its_failure_closes_the_banner()
    {
        var gate = new FailureNoticeGate();
        Assert.True(gate.ShouldShow(FailedToStart(First)));

        Assert.True(gate.Started(First, out var remaining));
        Assert.Null(remaining);
    }

    [Fact]
    public void Another_terminal_that_starts_leaves_the_banner()
    {
        var gate = new FailureNoticeGate();
        gate.ShouldShow(FailedToStart(First));

        Assert.False(gate.Started(Second, out _));
        Assert.False(gate.Started(new LiveTerminalKey(First.SessionId, LiveSurfaceKind.Split), out _));
    }

    [Fact]
    public void An_earlier_failure_that_recovers_leaves_the_newer_one_on_the_banner()
    {
        var gate = new FailureNoticeGate();
        gate.ShouldShow(ShellMissing(First));
        gate.ShouldShow(FailedToStart(Second));

        Assert.False(gate.Started(First, out _));
        Assert.True(gate.Started(Second, out var remaining));
        Assert.Null(remaining);
    }

    // The banner shows only the newest failure; when that terminal recovers, an older one still stands.
    [Fact]
    public void The_shown_failure_that_recovers_gives_the_banner_to_the_newest_one_left()
    {
        var gate = new FailureNoticeGate();
        gate.ShouldShow(ShellMissing(First));
        gate.ShouldShow(FailedToStart(Second));

        Assert.True(gate.Started(Second, out var remaining));
        Assert.Equal(ShellMissing(First), remaining);
        Assert.True(gate.Started(First, out remaining));
        Assert.Null(remaining);
    }

    [Fact]
    public void A_terminal_that_fails_again_is_the_newest_failure()
    {
        var gate = new FailureNoticeGate();
        gate.ShouldShow(FailedToStart(First));
        gate.ShouldShow(ShellMissing(Second));
        gate.ShouldShow(FailedToStart(First));

        Assert.True(gate.Started(First, out var remaining));
        Assert.Equal(ShellMissing(Second), remaining);
    }

    // The user closes a failed session; its failure must not come back when a newer one clears.
    [Fact]
    public void A_closed_session_s_failure_is_dropped_and_not_brought_back()
    {
        var gate = new FailureNoticeGate();
        gate.ShouldShow(ShellMissing(First));
        gate.ShouldShow(FailedToStart(Second));

        Assert.False(gate.KeepSessions([Second.SessionId], out _));
        Assert.True(gate.Started(Second, out var remaining));
        Assert.Null(remaining);
    }

    [Fact]
    public void Closing_the_session_whose_failure_is_shown_gives_the_banner_to_the_newest_one_left()
    {
        var gate = new FailureNoticeGate();
        gate.ShouldShow(ShellMissing(First));
        gate.ShouldShow(FailedToStart(Second));

        Assert.True(gate.KeepSessions([First.SessionId], out var remaining));
        Assert.Equal(ShellMissing(First), remaining);
        Assert.True(gate.KeepSessions([], out remaining));
        Assert.Null(remaining);
    }

    [Fact]
    public void Open_sessions_leave_the_banner_as_it_is()
    {
        var gate = new FailureNoticeGate();
        gate.ShouldShow(FailedToStart(First));

        Assert.False(gate.KeepSessions([First.SessionId, Second.SessionId], out _));
        Assert.True(gate.Started(First, out _));
    }

    [Fact]
    public void A_start_leaves_a_later_notice_about_something_else()
    {
        var gate = new FailureNoticeGate();
        gate.ShouldShow(FailedToStart(First));
        gate.ShouldShow(new LiveFailureNotice("Config reload failed", "bad keymap"));

        Assert.False(gate.Started(First, out _));
    }

    [Fact]
    public void A_start_leaves_a_fatal_notice()
    {
        var gate = new FailureNoticeGate();
        gate.ShouldShow(RendererDied, fatal: true);
        Assert.False(gate.ShouldShow(FailedToStart(First)));

        Assert.False(gate.Started(First, out _));
    }

    [Fact]
    public void A_banner_the_user_closed_is_not_closed_again()
    {
        var gate = new FailureNoticeGate();
        gate.ShouldShow(FailedToStart(First));

        gate.Dismissed();

        Assert.False(gate.Started(First, out _));
    }
}
