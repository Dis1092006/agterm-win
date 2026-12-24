using AgTerm.Core.Model;

namespace AgTerm.Terminal.Tests;

/// <summary>A copied program's argv is saved as one line and split again when its pane starts, so the
/// two have to be exact inverses.</summary>
public class QuotedLineTests
{
    [Theory]
    [InlineData("htop", "-d", "5")]
    [InlineData(@"C:\Program Files\Vim\vim.exe", @"C:\dir\", "")]
    [InlineData("say", "it's", "''", "'\"mixed\\' \\\"")]
    [InlineData("cmd.exe", "/s", "/c", "\"C:\\a b\\tool.cmd\" \"x\" & echo 'y'")]
    public void Splitting_a_quoted_line_gives_the_argv_back(params string[] argv) =>
        Assert.Equal(argv, CommandTokenizer.Tokenize(CommandRestore.QuotedLine(argv)));
}
