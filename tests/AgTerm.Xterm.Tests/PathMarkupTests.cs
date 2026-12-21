namespace AgTerm.Xterm.Tests;

public sealed class PathMarkupTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Null_or_blank_path_data_becomes_an_empty_figure(string? data) =>
        Assert.Equal("M0,0", PathMarkup.OrEmpty(data));

    [Fact]
    public void Path_data_passes_through_unchanged() =>
        Assert.Equal("M1,1 L2,2", PathMarkup.OrEmpty("M1,1 L2,2"));
}
