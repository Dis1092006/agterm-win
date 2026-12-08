using AgTerm.Core.Input;

namespace AgTerm.Core.Tests.Input;

public class LayoutConversionTests
{
    private const string En = "00000409";
    private const string Ru = "00000419";
    private const string Uk = "00000422";
    private const string Th = "0000041E";

    private static readonly Dictionary<char, (string Code, bool Shift)> Keys = new()
    {
        ['g'] = ("KeyG", false),
        ['h'] = ("KeyH", false),
        ['b'] = ("KeyB", false),
        ['d'] = ("KeyD", false),
        ['t'] = ("KeyT", false),
        ['n'] = ("KeyN", false),
        ['v'] = ("KeyV", false),
        ['j'] = ("KeyJ", false),
        ['1'] = ("Digit1", false),
        ['"'] = ("Quote", true),
        ['\''] = ("Quote", false),
        ['/'] = ("Slash", false),
        [' '] = ("Space", false),
    };

    private readonly TypingJournal journal = new();
    private readonly LayoutConversion conversion;
    private readonly IReadOnlyList<ILayoutTable> installed =
        [FakeLayoutTable.English(), FakeLayoutTable.Russian()];

    public LayoutConversionTests() => conversion = new LayoutConversion(journal);

    private void Type(string text)
    {
        foreach (var c in text)
        {
            var (code, shift) = Keys[c];
            Press(code, c, shift);
        }
    }

    private void Press(string code, char c, bool shift = false)
    {
        journal.Keystroke(code, c.ToString(), shift, false, false, false);
        journal.Data(c.ToString());
    }

    private static LineSnapshot Line(string text, bool wrapped = false) => new(text, wrapped);

    private static ActiveLayout? Active(string? id) => id is null ? null : new(id, id[4..] + id[4..]);

    private LayoutStepResult? Convert(string line, string? active = En, bool wrapped = false) =>
        conversion.Step(LayoutStep.Convert, Line(line, wrapped), installed, null, Active(active));

    private LayoutStepResult? Revert(string line, string? active = Ru) =>
        conversion.Step(LayoutStep.Revert, Line(line), installed, null, Active(active));

    private string JournalText() => new(journal.Entries.Select(e => e.Char).ToArray());

    [Fact]
    public void The_series_moves_the_boundary_left_and_back()
    {
        Type("\"ghbdtn vbh");

        Assert.Equal(new LayoutStepResult(3, "мир", Ru, null), Convert("❯ git commit -m \"ghbdtn vbh"));
        conversion.SwitchConfirmed(Active(Ru)!);
        Assert.Equal("\"ghbdtn мир", JournalText());

        Assert.Equal(new LayoutStepResult(11, "Эпривет мир", null, null), Convert("❯ git commit -m \"ghbdtn мир"));
        Assert.Equal("Эпривет мир", JournalText());

        Assert.Equal(new LayoutStepResult(11, "\"ghbdtn мир", null, null), Revert("❯ git commit -m Эпривет мир"));
        Assert.Equal("\"ghbdtn мир", JournalText());

        Assert.Equal(new LayoutStepResult(3, "vbh", null, "04090409"), Revert("❯ git commit -m \"ghbdtn мир"));
        Assert.Equal("\"ghbdtn vbh", JournalText());

        Assert.Null(Revert("❯ git commit -m \"ghbdtn vbh"));
    }

    [Fact]
    public void The_first_word_of_a_fresh_prompt_is_converted()
    {
        Type("ghbdtn");
        Assert.Equal(new LayoutStepResult(6, "привет", Ru, null), Convert("❯ ghbdtn"));
    }

    [Fact]
    public void A_trailing_space_is_kept_and_the_word_before_it_is_converted()
    {
        Type("ghbdtn ");
        Assert.Equal(new LayoutStepResult(7, "привет ", Ru, null), Convert("❯ ghbdtn "));
    }

    [Fact]
    public void Entries_are_converted_in_the_journal()
    {
        Type("ghbdtn");
        Convert("❯ ghbdtn");
        Assert.Equal([new KeyEntry("KeyG", false, 'п')], journal.Entries.Take(1));
    }

