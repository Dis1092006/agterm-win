using AgTerm.Core.Model;
using AgTerm.Core.Protocol;

namespace AgTerm.Core.Tests.Model;

/// <summary>layoutConversionPair, a Windows-only setting: the two keyboard layouts the layout
/// conversion switches between. Absent means automatic.</summary>
public sealed class LayoutConversionPairTests : IDisposable
{
    private readonly string directory = Directory.CreateTempSubdirectory("agterm-layout-pair-").FullName;
    private SettingsStore Store => new(directory);
    public void Dispose() => Directory.Delete(directory, recursive: true);

    [Fact]
    public void The_pair_round_trips_and_is_omitted_when_absent()
    {
        var settings = ControlJson.Deserialize<AppSettings>("""{"layoutConversionPair":["00000409","00000419"],"fontSize":15}""")!;

        Assert.Equal(["00000409", "00000419"], settings.LayoutConversionPair);
        Assert.Contains("\"layoutConversionPair\":[\"00000409\",\"00000419\"]", ControlJson.Serialize(settings));
        Assert.DoesNotContain("layoutConversionPair", ControlJson.Serialize(new AppSettings()));
    }

    [Fact]
    public void An_absent_key_stays_absent_in_the_saved_file()
    {
        File.WriteAllText(Store.FilePath, """{"fontSize":15}""");

        Store.UpdateCurrent(settings => settings with { FontSize = 16 });

        Assert.Contains("\"fontSize\":16", File.ReadAllText(Store.FilePath));
        Assert.DoesNotContain("layoutConversionPair", File.ReadAllText(Store.FilePath));
    }

    [Fact]
    public void The_pair_survives_a_save_and_a_read()
    {
        Store.Save(new AppSettings { LayoutConversionPair = ["00000409", "00000419"] });

        Assert.Equal(["00000409", "00000419"], Store.ReadStrict().Settings.LayoutConversionPair);
    }

    [Fact]
    public void Settings_with_different_pairs_are_not_equal_and_equal_pairs_are()
    {
        var english = new AppSettings { LayoutConversionPair = ["00000409", "00000419"] };

        Assert.Equal(english, new AppSettings { LayoutConversionPair = ["00000409", "00000419"] });
        Assert.NotEqual(english, new AppSettings { LayoutConversionPair = ["00000409", "00000407"] });
        Assert.NotEqual(english, new AppSettings());
    }

    [Fact]
    public void Two_different_layout_identifiers_are_the_effective_pair()
    {
        var settings = new AppSettings { LayoutConversionPair = ["00000409", "0000041a"] };

        Assert.Equal(["00000409", "0000041a"], settings.EffectiveLayoutConversionPair());
    }

    [Fact]
    public void Hex_digits_of_either_case_are_accepted()
    {
        var settings = new AppSettings { LayoutConversionPair = ["0000041A", "0000041b"] };

        Assert.Equal(["0000041A", "0000041b"], settings.EffectiveLayoutConversionPair());
    }

    [Theory]
    [InlineData]
    [InlineData("00000409")]
    [InlineData("00000409", "00000419", "00000407")]
    [InlineData("00000409", "00000409")]
    [InlineData("0000041a", "0000041A")]
    [InlineData("00000409", "en-RU")]
    [InlineData("00000409", "0000419")]
    [InlineData("00000409", "000000419")]
    [InlineData("00000409", "0000041g")]
    [InlineData("00000409", "")]
    [InlineData("00000409", null)]
    public void Anything_but_two_different_layout_identifiers_means_automatic(params string?[] pair)
    {
        Assert.Null(new AppSettings { LayoutConversionPair = pair! }.EffectiveLayoutConversionPair());
    }

    [Fact]
    public void No_pair_means_automatic()
    {
        Assert.Null(new AppSettings().EffectiveLayoutConversionPair());
    }

    [Theory]
    [InlineData("\"00000409\"")]
    [InlineData("3")]
    [InlineData("true")]
    [InlineData("{\"a\":1}")]
    [InlineData("[\"00000409\",3]")]
    [InlineData("[[\"00000409\"],\"00000419\"]")]
    public void A_value_of_the_wrong_shape_reads_as_absent_and_does_not_fail_the_file(string json)
    {
        File.WriteAllText(Store.FilePath, $$"""{"layoutConversionPair":{{json}},"fontSize":15}""");

        var settings = Store.ReadStrict().Settings;

        Assert.Null(settings.LayoutConversionPair);
        Assert.Equal(15, settings.FontSize);
    }

    [Fact]
    public void A_string_that_is_not_valid_text_reads_as_absent_and_keeps_the_other_settings()
    {
        File.WriteAllText(Store.FilePath, """{"fontSize":17,"layoutConversionPair":["\uD800","00000419"]}""");

        var strict = Store.ReadStrict().Settings;
        var startup = Store.Load();

        Assert.Null(strict.LayoutConversionPair);
        Assert.Equal(17, strict.FontSize);
        Assert.Null(startup.LayoutConversionPair);
        Assert.Equal(17, startup.FontSize);
    }

    [Fact]
    public void A_json_null_reads_as_absent()
    {
        File.WriteAllText(Store.FilePath, """{"layoutConversionPair":null,"fontSize":15}""");

        Assert.Null(Store.ReadStrict().Settings.LayoutConversionPair);
    }
}
