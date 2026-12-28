using AgTerm.Core.Input;

namespace AgTerm.Xterm.Tests;

public class TerminalPaneLayoutConversionTests
{
    private const string Del6 = "\u007f\u007f\u007f\u007f\u007f\u007f";
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(30);

    private static readonly Dictionary<char, string> Codes = new()
    {
        ['g'] = "KeyG", ['h'] = "KeyH", ['b'] = "KeyB", ['d'] = "KeyD", ['t'] = "KeyT", ['n'] = "KeyN",
        ['s'] = "KeyS", [' '] = "Space", ['x'] = "KeyX",
    };

    private readonly object _lock = new();
    private readonly List<string> _writes = [];
    private readonly FakeKeyboardLayouts _layouts = new();
    private readonly PaneInput _input;
    private readonly PaneLayoutConversion _pane;
    private int _failedEvents;
    private string? _lockedLayout;

    public TerminalPaneLayoutConversionTests()
    {
        _input = new PaneInput(Write);
        _input.WriteFailed += () => Interlocked.Increment(ref _failedEvents);
        _pane = new PaneLayoutConversion(_input, _layouts, () => null, () => _lockedLayout);
    }

    private Func<string, bool> Writer { get; set; } = _ => true;

    private string[] Writes
    {
        get { lock (_lock) return [.. _writes]; }
    }

    private string Journal => new(_pane.JournalEntries.Select(e => e.Char).ToArray());

    private static bool IsSwitch(string call) => call.StartsWith("activate") || call.StartsWith("profile");

    private static void Join(Task task, string what) =>
        Assert.True(task.Wait(Budget), $"timed out waiting for {what}");

    private bool Write(string text)
    {
        lock (_lock) _writes.Add(text);
        return Writer(text);
    }

    private void Type(string text)
    {
        foreach (var c in text)
        {
            _pane.KeyTyped(Codes[c], c.ToString(), false, false, false, false);
            _input.Typed(c.ToString());
        }
    }

    private AtomicWrite Convert(string line) => _pane.RunStep(LayoutStep.Convert, new LineSnapshot(line, false));

    private AtomicWrite Revert(string line) => _pane.RunStep(LayoutStep.Revert, new LineSnapshot(line, false));

    [Fact]
    public void A_convert_step_deletes_the_word_writes_the_other_layout_and_switches_to_it()
    {
        Type("ghbdtn");

        var outcome = Convert("❯ ghbdtn");

        Assert.Equal(AtomicWrite.Written, outcome);
        Assert.Equal(["g", "h", "b", "d", "t", "n", Del6 + "привет"], Writes);
        Assert.Equal(["activate:00000419"], _layouts.Calls.Where(IsSwitch));
    }

    [Fact]
    public void A_locked_terminal_layout_stays_while_the_text_is_converted_and_reverted()
    {
        _lockedLayout = "00000409";
        Type("ghbdtn");

        Assert.Equal(AtomicWrite.Written, Convert("❯ ghbdtn"));
        Assert.Equal(AtomicWrite.Written, Revert("❯ привет"));

        Assert.Equal([Del6 + "привет", Del6 + "ghbdtn"], Writes[6..]);
        Assert.DoesNotContain(_layouts.Calls, IsSwitch);
    }

    [Fact]
    public void A_locked_layout_that_is_not_installed_locks_nothing()
    {
        _lockedLayout = "0000040c";
        Type("ghbdtn");

        Convert("❯ ghbdtn");

        Assert.Equal(["activate:00000419"], _layouts.Calls.Where(IsSwitch));
    }

    [Fact]
    public void A_key_typed_after_a_step_reaches_the_pty_after_the_replacement()
    {
        Type("ghbdtn");
        Convert("❯ ghbdtn");

        Type("x");

        Assert.Equal([Del6 + "привет", "x"], Writes[6..]);
    }

    [Fact]
    public void A_trailing_space_of_the_line_survives_and_the_step_converts()
    {
        Type("ghbdtn ");

        var outcome = Convert("❯ ghbdtn ");

        Assert.Equal(AtomicWrite.Written, outcome);
        Assert.Equal(new string('\u007f', 7) + "привет ", Writes[^1]);
    }

