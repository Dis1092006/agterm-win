using System.Diagnostics;
using AgTerm.Xterm;

namespace AgTerm.Xterm.Tests;

public class TerminalLinkOpenerTests
{
    [Theory]
    [InlineData("https://example.com")]
    [InlineData("mailto:someone@example.com")]
    [InlineData("ftp://host/file.txt")]
    public void Urls_use_the_system_handler_without_probing_the_disk(string target)
    {
        var started = new List<ProcessStartInfo>();
        var opener = new TerminalLinkOpener(started.Add, _ => throw new InvalidOperationException("unexpected probe"));
        opener.Open(target);
        var info = Assert.Single(started);
        Assert.Equal(target, info.FileName);
        Assert.True(info.UseShellExecute);
    }

    [Theory]
    [InlineData(@"C:\my files\report.txt", @"C:\my files\report.txt")]
    [InlineData("file:///C:/my%20files/report.exe", @"C:\my files\report.exe")]
    [InlineData("file:///C:/my%20files/report.cmd", @"C:\my files\report.cmd")]
    [InlineData("file:///C:/my%20files/report.lnk", @"C:\my files\report.lnk")]
    [InlineData(@"C:\", @"C:\")]
    public void Files_and_directories_are_only_selected_in_trusted_Explorer(string target, string path)
    {
        var started = new List<ProcessStartInfo>();
        var probed = new List<string>();
        var opener = new TerminalLinkOpener(started.Add, value => { probed.Add(value); return true; });
        opener.Open(target);
        Assert.Equal(path, Assert.Single(probed));
        var info = Assert.Single(started);
        Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), info.FileName);
        Assert.False(info.UseShellExecute);
        Assert.Equal(AgTerm.Core.Model.HudLinkPolicy.ExplorerSelectArguments(path), info.Arguments);
    }

    [Fact]
    public void Missing_paths_return_a_normal_notice()
    {
        var started = new List<ProcessStartInfo>();
        var notice = new TerminalLinkOpener(started.Add, _ => false).Open(@"C:\missing.txt");
        Assert.Empty(started);
        Assert.Equal(new LiveFailureNotice("Path not found", @"Path not found: C:\missing.txt"), notice);
    }

    [Theory]
    [InlineData(@"C:\Program Files\x status pending", @"C:\Program Files\x status pending")]
    [InlineData(@"C:\Program Files\x status pending", @"C:\Program Files\x status")]
    [InlineData(@"C:\Program Files\x status pending", @"C:\Program Files\x")]
    [InlineData(@"C:\\Program Files\\x status pending", @"C:\Program Files\x")]
    [InlineData(@"C:\Program Files\x title: pending", @"C:\Program Files\x")]
    [InlineData(@"C:\git\Connect.Gateway\docs\2026-11-12-load-test-run-commands-design.md. Решения, которые я принял сам", @"C:\git\Connect.Gateway\docs\2026-11-12-load-test-run-commands-design.md")]
    [InlineData(@"C:\Program Files\x, next item", @"C:\Program Files\x")]
    [InlineData(@"C:\Program Files\x); next item", @"C:\Program Files\x")]
    [InlineData(@"C:\Program Files (x86) status", @"C:\Program Files (x86)")]
    [InlineData(@"C:\Program Files\report.md.", @"C:\Program Files\report.md")]
    public void Unquoted_paths_reveal_the_longest_existing_candidate(string target, string existing)
    {
        var started = new List<ProcessStartInfo>();
        var probed = new List<string>();
        var notice = new TerminalLinkOpener(started.Add, path =>
        {
            probed.Add(path);
            return path == existing || path == @"C:\Program";
        }).Open(target, allowPathFallback: true);
        Assert.Null(notice);
        Assert.Equal(existing, probed[^1]);
        Assert.DoesNotContain(@"C:\Program", probed);
        Assert.Equal(AgTerm.Core.Model.HudLinkPolicy.ExplorerSelectArguments(existing), Assert.Single(started).Arguments);
    }

    [Fact]
    public void All_missing_candidates_report_the_full_detected_path()
    {
        var probed = new List<string>();
        const string target = @"C:\Program Files\x status pending";
        var notice = new TerminalLinkOpener(_ => Assert.Fail("unexpected launch"), path =>
        {
            probed.Add(path);
            return false;
        }).Open(target, allowPathFallback: true);
        Assert.Equal(new[] { target, @"C:\Program Files\x status", @"C:\Program Files\x", @"C:\Program" }, probed);
        Assert.Equal(new LiveFailureNotice("Path not found", "Path not found: " + target), notice);
    }

