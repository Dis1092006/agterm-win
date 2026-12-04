namespace AgTerm.Core.Input;

/// <summary>DeleteCount DELs, then Text. ActivateLayoutId: the layout to switch the system to, or null.</summary>
public sealed record LayoutStepResult(int DeleteCount, string Text, string? ActivateLayoutId)
{
    private const char Del = '\u007f';

    /// <summary>DeleteCount times 0x7f, then Text.</summary>
    public string ToPtyInput() => new string(Del, DeleteCount) + Text;
}
