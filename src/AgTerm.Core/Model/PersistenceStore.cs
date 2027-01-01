using System.Globalization;
using AgTerm.Core.Protocol;

namespace AgTerm.Core.Model;

/// <summary>
/// Reads and writes the app Snapshot as JSON on disk. The storage directory is a constructor
/// parameter (defaulting to the agterm state dir) so tests can point it at a temp dir.
///
/// Recovery contract: a missing file, corrupt JSON, or a version mismatch all resolve to a default
/// empty Snapshot — Load() never throws or crashes out to the caller; a file that does not decode is renamed
/// aside so the empty tree saved next does not replace it. Save() writes atomically
/// (temp file then replace).
/// </summary>
public sealed class PersistenceStore
{
    private readonly string _directory;
    private readonly string _fileName;

    private string FilePath => Path.Combine(_directory, _fileName);

    /// <summary>Creates a store rooted at the directory. The file name defaults to workspaces.json;
    /// a per-window store overrides it to target windows\&lt;id&gt;.json.</summary>
    public PersistenceStore(string? directory = null, string fileName = "workspaces.json")
    {
        _directory = directory ?? DefaultDirectory;
        _fileName = fileName;
    }

    /// <summary>%AGTERM_STATE_DIR% when set, else ~\.agterm-win — this port's own state dir
    /// (see PLATFORM-NOTES; upstream uses ~/Library/Application Support/agterm, spec §3). The name
    /// differs from upstream's so an agterm install on the same machine never shares state files or
    /// a derived pipe name with this port.
    ///
    /// Under a test run the real user state dir is refused: a test that reaches the implicit default
    /// would overwrite the developer's own workspaces. Tests must name a directory explicitly (a temp
    /// dir per test, or %AGTERM_STATE_DIR%).</summary>
    public static string DefaultDirectory =>
        Environment.GetEnvironmentVariable("AGTERM_STATE_DIR")
        ?? (IsTestRun
            ? throw new InvalidOperationException(
                "the default agterm state directory is not available under a test run: pass an "
                + "explicit directory or set AGTERM_STATE_DIR, so the test cannot write to the "
                + "real user state directory")
            : RealUserDirectory);

    /// <summary>
    /// The real per-user state dir, bypassing the test-run guard. This is the rendezvous input for
    /// deriving the control pipe name — a pure string derivation that touches no files — so it stays
    /// available under a test run, where DefaultDirectory deliberately throws. Do NOT use it to read
    /// or write state.
    /// </summary>
    public static string RealUserDirectory =>
        Path.Combine(HomeDirectory, AppDirectoryName);

    /// <summary>The state/config dir name, under the home directory. Distinct from upstream's
    /// "agterm" so the two applications never collide.</summary>
    public const string AppDirectoryName = ".agterm-win";

    /// <summary>The user's home directory, falling back to the temp dir when it cannot be
    /// resolved (the analogue of upstream's no-HOME → /tmp fallback).</summary>
    private static string HomeDirectory =>
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) is { Length: > 0 } home
            ? home
            : Path.GetTempPath();

    /// <summary>True when a test host loaded this assembly. Detected from the loaded assemblies
    /// rather than an env var, so every test project is covered without per-project setup.</summary>
    private static bool IsTestRun =>
        AppDomain.CurrentDomain.GetAssemblies().Any(IsTestAssembly);

    private static bool IsTestAssembly(System.Reflection.Assembly assembly)
    {
        var name = assembly.GetName().Name;
        return name is not null
            && (name.StartsWith("xunit", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("testhost", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("Microsoft.TestPlatform", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>How long a read or a rename waits for another process to let go of the file.</summary>
    internal TimeSpan HeldTimeout { get; init; } = AtomicFile.DefaultTimeout;

    /// <summary>Set when LoadForUpdate left behind a file it could not read or decode, so the next Save must
    /// move that file aside before it writes.</summary>
    private bool _mustSetAside;

    /// <summary>Loads the snapshot, recovering a default empty snapshot on any failure (missing file,
    /// unreadable data, corrupt JSON, or version mismatch). The file is left as it is.</summary>
    public Snapshot Load() => Read(out _) ?? Empty();

    /// <summary>Load for the owner of the file, which saves its tree to this path next, at the latest when the
    /// app quits. A file that is there but does not load is renamed aside first; if it cannot be, the next Save
    /// tries again and writes nothing until it succeeds.</summary>
    public Snapshot LoadForUpdate()
    {
        var snapshot = Read(out var failed);
        if (failed) _mustSetAside = TrySetAside() != SetAsideResult.Moved;
        return snapshot ?? Empty();
    }

    /// <summary>The snapshot, or null; <paramref name="failed"/> is false only when it decoded or the file is not there.
    /// An error that is not a missing file counts as a file that is there: File.Exists is false for one it cannot query.</summary>
    private Snapshot? Read(out bool failed)
    {
        failed = false;
        Snapshot? snapshot = null;
        try
        {
            snapshot = ControlJson.Deserialize<Snapshot>(AtomicFile.ReadAllText(FilePath, HeldTimeout));
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException
                                      or System.Text.Json.JsonException or NotSupportedException)
        {
        }
        if (snapshot is not null && snapshot.Version == Snapshot.CurrentVersion) return snapshot;
        failed = true;
        return null;
    }

    /// <summary>Renames the file to <c>{name}.unreadable-{local time}</c>, adding a counter when that name is
    /// taken. SourceNotFound does not prove the file is gone: File.Move checks existence first, and that check is
    /// false for a file Windows cannot query.</summary>
    private SetAsideResult TrySetAside()
    {
        var stem = $"{FilePath}.unreadable-{DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}";
        var target = stem;
        for (var n = 2; File.Exists(target); n++) target = $"{stem}-{n}";
        try
        {
            AtomicFile.Move(FilePath, target, HeldTimeout);
            return SetAsideResult.Moved;
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return SetAsideResult.SourceNotFound;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return SetAsideResult.Failed;
        }
    }

    /// <summary>
    /// Writes the snapshot atomically: encodes to a temp file in the same directory and renames it
    /// into place, so a crashed write never leaves a half-written destination. Creates the directory
    /// if needed. Throws IOException, writing nothing, while a file LoadForUpdate could not load is still
    /// in the way.
    /// </summary>
    public void Save(Snapshot snapshot)
    {
        var aside = _mustSetAside ? TrySetAside() : SetAsideResult.Moved;
        if (aside == SetAsideResult.Failed) throw new IOException($"{FilePath} did not load and could not be set aside");
        Directory.CreateDirectory(_directory);
        var temp = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllText(temp, ControlJson.Serialize(snapshot));
        if (aside == SetAsideResult.SourceNotFound)
            PlaceNew(temp);
        else
            AtomicFile.Replace(temp, FilePath);
        _mustSetAside = false;
    }

    /// <summary>Renames the temp file to a path that must still be empty, so a file that was only out of reach
    /// and is back is not replaced.</summary>
    private void PlaceNew(string temp)
    {
        try
        {
            AtomicFile.Move(temp, FilePath, TimeSpan.Zero);
        }
        catch
        {
            File.Delete(temp);
            throw;
        }
    }

    private enum SetAsideResult { Moved, SourceNotFound, Failed }

    private static Snapshot Empty() => new() { Workspaces = Array.Empty<WorkspaceSnapshot>() };
}