    [Theory]
    [InlineData(@"C:\safe\NUL status", @"C:\safe\NUL status")]
    [InlineData(@"C:\safe\x title: pending", @"C:\safe\x")]
    public void Each_fallback_candidate_is_validated_before_probing(string target, string expectedProbe)
    {
        var probed = new List<string>();
        new TerminalLinkOpener(_ => { }, path => { probed.Add(path); return false; })
            .Open(target, allowPathFallback: true);
        Assert.Equal(new[] { expectedProbe }, probed);
    }

    [Theory]
    [InlineData(@"C:\Program Files\x status", false, @"C:\Program Files\x status")]
    [InlineData("file:///C:/Program%20Files/x%20status", true, @"C:\Program Files\x status")]
    public void Explicit_targets_do_not_try_shorter_paths(string target, bool allowPathFallback, string expectedProbe)
    {
        var probed = new List<string>();
        new TerminalLinkOpener(_ => Assert.Fail("unexpected launch"), path =>
        {
            probed.Add(path);
            return path == @"C:\Program Files\x";
        }).Open(target, allowPathFallback);
        Assert.Equal(new[] { expectedProbe }, probed);
    }

    [Theory]
    [InlineData(@"\\server\share\x")]
    [InlineData("file://remote/C:/x")]
    [InlineData("javascript:alert(1)")]
    [InlineData(@"C:\NUL")]
    public void Rejected_targets_never_probe_or_launch(string target) =>
        new TerminalLinkOpener(_ => Assert.Fail("unexpected launch"), _ => throw new InvalidOperationException("unexpected probe"))
            .Open(target);

    [Fact]
    public void Launch_failures_are_not_hidden() =>
        Assert.Throws<InvalidOperationException>(() =>
            new TerminalLinkOpener(_ => throw new InvalidOperationException("launch failed"), _ => true)
                .Open(@"C:\x.txt"));

    [Theory]
    [InlineData(@"C:\pics\cat.png", @"C:\pics\cat.png")]
    [InlineData("file:///C:/pics/cat.JPEG", @"C:\pics\cat.JPEG")]
    [InlineData(@"C:\pics\cat.webp", @"C:\pics\cat.webp")]
    public async Task A_shown_picture_is_not_revealed(string target, string path)
    {
        var asked = new List<string>();
        var notice = await new TerminalLinkOpener(_ => Assert.Fail("unexpected launch"), _ => true)
            .OpenAsync(target, showImage: value => { asked.Add(value); return Task.FromResult(true); });

        Assert.Null(notice);
        Assert.Equal([path], asked);
    }

    [Fact]
    public async Task A_picture_that_is_not_shown_is_revealed()
    {
        var started = new List<ProcessStartInfo>();
        var notice = await new TerminalLinkOpener(started.Add, _ => true)
            .OpenAsync(@"C:\pics\cat.gif", showImage: _ => Task.FromResult(false));

        Assert.Null(notice);
        Assert.Equal(AgTerm.Core.Model.HudLinkPolicy.ExplorerSelectArguments(@"C:\pics\cat.gif"), Assert.Single(started).Arguments);
    }

    [Theory]
    [InlineData(@"C:\pics\cat.svg")]
    [InlineData(@"C:\pics\cat.bmp")]
    [InlineData(@"C:\pics\png")]
    public async Task Other_files_are_revealed_without_asking(string target)
    {
        var started = new List<ProcessStartInfo>();
        await new TerminalLinkOpener(started.Add, _ => true)
            .OpenAsync(target, showImage: _ => throw new InvalidOperationException("unexpected show"));

        Assert.Single(started);
    }

    [Fact]
    public async Task A_missing_picture_is_not_asked_about()
    {
        var notice = await new TerminalLinkOpener(_ => Assert.Fail("unexpected launch"), _ => false)
            .OpenAsync(@"C:\pics\cat.png", showImage: _ => throw new InvalidOperationException("unexpected show"));

        Assert.Equal(new LiveFailureNotice("Path not found", @"Path not found: C:\pics\cat.png"), notice);
    }

