using AgTerm.Core.Input;
using AgTerm.Core.Model;
using AgTerm.Core.Protocol;

namespace AgTerm.Core.Tests.Model;

/// <summary>terminalInputSource: the keyboard layout held while a terminal has the keyboard, and its Settings row.</summary>
public sealed class TerminalInputSourceTests : IDisposable
{
    private const string Us = "00000409";
    private const string Phonetic = "a0000419";
    private static readonly KeyboardLayoutInfo[] Installed = [new(Us, "US"), new("A0000419", "Russian phonetic")];

    private readonly string directory = Directory.CreateTempSubdirectory("agterm-input-source-").FullName;
    private SettingsStore Store => new(directory);
    public void Dispose() => Directory.Delete(directory, recursive: true);

    private SettingsEditor Editor(string? layout)
    {
        Store.Save(new AppSettings { TerminalInputSource = layout });
        return new SettingsEditor(new SettingsCoordinator(Store));
    }

    [Fact]
    public void The_setting_is_stored_under_its_upstream_name_and_left_out_when_off()
    {
        Assert.Contains("\"terminalInputSource\":\"00000409\"",
            ControlJson.Serialize(new AppSettings { TerminalInputSource = Us }));
        Assert.DoesNotContain("terminalInputSource", ControlJson.Serialize(new AppSettings()));
    }

    [Fact]
    public async Task A_layout_that_is_not_installed_is_saved_and_off_removes_the_key()
    {
        var editor = Editor(null);
        await editor.SetAsync("terminalInputSource", "0000040c");
        Assert.Equal("0000040c", Store.ReadStrict().Settings.TerminalInputSource);
        await editor.SetAsync("terminalInputSource", null);
        Assert.DoesNotContain("terminalInputSource", File.ReadAllText(Store.FilePath));
    }

    [Fact]
    public void The_list_starts_with_off_and_then_has_the_installed_layouts()
    {
        Assert.Equal([new(null, "Off"), new(Us, "US"), new("A0000419", "Russian phonetic")],
            Editor(Us).TerminalLayoutChoices(Installed));
    }

    [Fact]
    public void A_saved_layout_that_is_no_longer_installed_stays_at_the_end_of_the_list()
    {
        Assert.Equal(new SettingChoice("0000040c", "0000040c (unavailable)"),
            Editor("0000040c").TerminalLayoutChoices(Installed)[^1]);
    }

    [Fact]
    public void A_saved_layout_in_another_case_is_the_installed_one()
    {
        var editor = Editor(Phonetic);
        Assert.Equal([new(null, "Off"), new(Us, "US"), new(Phonetic, "Russian phonetic")],
            editor.TerminalLayoutChoices(Installed));
        Assert.Equal(Phonetic, editor.ChoiceValue("terminalInputSource"));
    }

    [Fact]
    public void The_row_can_be_reset_only_when_a_layout_is_set()
    {
        Assert.False(Editor(null).CanReset("terminalInputSource"));
        Assert.True(Editor(Us).CanReset("terminalInputSource"));
    }
}
