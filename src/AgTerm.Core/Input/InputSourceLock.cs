namespace AgTerm.Core.Input;

/// <summary>Decides when the keyboard layout is switched to the configured one and when the earlier one comes back
/// (upstream InputSourceLock). Layouts are profiles, as in <see cref="ActiveLayout.Profile"/>.</summary>
public sealed class InputSourceLock
{
    /// <summary>The layout to return to. Not null exactly while the lock holds an override.</summary>
    public string? Baseline { get; private set; }

    /// <summary>The next layout to select, or null when no change is needed. A null target means that the setting is
    /// off or its layout is not installed; it releases an override and cannot start one.</summary>
    public string? Reconcile(bool terminalFocused, string? target, string current)
    {
        if (!terminalFocused || target is null) return Release(current);
        Baseline ??= current;
        return current == target ? null : target;
    }

    /// <summary>Ends the override. Returns the layout to restore, or null when there is none or it is already active.</summary>
    public string? Release(string current)
    {
        var held = Baseline;
        Baseline = null;
        return held == current ? null : held;
    }

    /// <summary>Drops an override that the system refused, so there is nothing to restore.</summary>
    public void SelectionFailed() => Baseline = null;
}
