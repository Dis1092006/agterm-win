using System.Text;

namespace AgTerm.Xterm.Tests;

public sealed class TerminalHistoryTests
{
    private static string Replay(TerminalHistory history) => string.Concat(history.Replay().Select(segment => Encoding.UTF8.GetString(segment.Output)));

    private static TerminalHistory Fed(int capacity, params string[] chunks)
    {
        var history = new TerminalHistory(capacity);
        foreach (var chunk in chunks) history.Append(Encoding.UTF8.GetBytes(chunk), 80, 24);
        return history;
    }

    [Fact]
    public void Output_below_the_capacity_replays_verbatim()
    {
        var history = Fed(100, "one\r\n", "\x1b[31mtwo", "\x1b[0m");

        Assert.Equal("one\r\n\x1b[31mtwo\x1b[0m", Replay(history));
        Assert.False(history.IsTrimmed);
    }

    [Fact]
    public void Appended_bytes_are_copied()
    {
        var history = new TerminalHistory(100);
        var buffer = "abc"u8.ToArray();
        history.Append(buffer, 80, 24);
        buffer[0] = (byte)'z';

        Assert.Equal("abc", Replay(history));
    }

    [Fact]
    public void Output_over_the_capacity_drops_the_oldest_bytes()
    {
        var history = Fed(6, "aaaa", "bbbb", "cc");

        Assert.Equal("bbbbcc", Replay(history));
        Assert.True(history.IsTrimmed);
    }

    [Fact]
    public void One_chunk_over_the_capacity_keeps_its_end() =>
        Assert.Equal("6789", Replay(Fed(4, "0123456789")));

    [Theory]
    [InlineData("\x1b[38;5;1", "2mred", "red")]
    [InlineData("\x1b]0;ti", "tle\x07text", "text")]
    [InlineData("\x1b]0;ti", "tle\x1b\\text", "text")]
    [InlineData("\x1bPq##", "##\x1b\\text", "text")]
    [InlineData("\x1b(", "Btext", "text")]
    public void The_cut_never_lands_inside_a_control_sequence(string dropped, string rest, string kept) =>
        Assert.Equal(kept, Replay(Fed(rest.Length, dropped, rest)));

    [Fact]
    public void The_cut_never_lands_inside_a_character()
    {
        var history = new TerminalHistory(3);
        var euro = "€"u8.ToArray();
        history.Append(euro.AsSpan(0, 1), 80, 24);
        history.Append([euro[1], euro[2], (byte)'x'], 80, 24);

        Assert.Equal("x", Replay(history));
    }

    [Theory]
    [InlineData("\x1b[?9001h\x1b[?1004h", "\x1b[?9001h\x1b[?1004h")]
    [InlineData("\x1b[?2004h\x1b[?2004l", "\x1b[?2004l")]
    [InlineData("\x1b[?1000;1006h", "\x1b[?1000h\x1b[?1006h")]
    [InlineData("\x1b[?25l", "\x1b[?25l")]
    [InlineData("\x1b[4h", "\x1b[4h")]
    [InlineData("\x1b=", "\x1b=")]
    [InlineData("\x1b=\x1b>", "")]
    [InlineData("\x1b[5 q", "\x1b[5 q")]
    [InlineData("\x1b[>4;2m", "\x1b[>4;2m")]
    [InlineData("\x1b[>4;2m\x1b[>4m", "")]
    [InlineData("\x1b[>5u", "\x1b[>5u")]
    [InlineData("\x1b[>5u\x1b[>1u\x1b[<u", "\x1b[>5u")]
    [InlineData("\x1b[>5u\x1b[<1u", "")]
    [InlineData("\x1b[>1u\x1b[=4;2u", "\x1b[>5u")]
    [InlineData("\x1b[?2004h\x1b[>5u\x1b=\x1b" + "c", "")]
    [InlineData("\x1b[?1049h", "\x1b[?1049h")]
    [InlineData("\x1b[?1049h\x1b[?1049l", "")]
    [InlineData("\x1b[>1u\x1b[?1049h\x1b[>5u", "\x1b[>1u\x1b[?1049h\x1b[>5u")]
    [InlineData("\x1b[?1048h\x1b[?2026h\x1b[31mtext", "")]
    public void Modes_set_in_the_dropped_output_are_set_again_before_the_kept_output(string dropped, string prologue) =>
        Assert.Equal(prologue + "tail", Replay(Fed(4, dropped, "tail")));

    [Fact]
    public void A_program_that_only_pushes_keyboard_flags_does_not_grow_the_replay()
    {
        // xterm.js keeps the current flags and 16 saved ones per screen
        var pushes = Enumerable.Range(1, 1000).Select(i => $"\x1b[>{i}u").ToArray();

        Assert.Equal(string.Concat(pushes.TakeLast(17)) + "tail", Replay(Fed(4, [.. pushes, "tail"])));
    }

    [Fact]
    public void Modes_the_renderer_does_not_know_are_not_kept()
    {
        var unknown = Enumerable.Range(3000, 1000).Select(i => $"\x1b[?{i}h\x1b[{i}h").ToArray();

        Assert.Equal("\x1b[?2004htail", Replay(Fed(4, [.. unknown, "\x1b[?2004h", "tail"])));
    }

    [Fact]
    public void Output_is_split_where_the_grid_changed()
    {
        var history = new TerminalHistory(100);
        history.Append("a"u8, 80, 24);
        history.Append("b"u8, 80, 24);
        history.Append("c"u8, 80, 10);

        Assert.Equal([(80, 24, "ab"), (80, 10, "c")], Segments(history));
    }

    [Fact]
    public void The_first_kept_output_and_the_restored_modes_take_the_grid_of_that_output()
    {
        var history = new TerminalHistory(4);
        history.Append("\x1b[?2004h"u8, 80, 24);
        history.Append("ab"u8, 100, 30);
        history.Append("cd"u8, 80, 10);

        Assert.Equal([(100, 30, "\x1b[?2004hab"), (80, 10, "cd")], Segments(history));
    }

    private static IEnumerable<(int, int, string)> Segments(TerminalHistory history) =>
        history.Replay().Select(segment => (segment.Cols, segment.Rows, Encoding.UTF8.GetString(segment.Output)));

    [Fact]
    public void The_order_of_the_last_changes_is_kept() =>
        Assert.Equal("\x1b[?1003h\x1b[?1000htail", Replay(Fed(4, "\x1b[?1000h\x1b[?1003h\x1b[?1000h", "tail")));

    [Fact]
    public void A_mode_in_the_kept_output_is_not_set_twice() =>
        Assert.Equal("\x1b[?2004h", Replay(Fed(8, "12", "\x1b[?2004h")));

    [Theory]
    [InlineData("\x1b[?1049h", "tail", true)]
    [InlineData("xx", "\x1b[?1049h", true)]
    [InlineData("\x1b[?1049h", "\x1b[?1049l", false)]
    [InlineData("xx", "tail", false)]
    public void Reports_whether_the_alternate_screen_is_shown(string first, string second, bool expected) =>
        Assert.Equal(expected, Fed(8, first, second).ShowsAlternateScreen);
}
