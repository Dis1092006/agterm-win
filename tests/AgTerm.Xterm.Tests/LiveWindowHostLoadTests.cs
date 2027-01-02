using AgTerm.Core.Model;
using AgTerm.Core.Protocol;

namespace AgTerm.Xterm.Tests;

// a window file that does not load is set aside before the window opens, so the saves that follow (a seed, a
// sidebar change, the save at quit) cannot replace the user's state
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

    private string Windows => Path.Combine(_stateDir, "windows");

    [Fact]
    public void An_undecodable_window_file_survives_beside_the_tree_the_window_saves()
    {
        Directory.CreateDirectory(Windows);
        byte[] garbage = "{ not a snapshot"u8.ToArray();
        File.WriteAllBytes(Path.Combine(Windows, $"{_windowId:D}.json"), garbage);

        var host = new LiveWindowHost(
            _windowId, "window 1", _stateDir, _stateDir,
            new ControlEventRing(), new RecentClosedStore(_stateDir),
            seedIfEmpty: true, launchRestore: true);
        host.Save();

        Assert.Single(host.Store.NamedWorkspaces);
        Assert.Single(new PersistenceStore(Windows, $"{_windowId:D}.json").Load().Workspaces, w => w.Root != true);
        Assert.Equal(garbage, File.ReadAllBytes(Assert.Single(Directory.GetFiles(Windows, $"{_windowId:D}.json.unreadable-*"))));
    }
}
