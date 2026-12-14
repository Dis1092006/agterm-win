namespace AgTerm.Core.Model;

/// <summary>
/// Names the saved browser store of one agterm state directory (upstream BrowserProfile, 8bf81a57).
/// WebView2 keys a named profile by this id inside the state directory's user data folder, and the id
/// file is what a clear and later opens agree on.
/// </summary>
public sealed class BrowserProfile(string directory)
{
    public sealed class Failure(string message) : Exception(message);

    public const string FileName = "browser-profile";

    // upstream refuses the two ids WebKit reserves; the port keeps the rule so one state directory
    // reads the same on both
    private static readonly Guid[] Reserved =
    [
        Guid.Empty,
        Guid.Parse("00000000-0000-0000-0000-000000000001"),
    ];

    private readonly string _file = Path.Combine(directory, FileName);

    /// <summary>
    /// Reads the profile id without creating one; null only when the file does not exist. A file that
    /// cannot be read or holds anything else throws and is left alone: a new id would orphan the store
    /// that holds every saved login.
    /// </summary>
    public Guid? ExistingIdentifier()
    {
        string text;
        try
        {
            text = File.ReadAllText(_file);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new Failure($"browser profile cannot be read: {_file}");
        }
        if (!Guid.TryParseExact(text.Trim(), "D", out var id) || Reserved.Contains(id))
            throw new Failure($"browser profile is not a UUID: {_file}");
        return id;
    }

    /// <summary>Reads the profile id, writing a new one only when the file does not exist.</summary>
    public Guid Identifier()
    {
        if (ExistingIdentifier() is { } existing) return existing;
        var id = Guid.NewGuid();
        Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
        var temp = _file + ".tmp";
        File.WriteAllText(temp, id.ToString("D").ToUpperInvariant() + "\n");
        AtomicFile.Replace(temp, _file);
        return id;
    }
}
