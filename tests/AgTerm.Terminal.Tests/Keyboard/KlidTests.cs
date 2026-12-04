using AgTerm.Terminal.Keyboard;

namespace AgTerm.Terminal.Tests.Keyboard;

public class KlidTests
{
    [Fact]
    public void OrdinaryLayoutIsTheHighWordAsEightHexDigits() =>
        Assert.Equal("00000419", Klid.FromHkl(0x04190419, layoutIdLookup: _ => null));

    [Fact]
    public void VariantIsLookedUpByItsLayoutId() =>
        Assert.Equal("00010409", Klid.FromHkl(0xF0020409, layoutIdLookup: id => id == "0002" ? "00010409" : null));

    [Fact]
    public void VariantMissingInTheRegistryGetsAnIdThatCannotCollideWithAnOrdinaryLayout() =>
        Assert.Equal("F0020409", Klid.FromHkl(0xF0020409, layoutIdLookup: _ => null));

    [Fact]
    public void LegacyImeHandleIsTheWholeHandleAsEightHexDigits() =>
        Assert.Equal("E0010411", Klid.FromHkl(0xE0010411, layoutIdLookup: _ => throw new InvalidOperationException()));

    [Fact]
    public void OrdinaryLayoutDoesNotTouchTheRegistry() =>
        Assert.Equal("00000409", Klid.FromHkl(0x04090809, layoutIdLookup: _ => throw new InvalidOperationException()));

    [Fact]
    public void SignExtendedHandleUsesItsLowThirtyTwoBits() =>
        Assert.Equal("00010409", Klid.FromHandle(unchecked((nint)(long)(int)0xF0020409), id => id == "0002" ? "00010409" : null));
}
