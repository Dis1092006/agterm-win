using System.Security.AccessControl;
using System.Security.Principal;

namespace AgTerm.Core.Tests.Install;

// cmd seeds %RANDOM% from the clock once a second, so wrappers started in one second draw the same
// temporary names. A RANDOM variable in the environment overrides the dynamic one, which gives two
// hooks the same names without the clock: <prefix>-4242-4242-<attempt>. The first hook runs a tool
// that waits, so it keeps its name while the second hook runs.
internal static class SameSecondHooks
{
    public const string SameRandom = "4242";

    public static string[] AllNames(string prefix) =>
        [.. Enumerable.Range(1, 20).Select(attempt => $"{prefix}-{SameRandom}-{SameRandom}-{attempt}")];

    // writes to stderr, so a captured run leaves the wrapper's log and an uncaptured one does not
    public const string HoldingTool =
        "@echo off\r\n"
        + "echo %*>> \"%AGTERM_CAPTURE%\"\r\n"
        + "echo tool stderr 1>&2\r\n"
        + "if not defined AGTERM_HOLD exit /b 9\r\n"
        + ":wait\r\n"
        + "if exist \"%AGTERM_HOLD%\" exit /b 9\r\n"
        + "ping -n 2 127.0.0.1 >nul\r\n"
        + "goto wait\r\n";

    public static void WaitUntilExists(string path)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (!File.Exists(path))
        {
            Assert.True(DateTime.UtcNow < deadline, $"{path} did not appear");
            Thread.Sleep(10);
        }
    }

    /// <summary>A directory where folders can be created and files cannot, in it or below it.</summary>
    public static string WithoutFileCreation(string path)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        var directory = new DirectoryInfo(path);
        directory.Create();
        var security = directory.GetAccessControl();
        security.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!,
            FileSystemRights.CreateFiles, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None, AccessControlType.Deny));
        directory.SetAccessControl(security);
        var probe = Path.Join(directory.FullName, "probe");
        Directory.CreateDirectory(probe);
        var denied = false;
        try { File.WriteAllText(Path.Join(probe, "file"), ""); }
        catch (UnauthorizedAccessException) { denied = true; }
        Directory.Delete(probe, recursive: true);
        Assert.True(denied, $"{directory.FullName} keeps no deny rule; this test needs TEMP on NTFS");
        return directory.FullName;
    }
}

// WithoutFileCreation sets a deny rule, which only a volume that keeps ACLs (NTFS, ReFS) can hold
public sealed class TemporaryAclFactAttribute : FactAttribute
{
    public TemporaryAclFactAttribute()
    {
        string format;
        try
        {
            format = new DriveInfo(Path.GetPathRoot(Path.GetTempPath())!).DriveFormat;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            format = "an unknown volume";
        }
        if (format is not ("NTFS" or "ReFS"))
            Skip = $"The temporary directory is on {format}, which keeps no ACLs.";
    }
}
