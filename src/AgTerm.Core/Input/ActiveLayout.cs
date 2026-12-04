namespace AgTerm.Core.Input;

/// <summary>Id: the KLID of the active layout. Profile: the exact input profile, the HKL as eight hex digits.</summary>
public sealed record ActiveLayout(string Id, string Profile);
