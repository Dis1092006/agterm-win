using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace AgTerm.Terminal.Keyboard;

/// <summary>The window that has the keyboard, in any app, and the layout requests to it.</summary>
[SupportedOSPlatform("windows")]
internal static class KeyboardWindow
{
    private const uint SwitchTimeoutMs = 200;

    /// <summary>Zero when no window has the keyboard, which happens for a moment while it moves.</summary>
    public static nint Focus()
    {
        var info = new KeyboardNative.GuiThreadInfo { Size = Marshal.SizeOf<KeyboardNative.GuiThreadInfo>() };
        return KeyboardNative.GetGUIThreadInfo(0, ref info) ? info.Focus : 0;
    }

    /// <summary>The focus window, or the foreground window when that app has no focus window.</summary>
    public static nint FocusOrForeground() => Focus() is var focus and not 0 ? focus : KeyboardNative.GetForegroundWindow();

    public static bool OwnedByThisProcess(nint window)
    {
        KeyboardNative.GetWindowThreadProcessId(window, out var processId);
        return processId == Environment.ProcessId;
    }

    public static nint LayoutOf(nint window) =>
        KeyboardNative.GetKeyboardLayout(KeyboardNative.GetWindowThreadProcessId(window, out _));

    /// <summary>The focus window belongs to the calling UI thread, so this is a direct window-procedure call; the timeout only bounds a focus window on another thread of the process.</summary>
    public static bool RequestSwitch(nint window, nint hkl) =>
        KeyboardNative.SendMessageTimeoutW(
            window, KeyboardNative.WmInputLangChangeRequest, 0, hkl, KeyboardNative.SmtoAbortIfHung, SwitchTimeoutMs, out _) != 0;

    /// <summary>For a window of another app: posted, so an app that does not answer cannot hold us.</summary>
    public static void PostSwitch(nint window, nint hkl) =>
        KeyboardNative.PostMessageW(window, KeyboardNative.WmInputLangChangeRequest, 0, hkl);
}
