using AgTerm.Terminal.Keyboard;

namespace AgTerm.Terminal.Tests.Keyboard;

public class ToUnicodeResultTests
{
    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(2)]
    public void OtherThanOneCharacterIsNull(int count) =>
        Assert.Null(ToUnicodeResult.SingleChar(count, new[] { 'a', 'b', '\0', '\0' }));

    [Fact]
    public void OneCharacterIsReturned() =>
        Assert.Equal('п', ToUnicodeResult.SingleChar(1, new[] { 'п', '\0', '\0', '\0' }));

    [Fact]
    public void ControlCharacterIsNull() =>
        Assert.Null(ToUnicodeResult.SingleChar(1, new[] { '\u0003', '\0', '\0', '\0' }));
}
