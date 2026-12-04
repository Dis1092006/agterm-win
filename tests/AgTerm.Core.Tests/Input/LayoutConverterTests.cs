using AgTerm.Core.Input;

namespace AgTerm.Core.Tests.Input;

public class LayoutConverterTests
{
    private readonly FakeLayoutTable en = FakeLayoutTable.English();
    private readonly FakeLayoutTable ru = FakeLayoutTable.Russian();

    private LayoutPair Pair() => new(en, ru);

    [Fact]
    public void English_key_goes_to_russian()
    {
        var result = LayoutConverter.Convert(new KeyEntry("KeyG", false, 'g'), Pair());

        Assert.Equal(new KeyEntry("KeyG", false, 'п'), result!.Value.Entry);
        Assert.Same(ru, result.Value.Target);
    }

    [Fact]
    public void Russian_key_goes_to_english()
    {
        var result = LayoutConverter.Convert(new KeyEntry("KeyG", false, 'п'), Pair());

        Assert.Equal(new KeyEntry("KeyG", false, 'g'), result!.Value.Entry);
        Assert.Same(en, result.Value.Target);
    }

    [Fact]
    public void Shifted_key_keeps_shift()
    {
        var result = LayoutConverter.Convert(new KeyEntry("Quote", true, '"'), Pair());

        Assert.Equal(new KeyEntry("Quote", true, 'Э'), result!.Value.Entry);
        Assert.Same(ru, result.Value.Target);
    }

    [Fact]
    public void Same_char_in_both_layouts_stays_without_target()
    {
        var result = LayoutConverter.Convert(new KeyEntry("Digit1", false, '1'), Pair());

        Assert.Equal(new KeyEntry("Digit1", false, '1'), result!.Value.Entry);
        Assert.Null(result.Value.Target);
    }

    [Fact]
    public void Case_the_table_does_not_predict_is_not_converted()
    {
        Assert.Null(LayoutConverter.Convert(new KeyEntry("KeyG", false, 'G'), Pair()));
    }

    [Fact]
    public void Char_no_layout_gives_is_not_converted()
    {
        Assert.Null(LayoutConverter.Convert(new KeyEntry("KeyE", false, '€'), Pair()));
    }

    [Fact]
    public void Key_the_other_layout_has_no_char_for_is_not_converted()
    {
        var pair = new LayoutPair(en, FakeLayoutTable.Empty("00000419"));

        Assert.Null(LayoutConverter.Convert(new KeyEntry("KeyG", false, 'g'), pair));
    }
}
