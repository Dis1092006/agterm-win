using AgTerm.Core.Model;

namespace AgTerm.Core.Input;

/// <summary>The Settings choice for layoutConversionPair: Automatic, or two different installed layouts.
/// Immutable: each change returns the next choice and the window shows that one.</summary>
public sealed class LayoutPairChoice
{
    private readonly KeyboardLayoutInfo[] options;

    public LayoutPairChoice(IReadOnlyList<string>? saved, IReadOnlyList<KeyboardLayoutInfo> installed)
        : this(installed, SavedPair(saved, installed))
    {
    }

    private LayoutPairChoice(IReadOnlyList<KeyboardLayoutInfo> installed, (string First, string Second)? pair)
    {
        options = [.. installed];
        var start = pair ?? (options.Length >= 2 ? (options[0].Id, options[1].Id) : null);
        First = start?.First;
        Second = start?.Second;
        IsAutomatic = pair is null;
    }

    public bool IsAutomatic { get; }

    /// <summary>Identifier of the first layout; null when fewer than two layouts are installed.</summary>
    public string? First { get; }

    public string? Second { get; }

    public IReadOnlyList<KeyboardLayoutInfo> Options => options;

    public bool CanChoosePair => options.Length >= 2;

    /// <summary>The identifiers as the system gives them, or null for Automatic, which saves the key as absent.</summary>
    public IReadOnlyList<string>? ToSetting() => IsAutomatic ? null : [First!, Second!];

    public LayoutPairChoice SelectAutomatic() => new(options, null);

    public LayoutPairChoice SelectPair() => IsAutomatic ? new(options, DefaultPair()) : this;

    public LayoutPairChoice PickFirst(string id)
    {
        var picked = Installed(id);
        return With(picked, picked == Second ? First! : Second!);
    }

    public LayoutPairChoice PickSecond(string id)
    {
        var picked = Installed(id);
        return With(picked == First ? Second! : First!, picked);
    }

    private LayoutPairChoice With(string first, string second) =>
        IsAutomatic ? this : new(options, (first, second));

    private string Installed(string id) =>
        options.FirstOrDefault(option => SameId(option.Id, id))?.Id
            ?? throw new ArgumentException($"Layout {id} is not installed.", nameof(id));

    private (string, string)? DefaultPair() => CanChoosePair ? (options[0].Id, options[1].Id) : null;

    private static (string, string)? SavedPair(IReadOnlyList<string>? saved, IReadOnlyList<KeyboardLayoutInfo> installed)
    {
        var effective = new AppSettings { LayoutConversionPair = saved }.EffectiveLayoutConversionPair();
        if (effective is null) return null;
        var first = installed.FirstOrDefault(option => SameId(option.Id, effective[0]));
        var second = installed.FirstOrDefault(option => SameId(option.Id, effective[1]));
        return first is null || second is null ? null : (first.Id, second.Id);
    }

    private static bool SameId(string left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
}
