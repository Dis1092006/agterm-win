using AgTerm.Core.Input;

namespace AgTerm.Core.Tests.Input;

internal sealed class FakeLayoutTable : ILayoutTable
{
    private readonly Dictionary<(string Code, bool Shift), char> keys;

    public FakeLayoutTable(string id, Dictionary<(string Code, bool Shift), char> keys)
    {
        Id = id;
        this.keys = keys;
    }

    public string Id { get; }

    public char? CharFor(string code, bool shift) =>
        keys.TryGetValue((code, shift), out var c) ? c : null;

    public static FakeLayoutTable Empty(string id) => new(id, []);

    public static FakeLayoutTable English() => new("00000409", Build(
        ("KeyG", "gG"), ("KeyH", "hH"), ("KeyB", "bB"), ("KeyD", "dD"), ("KeyT", "tT"), ("KeyN", "nN"),
        ("KeyS", "sS"), ("Quote", "'\""), ("Digit1", "1!"), ("KeyV", "vV"), ("KeyJ", "jJ"), ("Slash", "/?"), ("KeyQ", "qQ"), ("KeyW", "wW")));

    public static FakeLayoutTable Russian() => new("00000419", Build(
        ("KeyG", "пП"), ("KeyH", "рР"), ("KeyB", "иИ"), ("KeyD", "вВ"), ("KeyT", "еЕ"), ("KeyN", "тТ"),
        ("KeyS", "ыЫ"), ("Quote", "эЭ"), ("Digit1", "1!"), ("KeyV", "мМ"), ("Slash", ".,")));

    public static FakeLayoutTable Ukrainian() => new("00000422", Build(
        ("KeyG", "пП"), ("KeyH", "рР"), ("KeyB", "иИ"), ("KeyD", "вВ"), ("KeyT", "еЕ"), ("KeyN", "тТ"),
        ("KeyS", "іІ"), ("Quote", "єЄ"), ("Digit1", "1!"), ("KeyV", "мМ")));

    /// <summary>Thai Kedmanee: KeyJ is a combining mark that joins the character before it into one grapheme.</summary>
    public static FakeLayoutTable Thai() => new("0000041E", Build(
        ("KeyD", "กฏ"), ("KeyJ", "่๋")));

    /// <summary>Hangul jamo on plain keys: the consonant of KeyQ and the vowel of KeyW join into one syllable grapheme.</summary>
    public static FakeLayoutTable Jamo() => new("00000412", Build(
        ("KeyQ", "ᄀᄁ"), ("KeyW", "ᅡᅢ")));

    private static Dictionary<(string, bool), char> Build(params (string Code, string Chars)[] rows)
    {
        var map = new Dictionary<(string, bool), char>();
        foreach (var (code, chars) in rows)
        {
            map[(code, false)] = chars[0];
            map[(code, true)] = chars[1];
        }
        return map;
    }
}
