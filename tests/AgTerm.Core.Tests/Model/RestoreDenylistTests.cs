using AgTerm.Core.Model;

namespace AgTerm.Core.Tests.Model;

public sealed class RestoreDenylistTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("agterm-denylist-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    // the first case is upstream's CommandRestoreTests.parseDenylist
    [Fact]
    public void ANameIsOneTrimmedLineAndACommentIsNone()
    {
        var list = RestoreDenylist.Parse("tmux\r\n  screen  \n\n# vim\nzellij");

        Assert.All(new[] { "tmux", "screen", "zellij" }, name => Assert.Equal(name, list.EntryFor(name)));
        Assert.Null(list.EntryFor("vim"));
        Assert.Null(list.EntryFor("# vim"));
        Assert.Null(RestoreDenylist.Parse("").EntryFor(""));
        Assert.Null(RestoreDenylist.Parse("# only\n# comments").EntryFor("tmux"));
    }

    [Theory]
    [InlineData("ping", @"C:\Windows\system32\PING.EXE", "ping")]
    [InlineData("Ping.exe", "ping", "Ping")]
    [InlineData("node", @"C:\my tools\node.exe", "node")]
    [InlineData("node", "C:/tools/node", "node")]
    [InlineData("node", "node.cmd", null)]
    [InlineData("node", @"C:\node\tool.exe", null)]
    [InlineData("node", "nodejs", null)]
    [InlineData("node", null, null)]
    public void AProgramIsMatchedByItsFileNameAsWindowsNamesIt(string line, string? program, string? entry) =>
        Assert.Equal(entry, RestoreDenylist.Parse(line).EntryFor(program));

    [Fact]
    public void AMissingFileIsWrittenWithTheMultiplexersAndReadAtOnce()
    {
        var config = Path.Combine(_dir, "new");

        var list = RestoreDenylist.Load(config);

        Assert.All(new[] { "tmux", "screen", "zellij" }, name => Assert.Equal(name, list.EntryFor(name)));
        Assert.Null(list.EntryFor("vim"));
        Assert.StartsWith("# restore-denylist.conf: ", File.ReadAllText(Path.Combine(config, "restore-denylist.conf")));
    }

    [Fact]
    public void AnExistingFileIsReadAndKept()
    {
        var file = Path.Combine(_dir, "restore-denylist.conf");
        // Notepad can save a byte order mark
        File.WriteAllText(file, "less\n", new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

        var list = RestoreDenylist.Load(_dir);

        Assert.Equal("less", list.EntryFor("less"));
        Assert.Null(list.EntryFor("tmux"));
        Assert.Equal("less\n", File.ReadAllText(file));
    }

    [Fact]
    public void AFileThatCannotBeReadOrWrittenIsAnEmptyList()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "restore-denylist.conf"));
        Assert.Null(RestoreDenylist.Load(_dir).EntryFor("tmux"));

        var file = Path.Combine(_dir, "file");
        File.WriteAllText(file, "");
        Assert.Null(RestoreDenylist.Load(file).EntryFor("vim"));
    }
}
