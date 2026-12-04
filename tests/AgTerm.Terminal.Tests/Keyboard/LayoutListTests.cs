using AgTerm.Terminal.Keyboard;

namespace AgTerm.Terminal.Tests.Keyboard;

public class LayoutListTests
{
    [Fact]
    public void FirstHandlePerKlidIsKeptInTheOriginalOrder()
    {
        var handles = new (nint Hkl, string Klid)[]
        {
            (0x04090409, "00000409"),
            (0x04190419, "00000419"),
            (0x04090809, "00000409"),
            (unchecked((nint)0xF0020409), "00010409"),
        };

        var kept = LayoutList.FirstPerKlid(handles);

        Assert.Equal(new nint[] { 0x04090409, 0x04190419, unchecked((nint)0xF0020409) }, kept.Select(h => h.Hkl));
    }

    [Fact]
    public void VariantWithUnknownLayoutIdDoesNotReplaceTheOrdinaryLayoutOfItsLanguage()
    {
        var klids = new nint[] { unchecked((nint)0xF0020409), 0x04090409 }
            .Select(hkl => (hkl, Klid.FromHandle(hkl, _ => null)));

        Assert.Equal(2, LayoutList.FirstPerKlid(klids).Count);
    }

    [Fact]
    public void KlidsAreComparedIgnoringCase() =>
        Assert.Single(LayoutList.FirstPerKlid(new (nint, string)[] { (1, "0000040a"), (2, "0000040A") }));

    [Fact]
    public void DisplayNameIsTheResolvedNameThenLayoutTextThenTheKlid()
    {
        Assert.Equal("Russian", LayoutList.ChooseDisplayName("Russian", "Layout Text", "00000419"));
        Assert.Equal("Layout Text", LayoutList.ChooseDisplayName(null, "Layout Text", "00000419"));
        Assert.Equal("Layout Text", LayoutList.ChooseDisplayName("", "Layout Text", "00000419"));
        Assert.Equal("00000419", LayoutList.ChooseDisplayName(null, null, "00000419"));
        Assert.Equal("00000419", LayoutList.ChooseDisplayName(" ", "", "00000419"));
    }
}
