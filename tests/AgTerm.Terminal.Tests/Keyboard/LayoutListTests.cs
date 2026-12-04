using AgTerm.Core.Input;
using AgTerm.Terminal.Keyboard;

namespace AgTerm.Terminal.Tests.Keyboard;

public class LayoutListTests
{
    private const nint Us = 0x04090409;
    private const nint UsGb = 0x04090809;
    private const nint Japanese = 0x04110411;
    private const nint Russian = 0x04190419;
    private static readonly nint Dvorak = unchecked((nint)0xF0020409);

    private static LayoutHandle H(nint hkl, string klid, bool isKlid = true) => new(hkl, klid, isKlid);

    [Fact]
    public void FirstHandlePerKlidIsKeptInTheOriginalOrder()
    {
        var kept = LayoutList.FirstPerKlid([H(Us, "00000409"), H(Russian, "00000419"), H(UsGb, "00000409"), H(Dvorak, "00010409")]);

        Assert.Equal(new[] { Us, Russian, Dvorak }, kept.Select(h => h.Hkl));
    }

    [Fact]
    public void VariantWithUnknownLayoutIdDoesNotReplaceTheOrdinaryLayoutOfItsLanguage() =>
        Assert.Equal(2, LayoutList.FirstPerKlid(LayoutList.Describe([Dvorak, Us], _ => null)).Count);

    [Fact]
    public void KlidsAreComparedIgnoringCase() =>
        Assert.Single(LayoutList.FirstPerKlid([H(1, "0000040a"), H(2, "0000040A")]));

    [Fact]
    public void DisplayNameIsTheResolvedNameThenLayoutTextThenTheKlid()
    {
        Assert.Equal("Russian", LayoutList.ChooseDisplayName("Russian", "Layout Text", "00000419"));
        Assert.Equal("Layout Text", LayoutList.ChooseDisplayName(null, "Layout Text", "00000419"));
        Assert.Equal("Layout Text", LayoutList.ChooseDisplayName("", "Layout Text", "00000419"));
        Assert.Equal("00000419", LayoutList.ChooseDisplayName(null, null, "00000419"));
        Assert.Equal("00000419", LayoutList.ChooseDisplayName(" ", "", "00000419"));
    }

    [Fact]
    public void DescribeKeepsEveryHandleWithItsKlidAndWhetherTheKlidIsReal()
    {
        var described = LayoutList.Describe([Us, Dvorak, UsGb], id => id == "0002" ? "00010409" : null);

        Assert.Equal(
            new[] { H(Us, "00000409"), H(Dvorak, "00010409"), H(UsGb, "00000409") },
            described);
    }

    [Fact]
    public void DescribeMarksAVariantWithoutAKlidAsTemporary() =>
        Assert.Equal(H(Dvorak, "F0020409", isKlid: false), LayoutList.Describe([Dvorak], _ => null).Single());

    [Fact]
    public void AnImeDoesNotTakeThePlaceOfAWorkingLayoutInTheAutomaticPair()
    {
        var handles = LayoutList.Describe([Us, Japanese, Russian], _ => null);

        var selectable = LayoutList.Selectable(handles);

        Assert.Equal(new[] { "00000409", "00000419" }, selectable.Select(h => h.Klid));
        var tables = selectable.Select(h => (ILayoutTable)new IdOnlyTable(h.Klid)).ToList();
        var pair = LayoutPairChooser.Choose(tables, null, [new KeyEntry("KeyG", false, 'g')]);
        Assert.Equal(("00000409", "00000419"), (pair!.A.Id, pair.B.Id));
    }

    [Fact]
    public void SelectableKeepsTheFirstHandlePerKlid() =>
        Assert.Equal(new[] { Us }, LayoutList.Selectable([H(Us, "00000409"), H(UsGb, "00000409")]).Select(h => h.Hkl));

    [Fact]
    public void OfferedLeavesOutLayoutsWithoutARealKlid()
    {
        var offered = LayoutList.Offered([H(Us, "00000409"), H(Dvorak, "F0020409", isKlid: false)]);

        Assert.Equal(new[] { Us }, offered.Select(h => h.Hkl));
    }

    [Fact]
    public void ActivateByKlidPicksTheFirstProfileOfThatLayout()
    {
        var handles = new[] { H(Us, "00000409"), H(UsGb, "00000409") };

        Assert.Equal(Us, LayoutList.HandleForKlid(handles, "00000409"));
        Assert.Equal(Us, LayoutList.HandleForKlid(handles, "00000409".ToLowerInvariant()));
        Assert.Null(LayoutList.HandleForKlid(handles, "00000419"));
    }

    [Fact]
    public void ActivateByKlidSkipsAProfileThatIsAnInputMethod()
    {
        var handles = LayoutList.Describe([0x04090804, Us], _ => null);

        Assert.Equal(Us, LayoutList.HandleForSelectableKlid(handles, "00000409"));
    }

    [Fact]
    public void ActivateByProfilePicksExactlyThatHandle()
    {
        var handles = new[] { H(Us, "00000409"), H(UsGb, "00000409") };

        Assert.Equal(UsGb, LayoutList.HandleForProfile(handles, "04090809"));
        Assert.Null(LayoutList.HandleForProfile(handles, "04190419"));
    }

    [Fact]
    public void ProfileOfANegativeHandleIsItsLowThirtyTwoBits() =>
        Assert.Equal("F0020409", H(unchecked((nint)(long)(int)0xF0020409), "00010409").Profile);

    private sealed class IdOnlyTable(string id) : ILayoutTable
    {
        public string Id { get; } = id;

        public char? CharFor(string code, bool shift) => null;
    }
}
