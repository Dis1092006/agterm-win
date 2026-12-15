using AgTerm.Core.Model;

namespace AgTerm.Core.Tests.Model;

// Ported from upstream BrowserProfileTests (8bf81a57). The unsearchable-directory case is POSIX
// permissions and has no Windows analogue.
public sealed class BrowserProfileTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"agterm-browser-profile-{Guid.NewGuid()}");

    public BrowserProfileTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private string ProfileFile => Path.Combine(_dir, BrowserProfile.FileName);

    [Fact]
    public void AMissingFileCreatesAnIdentifierThatLaterReadsReturn()
    {
        var profile = new BrowserProfile(_dir);
        Assert.Null(profile.ExistingIdentifier());

        var first = profile.Identifier();

        Assert.Equal(first, profile.ExistingIdentifier());
        Assert.Equal(first, profile.Identifier());
        Assert.Equal(first, new BrowserProfile(_dir).Identifier());
        Assert.Equal(first.ToString("D").ToUpperInvariant() + "\n", File.ReadAllText(ProfileFile));
    }

    [Fact]
    public void TwoDirectoriesGetDifferentIdentifiers()
    {
        var other = Path.Combine(_dir, "other");

        Assert.NotEqual(new BrowserProfile(_dir).Identifier(), new BrowserProfile(other).Identifier());
    }

    [Fact]
    public void AMissingDirectoryReadsAsNoProfileAndIsCreatedOnDemand()
    {
        var missing = Path.Combine(_dir, "a", "b");
        Assert.Null(new BrowserProfile(missing).ExistingIdentifier());

        var id = new BrowserProfile(missing).Identifier();

        Assert.Equal(id, new BrowserProfile(missing).ExistingIdentifier());
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-uuid")]
    [InlineData("123")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    [InlineData("00000000-0000-0000-0000-000000000001")]
    public void AMalformedFileIsAnErrorAndStaysAsItWas(string content)
    {
        File.WriteAllText(ProfileFile, content);

        var created = Assert.Throws<BrowserProfile.Failure>(() => new BrowserProfile(_dir).Identifier());
        var read = Assert.Throws<BrowserProfile.Failure>(() => new BrowserProfile(_dir).ExistingIdentifier());

        Assert.Equal($"browser profile is not a UUID: {ProfileFile}", created.Message);
        Assert.Equal(created.Message, read.Message);
        Assert.Equal(content, File.ReadAllText(ProfileFile));
    }

    [Fact]
    public void AnUnreadableFileIsAnErrorAndStaysAsItWas()
    {
        Directory.CreateDirectory(ProfileFile);

        var failure = Assert.Throws<BrowserProfile.Failure>(() => new BrowserProfile(_dir).Identifier());

        Assert.Equal($"browser profile cannot be read: {ProfileFile}", failure.Message);
        Assert.True(Directory.Exists(ProfileFile));
    }

    [Fact]
    public void ATrailingNewlineIsAccepted()
    {
        var id = Guid.NewGuid();
        File.WriteAllText(ProfileFile, id.ToString("D").ToUpperInvariant() + "\n");

        Assert.Equal(id, new BrowserProfile(_dir).Identifier());
    }
}
