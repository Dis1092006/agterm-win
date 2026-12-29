using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace AgTerm.TestInfrastructure;

/// <summary>Gives each test process its own TEMP, so everything the tests create there goes away with one
/// delete. The test runner may kill the process before that delete ends, and WebView2 may still hold a file,
/// so each start also removes the directories of processes that have ended.</summary>
internal static class TestTempDirectory
{
    private const string Prefix = "agterm-run-";

    [ModuleInitializer]
    internal static void Redirect()
    {
        var parent = Path.GetTempPath();
        Sweep(parent);
        var own = Directory.CreateDirectory(Path.Combine(parent, Prefix + Environment.ProcessId)).FullName;
        Environment.SetEnvironmentVariable("TEMP", own);
        Environment.SetEnvironmentVariable("TMP", own);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => TryDelete(own);
    }

    internal static void Sweep(string parent)
    {
        foreach (var directory in Directory.GetDirectories(parent, Prefix + "*"))
        {
            if (int.TryParse(Path.GetFileName(directory)[Prefix.Length..], NumberStyles.None,
                    CultureInfo.InvariantCulture, out var id) && !IsRunning(id))
                TryDelete(directory);
        }
    }

    private static bool IsRunning(int id)
    {
        try
        {
            using var process = Process.GetProcessById(id);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static void TryDelete(string directory)
    {
        try
        {
            foreach (var file in new DirectoryInfo(directory).EnumerateFiles("*", new EnumerationOptions
                     {
                         RecurseSubdirectories = true,
                         AttributesToSkip = FileAttributes.ReparsePoint,
                     }))
            {
                if (file.IsReadOnly) file.IsReadOnly = false;
            }
            Directory.Delete(directory, recursive: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
        }
    }
}
