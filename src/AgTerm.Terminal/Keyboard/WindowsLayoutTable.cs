using System.Collections.Concurrent;
using System.Runtime.Versioning;
using AgTerm.Core.Input;

namespace AgTerm.Terminal.Keyboard;

[SupportedOSPlatform("windows")]
internal sealed class WindowsLayoutTable : ILayoutTable
{
    private const uint VkShift = 0x10;
    private const int KeyStateSize = 256;
    private const byte KeyDown = 0x80;

    private readonly nint _hkl;
    private readonly ConcurrentDictionary<(string Code, bool Shift), char?> _chars = new();

    public WindowsLayoutTable(string id, nint hkl)
    {
        Id = id;
        _hkl = hkl;
    }

    public string Id { get; }

    public char? CharFor(string code, bool shift) =>
        DomScanCodes.For(code) is { } scan
            ? _chars.GetOrAdd((code, shift), _ => Translate((uint)scan, shift))
            : null;

    private char? Translate(uint scan, bool shift)
    {
        var virtualKey = KeyboardNative.MapVirtualKeyExW(scan, KeyboardNative.MapvkVscToVkEx, _hkl);
        if (virtualKey == 0)
        {
            return null;
        }
        var state = new byte[KeyStateSize];
        state[VkShift] = shift ? KeyDown : (byte)0;
        var buffer = new char[4];
        var written = KeyboardNative.ToUnicodeEx(virtualKey, scan, state, buffer, buffer.Length, KeyboardNative.ToUnicodeKeepState, _hkl);
        return ToUnicodeResult.SingleChar(written, buffer);
    }
}
