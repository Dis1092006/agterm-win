namespace AgTerm.Core.Keymap;

/// <summary>A chord of the convert or revert layout action as the page needs it: Step is "convert" or "revert".</summary>
public sealed record LayoutChord(bool Ctrl, bool Alt, bool Shift, string Key, string Step);
