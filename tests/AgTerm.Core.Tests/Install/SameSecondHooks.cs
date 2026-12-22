using System.Security.AccessControl;
using System.Security.Principal;

namespace AgTerm.Core.Tests.Install;

// cmd seeds %RANDOM% from the clock once a second, so wrappers started in one second draw the same
// temporary names. A RANDOM variable in the environment overrides the dynamic one, which gives two
// hooks the same names without the clock. The first hook runs a tool that waits, so it keeps its
// stderr file open while the second hook runs.
internal static class SameSecondHooks
{
    public const string SameRandom = "4242";

    public const string HoldingTool =
        "@echo off\r\n"
        + "echo %*>> \"%AGTERM_CAPTURE%\"\r\n"
        + "if not defined AGTERM_HOLD exit /b 0\r\n"
        + ":wait\r\n"
        + "if exist \"%AGTERM_HOLD%\" exit /b 0\r\n"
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
        return directory.FullName;
    }
}
