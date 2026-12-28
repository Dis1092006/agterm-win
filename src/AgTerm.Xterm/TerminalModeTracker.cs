using System.Globalization;
using System.Text;

namespace AgTerm.Xterm;

/// <summary>
/// Reads VT output only far enough to know which terminal modes it leaves set, and can write the
/// sequences that set them again. Text, colors and cursor movement are ignored.
/// </summary>
internal sealed class TerminalModeTracker
{
    private const int MaxParameterLength = 256;
    private const byte Esc = 0x1b;

    // the modes xterm.js knows, so that a program that sets any number of others does not grow the list; without
    // 1048, which only saves the cursor, and 2026, which holds the screen back until its end, maybe in the kept output
    private static readonly HashSet<int> TrackedPrivateModes =
        [1, 6, 7, 9, 12, 25, 45, 66, 1000, 1002, 1003, 1004, 1006, 1016, 2004, 2031, 9001];
    private static readonly HashSet<int> TrackedModes = [4, 20];
    // xterm.js holds the current flags and 16 saved ones, and drops the oldest
    private const int MaxKeyboardLevels = 17;
    private static readonly HashSet<int> AlternateScreenModes = [47, 1047, 1049];

    private enum State { Ground, Escape, EscapeIntermediate, Csi, String, StringEscape }

    // in the order of the last change: of the mouse modes, the last one set wins
    private readonly List<(string Name, string Sequence)> _modes = [];
    // the kitty keyboard protocol has one stack of flags per screen
    private readonly List<int> _mainKeyboard = [];
    private readonly List<int> _alternateKeyboard = [];
    private readonly StringBuilder _parameters = new();
    private State _state = State.Ground;

    public bool AlternateScreen { get; private set; }

    public bool BetweenSequences => _state == State.Ground;

    public void Feed(ReadOnlySpan<byte> bytes)
    {
        foreach (var value in bytes) Feed(value);
    }

    public string Prologue()
    {
        var text = new StringBuilder();
        AppendKeyboard(text, _mainKeyboard);
        foreach (var (_, sequence) in _modes) text.Append(sequence);
        if (AlternateScreen)
        {
            text.Append("\x1b[?1049h");
            AppendKeyboard(text, _alternateKeyboard);
        }
        return text.ToString();
    }

    private static void AppendKeyboard(StringBuilder text, List<int> stack)
    {
        foreach (var flags in stack) text.Append(CultureInfo.InvariantCulture, $"\x1b[>{flags}u");
    }

    private void Feed(byte value)
    {
        switch (_state)
        {
            case State.Ground:
                if (value == Esc) _state = State.Escape;
                break;
            case State.Escape:
                StartSequence(value);
                break;
            case State.EscapeIntermediate:
                if (value == Esc) _state = State.Escape;
                else if (value >= 0x30) _state = State.Ground;
                break;
            case State.Csi:
                ReadCsi(value);
                break;
            case State.String:
                if (value == Esc) _state = State.StringEscape;
                else if (value is 0x07 or 0x18 or 0x1a) _state = State.Ground;
                break;
            case State.StringEscape:
                if (value == '\\') _state = State.Ground;
                else StartSequence(value);
                break;
        }
    }

    private void StartSequence(byte value)
    {
        _state = State.Ground;
        switch (value)
        {
            case Esc:
                _state = State.Escape;
                break;
            case (byte)'[':
                _parameters.Clear();
                _state = State.Csi;
                break;
            case (byte)']' or (byte)'P' or (byte)'X' or (byte)'^' or (byte)'_':
                _state = State.String;
                break;
            case >= 0x20 and <= 0x2f:
                _state = State.EscapeIntermediate;
                break;
            case (byte)'c':
                Reset();
                break;
            case (byte)'=':
                Set("keypad", "\x1b=");
                break;
            case (byte)'>':
                Forget("keypad");
                break;
        }
    }

    private void ReadCsi(byte value)
    {
        if (value == Esc)
        {
            _state = State.Escape;
        }
        else if (value is 0x18 or 0x1a)
        {
            _state = State.Ground;
        }
        else if (value is >= 0x40 and <= 0x7e)
        {
            _state = State.Ground;
            RunCsi(_parameters.ToString(), (char)value);
        }
        else if (value >= 0x20 && _parameters.Length < MaxParameterLength)
        {
            _parameters.Append((char)value);
        }
    }

    private void RunCsi(string parameters, char final)
    {
        switch (final)
        {
            case 'h' or 'l' when parameters.StartsWith('?'):
                foreach (var mode in Numbers(parameters[1..])) SetPrivateMode(mode, final);
                break;
            case 'h' or 'l':
                foreach (var mode in Numbers(parameters).Where(TrackedModes.Contains)) Set($"{mode}", $"\x1b[{mode}{final}");
                break;
            case 'q' when parameters.EndsWith(' '):
                Set("cursor", $"\x1b[{parameters}q");
                break;
            case 'p' when parameters == "!":
                SoftReset();
                break;
            case 'm' when parameters.StartsWith('>'):
                SetModifyOtherKeys(Numbers(parameters[1..]));
                break;
            case 'u' when parameters.Length > 0:
                ChangeKeyboard(parameters[0], Numbers(parameters[1..]));
                break;
        }
    }

    private void SetPrivateMode(int mode, char final)
    {
        if (AlternateScreenModes.Contains(mode))
        {
            AlternateScreen = final == 'h';
            return;
        }
        if (TrackedPrivateModes.Contains(mode)) Set($"?{mode}", $"\x1b[?{mode}{final}");
    }

    private void SetModifyOtherKeys(int[] numbers)
    {
        if (numbers.Length == 0 || numbers[0] != 4) return;
        var level = numbers.Length > 1 ? numbers[1] : 0;
        if (level == 0) Forget("modifyOtherKeys");
        else Set("modifyOtherKeys", $"\x1b[>4;{level}m");
    }

    private void ChangeKeyboard(char operation, int[] numbers)
    {
        var stack = AlternateScreen ? _alternateKeyboard : _mainKeyboard;
        var first = numbers.Length > 0 ? numbers[0] : 0;
        switch (operation)
        {
            case '>':
                stack.Add(first);
                if (stack.Count > MaxKeyboardLevels) stack.RemoveAt(0);
                break;
            case '<':
                var count = Math.Min(Math.Max(first, 1), stack.Count);
                stack.RemoveRange(stack.Count - count, count);
                break;
            case '=':
                var current = stack.Count > 0 ? stack[^1] : 0;
                var changed = (numbers.Length > 1 ? numbers[1] : 1) switch
                {
                    2 => current | first,
                    3 => current & ~first,
                    _ => first,
                };
                if (stack.Count > 0) stack[^1] = changed;
                else stack.Add(changed);
                break;
        }
    }

    private void Reset()
    {
        _modes.Clear();
        _mainKeyboard.Clear();
        _alternateKeyboard.Clear();
        AlternateScreen = false;
    }

    // DECSTR: the cursor shows, and insert, origin, cursor key and keypad modes end
    private void SoftReset()
    {
        foreach (var name in (string[])["?25", "?1", "?6", "4", "keypad", "modifyOtherKeys"]) Forget(name);
    }

    private void Set(string name, string sequence)
    {
        Forget(name);
        _modes.Add((name, sequence));
    }

    private void Forget(string name) => _modes.RemoveAll(mode => mode.Name == name);

    private static int[] Numbers(string parameters) =>
        [.. parameters.Split(';').Select(part =>
            int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : 0)];
}
