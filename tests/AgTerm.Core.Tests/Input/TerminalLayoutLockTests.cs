using AgTerm.Core.Input;

namespace AgTerm.Core.Tests.Input;

/// <summary>When the lock looks at the keyboard, and what it asks the system for.</summary>
public class TerminalLayoutLockTests
{
    private const string UsId = "00000409";
    private const string DeId = "00000407";
    private const string Us = "04090409";
    private const string De = "04070407";
    private const string Ru = "04190419";

    private readonly FakeSystem _system = new();
    private readonly FakeTimer _timer = new();
    private readonly TerminalLayoutLock _lock;
    private bool _terminal = true;

    public TerminalLayoutLockTests() => _lock = new TerminalLayoutLock(_system, () => _terminal, _timer);

    private void Tick()
    {
        Assert.True(_timer.Running);
        _lock.Tick();
    }

    private void Engage()
    {
        _lock.SetTarget(UsId);
        Tick();
        Assert.Equal([Us], _system.Switches);
        _system.Switches.Clear();
    }

    [Fact]
    public void Without_a_setting_nothing_runs()
    {
        _lock.SetTarget(null);
        _lock.RequestRefresh();
        Assert.False(_timer.Running);
    }

    [Fact]
    public void A_terminal_with_the_keyboard_gets_the_layout_after_the_delay()
    {
        _lock.SetTarget(UsId);
        Assert.Empty(_system.Switches);
        Tick();
        Assert.Equal([Us], _system.Switches);
    }

    [Fact]
    public void Each_focus_event_starts_the_delay_again()
    {
        _lock.SetTarget(UsId);
        _lock.RequestRefresh();
        _lock.RequestRefresh();
        Assert.Equal(3, _timer.Restarts);
    }

    [Fact]
    public void Setting_the_same_layout_again_does_nothing()
    {
        _lock.SetTarget(UsId);
        _lock.SetTarget(UsId);
        Assert.Equal(1, _timer.Restarts);
    }

    [Fact]
    public void The_timer_stops_when_no_terminal_has_the_keyboard()
    {
        _terminal = false;
        _lock.SetTarget(UsId);
        Tick();
        Assert.Empty(_system.Switches);
        Assert.False(_timer.Running);
    }

    [Fact]
    public void A_manual_switch_is_switched_back()
    {
        Engage();
        _system.Layout = De;
        Tick();
        Assert.Equal([Us], _system.Switches);
        Tick();
        Assert.Equal([Us], _system.Switches);
    }

    [Fact]
    public void A_text_field_of_the_app_gets_the_earlier_layout()
    {
        Engage();
        _terminal = false;
        Tick();
        Assert.Equal([Ru], _system.Switches);
        Assert.False(_timer.Running);
    }

    [Fact]
    public void Another_app_gets_the_earlier_layout_even_when_a_terminal_still_looks_focused()
    {
        Engage();
        _system.KeyboardHolder = KeyboardHolder.Other;
        Tick();
        Assert.Equal([Ru], _system.Switches);
        Assert.False(_timer.Running);
    }

    [Fact]
    public void While_nobody_has_the_keyboard_the_lock_waits()
    {
        Engage();
        _system.KeyboardHolder = KeyboardHolder.None;
        Tick();
        Assert.Empty(_system.Switches);
        _system.KeyboardHolder = KeyboardHolder.Other;
        Tick();
        Assert.Equal([Ru], _system.Switches);
    }

    [Fact]
    public void Turning_the_setting_off_restores_the_earlier_layout()
    {
        Engage();
        _lock.SetTarget(null);
        Tick();
        Assert.Equal([Ru], _system.Switches);
        Assert.False(_timer.Running);
    }

    [Fact]
    public void Another_layout_in_the_setting_takes_over_and_the_earlier_one_still_returns()
    {
        Engage();
        _lock.SetTarget(DeId);
        Tick();
        _terminal = false;
        Tick();
        Assert.Equal([De, Ru], _system.Switches);
    }

    [Fact]
    public void A_layout_that_is_not_installed_is_never_requested()
    {
        _lock.SetTarget("0000040c");
        Tick();
        Assert.Empty(_system.Switches);
        Assert.False(_timer.Running);
    }

    [Fact]
    public void A_refused_layout_is_not_requested_again_until_the_focus_changes()
    {
        _system.Refuses = true;
        _lock.SetTarget(UsId);
        Tick();
        Assert.False(_timer.Running);
        Assert.Equal([Us], _system.Switches);
        _lock.RequestRefresh();
        Tick();
        Assert.Equal([Us, Us], _system.Switches);
    }

    [Fact]
    public void Stopping_restores_at_once_and_ends_the_lock()
    {
        Engage();
        _lock.Stop();
        Assert.Equal([Ru], _system.Switches);
        Assert.False(_timer.Running);
        _lock.RequestRefresh();
        Assert.False(_timer.Running);
    }

    private sealed class FakeSystem : ITerminalLayoutSystem
    {
        public KeyboardHolder KeyboardHolder { get; set; } = KeyboardHolder.App;
        public string Layout { get; set; } = Ru;
        public bool Refuses { get; set; }
        public List<string> Switches { get; } = [];

        public KeyboardHolder Holder() => KeyboardHolder;
        public string? Profile(string layoutId) => layoutId switch { UsId => Us, DeId => De, _ => null };
        public string Current() => Layout;

        public void Switch(string profile)
        {
            Switches.Add(profile);
            if (!Refuses) Layout = profile;
        }
    }

    private sealed class FakeTimer : ILayoutLockTimer
    {
        public bool Running { get; private set; }
        public int Restarts { get; private set; }

        public void Restart()
        {
            Running = true;
            Restarts++;
        }

        public void Stop() => Running = false;
    }
}