    [Fact]
    public void A_line_that_does_not_end_with_the_journal_text_is_left_alone()
    {
        Type("ghbdtn");
        Assert.Null(Convert("❯ "));
    }

    [Fact]
    public void A_stale_snapshot_does_nothing_and_the_next_step_is_the_same_as_without_it()
    {
        Type("ghbdtn");
        var before = journal.Entries.ToArray();

        Assert.Null(Convert("❯ ghbd"));
        Assert.Equal(before, journal.Entries);
        Assert.Equal(new LayoutStepResult(6, "привет", Ru, null), Convert("❯ ghbdtn"));
    }

    [Fact]
    public void A_char_before_the_word_that_is_not_a_space_stops_the_step()
    {
        Type("ghbdtn");
        Assert.Null(Convert("foo€ghbdtn"));
    }

    [Fact]
    public void A_no_break_space_after_the_prompt_marker_counts_as_a_space()
    {
        Type("ghbdtn");
        Assert.Equal(new LayoutStepResult(6, "привет", Ru, null), Convert("❯\u00A0ghbdtn"));
    }

    [Fact]
    public void A_word_in_column_zero_is_converted_when_the_line_is_not_wrapped()
    {
        Type("ghbdtn");
        Assert.Equal(new LayoutStepResult(6, "привет", Ru, null), Convert("ghbdtn", wrapped: false));
    }

    [Fact]
    public void A_word_in_column_zero_of_a_wrapped_line_stops_the_step()
    {
        Type("ghbdtn");
        var before = journal.Entries.ToArray();

        Assert.Null(Convert("ghbdtn", wrapped: true));
        Assert.Equal(before, journal.Entries);
        Assert.Equal(new LayoutStepResult(6, "привет", Ru, null), Convert("ghbdtn", wrapped: false));
    }

    [Fact]
    public void A_word_longer_than_the_visible_line_stops_the_step()
    {
        Type("ghbdtn");
        Assert.Null(Convert("hbdtn"));
    }

    private void TypeRussianPri()
    {
        Press("KeyG", 'п');
        Press("KeyH", 'р');
        Press("KeyB", 'и');
    }

    [Fact]
    public void A_mixed_word_converts_only_the_tail_typed_in_the_last_layout()
    {
        TypeRussianPri();
        Type("/vbh");

        Assert.Equal(new LayoutStepResult(3, "мир", Ru, null), Convert("❯ при/vbh"));
        Assert.Equal("при/мир", JournalText());
    }

    [Fact]
    public void The_rest_of_a_mixed_word_is_the_next_step_and_each_revert_takes_one_step_back()
    {
        TypeRussianPri();
        Type("/vbh");
        Convert("❯ при/vbh");
        conversion.SwitchConfirmed(Active(Ru)!);

        Assert.Equal(new LayoutStepResult(7, "ghb.мир", null, null), Convert("❯ при/мир"));
        Assert.Equal(new LayoutStepResult(7, "при/мир", null, null), Revert("❯ ghb.мир"));
        Assert.Equal(new LayoutStepResult(3, "vbh", null, "04090409"), Revert("❯ при/мир"));
        Assert.Equal("при/vbh", JournalText());
        Assert.Null(Revert("❯ при/vbh"));
    }

    [Fact]
    public void The_second_step_in_a_word_converts_all_that_is_left_of_it()
    {
        Press("KeyG", 'g');
        Press("KeyH", 'р');
        Press("KeyB", 'b');

        Assert.Equal(new LayoutStepResult(1, "и", Ru, null), Convert("❯ gрb"));
        Assert.Equal(new LayoutStepResult(3, "пhи", null, null), Convert("❯ gри"));
        Assert.Equal(new LayoutStepResult(3, "gри", null, null), Revert("❯ пhи"));
        Assert.Equal(new LayoutStepResult(1, "b", null, null), Revert("❯ gри"));
    }

