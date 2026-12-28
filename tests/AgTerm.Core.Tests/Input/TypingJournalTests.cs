using AgTerm.Core.Input;

namespace AgTerm.Core.Tests.Input;

public class TypingJournalTests
{
    private readonly TypingJournal journal = new();

    private void Type(string code, char c, bool shift = false)
    {
        journal.Keystroke(code, c.ToString(), shift, false, false, false);
        journal.Data(c.ToString());
    }

    private void TypeG() => Type("KeyG", 'g');

    private void PressBackspace() =>
        journal.Keystroke("Backspace", "Backspace", false, false, false, false);

    [Fact]
    public void Keystroke_then_matching_data_appends_an_entry()
    {
        TypeG();
        Assert.Equal([new KeyEntry("KeyG", false, 'g')], journal.Entries);
    }

    [Fact]
    public void Shift_is_stored_in_the_entry()
    {
        Type("KeyG", 'G', shift: true);
        Assert.Equal([new KeyEntry("KeyG", true, 'G')], journal.Entries);
    }

    [Fact]
    public void Data_that_differs_from_the_keystroke_clears()
    {
        TypeG();
        journal.Keystroke("KeyG", "g", false, false, false, false);
        journal.Data("x");
        Assert.Empty(journal.Entries);
    }

    [Fact]
    public void Data_without_a_keystroke_clears()
    {
        journal.ReplaceTail(0, [new KeyEntry("KeyG", false, 'g')]);
        journal.Data("g");
        Assert.Empty(journal.Entries);
    }

    [Fact]
    public void Keystroke_is_consumed_by_its_data()
    {
        TypeG();
        journal.Data("g");
        Assert.Empty(journal.Entries);
    }

    [Fact]
    public void Backspace_removes_the_last_entry()
    {
        TypeG();
        Type("KeyH", 'h');
        PressBackspace();
        journal.Data("\u007f");
        Assert.Equal([new KeyEntry("KeyG", false, 'g')], journal.Entries);
    }

    [Fact]
    public void Backspace_on_an_empty_journal_stays_empty()
    {
        PressBackspace();
        journal.Data("\u007f");
        Assert.Empty(journal.Entries);
    }

    [Fact]
    public void Backspace_on_an_empty_journal_does_not_raise_changed()
    {
        var raised = 0;
        journal.Changed += () => raised++;
        PressBackspace();
        journal.Data("\u007f");
        Assert.Equal(0, raised);
    }

    [Fact]
    public void Del_without_a_backspace_keystroke_clears()
    {
        TypeG();
        journal.Data("\u007f");
        Assert.Empty(journal.Entries);
    }

    [Fact]
    public void Focus_reports_change_nothing()
    {
        TypeG();
        journal.Data("\u001b[I");
        journal.Data("\u001b[O");
        Assert.Equal([new KeyEntry("KeyG", false, 'g')], journal.Entries);
    }

    [Fact]
    public void Focus_report_does_not_consume_the_pending_keystroke()
    {
        journal.Keystroke("KeyG", "g", false, false, false, false);
        journal.Data("\u001b[I");
        journal.Data("g");
        Assert.Equal([new KeyEntry("KeyG", false, 'g')], journal.Entries);
    }

    // Claude Code with "tui": "fullscreen" asks for any-motion mouse tracking, so a pointer that only moves over
    // the pane sends these; SGR is 35 (motion + no button) plus modifier bits, the default encoding adds 32 to each byte
    public static TheoryData<string> PointerMoves => new()
    {
        "\u001b[<35;10;5M",
        "\u001b[<51;120;40M",
        "\u001b[M" + (char)(32 + 35) + (char)(32 + 10) + (char)(32 + 5),
    };

    [Theory]
    [MemberData(nameof(PointerMoves))]
    public void A_pointer_move_without_a_button_changes_nothing(string report)
    {
        TypeG();
        journal.Data(report);
        Assert.Equal([new KeyEntry("KeyG", false, 'g')], journal.Entries);
    }

    [Theory]
    [MemberData(nameof(PointerMoves))]
    public void A_pointer_move_does_not_consume_the_pending_keystroke(string report)
    {
        journal.Keystroke("KeyG", "g", false, false, false, false);
        journal.Data(report);
        journal.Data("g");
        Assert.Equal([new KeyEntry("KeyG", false, 'g')], journal.Entries);
    }

    // a click or a drag can move the caret or select, and the wheel scrolls the prompt off its place
    [Theory]
    [InlineData("\u001b[<0;10;5M")]
    [InlineData("\u001b[<0;10;5m")]
    [InlineData("\u001b[<32;10;5M")]
    [InlineData("\u001b[<64;10;5M")]
    [InlineData("\u001b[<35;10;5")]
    public void Other_mouse_reports_empty_the_journal(string report)
    {
        TypeG();
        journal.Data(report);
        Assert.Empty(journal.Entries);
    }

    [Theory]
    [InlineData("\u001b[D")]
    [InlineData("\r")]
    [InlineData("\t")]
    [InlineData("\u001b")]
    [InlineData("hello")]
    [InlineData("\u001b[<0;10;5M")]
    [InlineData("😀")]
    public void Other_data_clears(string data)
    {
        TypeG();
        journal.Data(data);
        Assert.Empty(journal.Entries);
    }

