namespace AgTerm.Terminal.Keyboard;

internal static class DomScanCodes
{
    public static IReadOnlyDictionary<string, int> All { get; } = Build();

    public static int? For(string code) => All.TryGetValue(code, out var scan) ? scan : null;

    private static Dictionary<string, int> Build()
    {
        var keys = new Dictionary<string, int> { ["Backquote"] = 0x29 };
        AddRun(keys, "Digit", "1234567890", 0x02);
        keys["Minus"] = 0x0C;
        keys["Equal"] = 0x0D;
        AddRun(keys, "Key", "QWERTYUIOP", 0x10);
        keys["BracketLeft"] = 0x1A;
        keys["BracketRight"] = 0x1B;
        keys["Backslash"] = 0x2B;
        AddRun(keys, "Key", "ASDFGHJKL", 0x1E);
        keys["Semicolon"] = 0x27;
        keys["Quote"] = 0x28;
        AddRun(keys, "Key", "ZXCVBNM", 0x2C);
        keys["Comma"] = 0x33;
        keys["Period"] = 0x34;
        keys["Slash"] = 0x35;
        keys["IntlBackslash"] = 0x56;
        keys["Space"] = 0x39;
        return keys;
    }

    private static void AddRun(Dictionary<string, int> keys, string prefix, string suffixes, int firstScan)
    {
        for (var i = 0; i < suffixes.Length; i++)
        {
            keys[prefix + suffixes[i]] = firstScan + i;
        }
    }
}
