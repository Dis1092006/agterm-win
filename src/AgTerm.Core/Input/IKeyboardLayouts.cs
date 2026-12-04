namespace AgTerm.Core.Input;

public interface IKeyboardLayouts
{
    /// <summary>Read from the system at each call, in the order the system gives them, one per KLID.</summary>
    IReadOnlyList<ILayoutTable> Installed();

    IReadOnlyList<KeyboardLayoutInfo> InstalledInfo();

    /// <summary>The layout of the thread that owns the focus window. Null: no focus window.</summary>
    string? ActiveId();

    /// <summary>True: the layout was switched, and ActiveId() read right after gives it. False: not installed or the focus window is not ours.</summary>
    bool Activate(string id);
}
