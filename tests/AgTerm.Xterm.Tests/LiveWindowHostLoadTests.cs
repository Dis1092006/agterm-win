using AgTerm.Core.Model;
using AgTerm.Core.Protocol;

namespace AgTerm.Xterm.Tests;

// upstream anUndecodableWindowFileSurvivesTheLoadByteForByte (078c2829): a window file the load cannot read is
// left as it is, so a file another process holds for a moment or one a newer build wrote is not replaced
public sealed class LiveWindowHostLoadTests : IDisposable
{
    private readonly string _stateDir = Directory.CreateTempSubdirectory("agterm-lwh-load-").FullName;
    private readonly Guid _windowId = Guid.NewGuid();

    public void Dispose()
    {
        try
        {
            Directory.Delete(_stateDir, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private string WindowFile => Path.Combine(_stateDir, "windows", $"{_windowId:D}.json");

    private LiveWindowHost Open(bool seedIfEmpty) => new(
        _windowId, "window 1", _stateDir, _stateDir,
        new ControlEventRing(), new RecentClosedStore(_stateDir),
        seedIfEmpty, launchRestore: true);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_undecodable_window_file_survives_the_load_byte_for_byte(bool seedIfEmpty)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(WindowFile)!);
        byte[] garbage = "{ not a snapshot"u8.ToArray();
        File.WriteAllBytes(WindowFile, garbage);

        var host = Open(seedIfEmpty);

        Assert.Empty(host.Store.Workspaces);
        Assert.Equal(garbage, File.ReadAllBytes(WindowFile));
    }

    [Fact]
    public void A_window_without_a_file_is_seeded_and_saved()
    {
        var host = Open(seedIfEmpty: true);

        Assert.Single(host.Store.Workspaces);
        Assert.Single(new PersistenceStore(Path.GetDirectoryName(WindowFile)!, Path.GetFileName(WindowFile)).Load().Workspaces);
    }
}
