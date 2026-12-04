namespace AgTerm.Core.Input;

public interface ILayoutTable
{
    /// <summary>The Windows KLID, e.g. "00000419".</summary>
    string Id { get; }

    /// <summary>The character the physical key gives in this layout. Null: no single character (dead key, unknown key).</summary>
    char? CharFor(string code, bool shift);
}
