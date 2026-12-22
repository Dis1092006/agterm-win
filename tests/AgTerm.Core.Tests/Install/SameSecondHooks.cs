namespace AgTerm.Core.Tests.Install;

// cmd seeds %RANDOM% from the clock once a second, so wrappers started in one second draw the same
// temporary names. The first hook runs a tool that waits, which keeps its stderr file open while the
// second hook starts in the same second.
internal static class SameSecondHooks
{
    public const string HoldingTool =
        "@echo off\r\n"
        + "echo %*>> \"%AGTERM_CAPTURE%\"\r\n"
        + "if not defined AGTERM_HOLD exit /b 0\r\n"
        + ":wait\r\n"
        + "if exist \"%AGTERM_HOLD%\" exit /b 0\r\n"
        + "ping -n 2 127.0.0.1 >nul\r\n"
        + "goto wait\r\n";

    public static void WaitForTheStartOfASecond()
    {
        while (DateTime.Now.Millisecond > 50)
            Thread.Sleep(1);
    }

    public static void WaitUntilExists(string path)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (!File.Exists(path))
        {
            Assert.True(DateTime.UtcNow < deadline, $"{path} did not appear");
            Thread.Sleep(10);
        }
    }
}
