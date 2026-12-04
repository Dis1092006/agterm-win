using AgTerm.Core.Input;

namespace AgTerm.Xterm.Tests;

internal sealed class FakeLayoutTable(string id, Dictionary<string, string> keys) : ILayoutTable
{
    public string Id { get; } = id;

    public char? CharFor(string code, bool shift) =>
        keys.TryGetValue(code, out var chars) ? chars[shift ? 1 : 0] : null;

    public static FakeLayoutTable English() => new("00000409", new()
    {
        ["KeyG"] = "gG", ["KeyH"] = "hH", ["KeyB"] = "bB", ["KeyD"] = "dD", ["KeyT"] = "tT", ["KeyN"] = "nN",
        ["KeyS"] = "sS", ["KeyX"] = "xX", ["Space"] = "  ",
    });

    public static FakeLayoutTable Russian(string id = "00000419") => new(id, new()
    {
        ["KeyG"] = "пП", ["KeyH"] = "рР", ["KeyB"] = "иИ", ["KeyD"] = "вВ", ["KeyT"] = "еЕ", ["KeyN"] = "тТ",
        ["KeyS"] = "ыЫ", ["KeyX"] = "чЧ", ["Space"] = "  ",
    });

    public static FakeLayoutTable Ukrainian() => new("00000422", new()
    {
        ["KeyG"] = "пП", ["KeyH"] = "рР", ["KeyB"] = "иИ", ["KeyD"] = "вВ", ["KeyT"] = "еЕ", ["KeyN"] = "тТ",
        ["KeyS"] = "іІ", ["KeyX"] = "чЧ", ["Space"] = "  ",
    });
}

/// <summary>Records every call. Activate behaves as the system does by default: the request is handled and the layout changes.</summary>
internal sealed class FakeKeyboardLayouts : IKeyboardLayouts
{
    private readonly object _lock = new();
    private readonly List<string> _calls = [];

    public FakeKeyboardLayouts()
    {
        OnActivate = id =>
        {
            ActiveNow = new ActiveLayout(id, id[4..] + id[4..]);
            return true;
        };
    }

    public IReadOnlyList<ILayoutTable> InstalledNow { get; set; } = [FakeLayoutTable.English(), FakeLayoutTable.Russian()];

    public ActiveLayout? ActiveNow { get; set; } = new("00000409", "04090409");

    public Func<string, bool> OnActivate { get; set; }

    public string[] Calls
    {
        get { lock (_lock) return [.. _calls]; }
    }

    public IReadOnlyList<ILayoutTable> Installed()
    {
        Record("installed");
        return InstalledNow;
    }

    public IReadOnlyList<KeyboardLayoutInfo> InstalledInfo() => [];

    public ActiveLayout? Active()
    {
        Record("active");
        return ActiveNow;
    }

    public bool Activate(string id)
    {
        Record($"activate:{id}");
        return OnActivate(id);
    }

    public bool ActivateProfile(string profile)
    {
        Record($"profile:{profile}");
        return true;
    }

    private void Record(string call)
    {
        lock (_lock) _calls.Add(call);
    }
}
