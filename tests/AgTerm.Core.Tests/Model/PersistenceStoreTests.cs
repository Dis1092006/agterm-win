using AgTerm.Core.Model;

namespace AgTerm.Core.Tests.Model;

public class PersistenceStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "agterm-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private PersistenceStore NewStore() => new(_dir);

    [Fact]
    public void MissingFileLoadsADefaultEmptySnapshot()
    {
        var snapshot = NewStore().Load();
        Assert.Equal(Snapshot.CurrentVersion, snapshot.Version);
        Assert.Empty(snapshot.Workspaces);
        Assert.Null(snapshot.SelectedSessionId);
    }

    [Fact]
    public void CorruptJsonLoadsADefaultEmptySnapshot()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "workspaces.json"), "{not json");
        Assert.Empty(NewStore().Load().Workspaces);
    }

    [Fact]
    public void VersionMismatchLoadsADefaultEmptySnapshot()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "workspaces.json"),
            "{\"version\":999,\"workspaces\":[{\"id\":\"" + Guid.NewGuid() + "\",\"name\":\"w\",\"sessions\":[]}]}");
        Assert.Empty(NewStore().Load().Workspaces);
    }

    [Fact]
    public void SaveThenLoadRoundTripsAndCreatesTheDirectory()
    {
        var store = NewStore();
        var snapshot = new Snapshot
        {
            Version = Snapshot.CurrentVersion,
            Workspaces = new[]
            {
                new WorkspaceSnapshot
                {
                    Id = Guid.NewGuid(), Name = "work",
                    Sessions = new[] { new SessionSnapshot { Id = Guid.NewGuid(), Cwd = "/home" } },
                },
            },
            SidebarWidth = 200.0,
        };

        store.Save(snapshot);
        var loaded = store.Load();

        Assert.Equal(snapshot.Workspaces[0].Id, loaded.Workspaces[0].Id);
        Assert.Equal("/home", loaded.Workspaces[0].Sessions[0].Cwd);
        Assert.Equal(200.0, loaded.SidebarWidth);
    }

    [Fact]
    public void SaveOverwritesThePreviousSnapshot()
    {
        var store = NewStore();
        store.Save(new Snapshot { Version = 1, Workspaces = Array.Empty<WorkspaceSnapshot>() });
        store.Save(new Snapshot
        {
            Version = 1,
            Workspaces = new[]
            {
                new WorkspaceSnapshot { Id = Guid.NewGuid(), Name = "second", Sessions = Array.Empty<SessionSnapshot>() },
            },
        });

        Assert.Equal("second", store.Load().Workspaces[0].Name);
    }

    [Fact]
    public void PerWindowFileNameIsHonored()
    {
        var store = new PersistenceStore(_dir, "windows-test.json");
        store.Save(new Snapshot { Version = 1, Workspaces = Array.Empty<WorkspaceSnapshot>() });
        Assert.True(File.Exists(Path.Combine(_dir, "windows-test.json")));
    }

    private string[] SetAside() => Directory.GetFiles(_dir, "workspaces.json.unreadable-*");

    [Fact]
    public void CorruptJsonIsSetAsideByteForByte()
    {
        Directory.CreateDirectory(_dir);
        byte[] garbage = "{ not a snapshot"u8.ToArray();
        File.WriteAllBytes(Path.Combine(_dir, "workspaces.json"), garbage);

        Assert.Empty(NewStore().Load().Workspaces);

        Assert.False(File.Exists(Path.Combine(_dir, "workspaces.json")));
        Assert.Equal(garbage, File.ReadAllBytes(Assert.Single(SetAside())));
    }

    [Fact]
    public void AVersionMismatchIsSetAside()
    {
        Directory.CreateDirectory(_dir);
        const string newer = "{\"version\":999,\"workspaces\":[]}";
        File.WriteAllText(Path.Combine(_dir, "workspaces.json"), newer);

        NewStore().Load();

        Assert.Equal(newer, File.ReadAllText(Assert.Single(SetAside())));
    }

    [Fact]
    public void ASecondUnreadableFileDoesNotReplaceTheFirst()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "workspaces.json"), "{ first");
        NewStore().Load();
        File.WriteAllText(Path.Combine(_dir, "workspaces.json"), "{ second");
        NewStore().Load();

        Assert.Equal(["{ first", "{ second"], SetAside().Select(File.ReadAllText).Order());
    }

    [Fact]
    public void AMissingFileSetsNothingAside()
    {
        Directory.CreateDirectory(_dir);
        NewStore().Load();
        Assert.Empty(Directory.GetFiles(_dir));
    }

    [Fact]
    public async Task AFileAnotherProcessHoldsForAMomentStillLoads()
    {
        var store = NewStore();
        store.Save(new Snapshot
        {
            Workspaces = [new WorkspaceSnapshot { Id = Guid.NewGuid(), Name = "w", Sessions = [] }],
        });
        var held = new FileStream(Path.Combine(_dir, "workspaces.json"), FileMode.Open, FileAccess.Read, FileShare.None);
        var release = Task.Delay(200).ContinueWith(_ => held.Dispose());

        var snapshot = store.Load();

        await release;
        Assert.Single(snapshot.Workspaces);
        Assert.Empty(SetAside());
    }
}
