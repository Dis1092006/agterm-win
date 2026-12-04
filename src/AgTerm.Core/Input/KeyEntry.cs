namespace AgTerm.Core.Input;

/// <summary>One character the user typed: the physical key, whether Shift was down, and the character the pty received.</summary>
public readonly record struct KeyEntry(string Code, bool Shift, char Char);