    [Fact]
    public void A_failed_write_empties_the_journal_and_leaves_the_layout_alone()
    {
        Type("ghbdtn");
        Writer = text => !text.StartsWith('\u007f');

        var outcome = Convert("❯ ghbdtn");

        Assert.Equal(AtomicWrite.Failed, outcome);
        Assert.Equal("", Journal);
        Assert.DoesNotContain(_layouts.Calls, IsSwitch);
        var attempts = Writes.Length;
        Assert.Equal(AtomicWrite.Nothing, Convert("❯ ghbdtn"));
        Assert.Equal(attempts, Writes.Length);
    }

    [Fact]
    public void A_key_with_no_data_then_a_paste_of_the_same_character_is_not_a_typed_key()
    {
        _pane.KeyTyped("KeyG", "g", false, false, false, false);
        _pane.Pasted();
        _input.Typed("g");

        Assert.Equal("", Journal);
        Assert.Equal(AtomicWrite.Nothing, Convert("❯ g"));
        Assert.DoesNotContain(Writes, w => w.StartsWith('\u007f'));
    }

    [Fact]
    public void A_paste_empties_the_journal()
    {
        Type("ghbdtn");

        _pane.Pasted();

        Assert.Equal("", Journal);
    }

    [Fact]
    public void A_stale_screen_writes_nothing_and_is_not_a_failure_and_the_next_press_converts()
    {
        Type("ghbdtn");

        Assert.Equal(AtomicWrite.Nothing, Convert("❯ ghbd"));
        Assert.Equal(0, _failedEvents);
        Assert.Equal(AtomicWrite.Written, Convert("❯ ghbdtn"));
        Assert.Equal(Del6 + "привет", Writes[^1]);
    }

    [Fact]
    public void A_full_revert_restores_the_profile_that_was_active_before_the_series()
    {
        _layouts.ActiveNow = new ActiveLayout("00000409", "08090409");
        Type("ghbdtn");
        Convert("❯ ghbdtn");

        var outcome = Revert("❯ привет");

        Assert.Equal(AtomicWrite.Written, outcome);
        Assert.Equal(Del6 + "ghbdtn", Writes[^1]);
        Assert.Equal(["activate:00000419", "profile:08090409"], _layouts.Calls.Where(IsSwitch));
    }

    [Fact]
    public void A_request_the_system_refused_is_not_confirmed_even_when_the_user_chose_that_layout()
    {
        Type("ghbdtn");
        _layouts.OnActivate = id =>
        {
            _layouts.ActiveNow = new ActiveLayout(id, id[4..] + id[4..]);
            return false;
        };
        Convert("❯ ghbdtn");

        Revert("❯ привет");

        Assert.Equal(["activate:00000419"], _layouts.Calls.Where(IsSwitch));
        Assert.Equal(Del6 + "ghbdtn", Writes[^1]);
    }

    [Fact]
    public void A_request_after_which_the_old_layout_is_still_active_is_not_confirmed()
    {
        Type("ghbdtn");
        _layouts.OnActivate = _ => true;
        Convert("❯ ghbdtn");
        _layouts.ActiveNow = new ActiveLayout("00000419", "04190419");

        Revert("❯ привет");

        Assert.Equal(["activate:00000419"], _layouts.Calls.Where(IsSwitch));
        Assert.Equal(Del6 + "ghbdtn", Writes[^1]);
    }

    [Fact]
    public void The_layout_id_is_compared_without_regard_to_case()
    {
        Type("ghbdtn");
        _layouts.InstalledNow = [FakeLayoutTable.English(), FakeLayoutTable.Russian("0000041a")];
        _layouts.OnActivate = _ =>
        {
            _layouts.ActiveNow = new ActiveLayout("0000041A", "041A041A");
            return true;
        };
        _layouts.ActiveNow = new ActiveLayout("00000409", "04090409");
        Convert("❯ ghbdtn");

        Revert("❯ привет");

        Assert.Equal(["activate:0000041a", "profile:04090409"], _layouts.Calls.Where(IsSwitch));
    }

    [Fact]
    public void A_session_type_waits_for_the_step_to_finish_its_layout_work_and_then_ends_the_series()
    {
        Type("ghbdtn");
        using var inWrite = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var order = new List<string>();
        Writer = text =>
        {
            if (!text.StartsWith('\u007f')) return true;
            inWrite.Set();
            Assert.True(release.Wait(Budget), "the test never released the writer");
            return true;
        };
        _layouts.OnActivate = id =>
        {
            lock (order) order.Add("activate");
            _layouts.ActiveNow = new ActiveLayout(id, id[4..] + id[4..]);
            return true;
        };
        _input.ExternalWritten += () => { lock (order) order.Add("external"); };
        var step = Task.Run(() => Convert("❯ ghbdtn"));
        var external = Task.CompletedTask;
        try
        {
            Assert.True(inWrite.Wait(Budget), "the step never reached the pty");
            external = Task.Run(() => _input.External(write => write("zz")));
        }
        finally
        {
            release.Set();
        }

        Join(Task.WhenAll(step, external), "step or session.type");
        Assert.Equal(["activate", "external"], order);
        Assert.Equal(AtomicWrite.Nothing, Revert("❯ привет"));
    }

