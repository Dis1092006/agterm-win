using System.ComponentModel;
using System.Diagnostics;
using AgTerm.Core.Model;

namespace AgTerm.Xterm;

/// <summary>Asks the installed OpenCode for its version, so the installer knows which plugin it can load.</summary>
public static class OpenCodeVersionProbe
{
    // The npm shim starts Node and then OpenCode: 2 to 3 seconds on a warm machine.
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(10);

    /// <summary>The raw output of <c>opencode --version</c>, or null when it cannot be read in time.</summary>
    public static string? Run(string command = "opencode", TimeSpan? timeout = null)
    {
        var limit = timeout ?? DefaultTimeout;
        var clock = Stopwatch.StartNew();
        // npm installs a .cmd shim, which only cmd.exe can start by its bare name.
        var startInfo = new ProcessStartInfo
        {
            FileName = Path.Join(Environment.SystemDirectory, "cmd.exe"),
            Arguments = $"/d /s /c \"\"{command}\" --version\"",
            // cmd.exe looks in the current directory before PATH.
            WorkingDirectory = Environment.SystemDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var name in SurfaceEnvironment.OwnedVariables)
            startInfo.Environment.Remove(name);

        try
        {
            using var process = new Process { StartInfo = startInfo };
            process.Start();
            process.StandardInput.Close();
            process.ErrorDataReceived += static (_, _) => { };
            process.BeginErrorReadLine();
            var output = process.StandardOutput.ReadToEndAsync();
            if (process.WaitForExit(limit) && output.Wait(Remaining()))
                return process.ExitCode == 0 ? output.Result : null;
            process.Kill(entireProcessTree: true);
            return null;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException or AggregateException)
        {
            return null;
        }

        TimeSpan Remaining() => limit > clock.Elapsed ? limit - clock.Elapsed : TimeSpan.Zero;
    }
}
