using System.Runtime.Versioning;
using AgTerm.Core.Input;

namespace AgTerm.Terminal.Keyboard;

/// <summary>Who is asked to change the layout.</summary>
public enum LayoutRequest { OwnWindow, OtherWindow, OwnThread }

/// <summary>
/// The Windows side of the terminalInputSource lock. Call it on the UI thread.
/// Windows changes a layout only in the window that has the keyboard: once another app has it, a request to our own
/// window or thread does nothing there. So the earlier layout is asked for in that app's window, with the message
/// Windows itself sends for Win+Space. An app that runs as administrator does not take messages from us and keeps
/// the locked layout.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsLayoutLockSystem : ITerminalLayoutSystem
{
    public KeyboardHolder Holder() => KeyboardWindow.FocusOrForeground() switch
    {
        0 => KeyboardHolder.None,
        var window => KeyboardWindow.OwnedByThisProcess(window) ? KeyboardHolder.App : KeyboardHolder.Other,
    };

    public string? Profile(string layoutId) =>
        LayoutList.HandleForSelectableKlid(InstalledLayouts.All(), layoutId) is { } hkl ? LayoutHandle.ProfileOf(hkl) : null;

    /// <summary>The layout of our window with the keyboard. When another app has the keyboard, our own thread still
    /// has the locked layout, so the lock sees that the earlier one has to be returned.</summary>
    public string Current() => Holder() == KeyboardHolder.App
        ? LayoutHandle.ProfileOf(KeyboardWindow.LayoutOf(KeyboardWindow.FocusOrForeground()))
        : OwnThreadProfile();

    public void Switch(string profile)
    {
        switch (Route(Holder(), KeyboardNative.LayoutPerApp()))
        {
            case LayoutRequest.OwnWindow:
                if (Handle(profile) is { } own) KeyboardWindow.RequestSwitch(KeyboardWindow.FocusOrForeground(), own);
                break;
            case LayoutRequest.OtherWindow:
                if (Handle(profile) is { } other) KeyboardWindow.PostSwitch(KeyboardWindow.FocusOrForeground(), other);
                break;
            default:
                SwitchOwnThread(profile);
                break;
        }
    }

    internal static LayoutRequest Route(KeyboardHolder holder, bool layoutPerApp) => holder switch
    {
        KeyboardHolder.App => LayoutRequest.OwnWindow,
        KeyboardHolder.Other when !layoutPerApp => LayoutRequest.OtherWindow,
        _ => LayoutRequest.OwnThread,
    };

    internal static void SwitchOwnThread(string profile)
    {
        if (Handle(profile) is { } hkl) KeyboardNative.ActivateKeyboardLayout(hkl, 0);
    }

    internal static string OwnThreadProfile() => LayoutHandle.ProfileOf(KeyboardNative.GetKeyboardLayout(0));

    private static nint? Handle(string profile) => LayoutList.HandleForProfile(InstalledLayouts.All(), profile);
}
