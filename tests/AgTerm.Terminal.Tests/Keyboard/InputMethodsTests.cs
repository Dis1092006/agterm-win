using AgTerm.Terminal.Keyboard;

namespace AgTerm.Terminal.Tests.Keyboard;

public class InputMethodsTests
{
    [Theory]
    [InlineData(0xE0010411u)]
    [InlineData(0xE0010409u)]
    public void LegacyImm32HandleIsAnImeWhateverItsLanguage(uint hkl) =>
        Assert.True(InputMethods.IsIme(hkl));

    [Theory]
    [InlineData(0x04110411u)]
    [InlineData(0x08040804u)]
    [InlineData(0x04120412u)]
    public void JapaneseChineseAndKoreanHandlesAreImes(uint hkl) =>
        Assert.True(InputMethods.IsIme(hkl));

    [Theory]
    [InlineData(0x04090409u)]
    [InlineData(0x04190419u)]
    [InlineData(0x04220422u)]
    [InlineData(0x04070407u)]
    public void OrdinaryLayoutsAreNotImes(uint hkl) =>
        Assert.False(InputMethods.IsIme(hkl));
}
