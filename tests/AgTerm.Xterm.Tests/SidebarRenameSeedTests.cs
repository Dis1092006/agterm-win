using AgTerm.Core.Model;

namespace AgTerm.Xterm.Tests;

public sealed class SidebarRenameSeedTests
{
    private static readonly AppSettings Settings = new();

    // the list labels say more than the name: "name : workspace" in the flat flagged list, and
    // "parent › name" for a companion listed away from its parent
    [Theory]
    [InlineData("api : w2", "api")]
    [InlineData("db : prod : w2", "db : prod")]
    [InlineData("api › logs : w2", "logs")]
    [InlineData("api › logs", "logs")]
    public void The_rename_starts_from_the_bare_name(string label, string name)
    {
        var row = new SidebarRow(SidebarRowKind.Session, Guid.NewGuid(), label)
        {
            Name = name,
            IsCompanion = label.Contains('›'),
        };

        Assert.Equal(name, SidebarRenameSeed.Of(row, Settings));
    }

    // the row hides Claude's own star behind the agent icon, so the rename does too
    [Fact]
    public void The_rename_starts_without_the_star_the_row_hides()
    {
        var row = new SidebarRow(SidebarRowKind.Session, Guid.NewGuid(), "api › ✳ Fix login")
        {
            Name = "✳ Fix login",
            Agent = SessionAgent.Claude,
            IsCompanion = true,
        };

        Assert.Equal("Fix login", SidebarRenameSeed.Of(row, Settings));
        Assert.Equal("✳ Fix login", SidebarRenameSeed.Of(row with { HasCustomName = true }, Settings));
    }
}
