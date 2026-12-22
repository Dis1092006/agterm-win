namespace AgTerm.Core.Tests.Model;

/// <summary>Tests that set %AGTERM_STATE_DIR% share this collection. The variable is
/// process-wide, so two such classes running in parallel would see each other's value.</summary>
public static class StateDirectoryEnvironment
{
    public const string Collection = "AGTERM_STATE_DIR environment";
}
