using AgTerm.Core.Model;
using AgTerm.Core.Protocol;
using AgTerm.Core.Tests.TestSupport;

namespace AgTerm.Core.Tests.Model;

public sealed class TransparencyEffectsTests
{
    private static readonly AppSettings Translucent = new()
    {
        Theme = "Moonwalk", BackgroundOpacity = 0.6, BackgroundBlur = 20, OverlayOpacity = 0.5,
    };

    [Fact]
    public void Transparency_effects_on_show_the_saved_opacity_and_blur()
    {
        Assert.Equal(Translucent, Translucent.ForTransparencyEffects(enabled: true));

        var ignoring = Translucent with { IgnoreReduceTransparency = true };
        Assert.Equal(ignoring, ignoring.ForTransparencyEffects(enabled: true));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(false)]
    public void Transparency_effects_off_make_the_window_opaque_and_keep_every_other_setting(bool? ignore)
    {
        var saved = Translucent with { IgnoreReduceTransparency = ignore };

        Assert.Equal(saved with { BackgroundOpacity = null, BackgroundBlur = null },
            saved.ForTransparencyEffects(enabled: false));
        Assert.Equal(0.6, saved.BackgroundOpacity);
    }

    // Windows draws Acrylic as a solid color while the effects are off, so blur would undo the opacity
    [Fact]
    public void Ignoring_the_switch_keeps_the_opacity_and_drops_the_blur()
    {
        var saved = Translucent with { IgnoreReduceTransparency = true };

        Assert.Equal(saved with { BackgroundBlur = null }, saved.ForTransparencyEffects(enabled: false));
    }

    [Fact]
    public void Ignoring_the_switch_does_not_change_the_panels() =>
        Assert.Equal(1, (Translucent with { IgnoreReduceTransparency = true }).EffectiveOverlayOpacity(false));

    [Fact]
    public void Field_is_absent_by_default_and_round_trips()
    {
        Assert.DoesNotContain("ignoreReduceTransparency", ControlJson.Serialize(new AppSettings()));

        var settings = ControlJson.Deserialize<AppSettings>("""{"ignoreReduceTransparency":true}""")!;
        Assert.True(settings.IgnoreReduceTransparency);
        Assert.Contains("\"ignoreReduceTransparency\":true", ControlJson.Serialize(settings));
        Assert.NotEqual(new AppSettings(), settings);
        Assert.Contains("ignoreReduceTransparency", ParitySurface.Adopted("settings"));
    }

    [Fact]
    public async Task Toggle_stores_true_and_removes_the_key_when_it_is_turned_off()
    {
        var directory = Directory.CreateTempSubdirectory("agterm-transparency-").FullName;
        try
        {
            var store = new SettingsStore(directory);
            var editor = new SettingsEditor(new SettingsCoordinator(store));
            Assert.False(editor.ToggleValue("ignoreReduceTransparency"));

            await editor.SetAsync("ignoreReduceTransparency", true);
            Assert.True(store.Load().IgnoreReduceTransparency);

            await editor.SetAsync("ignoreReduceTransparency", false);
            Assert.DoesNotContain("ignoreReduceTransparency", File.ReadAllText(store.FilePath));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
