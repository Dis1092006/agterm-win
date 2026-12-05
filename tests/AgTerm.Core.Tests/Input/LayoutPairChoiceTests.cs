using AgTerm.Core.Input;

namespace AgTerm.Core.Tests.Input;

/// <summary>The Settings choice for layoutConversionPair: Automatic, or two different installed layouts.</summary>
public sealed class LayoutPairChoiceTests
{
    private static readonly KeyboardLayoutInfo English = new("00000409", "English (United States)");
    private static readonly KeyboardLayoutInfo Russian = new("00000419", "Russian");
    private static readonly KeyboardLayoutInfo German = new("00000407", "German");
    private static readonly KeyboardLayoutInfo[] Three = [English, Russian, German];

    [Fact]
    public void A_saved_pair_of_installed_layouts_shows_as_that_pair()
    {
        var choice = new LayoutPairChoice(["00000419", "00000409"], Three);

        Assert.False(choice.IsAutomatic);
        Assert.Equal("00000419", choice.First);
        Assert.Equal("00000409", choice.Second);
        Assert.Equal(["00000419", "00000409"], choice.ToSetting());
    }

    [Fact]
    public void Identifiers_match_ignoring_case_and_come_out_as_the_system_spells_them()
    {
        KeyboardLayoutInfo[] installed = [new("0000041A", "Croatian"), English];

        var choice = new LayoutPairChoice(["0000041a", "00000409"], installed);

        Assert.False(choice.IsAutomatic);
        Assert.Equal(["0000041A", "00000409"], choice.ToSetting());
    }

    [Fact]
    public void Options_are_the_installed_layouts_in_the_order_the_system_gives_them()
    {
        Assert.Equal(Three, new LayoutPairChoice(null, Three).Options);
    }

    [Theory]
    [InlineData("00000409", "0000040c")]
    [InlineData("0000040c", "00000409")]
    public void A_saved_layout_that_is_not_installed_shows_as_automatic(string first, string second)
    {
        var choice = new LayoutPairChoice([first, second], Three);

        Assert.True(choice.IsAutomatic);
        Assert.Null(choice.ToSetting());
    }

    [Theory]
    [InlineData("00000409")]
    [InlineData("00000409", "00000409")]
    [InlineData("00000409", "en-RU")]
    [InlineData("00000409", "00000419", "00000407")]
    public void A_saved_value_the_conversion_would_reject_shows_as_automatic(params string[] saved)
    {
        Assert.True(new LayoutPairChoice(saved, Three).IsAutomatic);
    }

    [Fact]
    public void No_saved_pair_is_automatic_and_saves_as_absent()
    {
        var choice = new LayoutPairChoice(null, Three);

        Assert.True(choice.IsAutomatic);
        Assert.Null(choice.ToSetting());
    }

    [Fact]
    public void Choosing_a_pair_from_automatic_starts_with_the_first_two_installed_layouts()
    {
        var choice = new LayoutPairChoice(null, Three).SelectPair();

        Assert.False(choice.IsAutomatic);
        Assert.Equal(["00000409", "00000419"], choice.ToSetting());
    }

    [Fact]
    public void Choosing_automatic_from_a_pair_saves_as_absent()
    {
        var choice = new LayoutPairChoice(["00000409", "00000419"], Three).SelectAutomatic();

        Assert.True(choice.IsAutomatic);
        Assert.Null(choice.ToSetting());
    }

    [Fact]
    public void Picking_a_layout_in_the_first_list_changes_only_the_first()
    {
        var choice = new LayoutPairChoice(["00000409", "00000419"], Three).PickFirst("00000407");

        Assert.Equal(["00000407", "00000419"], choice.ToSetting());
    }

    [Fact]
    public void Picking_the_layout_the_second_list_holds_swaps_the_two()
    {
        var choice = new LayoutPairChoice(["00000409", "00000419"], Three).PickFirst("00000419");

        Assert.Equal(["00000419", "00000409"], choice.ToSetting());
    }

    [Fact]
    public void Picking_the_layout_the_first_list_holds_swaps_the_two_from_the_second_list_too()
    {
        var choice = new LayoutPairChoice(["00000409", "00000419"], Three).PickSecond("00000409");

        Assert.Equal(["00000419", "00000409"], choice.ToSetting());
    }

    [Fact]
    public void Picking_the_layout_a_list_already_holds_changes_nothing()
    {
        var choice = new LayoutPairChoice(["00000409", "00000419"], Three);

        Assert.Equal(["00000409", "00000419"], choice.PickFirst("00000409").ToSetting());
    }

    [Fact]
    public void Picking_a_layout_that_is_not_installed_is_an_error()
    {
        var choice = new LayoutPairChoice(["00000409", "00000419"], Three);

        Assert.Throws<ArgumentException>(() => choice.PickFirst("0000040c"));
    }

    [Fact]
    public void With_two_installed_layouts_the_pair_can_be_chosen()
    {
        var choice = new LayoutPairChoice(null, [English, Russian]);

        Assert.True(choice.CanChoosePair);
        Assert.Equal(["00000409", "00000419"], choice.SelectPair().ToSetting());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void With_fewer_than_two_installed_layouts_the_pair_choice_is_disabled(int installedCount)
    {
        var choice = new LayoutPairChoice(["00000409", "00000419"], Three.Take(installedCount).ToArray());

        Assert.False(choice.CanChoosePair);
        Assert.True(choice.IsAutomatic);
        Assert.Null(choice.ToSetting());
        Assert.Null(choice.SelectPair().ToSetting());
    }
}
