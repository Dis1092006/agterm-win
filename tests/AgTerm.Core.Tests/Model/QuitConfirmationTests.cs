using AgTerm.Core.Model;
using AgTerm.Core.Tests.TestSupport;

namespace AgTerm.Core.Tests.Model;

// Upstream b4460858: QuitPrompt.swift, AppDelegate.applicationShouldTerminate and the setting confirmQuit.
public sealed class QuitConfirmationTests : IDisposable
{
    private readonly string directory = Directory.CreateTempSubdirectory("agterm-quit-confirmation-").FullName;
    private SettingsStore Store => new(directory);
    public void Dispose() => Directory.Delete(directory, recursive: true);

    private int asked;
    private int turnedOff;

    private Task<bool> Confirm(QuitConfirmation quit, bool? confirmQuit, QuitAnswer answer, int openWindows = 1) =>
        quit.ConfirmAsync(confirmQuit, openWindows,
            ask: () => { asked++; return Task.FromResult(answer); },
            turnOff: () => { turnedOff++; return Task.CompletedTask; });

    [Theory]
    [InlineData(1, 1, "This closes 1 window and 1 session, ending all running shells.")]
    [InlineData(2, 0, "This closes 2 windows and 0 sessions, ending all running shells.")]
    public void The_message_counts_what_the_quit_ends(int windows, int sessions, string first)
    {
        Assert.Equal("Quit agterm-win?", QuitPrompt.Title);
        Assert.Equal(first + "\n\nYou can turn this confirmation back on in Settings ▸ General.",
            QuitPrompt.Message(windows, sessions));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(true)]
    public async Task An_absent_or_true_setting_asks(bool? confirmQuit)
    {
        Assert.True(await Confirm(new(), confirmQuit, new(Quit: true, DontAskAgain: false)));

        Assert.Equal(1, asked);
        Assert.Equal(0, turnedOff);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(null, 0)]
    public async Task A_setting_that_is_off_or_no_open_window_quits_without_asking(bool? confirmQuit, int openWindows)
    {
        Assert.True(await Confirm(new(), confirmQuit, new(Quit: false, DontAskAgain: false), openWindows));

        Assert.Equal(0, asked);
    }

    [Theory]
    [InlineData(false, false, 0)]
    [InlineData(false, true, 0)]
    [InlineData(true, true, 1)]
    public async Task Dont_ask_again_counts_only_with_Quit(bool choseQuit, bool dontAskAgain, int expected)
    {
        Assert.Equal(choseQuit, await Confirm(new(), null, new(choseQuit, dontAskAgain)));

        Assert.Equal(expected, turnedOff);
    }

    [Fact]
    public async Task A_quit_while_the_question_is_up_asks_nothing_and_does_not_quit()
    {
        var quit = new QuitConfirmation();
        var answer = new TaskCompletionSource<QuitAnswer>();
        var first = quit.ConfirmAsync(null, 1, () => answer.Task, () => Task.CompletedTask);

        Assert.False(await Confirm(quit, null, new(Quit: true, DontAskAgain: false)));
        Assert.False(await Confirm(quit, false, new(Quit: true, DontAskAgain: false)));
        answer.SetResult(new(Quit: false, DontAskAgain: false));
        Assert.False(await first);

        Assert.Equal(0, asked);
        Assert.True(await Confirm(quit, null, new(Quit: true, DontAskAgain: false)));
        Assert.Equal(1, asked);
    }

    [Fact]
    public async Task A_setting_that_cannot_be_saved_does_not_stop_the_quit()
    {
        var quit = new QuitConfirmation();

        Assert.True(await quit.ConfirmAsync(null, 1,
            () => Task.FromResult(new QuitAnswer(Quit: true, DontAskAgain: true)),
            () => Task.FromException(new IOException("read-only"))));
    }

    [Fact]
    public async Task The_setting_is_on_by_default_and_only_off_is_stored()
    {
        var editor = new SettingsEditor(new SettingsCoordinator(Store));
        var field = Assert.Single(SettingsEditor.Fields, field => field.Key == "confirmQuit");
        Assert.Equal(("General", "Confirm before quitting", SettingControl.Toggle),
            (field.Tab, field.Label, field.Control));
        Assert.True(editor.ToggleValue("confirmQuit"));

        await editor.SetToggleAsync("confirmQuit", false);
        Assert.Contains("\"confirmQuit\":false", File.ReadAllText(Store.FilePath));
        Assert.False(Store.ReadStrict().Settings.ConfirmQuit);
        Assert.NotEqual(new AppSettings(), Store.ReadStrict().Settings);

        await editor.SetToggleAsync("confirmQuit", true);
        Assert.DoesNotContain("confirmQuit", File.ReadAllText(Store.FilePath));
        Assert.Null(Store.ReadStrict().Settings.ConfirmQuit);
    }

    [Fact]
    public void The_setting_is_recorded_as_adopted_from_upstream()
    {
        Assert.Contains("confirmQuit", ParitySurface.Adopted("settings"));
        Assert.DoesNotContain("confirmQuit", ParitySurface.WindowsOnly("settings"));
    }
}
