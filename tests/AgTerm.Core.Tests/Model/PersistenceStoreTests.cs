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

    private string StateFile => Path.Combine(_dir, "workspaces.json");

    private PersistenceStore QuickStore() => new(_dir) { HeldTimeout = TimeSpan.FromMilliseconds(50) };

    private static Snapshot OneWorkspace() => new()
    {
        Workspaces = [new WorkspaceSnapshot { Id = Guid.NewGuid(), Name = "w", Sessions = [] }],
    };

    [Fact]
    public void CorruptJsonIsSetAsideByteForByte()
    {
        Directory.CreateDirectory(_dir);
        byte[] garbage = "{ not a snapshot"u8.ToArray();
        File.WriteAllBytes(StateFile, garbage);

        Assert.Empty(NewStore().LoadForUpdate().Workspaces);

        Assert.False(File.Exists(StateFile));
        Assert.Equal(garbage, File.ReadAllBytes(Assert.Single(SetAside())));
    }

    [Fact]
    public void AVersionMismatchIsSetAside()
    {
        Directory.CreateDirectory(_dir);
        const string newer = "{\"version\":999,\"workspaces\":[]}";
        File.WriteAllText(StateFile, newer);

        NewStore().LoadForUpdate();

        Assert.Equal(newer, File.ReadAllText(Assert.Single(SetAside())));
    }

    [Fact]
    public void APlainLoadLeavesAnUndecodableFileInPlace()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(StateFile, "{ not a snapshot");

        Assert.Empty(NewStore().Load().Workspaces);

        Assert.Equal("{ not a snapshot", File.ReadAllText(StateFile));
        Assert.Empty(SetAside());
    }

    [Fact]
    public void ASecondUnreadableFileDoesNotReplaceTheFirst()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(StateFile, "{ first");
        NewStore().LoadForUpdate();
        File.WriteAllText(StateFile, "{ second");
        NewStore().LoadForUpdate();

        Assert.Equal(["{ first", "{ second"], SetAside().Select(File.ReadAllText).Order());
    }

    [Fact]
    public void AMissingFileSetsNothingAside()
    {
        Directory.CreateDirectory(_dir);
        NewStore().LoadForUpdate();
        NewStore().Save(OneWorkspace());
        Assert.Equal([StateFile], Directory.GetFiles(_dir));
    }

    [Fact]
    public async Task AFileAnotherProcessHoldsForAMomentStillLoads()
    {
        var store = NewStore();
        store.Save(OneWorkspace());
        var held = new FileStream(StateFile, FileMode.Open, FileAccess.Read, FileShare.None);
        var release = Task.Delay(200).ContinueWith(_ => held.Dispose());

        var snapshot = store.LoadForUpdate();

        await release;
        Assert.Single(snapshot.Workspaces);
        Assert.Empty(SetAside());
    }

    [Fact]
    public void AFileHeldThroughTheLoadIsSetAsideBeforeTheNextSave()
    {
        NewStore().Save(OneWorkspace());
        var original = File.ReadAllBytes(StateFile);
        var store = QuickStore();
        using (new FileStream(StateFile, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Empty(store.LoadForUpdate().Workspaces);

        store.Save(new Snapshot { Workspaces = [] });

        Assert.Equal(original, File.ReadAllBytes(Assert.Single(SetAside())));
        Assert.Empty(NewStore().Load().Workspaces);
    }

    [Fact]
    public void AnUndecodableFileThatCouldNotBeMovedIsSetAsideBeforeTheNextSave()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(StateFile, "{ not a snapshot");
        var store = QuickStore();
        using (new FileStream(StateFile, FileMode.Open, FileAccess.Read, FileShare.Read))
            store.LoadForUpdate();
        Assert.Empty(SetAside());

        store.Save(OneWorkspace());

        Assert.Equal("{ not a snapshot", File.ReadAllText(Assert.Single(SetAside())));
        Assert.Single(NewStore().Load().Workspaces);
    }

    [Fact]
    public void ASaveRefusesWhileTheFileItCouldNotReadCannotBeMoved()
    {
        NewStore().Save(OneWorkspace());
        var original = File.ReadAllBytes(StateFile);
        var store = QuickStore();
        using var held = new FileStream(StateFile, FileMode.Open, FileAccess.Read, FileShare.None);
        store.LoadForUpdate();

        Assert.ThrowsAny<IOException>(() => store.Save(new Snapshot { Workspaces = [] }));

        held.Dispose();
        Assert.Equal(original, File.ReadAllBytes(StateFile));
    }

    // a directory at the path fails the read, and File.Move's own existence check calls the source missing,
    // the way a file on a share that dropped looks
    [Fact]
    public void AFileThatReturnsAfterANotFoundMoveIsSetAsideBeforeTheNextSave()
    {
        Directory.CreateDirectory(StateFile);
        var store = QuickStore();
        store.LoadForUpdate();
        Directory.Delete(StateFile);
        NewStore().Save(OneWorkspace());
        var original = File.ReadAllBytes(StateFile);

        store.Save(new Snapshot { Workspaces = [] });

        Assert.Equal(original, File.ReadAllBytes(Assert.Single(SetAside())));
    }

    [Fact]
    public void AFileThatStaysGoneAfterANotFoundMoveIsSavedAnew()
    {
        Directory.CreateDirectory(StateFile);
        var store = QuickStore();
        store.LoadForUpdate();
        Directory.Delete(StateFile);

        store.Save(OneWorkspace());
        store.Save(OneWorkspace());

        Assert.Single(NewStore().Load().Workspaces);
        Assert.Empty(SetAside());
    }
}
