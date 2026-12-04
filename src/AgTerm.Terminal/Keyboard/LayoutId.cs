namespace AgTerm.Terminal.Keyboard;

/// <summary>IsKlid: Value is a KLID from the registry. False: an id made from the handle, valid inside the process only.</summary>
internal readonly record struct LayoutId(string Value, bool IsKlid);