    [Fact]
    public void Surrogate_pair_matching_its_keystroke_key_clears()
    {
        TypeG();
        journal.Keystroke("KeyG", "😀", false, false, false, false);
        journal.Data("😀");
        Assert.Empty(journal.Entries);
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public void Chord_with_a_modifier_clears(bool ctrl, bool alt, bool meta)
    {
        TypeG();
        journal.Keystroke("KeyG", "g", false, ctrl, alt, meta);
        journal.Data("g");
        Assert.Empty(journal.Entries);
    }

    [Fact]
    public void AltGr_character_clears()
    {
        TypeG();
        journal.Keystroke("KeyE", "€", false, true, true, false);
        journal.Data("€");
        Assert.Empty(journal.Entries);
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public void Backspace_with_a_modifier_clears_instead_of_removing_one(bool ctrl, bool alt, bool meta)
    {
        TypeG();
        Type("KeyH", 'h');
        journal.Keystroke("Backspace", "Backspace", false, ctrl, alt, meta);
        journal.Data("\u007f");
        Assert.Empty(journal.Entries);
    }

    [Fact]
    public void Clear_drops_the_pending_keystroke()
    {
        journal.Keystroke("KeyG", "g", false, false, false, false);
        journal.Clear();
        journal.ReplaceTail(0, [new KeyEntry("KeyA", false, 'a')]);
        journal.Data("g");
        Assert.Empty(journal.Entries);
    }

    [Fact]
    public void ReplaceTail_with_the_journals_own_entries_keeps_them()
    {
        TypeG();
        Type("KeyH", 'h');
        journal.ReplaceTail(0, journal.Entries);
        Assert.Equal([new KeyEntry("KeyG", false, 'g'), new KeyEntry("KeyH", false, 'h')], journal.Entries);
    }

    [Fact]
    public void Entries_cannot_be_mutated_through_a_cast()
    {
        TypeG();
        Assert.False(journal.Entries is List<KeyEntry>);
        Assert.Throws<NotSupportedException>(() => ((IList<KeyEntry>)journal.Entries).Clear());
    }

    [Fact]
    public void Typing_over_the_cap_drops_the_oldest_entries()
    {
        for (var i = 0; i < TypingJournal.Cap + 1; i++)
        {
            Type(i == 1 ? "KeyB" : "KeyA", i == 1 ? 'b' : 'a');
        }
        Assert.Equal(TypingJournal.Cap, journal.Entries.Count);
        Assert.Equal(new KeyEntry("KeyB", false, 'b'), journal.Entries[0]);
    }

    [Fact]
    public void Newer_keystroke_replaces_a_pending_one_without_clearing()
    {
        TypeG();
        journal.Keystroke("ShiftLeft", "Shift", true, false, false, false);
        journal.Keystroke("KeyH", "h", false, false, false, false);
        journal.Data("h");
        Assert.Equal([new KeyEntry("KeyG", false, 'g'), new KeyEntry("KeyH", false, 'h')], journal.Entries);
    }

    [Fact]
    public void Clear_empties_and_raises_changed()
    {
        TypeG();
        var raised = 0;
        journal.Changed += () => raised++;
        journal.Clear();
        Assert.Empty(journal.Entries);
        Assert.Equal(1, raised);
    }

    [Fact]
    public void Clear_on_an_empty_journal_does_not_raise_changed()
    {
        var raised = 0;
        journal.Changed += () => raised++;
        journal.Clear();
        Assert.Equal(0, raised);
    }

    [Fact]
    public void Changed_is_raised_once_per_typed_key_and_backspace_and_clearing_data()
    {
        var raised = 0;
        journal.Changed += () => raised++;
        TypeG();
        Assert.Equal(1, raised);
        PressBackspace();
        journal.Data("\u007f");
        Assert.Equal(2, raised);
        TypeG();
        journal.Data("\r");
        Assert.Equal(4, raised);
    }

    [Fact]
    public void Changed_is_not_raised_by_focus_reports_or_a_keystroke_alone()
    {
        TypeG();
        var raised = 0;
        journal.Changed += () => raised++;
        journal.Keystroke("KeyH", "h", false, false, false, false);
        journal.Data("\u001b[I");
        Assert.Equal(0, raised);
    }

    [Fact]
    public void Data_on_an_empty_journal_does_not_raise_changed()
    {
        var raised = 0;
        journal.Changed += () => raised++;
        journal.Data("\r");
        Assert.Equal(0, raised);
    }

    [Fact]
    public void ReplaceTail_replaces_from_the_index_and_does_not_raise_changed()
    {
        TypeG();
        Type("KeyH", 'h');
        var raised = 0;
        journal.Changed += () => raised++;
        journal.ReplaceTail(1, [new KeyEntry("KeyH", false, 'р'), new KeyEntry("KeyJ", false, 'о')]);
        Assert.Equal(
            [new KeyEntry("KeyG", false, 'g'), new KeyEntry("KeyH", false, 'р'), new KeyEntry("KeyJ", false, 'о')],
            journal.Entries);
        Assert.Equal(0, raised);
    }

    [Fact]
    public void ReplaceTail_at_Count_appends()
    {
        TypeG();
        journal.ReplaceTail(1, [new KeyEntry("KeyH", false, 'h')]);
        Assert.Equal(2, journal.Entries.Count);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(2)]
    public void ReplaceTail_out_of_range_throws(int index)
    {
        TypeG();
        Assert.Throws<ArgumentOutOfRangeException>(() => journal.ReplaceTail(index, []));
    }

    [Fact]
    public void ReplaceTail_is_capped_by_dropping_the_oldest()
    {
        var entries = Enumerable.Range(0, TypingJournal.Cap + 5)
            .Select(i => new KeyEntry("KeyA", false, (char)('a' + i % 26)))
            .ToList();
        journal.ReplaceTail(0, entries);
        Assert.Equal(TypingJournal.Cap, journal.Entries.Count);
        Assert.Equal(entries[5], journal.Entries[0]);
    }
}
