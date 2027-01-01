namespace AgTerm.ControlServer.Tests;

// upstream anUndecodableWindowFileSurvivesTheLoadByteForByte (078c2829), for the headless host's one window
public sealed class HeadlessLoadTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("agterm-headless-load-").FullName;
    private HeadlessHost? _host;

    public void Dispose()
    {
        _host?.Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    private string StateFile => Path.Combine(_dir, "workspaces.json");

    private void Bootstrap()
    {
        _host = new HeadlessHost(new HeadlessHostOptions
        {
            StateDir = _dir, PipeName = "agterm-headless-load-" + Guid.NewGuid().ToString("N"), HomeDirectory = _dir,
        });
        _host.Bootstrap();
    }

    [Fact]
    public void An_undecodable_state_file_survives_the_bootstrap_byte_for_byte()
    {
        byte[] garbage = "{ not a snapshot"u8.ToArray();
        File.WriteAllBytes(StateFile, garbage);

        Bootstrap();

        Assert.Empty(_host!.Store.Workspaces);
        Assert.Equal(garbage, File.ReadAllBytes(StateFile));
    }

    [Fact]
    public void A_missing_state_file_is_seeded_and_saved()
    {
        Bootstrap();

        Assert.Single(_host!.Store.Workspaces);
        Assert.True(File.Exists(StateFile));
    }
}
