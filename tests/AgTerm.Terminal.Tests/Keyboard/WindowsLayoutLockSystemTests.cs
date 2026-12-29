using System.Runtime.ExceptionServices;
using System.Runtime.Versioning;
using AgTerm.Core.Input;
using AgTerm.Terminal.Keyboard;

namespace AgTerm.Terminal.Tests.Keyboard;

[Collection("Windows keyboard layouts")]
[SupportedOSPlatform("windows")]
public class WindowsLayoutLockSystemTests
{
    // Windows has a setting "Let me use a different input method for each app window". With it on, a layout belongs
    // to one app and another app's window must never be asked.
    [Theory]
    [InlineData(KeyboardHolder.App, false, LayoutRequest.OwnWindow)]
    [InlineData(KeyboardHolder.App, true, LayoutRequest.OwnWindow)]
    [InlineData(KeyboardHolder.Other, false, LayoutRequest.OtherWindow)]
    [InlineData(KeyboardHolder.Other, true, LayoutRequest.OwnThread)]
    [InlineData(KeyboardHolder.None, false, LayoutRequest.OwnThread)]
    [InlineData(KeyboardHolder.None, true, LayoutRequest.OwnThread)]
    public void The_request_goes_to_the_window_that_has_the_keyboard(
        KeyboardHolder holder, bool layoutPerApp, LayoutRequest expected) =>
        Assert.Equal(expected, WindowsLayoutLockSystem.Route(holder, layoutPerApp));

    [Fact]
    public void An_uninstalled_layout_has_no_profile() =>
        Assert.Null(new WindowsLayoutLockSystem().Profile("0000FFFF"));

    [SkippableFact]
    public void Every_layout_offered_in_the_settings_has_a_profile_whatever_the_case_of_its_id()
    {
        var offered = new WindowsKeyboardLayouts().InstalledInfo();
        SkipTestException.If(offered.Count == 0, "No keyboard layout is installed on this runner.");

        var system = new WindowsLayoutLockSystem();
        Assert.All(offered, layout =>
        {
            Assert.Matches("^[0-9A-F]{8}$", system.Profile(layout.Id));
            Assert.Equal(system.Profile(layout.Id), system.Profile(layout.Id.ToLowerInvariant()));
        });
    }

    [SkippableFact]
    public void The_own_thread_takes_a_layout_when_no_window_can_be_asked()
    {
        var profiles = InstalledLayouts.Selectable().Select(layout => layout.Profile).Distinct().ToList();
        SkipTestException.If(profiles.Count < 2, "This test needs two installed keyboard layouts.");

        // on a thread of its own: the layout of a thread goes away with it
        OnOwnThread(() =>
        {
            foreach (var profile in profiles)
            {
                WindowsLayoutLockSystem.SwitchOwnThread(profile);
                Assert.Equal(profile, WindowsLayoutLockSystem.OwnThreadProfile());
            }
        });
    }

    private static void OnOwnThread(Action work)
    {
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try { work(); }
            catch (Exception ex) { failure = ExceptionDispatchInfo.Capture(ex); }
        });
        thread.Start();
        thread.Join();
        failure?.Throw();
    }
}
