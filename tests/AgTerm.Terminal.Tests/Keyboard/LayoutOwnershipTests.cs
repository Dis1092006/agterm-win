using System.Runtime.Versioning;
using AgTerm.Terminal.Keyboard;

namespace AgTerm.Terminal.Tests.Keyboard;

[SupportedOSPlatform("windows")]
public class LayoutOwnershipTests
{
    private static string KlidOf(nint hkl) => Klid.FromHandle(hkl, id => id == "0001" ? "00020409" : null);

    [Fact]
    public void ANewHandleForTheRequestedKlidWasLoadedByTheHelper() =>
        Assert.True(TestLayoutLoader.IsLoadedByHelper("00020409", unchecked((nint)0xF0010409), [0x04090409], KlidOf));

    [Fact]
    public void TheSystemDefaultLayoutReturnedInsteadIsNotOurs() =>
        Assert.False(TestLayoutLoader.IsLoadedByHelper("00020409", 0x04090409, [0x04190419], KlidOf));

    [Fact]
    public void AHandleThatWasAlreadyInTheListIsNotOurs() =>
        Assert.False(TestLayoutLoader.IsLoadedByHelper("00020409", unchecked((nint)0xF0010409), [unchecked((nint)0xF0010409)], KlidOf));

    [Fact]
    public void ZeroIsNotOurs() =>
        Assert.False(TestLayoutLoader.IsLoadedByHelper("00020409", 0, [], _ => "00020409"));
}