    [Fact]
    public void A_tail_that_would_join_the_untouched_start_of_the_word_into_one_grapheme_is_not_converted()
    {
        IReadOnlyList<ILayoutTable> englishAndJamo = [FakeLayoutTable.English(), FakeLayoutTable.Jamo()];
        Press("KeyQ", 'ᄀ');
        Press("KeyW", 'w');
        var before = journal.Entries.ToArray();

        Assert.Null(conversion.Step(LayoutStep.Convert, Line("❯ ᄀw"), englishAndJamo, null, Active(En)));
        Assert.Equal(before, journal.Entries);
    }

    [Fact]
    public void A_grapheme_in_the_untouched_start_of_the_word_does_not_stop_the_tail()
    {
        Press("KeyD", 'ก');
        Press("KeyJ", '่');
        Press("KeyD", 'd');

        var result = conversion.Step(LayoutStep.Convert, Line("❯ ก่d"), EnglishAndThai(), null, Active(En));

        Assert.Equal(new LayoutStepResult(1, "ก", Th, null), result);
    }

    [Fact]
    public void A_sign_that_becomes_a_letter_belongs_to_the_converted_tail()
    {
        TypeRussianPri();
        Type("'vbh");

        Assert.Equal(new LayoutStepResult(4, "эмир", Ru, null), Convert("❯ при'vbh"));
    }

    [Fact]
    public void A_key_that_both_layouts_give_the_same_does_not_end_the_tail()
    {
        TypeRussianPri();
        Type("/v1bh");

        Assert.Equal(new LayoutStepResult(4, "м1ир", Ru, null), Convert("❯ при/v1bh"));
    }

    [Fact]
    public void A_mixed_word_whose_tail_is_only_signs_is_converted_whole()
    {
        TypeRussianPri();
        Type("/");

        Assert.Equal(new LayoutStepResult(4, "ghb.", null, null), Convert("❯ при/"));
    }

    [Fact]
    public void A_sign_inside_a_word_typed_in_one_layout_is_converted_with_it()
    {
        Type("gh/vb");

        Assert.Equal(new LayoutStepResult(5, "пр.ми", Ru, null), Convert("❯ gh/vb"));
    }

    [Fact]
    public void The_tail_of_a_mixed_word_activates_its_target_layout()
    {
        Press("KeyG", 'g');
        Press("KeyH", 'р');

        Assert.Equal(new LayoutStepResult(1, "h", En, null), Convert("❯ gр", active: Ru));
    }

    [Fact]
    public void The_screen_check_of_a_mixed_word_reads_the_whole_word()
    {
        TypeRussianPri();
        Type("/vbh");

        Assert.Null(Convert("foo€при/vbh"));
        Assert.Null(Convert("❯ пр/vbh"));
    }

    [Fact]
    public void A_revert_of_a_tail_that_fails_the_screen_check_does_nothing()
    {
        TypeRussianPri();
        Type("/vbh");
        Convert("❯ при/vbh");

        Assert.Null(Revert("foo€при/мир"));
        Assert.Equal(new LayoutStepResult(3, "vbh", null, null), Revert("❯ при/мир"));
    }

    [Fact]
    public void A_word_with_an_unexplained_key_is_not_converted_and_the_step_does_not_go_past_it()
    {
        Type("ghbdtn ");
        Press("KeyX", 'x');
        var before = journal.Entries.ToArray();

        Assert.Null(Convert("❯ ghbdtn x"));
        Assert.Null(Convert("❯ ghbdtn x"));
        Assert.Equal(before, journal.Entries);
    }

    [Fact]
    public void An_empty_journal_does_nothing()
    {
        Assert.Null(Convert("❯ "));
    }

    [Fact]
    public void A_journal_of_spaces_only_does_nothing()
    {
        Type("  ");
        Assert.Null(Convert("❯   "));
    }

    [Fact]
    public void A_boundary_at_the_first_entry_does_nothing_and_keeps_the_series()
    {
        Type("ghbdtn");
        Convert("❯ ghbdtn");

        Assert.Null(Convert("❯ привет"));
        Assert.Equal(new LayoutStepResult(6, "ghbdtn", null, null), Revert("❯ привет"));
    }

