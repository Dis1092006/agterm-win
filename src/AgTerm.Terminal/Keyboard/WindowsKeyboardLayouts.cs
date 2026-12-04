using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using AgTerm.Core.Input;

namespace AgTerm.Terminal.Keyboard;

[SupportedOSPlatform("windows")]
public sealed class WindowsKeyboardLayouts : IKeyboardLayouts
{
    private const uint SwitchTimeoutMs = 200;

    public IReadOnlyList<ILayoutTable> Installed() =>
        InstalledLayouts.Selectable().Select(h => (ILayoutTable)new WindowsLayoutTable(h.Klid, h.Hkl)).ToList();

    /// <summary>Only layouts with a real KLID: Settings saves the ids from this list.</summary>
    public IReadOnlyList<KeyboardLayoutInfo> InstalledInfo() =>
        LayoutList.Offered(InstalledLayouts.Selectable()).Select(h => new KeyboardLayoutInfo(h.Klid, DisplayName(h.Klid))).ToList();

    public ActiveLayout? Active()
    {
        var focus = FocusWindow();
        if (focus == 0)
        {
            return null;
        }
        var hkl = KeyboardNative.GetKeyboardLayout(KeyboardNative.GetWindowThreadProcessId(focus, out _));
        return new ActiveLayout(Klid.FromHandle(hkl, KeyboardRegistry.KlidOfLayoutId), LayoutHandle.ProfileOf(hkl));
    }

    public bool Activate(string id) => Request(handles => LayoutList.HandleForSelectableKlid(handles, id));

    public bool ActivateProfile(string profile) => Request(handles => LayoutList.HandleForProfile(handles, profile));

    private static bool Request(Func<IReadOnlyList<LayoutHandle>, nint?> choose)
    {
        if (choose(InstalledLayouts.All()) is not { } hkl)
        {
            return false;
        }
        var focus = FocusWindow();
        return focus != 0 && OwnedByThisProcess(focus) && RequestSwitch(focus, hkl);
    }

    /// <summary>The focus window belongs to the calling UI thread, so this is a direct window-procedure call; the timeout only bounds a focus window on another thread of the process.</summary>
    private static bool RequestSwitch(nint focus, nint hkl) =>
        KeyboardNative.SendMessageTimeoutW(
            focus, KeyboardNative.WmInputLangChangeRequest, 0, hkl, KeyboardNative.SmtoAbortIfHung, SwitchTimeoutMs, out _) != 0;

    private static nint FocusWindow()
    {
        var info = new KeyboardNative.GuiThreadInfo { Size = Marshal.SizeOf<KeyboardNative.GuiThreadInfo>() };
        return KeyboardNative.GetGUIThreadInfo(0, ref info) ? info.Focus : 0;
    }

    private static bool OwnedByThisProcess(nint window)
    {
        KeyboardNative.GetWindowThreadProcessId(window, out var processId);
        return processId == Environment.ProcessId;
    }

    private static string DisplayName(string klid)
    {
        var indirect = KeyboardRegistry.Value(klid, "Layout Display Name");
        var resolved = indirect is null ? null : ResolveIndirect(indirect);
        return LayoutList.ChooseDisplayName(resolved, KeyboardRegistry.Value(klid, "Layout Text"), klid);
    }

    private static string? ResolveIndirect(string source)
    {
        var buffer = new char[256];
        return KeyboardNative.SHLoadIndirectString(source, buffer, (uint)buffer.Length, 0) >= 0
            ? new string(buffer).TrimEnd('\0')
            : null;
    }
}
