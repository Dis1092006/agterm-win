using System.Text.RegularExpressions;

namespace AgTerm.Core.Install;

/// <summary>Removes the temp directories of status and resume hooks that were killed before their own cleanup.
/// An agent kills a hook at its time limit, 10 seconds in the hooks the app installs.</summary>
public static partial class HookTempCleanup
{
    private static readonly TimeSpan MinimumAge = TimeSpan.FromHours(1);

    public static void Run(string tempDirectory, DateTime utcNow)
    {
        try
        {
            foreach (var directory in new DirectoryInfo(tempDirectory).EnumerateDirectories("agterm-*"))
                if (HookDirectoryName().IsMatch(directory.Name) && utcNow - directory.LastWriteTimeUtc > MinimumAge)
                    Remove(directory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    // Not recursive: a directory that holds anything a hook does not write stays.
    private static void Remove(DirectoryInfo directory)
    {
        try
        {
            if (directory.EnumerateFileSystemInfos().Any(entry => entry.Name != "stderr.txt"))
                return;
            File.Delete(Path.Join(directory.FullName, "stderr.txt"));
            directory.Delete();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    [GeneratedRegex(@"^agterm-(status|resume)-\d+-\d+-\d+$", RegexOptions.CultureInvariant)]
    private static partial Regex HookDirectoryName();
}
