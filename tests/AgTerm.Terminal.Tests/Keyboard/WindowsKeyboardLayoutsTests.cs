using System.Runtime.Versioning;
using AgTerm.Terminal.Keyboard;

namespace AgTerm.Terminal.Tests.Keyboard;

// These tests load and unload layouts for the whole Windows session, so no test that reads the layout list may run beside them.
[Collection("Windows keyboard layouts")]
[SupportedOSPlatform("windows")]
public class WindowsKeyboardLayoutsTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private readonly WindowsKeyboardLayouts _layouts = new();

    [SkippableFact]
    public void RussianTableGivesCyrillicCharacters()
    {
        using var loaded = TestLayoutLoader.Require(TestLayoutLoader.Russian);
        var table = _layouts.Installed().Single(t => t.Id == TestLayoutLoader.Russian);

        Assert.Equal('п', table.CharFor("KeyG", false));
        Assert.Equal('П', table.CharFor("KeyG", true));
        Assert.Equal('Э', table.CharFor("Quote", true));
        Assert.Equal(' ', table.CharFor("Space", false));
        Assert.Null(table.CharFor("F5", false));
    }

    [SkippableFact]
    public void ReadingTheSameKeyTwiceGivesTheSameCharacter()
    {
        using var loaded = TestLayoutLoader.Require(TestLayoutLoader.Russian);
        var table = _layouts.Installed().Single(t => t.Id == TestLayoutLoader.Russian);

        Assert.Equal(table.CharFor("KeyG", false), table.CharFor("KeyG", false));
    }

    [SkippableFact]
    public void UsLayoutGivesEveryLetterAndDigitOnItsOwnKey()
    {
        var us = _layouts.Installed().FirstOrDefault(t => t.Id == "00000409");
        SkipTestException.If(us is null, "US layout 00000409 is not installed.");

        foreach (var letter in "ABCDEFGHIJKLMNOPQRSTUVWXYZ")
        {
            Assert.Equal(char.ToLowerInvariant(letter), us!.CharFor("Key" + letter, false));
            Assert.Equal(letter, us.CharFor("Key" + letter, true));
        }
        foreach (var digit in "1234567890")
        {
            Assert.Equal(digit, us!.CharFor("Digit" + digit, false));
        }
    }

    [SkippableFact]
    public void DeadKeyIsNullAndLeavesNothingPendingForTheNextKey()
    {
        var before = InstalledLayouts.All().Select(h => h.Hkl).ToList();
        using (var loaded = TestLayoutLoader.Require(TestLayoutLoader.UsInternational))
        {
            var table = _layouts.Installed().Single(t => t.Id == TestLayoutLoader.UsInternational);

            var quote = table.CharFor("Quote", false);
            var e = table.CharFor("KeyE", false);

            output.WriteLine($"loaded by the test: {loaded.LoadedByThisHelper}; Quote: {quote?.ToString() ?? "null"}; KeyE: {e?.ToString() ?? "null"}");
            Assert.Null(quote);
            Assert.Equal('e', e);
        }

        Assert.Equal(before, InstalledLayouts.All().Select(h => h.Hkl));
    }

    [SkippableFact]
    public void EveryInstalledTableIsListedByInstalledInfoWithAName()
    {
        var info = _layouts.InstalledInfo();
        var tables = _layouts.Installed();
        SkipTestException.If(tables.Count == 0, "No keyboard layout is installed on this runner.");

        foreach (var i in info)
        {
            output.WriteLine($"{i.Id} {i.DisplayName}");
        }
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

    [Fact]
    public void ActivatingAnUnknownProfileIsRefused() =>
        Assert.False(_layouts.ActivateProfile("FFFFFFFF"));

    [Fact]
    public void InstalledInfoOffersOnlyRealKlidsThatInstalledAlsoHas()
    {
        var installed = _layouts.Installed().Select(t => t.Id).ToList();

        Assert.All(_layouts.InstalledInfo(), i => Assert.Contains(i.Id, installed));
    }
}