    [Fact]
    public void A_typed_key_after_a_step_ends_the_series()
    {
        Type("ghbdtn vbh");
        Convert("❯ ghbdtn vbh");
        Type(" vbh");

        Assert.Equal(new LayoutStepResult(3, "мир", Ru, null), Convert("❯ ghbdtn мир vbh"));
    }

    [Fact]
    public void A_typed_key_after_a_step_makes_revert_do_nothing()
    {
        Type("ghbdtn");
        Convert("❯ ghbdtn");
        Type(" ");

        Assert.Null(Revert("❯ привет "));
    }

    [Fact]
    public void Convert_after_a_full_revert_starts_again_from_the_last_word()
    {
        Type("ghbdtn vbh");
        Convert("❯ ghbdtn vbh");
        conversion.SwitchConfirmed(Active(Ru)!);
        Revert("❯ ghbdtn мир", Ru);

        Assert.Equal(new LayoutStepResult(3, "мир", Ru, null), Convert("❯ ghbdtn vbh", En));
    }

    [Fact]
    public void Revert_outside_a_series_does_nothing_and_leaves_the_journal()
    {
        Type("ghbdtn");
        var before = journal.Entries.ToArray();

        Assert.Null(Revert("❯ ghbdtn"));
        Assert.Equal(before, journal.Entries);
    }

    [Fact]
    public void A_revert_that_fails_the_screen_check_keeps_the_boundary()
    {
        Type("ghbdtn vbh");
        Convert("❯ ghbdtn vbh");
        Convert("❯ ghbdtn мир");
        var before = journal.Entries.ToArray();

        Assert.Null(Revert("❯ привет ми"));
        Assert.Equal(before, journal.Entries);
        Assert.Equal(new LayoutStepResult(10, "ghbdtn мир", null, null), Revert("❯ привет мир"));
    }

    [Fact]
    public void A_convert_that_fails_does_not_move_the_boundary_or_end_the_series()
    {
        Type("ghbdtn vbh");
        Convert("❯ ghbdtn vbh");

        Assert.Null(Convert("❯ stale"));
        Assert.Equal(new LayoutStepResult(10, "привет мир", null, null), Convert("❯ ghbdtn мир"));
    }

    [Fact]
    public void A_series_that_cannot_start_does_not_leave_a_series_behind()
    {
        Type("ghbdtn");
        Convert("❯ stale");

        Assert.Null(Revert("❯ ghbdtn"));
    }

    [Fact]
    public void With_one_installed_layout_nothing_is_converted()
    {
        Type("ghbdtn");
        var result = conversion.Step(LayoutStep.Convert, Line("❯ ghbdtn"), [FakeLayoutTable.English()], null, Active(En));

        Assert.Null(result);
        Assert.Equal("ghbdtn", JournalText());
    }

    [Fact]
    public void The_configured_pair_picks_the_target_layout()
    {
        Type("ghbdtn");
        IReadOnlyList<ILayoutTable> three = [FakeLayoutTable.English(), FakeLayoutTable.Russian(), FakeLayoutTable.Ukrainian()];

        var result = conversion.Step(LayoutStep.Convert, Line("❯ ghbdtn"), three, [En, Uk], Active(En));

        Assert.Equal(new LayoutStepResult(6, "привет", Uk, null), result);
    }

    [Fact]
    public void The_layout_is_not_activated_when_it_is_already_the_target()
    {
        Type("ghbdtn");
        Assert.Equal(new LayoutStepResult(6, "привет", null, null), Convert("❯ ghbdtn", Ru));
    }

    [Fact]
    public void Only_the_first_step_activates_a_layout()
    {
        Type("ghbdtn vbh");
        Convert("❯ ghbdtn vbh");

        Assert.Null(Convert("❯ ghbdtn мир", En)?.ActivateLayoutId);
    }

    [Fact]
    public void A_full_revert_restores_the_layout_only_when_it_is_still_the_confirmed_one()
    {
        Type("ghbdtn");
        Convert("❯ ghbdtn");
        conversion.SwitchConfirmed(Active(Ru)!);

        Assert.Equal(new LayoutStepResult(6, "ghbdtn", null, null), Revert("❯ привет", Uk));
    }

