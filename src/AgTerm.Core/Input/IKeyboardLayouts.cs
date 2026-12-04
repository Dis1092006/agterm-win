namespace AgTerm.Core.Input;

public interface IKeyboardLayouts
{
    /// <summary>Read from the system at each call, in the order the system gives them, one per KLID, without IMEs.</summary>
    IReadOnlyList<ILayoutTable> Installed();

    /// <summary>The same layouts for a settings list, only those with a KLID that is still the same after a restart.</summary>
    IReadOnlyList<KeyboardLayoutInfo> InstalledInfo();

    /// <summary>The layout of the thread that owns the focus window, IMEs included. Null: no focus window.</summary>
    ActiveLayout? Active();

    /// <summary>By KLID: the first installed profile with that layout. True: the request was handled; Active() read right after shows whether the layout changed. False: not installed or the focus window is not ours.</summary>
    bool Activate(string id);

    /// <summary>The exact profile from Active(). True: the request was handled; Active() read right after shows whether the profile changed. False: no longer in the list, or the focus window is not ours.</summary>
    bool ActivateProfile(string profile);
}
