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
    public void A_change_of_another_field_keeps_a_pair_whose_text_cannot_be_decoded_as_written()
    {
        File.WriteAllText(Store.FilePath, """{"fontSize":17,"layoutConversionPair":["\uD800","00000419"]}""");

        Store.UpdateCurrent(settings => settings with { FontSize = 18 });

        Assert.Contains("""["\uD800","00000419"]""", File.ReadAllText(Store.FilePath));
        Assert.Equal(18, Store.ReadStrict().Settings.FontSize);
        Assert.Null(Store.ReadStrict().Settings.LayoutConversionPair);
    }

    [Fact]
    public async Task The_editor_saves_another_field_next_to_values_whose_text_cannot_be_decoded()
    {
        File.WriteAllText(Store.FilePath,
            """{"fontSize":17,"layoutConversionPair":["\uD800","00000419"],"someUnknownKey":{"inner":"\uD800"}}""");
        var editor = new SettingsEditor(new SettingsCoordinator(Store));

        await editor.SetAsync("fontSize", 18);

        var saved = File.ReadAllText(Store.FilePath);
        Assert.Contains("""["\uD800","00000419"]""", saved);
        Assert.Contains("""{"inner":"\uD800"}""", saved);
        Assert.Equal(18, Store.ReadStrict().Settings.FontSize);
    }

    [Fact]
    public async Task Automatic_removes_a_pair_whose_text_cannot_be_decoded()
    {
        File.WriteAllText(Store.FilePath, """{"fontSize":17,"layoutConversionPair":["\uD800","00000419"]}""");
        var editor = new SettingsEditor(new SettingsCoordinator(Store));

        await editor.SetLayoutConversionPairAsync(null);

        Assert.DoesNotContain("layoutConversionPair", File.ReadAllText(Store.FilePath));
        Assert.Equal(17, Store.ReadStrict().Settings.FontSize);
    }

    [Theory]
    [InlineData("42")]
    [InlineData("""["00000409","00000419"]""")]
    [InlineData("""["no","such"]""")]
    public async Task Automatic_removes_the_key_whatever_its_stored_value_is(string stored)
    {
        File.WriteAllText(Store.FilePath, $$"""{"fontSize":15,"layoutConversionPair":{{stored}}}""");
        var editor = new SettingsEditor(new SettingsCoordinator(Store));

        await editor.SetLayoutConversionPairAsync(null);

        var saved = File.ReadAllText(Store.FilePath);
        Assert.DoesNotContain("layoutConversionPair", saved);
        Assert.Equal(15, Store.ReadStrict().Settings.FontSize);
    }

    [Theory]
    [InlineData("""{"fontSize":15,"layoutConversionPair":42}""", true)]
    [InlineData("""{"layoutConversionPair":["00000409","00000419"]}""", true)]
    [InlineData("""{"fontSize":15}""", false)]
    public void The_editor_knows_whether_the_file_has_the_key_whatever_its_value(string file, bool stored)
    {
        File.WriteAllText(Store.FilePath, file);

        Assert.Equal(stored, new SettingsEditor(new SettingsCoordinator(Store)).HasStoredLayoutConversionPair);
    }

    [Fact]
    public async Task The_editor_has_no_stored_pair_after_the_reset_and_has_one_after_a_pick()
    {
        File.WriteAllText(Store.FilePath, """{"layoutConversionPair":42}""");
        var editor = new SettingsEditor(new SettingsCoordinator(Store));

        await editor.SetLayoutConversionPairAsync(null);
        Assert.False(editor.HasStoredLayoutConversionPair);

        await editor.SetLayoutConversionPairAsync(["00000409", "00000419"]);
        Assert.True(editor.HasStoredLayoutConversionPair);
    }

    [Fact]
    public void A_reset_of_a_wrong_stored_value_is_not_a_conflict()
    {
        File.WriteAllText(Store.FilePath, """{"fontSize":15}""");
        var baseline = Store.ReadStrict();
        File.WriteAllText(Store.FilePath, """{"fontSize":15,"layoutConversionPair":42}""");

        Store.Update(baseline, settings => settings, reset: ["layoutConversionPair"]);

        Assert.DoesNotContain("layoutConversionPair", File.ReadAllText(Store.FilePath));
    }

    [Fact]
    public void A_reset_of_a_valid_pair_written_after_the_snapshot_is_still_a_conflict()
    {
        File.WriteAllText(Store.FilePath, """{"layoutConversionPair":["00000409","00000419"]}""");
        var baseline = Store.ReadStrict();
        File.WriteAllText(Store.FilePath, """{"layoutConversionPair":["00000409","00000407"]}""");

        Assert.Throws<SettingsConflictException>(() => Store.Update(baseline,
            settings => settings with { LayoutConversionPair = null }, reset: ["layoutConversionPair"]));
    }

    [Fact]
    public async Task A_change_of_another_field_leaves_a_wrong_value_untouched()
    {
        File.WriteAllText(Store.FilePath, """{"fontSize":15,"layoutConversionPair":42}""");
        var editor = new SettingsEditor(new SettingsCoordinator(Store));

        await editor.SetAsync("fontSize", 16d);

        Assert.Contains("\"layoutConversionPair\":42", File.ReadAllText(Store.FilePath));
    }

    [Fact]
    public async Task Automatic_with_no_key_leaves_the_file_as_it_was()
    {
        File.WriteAllText(Store.FilePath, """{"fontSize":15}""");
        var editor = new SettingsEditor(new SettingsCoordinator(Store));

        await editor.SetLayoutConversionPairAsync(null);

        Assert.Equal("""{"fontSize":15}""", File.ReadAllText(Store.FilePath));
    }

    [Fact]
    public void A_json_null_reads_as_absent()
    {
        File.WriteAllText(Store.FilePath, """{"layoutConversionPair":null,"fontSize":15}""");

        Assert.Null(Store.ReadStrict().Settings.LayoutConversionPair);
    }
}