    [Fact]
    public void A_session_type_between_typing_and_the_step_ends_the_journal()
    {
        Type("ghbdtn");
        _input.External(write => write("zz"));

        Assert.Equal(AtomicWrite.Nothing, Convert("❯ ghbdtnzz"));
        Assert.Equal("", Journal);
    }

    [Fact]
    public void A_pending_key_does_not_explain_a_character_that_came_after_a_session_type()
    {
        _pane.KeyTyped("KeyG", "g", false, false, false, false);
        _input.External(write => write("zz"));
        _input.Typed("g");

        Assert.Equal("", Journal);
        Assert.Equal(AtomicWrite.Nothing, Convert("❯ g"));
    }

    [Fact]
    public void Typing_in_the_alternate_screen_does_not_come_back_to_the_normal_screen()
    {
        _pane.BufferChanged(true);
        Type("dd");
        _pane.BufferChanged(false);

        Assert.Equal("", Journal);
        Assert.Equal(AtomicWrite.Nothing, Convert("❯ dd"));
    }

    [Fact]
    public void Entering_the_alternate_screen_empties_the_journal()
    {
        Type("ghbdtn");

        _pane.BufferChanged(true);

        Assert.Equal("", Journal);
    }

    [Fact]
    public void A_word_typed_on_the_alternate_screen_converts()
    {
        // Claude Code with "tui": "fullscreen" draws its prompt on the alternate screen
        _pane.BufferChanged(true);
        Type("ghbdtn");

        Assert.Equal(AtomicWrite.Written, Convert("❯ ghbdtn"));
        Assert.Equal(Del6 + "привет", Writes[^1]);
        Assert.Equal(["activate:00000419"], _layouts.Calls.Where(IsSwitch));
    }

    [Fact]
    public void A_step_on_the_alternate_screen_can_be_reverted()
    {
        _pane.BufferChanged(true);
        Type("ghbdtn");
        Convert("❯ ghbdtn");

        Assert.Equal(AtomicWrite.Written, Revert("❯ привет"));
        Assert.Equal(Del6 + "ghbdtn", Writes[^1]);
    }

    [Fact]
    public void A_step_on_the_alternate_screen_needs_the_word_on_screen()
    {
        // vim in normal mode reads the keys as commands and does not draw them at the cursor
        _pane.BufferChanged(true);
        Type("ghbdtn");
        var before = Writes.Length;

        Assert.Equal(AtomicWrite.Nothing, Convert(""));
        Assert.Equal(before, Writes.Length);
        Assert.DoesNotContain(_layouts.Calls, IsSwitch);
    }

    [Fact]
    public void A_step_after_returning_to_the_normal_screen_works_again()
    {
        _pane.BufferChanged(true);
        _pane.BufferChanged(false);
        Type("ghbdtn");

        Assert.Equal(AtomicWrite.Written, Convert("❯ ghbdtn"));
    }

    [Fact]
    public void The_end_of_the_process_empties_the_journal()
    {
        Type("ghbdtn");

        _pane.ProcessExited();

        Assert.Equal("", Journal);
        Assert.Equal(AtomicWrite.Nothing, Convert("❯ ghbdtn"));
    }

    [Fact]
    public void The_installed_layouts_are_read_again_at_each_step()
    {
        Type("s");
        Convert("❯ s");
        Assert.Equal("\u007fы", Writes[^1]);
        _layouts.InstalledNow = [FakeLayoutTable.English(), FakeLayoutTable.Ukrainian(), FakeLayoutTable.Russian()];
        Type(" s");

        Convert("❯ ы s");

        Assert.Equal("\u007fі", Writes[^1]);
    }

    [Fact]
    public void The_active_layout_is_read_again_at_each_step()
    {
        Type("ghbdtn");
        Convert("❯ ghbdtn");
        Type(" ghbdtn");

        Convert("❯ привет ghbdtn");

        Assert.Equal(["activate:00000419"], _layouts.Calls.Where(IsSwitch));
        Assert.Equal(Del6 + "привет", Writes[^1]);
    }
}
