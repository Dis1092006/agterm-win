using System.Runtime.Versioning;
using AgTerm.Terminal.Keyboard;

namespace AgTerm.Terminal.Tests.Keyboard;

[SupportedOSPlatform("windows")]
public class WindowsKeyboardLayoutsTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private readonly WindowsKeyboardLayouts _layouts = new();

    [LiveLayoutFact]
    public void RussianTableGivesCyrillicCharacters()
    {
        using var loaded = TestLayoutLoader.TryLoad(TestLayoutLoader.Russian);
        var table = _layouts.Installed().Single(t => t.Id == TestLayoutLoader.Russian);

        Assert.Equal('п', table.CharFor("KeyG", false));
        Assert.Equal('П', table.CharFor("KeyG", true));
        Assert.Equal('Э', table.CharFor("Quote", true));
        Assert.Equal(' ', table.CharFor("Space", false));
        Assert.Null(table.CharFor("F5", false));
    }

    [LiveLayoutFact]
    public void ReadingTheSameKeyTwiceGivesTheSameCharacter()
    {
        using var loaded = TestLayoutLoader.TryLoad(TestLayoutLoader.Russian);
        var table = _layouts.Installed().Single(t => t.Id == TestLayoutLoader.Russian);

        Assert.Equal(table.CharFor("KeyG", false), table.CharFor("KeyG", false));
    }

    [Fact]
    public void EveryInstalledTableIsListedByInstalledInfoWithAName()
    {
        var info = _layouts.InstalledInfo();
        var tables = _layouts.Installed();

        foreach (var i in info)
        {
            output.WriteLine($"{i.Id} {i.DisplayName}");
        }
        Assert.NotEmpty(tables);
        Assert.Equal(tables.Select(t => t.Id), info.Select(i => i.Id));
        Assert.All(info, i => Assert.False(string.IsNullOrWhiteSpace(i.DisplayName)));
        Assert.Equal(tables.Count, tables.Select(t => t.Id.ToUpperInvariant()).Distinct().Count());
    }

    [Fact]
    public void AnUnknownKeyHasNoCharacterInAnyInstalledLayout() =>
        Assert.All(_layouts.Installed(), t => Assert.Null(t.CharFor("F5", true)));

    [Fact]
    public void ActivatingAnUninstalledLayoutIsRefused() =>
        Assert.False(_layouts.Activate("0000FFFF"));
}
