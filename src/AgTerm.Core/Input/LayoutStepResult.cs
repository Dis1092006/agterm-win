namespace AgTerm.Core.Input;

/// <summary>DeleteCount DELs, then Text. ActivateLayoutId: the layout (KLID) to switch to, or null. RestoreProfile: the exact profile to go back to, or null.</summary>
public sealed record LayoutStepResult(int DeleteCount, string Text, string? ActivateLayoutId, string? RestoreProfile)
{
    private const char Del = '\u007f';

    /// <summary>DeleteCount times 0x7f, then Text.</summary>
    public string ToPtyInput() => new string(Del, DeleteCount) + Text;
}
