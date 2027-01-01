namespace AgTerm.Core.Model;

// port of CheckedSessionClose (umputun/agterm 1ac04762); the remote refusal has no counterpart here

public enum CheckedCloseRefusal
{
    MissingSession,
    AmbiguousSession,
    WindowNotFound,
    CompanionsChanged,
    ParkedCompanions,
}

/// <summary>What became of a checked close: the ids it closed and the Recent Closed entry it wrote, or
/// why nothing was closed.</summary>
public sealed record CheckedSessionClose(
    IReadOnlyList<Guid> Closed, Guid? Recent, CheckedCloseRefusal? Refusal = null)
{
    public static CheckedSessionClose Refused(CheckedCloseRefusal refusal) => new([], null, refusal);
}

/// <summary>A well-formed session.close.checked request.</summary>
public sealed record CheckedCloseRequest(Guid Target, Guid Window, IReadOnlySet<Guid> ExpectCompanions);
