using System.Text;

namespace AgTerm.Xterm.Tests;

public sealed class TerminalHistoryTests
{
    private static string Replay(TerminalHistory history) => Encoding.UTF8.GetString(history.Replay());

    private static TerminalHistory Fed(int capacity, params string[] chunks)
    {
        var history = new TerminalHistory(capacity);
        foreach (var chunk in chunks) history.Append(Encoding.UTF8.GetBytes(chunk));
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
        history.Append(buffer);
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
        history.Append(euro.AsSpan(0, 1));
        history.Append([euro[1], euro[2], (byte)'x']);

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
