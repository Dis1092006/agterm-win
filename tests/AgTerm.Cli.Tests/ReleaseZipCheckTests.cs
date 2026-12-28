using System.Diagnostics;
using System.IO.Compression;

namespace AgTerm.Cli.Tests;

/// <summary>
/// tools/check-release-zip.ps1 stops a release zip that does not unpack into one agterm-win folder, or
/// whose exes are built for another architecture. An x64 exe starts on the ARM64 runner under emulation,
/// so the start check alone does not see a wrong platform.
/// </summary>
public sealed class ReleaseZipCheckTests : IDisposable
{
    private const ushort X64 = 0x8664;
    private const ushort Arm64 = 0xAA64;
    private static readonly TimeSpan ProcessTimeout = TimeSpan.FromSeconds(60);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "agterm-release-zip-" + Guid.NewGuid().ToString("N"));

    public ReleaseZipCheckTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void A_zip_with_both_exes_for_its_architecture_passes()
    {
        var zip = MakeZip("arm64", ("agterm-win/agterm-win.exe", Pe(Arm64)), ("agterm-win/agtermctl.exe", Pe(Arm64)),
            ("agterm-win/LICENSE", "MIT"u8.ToArray()));

        var (exit, _, stderr) = Run(zip, "arm64");

        Assert.True(exit == 0, stderr);
    }

    [Fact]
    public void An_arm64_zip_with_an_x64_exe_fails()
    {
        var zip = MakeZip("arm64", ("agterm-win/agterm-win.exe", Pe(X64)), ("agterm-win/agtermctl.exe", Pe(Arm64)));

        var (exit, _, stderr) = Run(zip, "arm64");

        Assert.Equal(1, exit);
        Assert.Contains("agterm-win/agterm-win.exe is built for x64, not arm64", stderr, StringComparison.Ordinal);
    }

    [Fact]
    public void A_zip_without_the_top_folder_fails()
    {
        var zip = MakeZip("x64", ("agterm-win.exe", Pe(X64)), ("agterm-win/agterm-win.exe", Pe(X64)),
            ("agterm-win/agtermctl.exe", Pe(X64)));

        var (exit, _, stderr) = Run(zip, "x64");

        Assert.Equal(1, exit);
        Assert.Contains("not under agterm-win/: agterm-win.exe", stderr, StringComparison.Ordinal);
    }

    [Fact]
    public void A_zip_without_agtermctl_fails()
    {
        var zip = MakeZip("x64", ("agterm-win/agterm-win.exe", Pe(X64)));

        var (exit, _, stderr) = Run(zip, "x64");

        Assert.Equal(1, exit);
        Assert.Contains("missing: agterm-win/agtermctl.exe", stderr, StringComparison.Ordinal);
    }

    [Fact]
    public void An_exe_that_is_not_a_pe_file_fails()
    {
        var zip = MakeZip("x64", ("agterm-win/agterm-win.exe", "not an exe"u8.ToArray()), ("agterm-win/agtermctl.exe", Pe(X64)));

        var (exit, _, stderr) = Run(zip, "x64");

        Assert.Equal(1, exit);
        Assert.Contains("agterm-win/agterm-win.exe is not a PE file", stderr, StringComparison.Ordinal);
    }

    [Fact]
    public void A_zip_in_a_folder_with_brackets_is_read_from_that_folder()
    {
        var zip = MakeZip("x64", ("agterm-win/agterm-win.exe", Pe(X64)), ("agterm-win/agtermctl.exe", Pe(X64)));
        var bracketed = Path.Combine(_root, "[1]");
        Directory.CreateDirectory(bracketed);
        var moved = Path.Combine(bracketed, Path.GetFileName(zip));
        File.Move(zip, moved);

        var (exit, _, stderr) = Run(moved, "x64");

        Assert.True(exit == 0, stderr);
    }

    private string MakeZip(string arch, params (string Name, byte[] Bytes)[] entries)
    {
        var path = Path.Combine(_root, $"agterm-win-0.2.0-{arch}.zip");
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, bytes) in entries)
        {
            using var stream = archive.CreateEntry(name).Open();
            stream.Write(bytes);
        }
        return path;
    }

    /// <summary>The smallest header the check reads: "MZ", the PE header offset at 0x3C, "PE\0\0" and the machine.</summary>
    private static byte[] Pe(ushort machine)
    {
        var bytes = new byte[0x40 + 6];
        bytes[0] = (byte)'M';
        bytes[1] = (byte)'Z';
        BitConverter.GetBytes(0x40).CopyTo(bytes, 0x3C);
        "PE\0\0"u8.ToArray().CopyTo(bytes, 0x40);
        BitConverter.GetBytes(machine).CopyTo(bytes, 0x44);
        return bytes;
    }

    private static (int Exit, string Stdout, string Stderr) Run(string zip, string arch)
    {
        var script = Path.Combine(SkillTextTests.FindRepoRoot(), "tools", "check-release-zip.ps1");
        var info = new ProcessStartInfo("pwsh")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var arg in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-File", script, "-Zip", zip, "-Arch", arch })
            info.ArgumentList.Add(arg);
        using var process = Process.Start(info)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(ProcessTimeout))
        {
            process.Kill(entireProcessTree: true);
            Assert.Fail($"check-release-zip.ps1 did not exit in {ProcessTimeout.TotalSeconds} s");
        }
        return (process.ExitCode, stdout.Result, stderr.Result);
    }
}