    [Fact]
    public async Task The_path_fallback_shows_the_existing_picture()
    {
        var asked = new List<string>();
        var notice = await new TerminalLinkOpener(_ => Assert.Fail("unexpected launch"), path => path == @"C:\pics\cat.png")
            .OpenAsync(@"C:\pics\cat.png. More text", allowPathFallback: true,
                showImage: value => { asked.Add(value); return Task.FromResult(true); });

        Assert.Null(notice);
        Assert.Equal([@"C:\pics\cat.png"], asked);
    }

    [Theory]
    [InlineData(@"C:\docs\notes.md", @"C:\docs\notes.md")]
    [InlineData("file:///C:/docs/notes.MARKDOWN", @"C:\docs\notes.MARKDOWN")]
    public async Task A_shown_markdown_file_is_not_revealed(string target, string path)
    {
        var asked = new List<string>();
        var notice = await new TerminalLinkOpener(_ => Assert.Fail("unexpected launch"), _ => true)
            .OpenAsync(target, showImage: _ => throw new InvalidOperationException("unexpected picture"),
                showMarkdown: value => { asked.Add(value); return Task.FromResult(true); });

        Assert.Null(notice);
        Assert.Equal([path], asked);
    }

    [Fact]
    public async Task A_markdown_file_that_is_not_shown_is_revealed()
    {
        var started = new List<ProcessStartInfo>();
        var notice = await new TerminalLinkOpener(started.Add, _ => true)
            .OpenAsync(@"C:\docs\notes.md", showMarkdown: _ => Task.FromResult(false));

        Assert.Null(notice);
        Assert.Equal(AgTerm.Core.Model.HudLinkPolicy.ExplorerSelectArguments(@"C:\docs\notes.md"), Assert.Single(started).Arguments);
    }

    [Fact]
    public async Task A_picture_is_not_offered_as_markdown()
    {
        var started = new List<ProcessStartInfo>();
        await new TerminalLinkOpener(started.Add, _ => true)
            .OpenAsync(@"C:\pics\cat.png", showMarkdown: _ => throw new InvalidOperationException("unexpected markdown"));

        Assert.Single(started);
    }

    [Theory]
    [InlineData("https://example.com/docs")]
    [InlineData("http://localhost:8080/")]
    public async Task A_web_link_shown_in_an_overlay_is_not_launched(string target)
    {
        var asked = new List<string>();
        var notice = await new TerminalLinkOpener(_ => Assert.Fail("unexpected launch"), _ => throw new InvalidOperationException("unexpected probe"))
            .OpenAsync(target, showUrl: value => { asked.Add(value); return Task.FromResult(true); });

        Assert.Null(notice);
        Assert.Equal([target], asked);
    }

    [Fact]
    public async Task A_web_link_the_overlay_refuses_opens_in_the_browser()
    {
        var started = new List<ProcessStartInfo>();
        await new TerminalLinkOpener(started.Add).OpenAsync("https://example.com", showUrl: _ => Task.FromResult(false));

        Assert.Equal("https://example.com", Assert.Single(started).FileName);
    }

    [Theory]
    [InlineData("mailto:someone@example.com")]
    [InlineData("ftp://host/file.txt")]
    public async Task Links_an_overlay_cannot_show_are_not_offered_to_it(string target)
    {
        var started = new List<ProcessStartInfo>();
        await new TerminalLinkOpener(started.Add)
            .OpenAsync(target, showUrl: _ => throw new InvalidOperationException("unexpected overlay"));

        Assert.Equal(target, Assert.Single(started).FileName);
    }

    [Theory]
    [InlineData(@"inbox\x.txt", @"C:\repo", @"C:\repo\inbox\x.txt")]
    [InlineData(@".\x.txt", @"C:\repo", @"C:\repo\x.txt")]
    [InlineData(@"..\x.txt", @"C:\repo\sub", @"C:\repo\x.txt")]
    [InlineData("src/x.txt", @"C:\My Repo", @"C:\My Repo\src\x.txt")]
    public void A_relative_link_reveals_the_file_in_the_cwd(string target, string cwd, string path)
    {
        var started = new List<ProcessStartInfo>();
        var probed = new List<string>();
        var notice = new TerminalLinkOpener(started.Add, value => { probed.Add(value); return true; })
            .Open(target, allowPathFallback: true, cwd: cwd);

        Assert.Null(notice);
        Assert.Equal(path, Assert.Single(probed));
        Assert.Equal(AgTerm.Core.Model.HudLinkPolicy.ExplorerSelectArguments(path), Assert.Single(started).Arguments);
    }

