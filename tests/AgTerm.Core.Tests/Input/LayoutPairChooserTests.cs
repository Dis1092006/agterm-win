using AgTerm.Core.Input;

namespace AgTerm.Core.Tests.Input;

public class LayoutPairChooserTests
{
    private readonly FakeLayoutTable en = FakeLayoutTable.English();
    private readonly FakeLayoutTable ru = FakeLayoutTable.Russian();
    private readonly FakeLayoutTable uk = FakeLayoutTable.Ukrainian();

    private const string GhbdtnCodes = "KeyG KeyH KeyB KeyD KeyT KeyN";

    private static KeyEntry[] Word(string codes, string chars) =>
        codes.Split(' ').Zip(chars, (code, c) => new KeyEntry(code, false, c)).ToArray();

    private static KeyEntry[] Ghbdtn => Word(GhbdtnCodes, "ghbdtn");

    private static KeyEntry[] Privet => Word(GhbdtnCodes, "привет");

    [Fact]
    public void One_installed_layout_gives_null()
    {
        Assert.Null(LayoutPairChooser.Choose([en], null, Ghbdtn));
    }

    [Fact]
    public void No_installed_layout_gives_null()
    {
        Assert.Null(LayoutPairChooser.Choose([], null, Ghbdtn));
    }

    [Fact]
    public void Two_installed_layouts_are_the_pair_whatever_the_word()
    {
        var pair = LayoutPairChooser.Choose([en, ru], null, Word("KeyE", "€"));

        Assert.Same(en, pair!.A);
        Assert.Same(ru, pair.B);
    }

    [Fact]
    public void Three_installed_the_first_that_explains_the_word_then_the_next()
    {
        var pair = LayoutPairChooser.Choose([en, ru, uk], null, Ghbdtn);

        Assert.Same(en, pair!.A);
        Assert.Same(ru, pair.B);
    }

    [Fact]
    public void Three_installed_russian_word_pairs_russian_with_the_next()
    {
        var pair = LayoutPairChooser.Choose([en, ru, uk], null, Privet);

        Assert.Same(ru, pair!.A);
        Assert.Same(uk, pair.B);
    }

    [Fact]
    public void Three_installed_the_source_after_the_last_wraps_to_the_first()
    {
        var pair = LayoutPairChooser.Choose([en, ru, uk], null, Word("KeyS", "і"));

        Assert.Same(uk, pair!.A);
        Assert.Same(en, pair.B);
    }

    [Fact]
    public void Three_installed_the_word_tells_russian_from_ukrainian()
    {
        var pair = LayoutPairChooser.Choose([en, ru, uk], null, Word("KeyS", "ы"));

        Assert.Same(ru, pair!.A);
        Assert.Same(uk, pair.B);
    }

    [Fact]
    public void Three_installed_no_layout_explains_the_whole_word_gives_null()
    {
        Assert.Null(LayoutPairChooser.Choose([en, ru, uk], null, Word("KeyG KeyH", "gр")));
    }

    [Fact]
    public void Three_installed_empty_word_gives_the_first_two()
    {
        var pair = LayoutPairChooser.Choose([en, ru, uk], null, []);

        Assert.Same(en, pair!.A);
        Assert.Same(ru, pair.B);
    }

    [Fact]
    public void Configured_pair_wins_whatever_the_word()
    {
        var pair = LayoutPairChooser.Choose([en, ru, uk], ["00000409", "00000422"], Privet);

        Assert.Same(en, pair!.A);
        Assert.Same(uk, pair.B);
    }

    [Fact]
    public void Configured_pair_keeps_the_configured_order()
    {
        var pair = LayoutPairChooser.Choose([en, ru, uk], ["00000422", "00000409"], Ghbdtn);

        Assert.Same(uk, pair!.A);
        Assert.Same(en, pair.B);
    }

    [Fact]
    public void Configured_klid_ignores_case()
    {
        var abc = FakeLayoutTable.Empty("0000040a");
        var def = FakeLayoutTable.Empty("0000040B");

        var pair = LayoutPairChooser.Choose([en, abc, def], ["0000040A", "0000040b"], Ghbdtn);

        Assert.Same(abc, pair!.A);
        Assert.Same(def, pair.B);
    }

    [Fact]
    public void Configured_layout_not_installed_falls_back_to_automatic()
    {
        var pair = LayoutPairChooser.Choose([en, ru, uk], ["00000409", "0000ffff"], Privet);

        Assert.Same(ru, pair!.A);
        Assert.Same(uk, pair.B);
    }

    [Fact]
    public void Configured_same_klid_twice_falls_back_to_automatic()
    {
        var pair = LayoutPairChooser.Choose([en, ru, uk], ["00000409", "00000409"], Privet);

        Assert.Same(ru, pair!.A);
        Assert.Same(uk, pair.B);
    }

    [Fact]
    public void Configured_with_wrong_count_falls_back_to_automatic()
    {
        var pair = LayoutPairChooser.Choose([en, ru, uk], ["00000409"], Privet);

        Assert.Same(ru, pair!.A);
        Assert.Same(uk, pair.B);
    }

    [Fact]
    public void Configured_with_one_installed_gives_null()
    {
        Assert.Null(LayoutPairChooser.Choose([en], ["00000409", "00000419"], Ghbdtn));
    }
}
