namespace AgTerm.ControlServer.Tests;

// the headless host's state file that does not load is set aside before the seed saves over it
public sealed class HeadlessLoadTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("agterm-headless-load-").FullName;
    private HeadlessHost? _host;

    public void Dispose()
    {
        _host?.Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void An_undecodable_state_file_survives_beside_the_seeded_tree()
    {
        byte[] garbage = "{ not a snapshot"u8.ToArray();
        File.WriteAllBytes(Path.Combine(_dir, "workspaces.json"), garbage);

        _host = new HeadlessHost(new HeadlessHostOptions
        {
            StateDir = _dir, PipeName = "agterm-headless-load-" + Guid.NewGuid().ToString("N"), HomeDirectory = _dir,
        });
        _host.Bootstrap();

        Assert.Single(_host.Store.NamedWorkspaces);
        Assert.True(File.Exists(Path.Combine(_dir, "workspaces.json")));
        Assert.Equal(garbage, File.ReadAllBytes(Assert.Single(Directory.GetFiles(_dir, "workspaces.json.unreadable-*"))));
    }
}
