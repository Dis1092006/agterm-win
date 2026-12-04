namespace AgTerm.Core.Input;

/// <summary>An installed layout for a settings list: the KLID and the name the user knows it by.</summary>
public sealed record KeyboardLayoutInfo(string Id, string DisplayName);
