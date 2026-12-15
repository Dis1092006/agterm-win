using AgTerm.Core.Model;
using AgTerm.Core.Protocol;

namespace AgTerm.Core.Tests.Model;

// The store-side behavior of upstream HtmlOverlayRegistry (8bf81a57): open check and browser.clear.
public sealed class PersistentBrowserStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"agterm-browser-store-{Guid.NewGuid()}");
    private readonly List<Guid> _cleared = [];

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private string ProfileFile => Path.Combine(_dir, BrowserProfile.FileName);

    private PersistentBrowserStore Store(int openPages = 0) =>
        new(new BrowserProfile(_dir), id => { _cleared.Add(id); return Task.CompletedTask; })
        {
            OpenPages = () => openPages,
        };

    [Fact]
    public void NoProfileIsUnavailable()
    {
        var store = new PersistentBrowserStore(null, _ => Task.CompletedTask);

        Assert.Equal(OverlayHtmlError.PersistentUnavailable, store.Failure());
        Assert.Null(store.Identifier);
    }

    [Fact]
    public void TheFirstOpenCreatesTheProfile()
    {
        var store = Store();

        Assert.Null(store.Failure());

        Assert.Equal(new BrowserProfile(_dir).ExistingIdentifier(), store.Identifier);
        Assert.NotNull(store.Identifier);
    }

    [Fact]
    public void AMalformedProfileRefusesTheOpen()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(ProfileFile, "nope");

        Assert.Equal($"browser profile is not a UUID: {ProfileFile}", Store().Failure());
    }

    [Theory]
    [InlineData(1, "1 persistent page still open")]
    [InlineData(2, "2 persistent pages still open")]
    public async Task AnOpenPersistentPageRefusesTheClear(int open, string error)
    {
        var store = Store(open);
        store.Failure();

        Assert.Equal(error, await store.ClearAsync());
        Assert.Empty(_cleared);
    }

    [Fact]
    public async Task OpenPagesAreCountedBeforeTheProfile()
    {
        var store = new PersistentBrowserStore(null, _ => Task.CompletedTask) { OpenPages = () => 1 };

        Assert.Equal(BrowserClearError.PagesOpen(1), await store.ClearAsync());
    }

    [Fact]
    public async Task NoProfileCannotBeCleared()
    {
        var store = new PersistentBrowserStore(null, _ => Task.CompletedTask);

        Assert.Equal(OverlayHtmlError.PersistentUnavailable, await store.ClearAsync());
    }

    [Fact]
    public async Task AProfileNeverCreatedHasNothingToClearAndIsNotCreated()
    {
        Assert.Null(await Store().ClearAsync());

        Assert.Empty(_cleared);
        Assert.False(File.Exists(ProfileFile));
    }

    [Fact]
    public async Task ClearEmptiesTheSavedStoreOfThisProfile()
    {
        var id = new BrowserProfile(_dir).Identifier();

        Assert.Null(await Store().ClearAsync());

        Assert.Equal([id], _cleared);
    }

    [Fact]
    public async Task AMalformedProfileRefusesTheClear()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(ProfileFile, "nope");

        Assert.Equal($"browser profile is not a UUID: {ProfileFile}", await Store().ClearAsync());
        Assert.Empty(_cleared);
    }

    [Fact]
    public async Task OpensAndClearsWaitOutARunningClear()
    {
        new BrowserProfile(_dir).Identifier();
        var release = new TaskCompletionSource();
        var store = new PersistentBrowserStore(new BrowserProfile(_dir), _ => release.Task);

        var first = store.ClearAsync();

        Assert.False(first.IsCompleted);
        Assert.Equal(BrowserClearError.Clearing, store.Failure());
        Assert.Equal(BrowserClearError.Clearing, await store.ClearAsync());

        release.SetResult();
        Assert.Null(await first);
        Assert.Null(store.Failure());
    }

    [Fact]
    public async Task ARefusedClearLeavesOpensAllowed()
    {
        var store = Store(1);

        await store.ClearAsync();

        Assert.Null(store.Failure());
    }
}