    [Fact]
    public async Task A_relative_markdown_link_is_shown()
    {
        var asked = new List<string>();
        var notice = await new TerminalLinkOpener(_ => Assert.Fail("unexpected launch"), _ => true)
            .OpenAsync(@"inbox\x.md", showMarkdown: value => { asked.Add(value); return Task.FromResult(true); },
                cwd: @"C:\repo");

        Assert.Null(notice);
        Assert.Equal([@"C:\repo\inbox\x.md"], asked);
    }

    [Theory]
    [InlineData(@"inbox\my notes\x.txt status", @"C:\My Repo", @"C:\My Repo\inbox\my notes\x.txt")]
    [InlineData(@"inbox\x.txt status pending", @"C:\My Repo", @"C:\My Repo\inbox\x.txt")]
    public void The_relative_fallback_trims_only_the_link_text(string target, string cwd, string existing)
    {
        var probed = new List<string>();
        var started = new List<ProcessStartInfo>();
        var notice = new TerminalLinkOpener(started.Add, path =>
        {
            probed.Add(path);
            return path == existing || path == @"C:\My";
        }).Open(target, allowPathFallback: true, cwd: cwd);

        Assert.Null(notice);
        Assert.Equal(existing, probed[^1]);
        Assert.DoesNotContain(@"C:\My", probed);
        Assert.DoesNotContain(@"C:\My Repo", probed);
        Assert.Equal(AgTerm.Core.Model.HudLinkPolicy.ExplorerSelectArguments(existing), Assert.Single(started).Arguments);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("/home/u")]
    public void A_relative_link_without_a_drive_cwd_does_nothing(string? cwd) =>
        Assert.Null(new TerminalLinkOpener(_ => Assert.Fail("unexpected launch"),
                _ => throw new InvalidOperationException("unexpected probe"))
            .Open(@"inbox\x.txt", allowPathFallback: true, cwd: cwd));

    [Fact]
    public void A_missing_relative_file_returns_no_notice()
    {
        var probed = new List<string>();
        var notice = new TerminalLinkOpener(_ => Assert.Fail("unexpected launch"), path => { probed.Add(path); return false; })
            .Open(@"inbox\x.txt", allowPathFallback: true, cwd: @"C:\repo");

        Assert.Null(notice);
        Assert.Equal([@"C:\repo\inbox\x.txt"], probed);
    }

    [Fact]
    public void A_relative_link_that_fails_validation_never_probes() =>
        Assert.Null(new TerminalLinkOpener(_ => Assert.Fail("unexpected launch"),
                _ => throw new InvalidOperationException("unexpected probe"))
            .Open(@"inbox\x.txt:stream", cwd: @"C:\repo"));

    [Theory]
    [InlineData(@"~\.agterm-win\windows.json", @"C:\Users\me\.agterm-win\windows.json")]
    [InlineData("~/notes/a.txt", @"C:\Users\me\notes\a.txt")]
    public void A_home_link_reveals_the_file_in_the_user_profile(string target, string path)
    {
        var started = new List<ProcessStartInfo>();
        var probed = new List<string>();
        var notice = new TerminalLinkOpener(started.Add, value => { probed.Add(value); return true; }, home: @"C:\Users\me")
            .Open(target, allowPathFallback: true);

        Assert.Null(notice);
        Assert.Equal(path, Assert.Single(probed));
        Assert.Equal(AgTerm.Core.Model.HudLinkPolicy.ExplorerSelectArguments(path), Assert.Single(started).Arguments);
    }

    [Fact]
    public void The_home_fallback_trims_the_link_text()
    {
        var started = new List<ProcessStartInfo>();
        var notice = new TerminalLinkOpener(started.Add, path => path == @"C:\Users\me\My Docs\x.txt",
                home: @"C:\Users\me")
            .Open(@"~\My Docs\x.txt status", allowPathFallback: true);

        Assert.Null(notice);
        Assert.Equal(AgTerm.Core.Model.HudLinkPolicy.ExplorerSelectArguments(@"C:\Users\me\My Docs\x.txt"),
            Assert.Single(started).Arguments);
    }

    [Fact]
    public void A_missing_home_path_returns_a_notice()
    {
        var notice = new TerminalLinkOpener(_ => Assert.Fail("unexpected launch"), _ => false, home: @"C:\Users\me")
            .Open(@"~\x.txt");

        Assert.Equal(new LiveFailureNotice("Path not found", @"Path not found: ~\x.txt"), notice);
    }
}
