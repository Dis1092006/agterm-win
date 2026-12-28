using System.Runtime.InteropServices;

namespace AgTerm.Terminal.Keyboard;

/// <summary>user32 and shlwapi calls for reading keyboard layouts. The app never loads a layout the user has not installed.</summary>
internal static class KeyboardNative
{
    internal const uint MapvkVscToVkEx = 3;

    /// <summary>ToUnicodeEx flag: leave the keyboard state and a pending dead key of the user alone.</summary>
    internal const uint ToUnicodeKeepState = 4;

    internal const uint WmInputLangChangeRequest = 0x50;
    internal const uint SmtoAbortIfHung = 0x0002;
    private const uint SpiGetThreadLocalInputSettings = 0x104E;

    [StructLayout(LayoutKind.Sequential)]
    internal struct GuiThreadInfo
    {
        public int Size;
        public uint Flags;
        public IntPtr Active;
        public IntPtr Focus;
        public IntPtr Capture;
        public IntPtr MenuOwner;
        public IntPtr MoveSize;
        public IntPtr Caret;
        public int CaretLeft;
        public int CaretTop;
        public int CaretRight;
        public int CaretBottom;
    }

    [DllImport("user32.dll")]
    internal static extern int GetKeyboardLayoutList(int count, [Out] IntPtr[]? list);

    [DllImport("user32.dll")]
    internal static extern IntPtr GetKeyboardLayout(uint threadId);

    [DllImport("user32.dll")]
    internal static extern bool GetGUIThreadInfo(uint threadId, ref GuiThreadInfo info);

    [DllImport("user32.dll")]
    internal static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("user32.dll")]
    internal static extern IntPtr SendMessageTimeoutW(
        IntPtr window, uint message, IntPtr wParam, IntPtr lParam, uint flags, uint timeoutMs, out IntPtr result);

    [DllImport("user32.dll")]
    internal static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    internal static extern bool PostMessageW(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    internal static extern IntPtr ActivateKeyboardLayout(IntPtr layout, uint flags);

    [DllImport("user32.dll")]
    private static extern bool SystemParametersInfoW(uint action, uint param, out int value, uint update);

    /// <summary>The Windows setting "Let me use a different input method for each app window".</summary>
    internal static bool LayoutPerApp() =>
        SystemParametersInfoW(SpiGetThreadLocalInputSettings, 0, out var value, 0) && value != 0;

    [DllImport("user32.dll")]
    internal static extern uint MapVirtualKeyExW(uint code, uint mapType, IntPtr layout);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    internal static extern int ToUnicodeEx(
        uint virtualKey, uint scanCode, byte[] keyState, [Out] char[] buffer, int bufferSize, uint flags, IntPtr layout);

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    internal static extern int SHLoadIndirectString(string source, [Out] char[] outBuffer, uint outBufferSize, IntPtr reserved);
}