    [Fact]
    public void A_full_revert_of_a_series_that_did_not_switch_activates_nothing()
    {
        Press("KeyG", 'g');
        Press("KeyH", 'р');
        Convert("❯ gр");
        conversion.SwitchConfirmed(Active(Ru)!);

        Assert.Equal(new LayoutStepResult(1, "р", null, null), Revert("❯ gh", Ru));
    }

    [Fact]
    public void A_full_revert_without_a_confirmation_when_windows_never_applied_the_switch_restores_the_text_only()
    {
        Type("ghbdtn");
        Convert("❯ ghbdtn");

        Assert.Equal(new LayoutStepResult(6, "ghbdtn", null, null), Revert("❯ привет", En));
    }

    [Fact]
    public void A_full_revert_without_a_confirmation_when_the_user_chose_the_layout_restores_the_text_only()
    {
        Type("ghbdtn");
        Convert("❯ ghbdtn");

        Assert.Equal(new LayoutStepResult(6, "ghbdtn", null, null), Revert("❯ привет", Ru));
    }

    [Fact]
    public void A_confirmation_for_a_layout_the_series_did_not_ask_for_is_ignored()
    {
        Type("ghbdtn");
        Convert("❯ ghbdtn");
        conversion.SwitchConfirmed(Active(Uk)!);

        Assert.Equal(new LayoutStepResult(6, "ghbdtn", null, null), Revert("❯ привет", Uk));
    }

    [Fact]
    public void A_confirmation_outside_a_series_is_ignored()
    {
        Type("ghbdtn");
        conversion.SwitchConfirmed(Active(Ru)!);
        Convert("❯ ghbdtn");

        Assert.Equal(new LayoutStepResult(6, "ghbdtn", null, null), Revert("❯ привет", Ru));
    }

    [Fact]
    public void A_full_revert_with_an_unknown_layout_before_the_series_activates_nothing()
    {
        Type("ghbdtn");
        Convert("❯ ghbdtn", active: null);
        conversion.SwitchConfirmed(Active(Ru)!);

        Assert.Equal(new LayoutStepResult(6, "ghbdtn", null, null), Revert("❯ привет", Ru));
    }

    [Fact]
    public void A_key_that_both_layouts_give_the_same_stays_in_a_converted_word()
    {
        Type("ghbdtn1");
        Assert.Equal(new LayoutStepResult(7, "привет1", Ru, null), Convert("❯ ghbdtn1"));
    }

    [Fact]
    public void A_word_of_keys_that_both_layouts_give_the_same_has_no_target_layout()
    {
        Type(" 1");
        Assert.Equal(new LayoutStepResult(1, "1", null, null), Convert("❯  1"));
    }

    [Fact]
    public void A_confirmation_after_a_later_step_still_counts_for_the_full_revert()
    {
        Type("ghbdtn vbh");
        Convert("❯ ghbdtn vbh");
        Convert("❯ ghbdtn мир");
        conversion.SwitchConfirmed(Active(Ru)!);
        Revert("❯ привет мир");

        Assert.Equal(new LayoutStepResult(3, "vbh", null, "04090409"), Revert("❯ ghbdtn мир"));
    }

    private LayoutStepResult? FullRevertAfterConfirmedSwitch(ActiveLayout before, ActiveLayout confirmed, ActiveLayout atRevert)
    {
        Type("ghbdtn");
        conversion.Step(LayoutStep.Convert, Line("❯ ghbdtn"), installed, null, before);
        conversion.SwitchConfirmed(confirmed);
        return conversion.Step(LayoutStep.Revert, Line("❯ привет"), installed, null, atRevert);
    }

    [Fact]
    public void A_full_revert_restores_the_exact_profile_that_was_active_before_the_series()
    {
        var ru = new ActiveLayout(Ru, "04190419");

        var result = FullRevertAfterConfirmedSwitch(new ActiveLayout(En, "04090809"), ru, ru);

        Assert.Equal(new LayoutStepResult(6, "ghbdtn", null, "04090809"), result);
    }

