using AgTerm.Terminal.Keyboard;

namespace AgTerm.Terminal.Tests.Keyboard;

public class DomScanCodesTests
{
    [Fact]
    public void LetterKeyGivesItsScanCode()
    {
        Assert.Equal(0x22, DomScanCodes.For("KeyG"));
        Assert.Null(DomScanCodes.For("F5"));
    }

    [Theory]
    [InlineData("Backquote", 0x29)]
    [InlineData("Digit1", 0x02)]
    [InlineData("Digit0", 0x0B)]
    [InlineData("Minus", 0x0C)]
    [InlineData("Equal", 0x0D)]
    [InlineData("KeyQ", 0x10)]
    [InlineData("KeyP", 0x19)]
    [InlineData("BracketLeft", 0x1A)]
    [InlineData("BracketRight", 0x1B)]
    [InlineData("Backslash", 0x2B)]
    [InlineData("KeyA", 0x1E)]
    [InlineData("KeyL", 0x26)]
    [InlineData("Semicolon", 0x27)]
    [InlineData("Quote", 0x28)]
    [InlineData("KeyZ", 0x2C)]
    [InlineData("KeyM", 0x32)]
    [InlineData("Comma", 0x33)]
    [InlineData("Period", 0x34)]
    [InlineData("Slash", 0x35)]
    [InlineData("IntlBackslash", 0x56)]
    [InlineData("Space", 0x39)]
    public void KeyGivesItsScanCode(string code, int scan) => Assert.Equal(scan, DomScanCodes.For(code));

    [Fact]
    public void ThereAreFortyNineKeysWithDistinctScanCodes()
    {
        Assert.Equal(49, DomScanCodes.All.Count);
        Assert.Equal(49, DomScanCodes.All.Values.Distinct().Count());
    }
}
