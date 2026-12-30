namespace AgTerm.Core.Model;

/// <summary>`crash.log` in the state directory: the errors that end the app.</summary>
public static class CrashLog
{
    public const string FileName = "crash.log";
    public const int MaxBytes = 256 * 1024;

    /// <summary>Never throws: it runs while the process is going down.</summary>
    public static void Write(string directory, string version, string message, Exception? error, DateTimeOffset now)
    {
        try
        {
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, FileName);
            var entry = $"{now:O} agterm-win {version}{Environment.NewLine}{message}{Environment.NewLine}"
                + $"{error}{Environment.NewLine}{Environment.NewLine}";
            var file = new FileInfo(path);
            if (file.Exists && file.Length > MaxBytes)
                File.WriteAllText(path, entry);
            else
                File.AppendAllText(path, entry);
        }
        catch (Exception)
        {
        }
    }
}
