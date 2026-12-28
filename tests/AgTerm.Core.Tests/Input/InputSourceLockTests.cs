using AgTerm.Core.Input;

namespace AgTerm.Core.Tests.Input;

/// <summary>Ported from upstream InputSourceLockTests. Upstream passes the enabled sources; here the caller resolves
/// the target first, and a target that is not installed arrives as null.</summary>
public class InputSourceLockTests
{
    private const string Us = "04090409";
    private const string Ru = "04190419";
    private const string De = "04070407";

    private static InputSourceLock Engaged()
    {
        var held = new InputSourceLock();
        Assert.Equal(Us, held.Reconcile(terminalFocused: true, target: Us, current: Ru));
        return held;
    }

    [Fact]
    public void Engaging_selects_the_target_and_remembers_the_earlier_layout() =>
        Assert.Equal(Ru, Engaged().Baseline);

    [Fact]
    public void A_manual_switch_while_engaged_is_switched_back_and_the_baseline_kept()
    {
        var held = Engaged();
        Assert.Null(held.Reconcile(true, Us, Us));
        Assert.Equal(Us, held.Reconcile(true, Us, De));
        Assert.Equal(Ru, held.Baseline);
    }

    [Fact]
    public void Losing_terminal_focus_restores_the_earlier_layout_once()
    {
        var held = Engaged();
        Assert.Equal(Ru, held.Reconcile(false, Us, Us));
        Assert.Null(held.Baseline);
        Assert.Null(held.Reconcile(false, Us, Ru));
    }

    [Fact]
    public void Engaging_on_the_target_itself_selects_nothing_either_way()
    {
        var held = new InputSourceLock();
        Assert.Null(held.Reconcile(true, Us, Us));
        Assert.Equal(Us, held.Baseline);
        Assert.Null(held.Reconcile(false, Us, Us));
    }

    [Fact]
    public void A_target_turned_off_or_uninstalled_while_engaged_restores()
    {
        var held = Engaged();
        Assert.Equal(Ru, held.Reconcile(true, null, Us));
        Assert.Null(held.Baseline);
    }

    [Fact]
    public void Changing_the_target_while_engaged_keeps_the_original_baseline()
    {
        var held = Engaged();
        Assert.Equal(De, held.Reconcile(true, De, Us));
        Assert.Equal(Ru, held.Baseline);
    }

    [Fact]
    public void Without_a_target_nothing_engages()
    {
        var held = new InputSourceLock();
        Assert.Null(held.Reconcile(true, null, Ru));
        Assert.Null(held.Baseline);
    }

    [Fact]
    public void A_refused_selection_leaves_nothing_to_restore()
    {
        var held = Engaged();
        held.SelectionFailed();
        Assert.Null(held.Release(Ru));
    }
}