    [Fact]
    public void A_full_revert_does_not_restore_when_another_profile_of_the_same_layout_is_active()
    {
        var result = FullRevertAfterConfirmedSwitch(new ActiveLayout(En, "04090809"), new ActiveLayout(Ru, "04190419"), new ActiveLayout(Ru, "04190C19"));

        Assert.Equal(new LayoutStepResult(6, "ghbdtn", null, null), result);
    }

    [Fact]
    public void A_full_revert_never_restores_a_profile_when_the_first_step_saw_no_active_layout()
    {
        var ru = new ActiveLayout(Ru, "04190419");
        Type("ghbdtn");
        conversion.Step(LayoutStep.Convert, Line("❯ ghbdtn"), installed, null, null);
        conversion.SwitchConfirmed(ru);

        var result = conversion.Step(LayoutStep.Revert, Line("❯ привет"), installed, null, ru);

        Assert.Equal(new LayoutStepResult(6, "ghbdtn", null, null), result);
    }

    [Fact]
    public void Revert_restores_the_typed_entries_and_does_not_convert_back()
    {
        Press("KeyS", 'і');
        var typed = journal.Entries.ToArray();
        IReadOnlyList<ILayoutTable> three = [FakeLayoutTable.English(), FakeLayoutTable.Russian(), FakeLayoutTable.Ukrainian()];

        conversion.Step(LayoutStep.Convert, Line("❯ і"), three, null, Active(Uk));
        Assert.Equal("s", JournalText());
        conversion.Step(LayoutStep.Revert, Line("❯ s"), three, null, Active(Uk));

        Assert.Equal(typed, journal.Entries);
    }

    private IReadOnlyList<ILayoutTable> EnglishAndThai() => [FakeLayoutTable.English(), FakeLayoutTable.Thai()];

    [Fact]
    public void A_conversion_that_writes_a_multi_char_grapheme_is_not_made()
    {
        Type("dj");
        var before = journal.Entries.ToArray();
        var line = Line("❯ dj");

        Assert.Null(conversion.Step(LayoutStep.Convert, line, EnglishAndThai(), null, Active(En)));
        Assert.Null(conversion.Step(LayoutStep.Convert, line, EnglishAndThai(), null, Active(En)));
        Assert.Equal(before, journal.Entries);
    }

    [Fact]
    public void A_conversion_that_deletes_a_multi_char_grapheme_is_not_made()
    {
        Press("KeyD", 'ก');
        Press("KeyJ", '่');
        var before = journal.Entries.ToArray();

        Assert.Null(conversion.Step(LayoutStep.Convert, Line("❯ ก่"), EnglishAndThai(), null, Active(Th)));
        Assert.Equal(before, journal.Entries);
    }

    [Fact]
    public void A_grapheme_in_the_last_word_leaves_the_words_before_it_alone()
    {
        Type("ghbdtn dj");
        IReadOnlyList<ILayoutTable> three = [FakeLayoutTable.English(), FakeLayoutTable.Russian(), FakeLayoutTable.Thai()];

        Assert.Null(conversion.Step(LayoutStep.Convert, Line("❯ ghbdtn dj"), three, [En, Th], Active(En)));
        Assert.Equal("ghbdtn dj", JournalText());
    }

    [Fact]
    public void A_conversion_that_writes_a_leading_combining_mark_is_not_made()
    {
        Type("j");
        var before = journal.Entries.ToArray();

        Assert.Null(conversion.Step(LayoutStep.Convert, Line("❯ j"), EnglishAndThai(), null, Active(En)));
        Assert.Equal(before, journal.Entries);
    }

    [Fact]
    public void A_conversion_that_deletes_a_leading_combining_mark_is_not_made()
    {
        Press("KeyJ", '่');
        var before = journal.Entries.ToArray();

        Assert.Null(conversion.Step(LayoutStep.Convert, Line("❯ ่"), EnglishAndThai(), null, Active(Th)));
        Assert.Equal(before, journal.Entries);
    }

    [Fact]
    public void The_pty_input_is_the_deletes_and_then_the_text()
    {
        Assert.Equal("\u007f\u007f\u007fab", new LayoutStepResult(3, "ab", null, null).ToPtyInput());
    }
}
