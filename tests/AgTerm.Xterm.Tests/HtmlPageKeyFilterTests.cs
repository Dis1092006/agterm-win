using AgTerm.Core.Keymap;

namespace AgTerm.Xterm.Tests;

public sealed class HtmlPageKeyFilterTests
{
    private const int Tab = 0x09, Escape = 0x1B, F1 = 0x70, F12 = 0x7B, N = 0x4E, X = 0x58;
    private const int Ctrl = 0x11, LeftCtrl = 0xA2, RightCtrl = 0xA3, Alt = 0x12, LeftShift = 0xA0;

    private static readonly PhysicalChord AltN = new(false, true, false, "n");

    private static HtmlPageKeyFilter Filter() => new(chord => chord == AltN);

    [Fact]
    public void AnAppChordIsTakenFromThePage()
    {
        var key = Filter().Down(N, ctrl: false, alt: true, shift: false, switcherActive: false);

        Assert.Equal(new HtmlPageKey(true, HtmlPageKeyCommand.Chord, AltN), key);
    }

    [Fact]
    public void AKeyTheAppDoesNotBindGoesToThePageAsUserInput()
    {
        var filter = Filter();

        Assert.Equal(new HtmlPageKey(false, HtmlPageKeyCommand.None, PageInput: true),
            filter.Down(X, ctrl: false, alt: true, shift: false, switcherActive: false));
        Assert.Equal(new HtmlPageKey(false, HtmlPageKeyCommand.None, PageInput: true),
            filter.Down(F12, ctrl: true, alt: false, shift: false, switcherActive: false));
    }

    [Fact]
    public void AModifierAloneIsNotUserInput()
    {
        var filter = Filter();

        foreach (var modifier in new[] { Ctrl, LeftCtrl, Alt, LeftShift, 0x5B })
            Assert.Equal(new HtmlPageKey(false, HtmlPageKeyCommand.None),
                filter.Down(modifier, ctrl: false, alt: false, shift: false, switcherActive: false));
    }

    [Fact]
    public void TheReleaseOfATakenKeyIsTakenOnce()
    {
        var filter = Filter();
        filter.Down(N, ctrl: false, alt: true, shift: false, switcherActive: false);

        Assert.True(filter.Up(N, switcherActive: false).Swallow);
        Assert.False(filter.Up(N, switcherActive: false).Swallow);
        Assert.False(filter.Up(X, switcherActive: false).Swallow);
    }

    [Fact]
    public void CtrlTabDrivesTheSwitcher()
    {
        var filter = Filter();

        Assert.Equal(new HtmlPageKey(true, HtmlPageKeyCommand.SwitcherTab),
            filter.Down(Tab, ctrl: true, alt: false, shift: false, switcherActive: false));
        Assert.Equal(new HtmlPageKey(true, HtmlPageKeyCommand.SwitcherReverseTab),
            filter.Down(Tab, ctrl: true, alt: false, shift: true, switcherActive: true));
        Assert.Equal(new HtmlPageKey(false, HtmlPageKeyCommand.None, PageInput: true),
            filter.Down(Tab, ctrl: false, alt: false, shift: false, switcherActive: false));
    }

    [Fact]
    public void EscapeIsTakenOnlyWhileTheSwitcherIsOpen()
    {
        var filter = Filter();

        Assert.Equal(new HtmlPageKey(true, HtmlPageKeyCommand.SwitcherEscape),
            filter.Down(Escape, ctrl: true, alt: false, shift: false, switcherActive: true));
        Assert.Equal(new HtmlPageKey(false, HtmlPageKeyCommand.None, PageInput: true),
            filter.Down(Escape, ctrl: false, alt: false, shift: false, switcherActive: false));
    }

    [Fact]
    public void ReleasingCtrlEndsTheSwitcherAndStillReachesThePage()
    {
        var filter = Filter();

        foreach (var ctrl in new[] { Ctrl, LeftCtrl, RightCtrl })
            Assert.Equal(new HtmlPageKey(false, HtmlPageKeyCommand.SwitcherControlReleased),
                filter.Up(ctrl, switcherActive: true));
        Assert.Equal(new HtmlPageKey(false, HtmlPageKeyCommand.None), filter.Up(Ctrl, switcherActive: false));
    }

    [Fact]
    public void AfterItsOwnCtrlTabTheFilterEndsTheSwitchBeforeTheWindowReportsIt()
    {
        var filter = Filter();
        filter.Down(Tab, ctrl: true, alt: false, shift: false, switcherActive: false);
        filter.Up(Tab, switcherActive: false);

        Assert.Equal(HtmlPageKeyCommand.SwitcherControlReleased, filter.Up(LeftCtrl, switcherActive: false).Command);
        Assert.Equal(HtmlPageKeyCommand.None, filter.Up(LeftCtrl, switcherActive: false).Command);
    }

    [Fact]
    public void AfterItsOwnCtrlTabTheFilterTakesEscapeBeforeTheWindowReportsTheSwitch()
    {
        var filter = Filter();
        filter.Down(Tab, ctrl: true, alt: false, shift: false, switcherActive: false);

        Assert.Equal(HtmlPageKeyCommand.SwitcherEscape,
            filter.Down(Escape, ctrl: true, alt: false, shift: false, switcherActive: false).Command);
        Assert.Equal(HtmlPageKeyCommand.None,
            filter.Down(Escape, ctrl: true, alt: false, shift: false, switcherActive: false).Command);
    }

    [Fact]
    public void CtrlShiftF1OpensKeyboardShortcuts()
    {
        var filter = Filter();

        Assert.Equal(new HtmlPageKey(true, HtmlPageKeyCommand.KeyboardShortcuts),
            filter.Down(F1, ctrl: true, alt: false, shift: true, switcherActive: false));
        Assert.False(filter.Down(F1, ctrl: true, alt: true, shift: true, switcherActive: false).Swallow);
    }

    // upstream 00fc83db: the undo chord typed in a page undoes the edit there, not the session close
    [Theory]
    [InlineData(BuiltinAction.UndoClose, true, false, false, "z", true)]
    [InlineData(BuiltinAction.UndoClose, true, false, true, "z", true)]
    [InlineData(BuiltinAction.UndoClose, true, false, false, "y", true)]
    [InlineData(BuiltinAction.UndoClose, false, true, false, "z", false)]
    [InlineData(BuiltinAction.UndoClose, true, true, false, "z", false)]
    [InlineData(BuiltinAction.UndoClose, true, false, true, "u", false)]
    [InlineData(BuiltinAction.NewSession, true, false, false, "z", false)]
    public void ThePageKeepsItsOwnUndoChordFromUndoClose(
        BuiltinAction action, bool ctrl, bool alt, bool shift, string key, bool kept)
    {
        Assert.Equal(kept, HtmlPageKeyFilter.StaysWithPage(action, new PhysicalChord(ctrl, alt, shift, key)));
    }

    // MainWindow is a WinUI type the test project does not compile, so the use of the rule is pinned in its source
    [Fact]
    public void TheWindowAsksWhetherAChordStaysWithThePage()
    {
        var code = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "src", "AgTerm.App", "MainWindow.xaml.cs"));
        var start = code.IndexOf("private bool IsPageAppChord(", StringComparison.Ordinal);
        Assert.True(start >= 0);
        var body = code[start..code.IndexOf("private void OnPageKey(", start, StringComparison.Ordinal)];

        Assert.Contains("!HtmlPageKeyFilter.StaysWithPage(action, physical)", body, StringComparison.Ordinal);
    }
}
