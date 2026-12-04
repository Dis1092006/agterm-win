namespace AgTerm.Core.Input;

/// <summary>What the page read at the key press.</summary>
public readonly record struct LineSnapshot(string TextBeforeCursor, bool LineIsWrapped);
