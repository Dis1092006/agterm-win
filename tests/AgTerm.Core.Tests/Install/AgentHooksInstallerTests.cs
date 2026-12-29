using System.Text.Json;
using System.Diagnostics;
using AgTerm.Core.Install;

namespace AgTerm.Core.Tests.Install;

public sealed class AgentHooksInstallerTests : IDisposable
{
    private readonly string _home = Path.Join(Path.GetTempPath(), $"agterm-hooks-{Guid.NewGuid():N}");

    public AgentHooksInstallerTests()
    {
        Directory.CreateDirectory(_home);
        File.WriteAllText(Path.Join(_home, "agtermctl.exe"), "");
    }
    public void Dispose() => Directory.Delete(_home, recursive: true);

    private static readonly string Cmd = Path.Join(Environment.SystemDirectory, "cmd.exe");
    private static readonly string PowerShell =
        Path.Join(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");

    [Fact]
    public void MergeAddsFiveClaudeEventsAndPreservesUserHooks()
    {
        const string existing = """{"theme":"dark","hooks":{"Stop":[{"hooks":[{"type":"command","command":"my-hook"}]}]}}""";
        var result = AgentHooksInstaller.MergeClaude(existing, @"C:\a b\agterm-agent-status.cmd");
        Assert.True(result.Changed);
        using var json = JsonDocument.Parse(result.Contents);
        Assert.Equal("dark", json.RootElement.GetProperty("theme").GetString());
        var hooks = json.RootElement.GetProperty("hooks");
        Assert.Equal("my-hook", hooks.GetProperty("Stop")[0].GetProperty("hooks")[0].GetProperty("command").GetString());
        Assert.Equal(2, hooks.GetProperty("Stop").GetArrayLength());
        Assert.Equal("permission_prompt", hooks.GetProperty("Notification")[0].GetProperty("matcher").GetString());
        Assert.Contains("blocked", hooks.GetProperty("PermissionRequest")[0].GetProperty("hooks")[0]
            .GetProperty("args").EnumerateArray().Select(value => value.GetString()));
        foreach (var eventName in new[] { "UserPromptSubmit", "PostToolUse", "Stop", "Notification", "PermissionRequest" })
        {
            var handler = hooks.GetProperty(eventName)[hooks.GetProperty(eventName).GetArrayLength() - 1]
                .GetProperty("hooks")[0];
            Assert.Equal(Cmd, handler.GetProperty("command").GetString());
            Assert.Contains(@"C:\a b\agterm-agent-status.cmd",
                handler.GetProperty("args").EnumerateArray().Select(arg => arg.GetString()));
        }
        Assert.False(AgentHooksInstaller.MergeClaude(result.Contents, @"C:\a b\agterm-agent-status.cmd").Changed);
    }

    [Fact]
    public void MergeUpdatesOwnedPathWithoutDuplicatingHooks()
    {
        var first = AgentHooksInstaller.MergeClaude(null, @"C:\old\agterm-agent-status.cmd");
        var updated = AgentHooksInstaller.MergeClaude(first.Contents, @"C:\new\agterm-agent-status.cmd");
        Assert.True(updated.Changed);
        Assert.DoesNotContain(@"C:\old\", updated.Contents, StringComparison.Ordinal);
        using var json = JsonDocument.Parse(updated.Contents);
        Assert.Equal(1, json.RootElement.GetProperty("hooks").GetProperty("Stop").GetArrayLength());
    }

    [Theory]
    [InlineData("cmd.exe")]
    [InlineData(@"D:\WinNT\SYSTEM32\CMD.EXE")]
    public void MergeReplacesAnOwnedHookThatNamesCmdInAnotherWay(string command)
    {
        const string wrapper = @"C:\a b\agterm-agent-status.cmd";
        var current = AgentHooksInstaller.MergeClaude(null, wrapper).Contents;
        var installed = current.Replace(JsonSerializer.Serialize(Cmd), JsonSerializer.Serialize(command), StringComparison.Ordinal);
        Assert.NotEqual(current, installed);

        Assert.Equal((current, true), AgentHooksInstaller.MergeClaude(installed, wrapper));
    }

    [Fact]
    public void MergeRefusesAHookThatRunsTheWrapperWithACmdOutsideWindows()
    {
        const string wrapper = @"C:\a b\agterm-agent-status.cmd";
        var altered = AgentHooksInstaller.MergeClaude(null, wrapper).Contents
            .Replace(JsonSerializer.Serialize(Cmd), JsonSerializer.Serialize(@"C:\tools\cmd.exe"), StringComparison.Ordinal);

        Assert.Throws<InvalidDataException>(() => AgentHooksInstaller.MergeClaude(altered, wrapper));
    }

    [Fact]
    public void MergeDoesNotDuplicateAmbiguousExistingWrapper()
    {
        var original = AgentHooksInstaller.MergeClaude(null, @"C:\old\agterm-agent-status.cmd").Contents;
        var altered = original.Replace("\"agterm-win\"", "\"unknown\"", StringComparison.Ordinal);

        Assert.Throws<InvalidDataException>(() =>
            AgentHooksInstaller.MergeClaude(altered, @"C:\new\agterm-agent-status.cmd"));
    }

    [Theory]
    [InlineData("{broken")]
    [InlineData("[]")]
    [InlineData("""{"hooks":42}""")]
    [InlineData("""{"hooks":null}""")]
    [InlineData("""{"hooks":{"Stop":"wrong"}}""")]
    [InlineData("""{"hooks":{"Stop":null}}""")]
    [InlineData("""{"hooks":{"Stop":[null]}}""")]
    [InlineData("""{"hooks":{"Stop":[{"hooks":"wrong"}]}}""")]
    public void MergeRefusesInvalidExistingSettings(string existing) =>
        Assert.Throws<InvalidDataException>(() => AgentHooksInstaller.MergeClaude(existing, @"C:\hook.cmd"));

    [Fact]
    public void InstallMakesBackupAndPreservesForeignPiExtension()
    {
        Directory.CreateDirectory(Path.Join(_home, ".claude"));
        Directory.CreateDirectory(Path.Join(_home, ".pi", "agent", "extensions"));
        var settings = Path.Join(_home, ".claude", "settings.json");
        File.WriteAllText(settings, """{"theme":"dark"}""");
        var pi = Path.Join(_home, ".pi", "agent", "extensions", "agterm-status.ts");
        File.WriteAllText(pi, "user extension");

        var outcome = Install(_home, "rem agterm-win-status-hook\n",
            "// agterm-win-pi-status-extension\n", Path.Join(_home, "agtermctl.exe"));

        Assert.True(outcome.IsWarning);
        Assert.Contains("Pi", outcome.Message);
        Assert.Equal("user extension", File.ReadAllText(pi));
        Assert.Equal("""{"theme":"dark"}""", File.ReadAllText(settings + ".bak"));
        using var json = JsonDocument.Parse(File.ReadAllText(settings));
        Assert.Equal("dark", json.RootElement.GetProperty("theme").GetString());
    }

    [Fact]
    public void RerunIsIdempotentAndMalformedSettingsStayUntouched()
    {
        var tool = Path.Join(_home, "agtermctl.exe");
        var first = Install(_home, "rem agterm-win-status-hook\n",
            "// agterm-win-pi-status-extension\n", tool);
        Assert.False(first.IsWarning);
        var settings = Path.Join(_home, ".claude", "settings.json");
        var bytes = File.ReadAllBytes(settings);
        var second = Install(_home, "rem agterm-win-status-hook\n",
            "// agterm-win-pi-status-extension\n", tool);
        Assert.False(second.IsWarning);
        Assert.Equal(bytes, File.ReadAllBytes(settings));
        Assert.False(File.Exists(settings + ".bak"));
        File.WriteAllText(settings, "{broken");
        var invalid = Install(_home, "rem agterm-win-status-hook\n",
            "// agterm-win-pi-status-extension\n", tool);
        Assert.True(invalid.IsWarning);
        Assert.Equal("{broken", File.ReadAllText(settings));
    }

    [Fact]
    public void ExistingSettingsWithInvalidUtf8AreNeverRewritten()
    {
        Directory.CreateDirectory(Path.Join(_home, ".claude"));
        var settings = Path.Join(_home, ".claude", "settings.json");
        var bytes = new byte[] { (byte)'{', (byte)'"', (byte)'x', (byte)'"', (byte)':',
            (byte)'"', 0xff, (byte)'"', (byte)'}' };
        File.WriteAllBytes(settings, bytes);

        var outcome = Install(_home, "rem agterm-win-status-hook\n",
            "// agterm-win-pi-status-extension\n", Path.Join(_home, "agtermctl.exe"));

        Assert.True(outcome.IsWarning);
        Assert.Equal(bytes, File.ReadAllBytes(settings));
        Assert.False(File.Exists(settings + ".bak"));
    }

    [Fact]
    public void PiInstallsOnlyInExistingAgentDirectoryAndRefreshesManagedExtension()
    {
        Directory.CreateDirectory(Path.Join(_home, ".pi", "agent"));
        var tool = Path.Join(_home, "agtermctl.exe");
        var first = Install(_home, "rem agterm-win-status-hook\n",
            "// agterm-win-pi-status-extension\nconst wrapper = __AGTERM_STATUS_WRAPPER__;\npi.exec(\"cmd.exe\");\n", tool);
        var pi = Path.Join(_home, ".pi", "agent", "extensions", AgentHooksInstaller.PiName);
        Assert.False(first.IsWarning);
        Assert.Contains("agterm-agent-status.cmd", File.ReadAllText(pi), StringComparison.Ordinal);
        Assert.Contains("pi.exec(\"cmd.exe\"", File.ReadAllText(pi), StringComparison.Ordinal);
        var second = Install(_home, "rem agterm-win-status-hook\n",
            "// agterm-win-pi-status-extension\nconst wrapper = __AGTERM_STATUS_WRAPPER__;\npi.exec(\"cmd.exe\");\n", tool);
        Assert.False(second.IsWarning);
        Assert.Contains("agterm-agent-status.cmd", File.ReadAllText(pi), StringComparison.Ordinal);
    }

    [Fact]
    public void ExistingForeignStatusScriptPreventsClaimingCompleteInstall()
    {
        var directory = Path.Join(_home, ".config", "agterm", "agent-status");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Join(directory, AgentHooksInstaller.WrapperName), "user script");

        var outcome = Install(_home, "rem agterm-win-status-hook\n",
            "// agterm-win-pi-status-extension\n", Path.Join(_home, "agtermctl.exe"));

        Assert.Equal("Install Failed", outcome.Title);
        Assert.Contains("not an agterm-win file", outcome.Message);
        Assert.DoesNotContain("was not installed", outcome.Message);
        Assert.False(Directory.Exists(Path.Join(_home, ".claude")));
    }

    [Fact]
    public void ChangedSettingsDoNotOverwritePriorBackup()
    {
        var tool = Path.Join(_home, "agtermctl.exe");
        var cmd = "rem agterm-win-status-hook\n";
        var pi = "// agterm-win-pi-status-extension\n";
        Directory.CreateDirectory(Path.Join(_home, ".claude"));
        var settings = Path.Join(_home, ".claude", "settings.json");
        File.WriteAllText(settings, """{"theme":"dark"}""");
        File.WriteAllText(settings + ".bak", "older backup");
        Install(_home, cmd, pi, tool);
        Assert.Equal("older backup", File.ReadAllText(settings + ".bak"));
        Assert.True(File.Exists(settings + ".bak.1"));
        Assert.Equal("""{"theme":"dark"}""", File.ReadAllText(settings + ".bak.1"));
    }

    [Fact]
    public void CmdWrapperReportsPaneSpecificStatusAndIsSilentOutsideAgterm()
    {
        var template = File.ReadAllText(Path.GetFullPath(
            Path.Join(AppContext.BaseDirectory, "..", "..", "..", "..",
                "src", "AgTerm.Xterm", "AgentStatus", AgentHooksInstaller.WrapperName)));
        var tool = Path.Join(_home, "fake tool.cmd");
        var capture = Path.Join(_home, "capture.txt");
        File.WriteAllText(tool, "@echo off\r\necho %*>> \"%AGTERM_CAPTURE%\"\r\nexit /b 9\r\n");
        Install(_home, template, "// agterm-win-pi-status-extension\n", tool);
        var wrapper = Path.Join(_home, ".config", "agterm", "agent-status", AgentHooksInstaller.WrapperName);

        var outside = InvokeStatus(wrapper, capture, inside: false);
        Assert.Equal((0, "", ""), outside);
        Assert.False(File.Exists(capture));

        var inside = InvokeStatus(wrapper, capture, inside: true);
        Assert.Equal((0, "", ""), inside);
        var line = File.ReadAllText(capture);
        Assert.Contains("session status \"active\" --target \"ABC\"", line);
        Assert.Contains("--socket \"pipe name\"", line);
        Assert.Contains("--pane \"right\"", line);
        Assert.Contains("--pane-id \"token-1\"", line);
        Assert.Contains("--blink", line);
    }

    private static (int Code, string Output, string Error) InvokeStatus(string wrapper, string capture, bool inside,
        string? temporary = null, string? random = null)
    {
        using var child = StartStatus(wrapper, capture, inside, temporary, random: random);
        var output = child.StandardOutput.ReadToEnd();
        var error = child.StandardError.ReadToEnd();
        child.WaitForExit();
        return (child.ExitCode, output, error);
    }

    // an empty temporary removes TEMP from the hook's environment
    private static Process StartStatus(string wrapper, string capture, bool inside, string? temporary = null,
        string? hold = null, string? random = null, string? directory = null)
    {
        var process = new ProcessStartInfo("cmd.exe")
        {
            WorkingDirectory = directory ?? "",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var arg in new[] { "/d", "/v:on", "/c", "call", wrapper,
            "active", "--blink", "agterm-win" })
            process.ArgumentList.Add(arg);
        process.Environment["AGTERM_CAPTURE"] = capture;
        process.Environment["AGTERM_SESSION_ID"] = inside ? "ABC" : "";
        process.Environment["AGTERM_SOCKET"] = "pipe name";
        process.Environment["AGTERM_PANE"] = "right";
        process.Environment["AGTERM_PANE_ID"] = "token-1";
        process.Environment.Remove("AGTERMCTL");
        if (temporary == "") process.Environment.Remove("TEMP");
        else if (temporary is not null) process.Environment["TEMP"] = temporary;
        if (hold is not null) process.Environment["AGTERM_HOLD"] = hold;
        if (random is not null) process.Environment["RANDOM"] = random;
        return Process.Start(process)!;
    }

    private string InstallStatusWrapper(string toolBody)
    {
        var template = File.ReadAllText(Path.GetFullPath(Path.Join(AppContext.BaseDirectory, "..", "..", "..", "..",
            "src", "AgTerm.Xterm", "AgentStatus", AgentHooksInstaller.WrapperName)));
        var tool = Path.Join(_home, "fake tool.cmd");
        File.WriteAllText(tool, toolBody);
        Install(_home, template, PiTemplate, tool);
        return Path.Join(_home, ".config", "agterm", "agent-status", AgentHooksInstaller.WrapperName);
    }

    private string StatusLog => Path.Join(_home, ".config", "agterm", "agent-status", "agent-status.log");

    [Fact]
    public void AHookThatDrawsTheNameOfARunningHookCapturesUnderItsNextName()
    {
        var wrapper = InstallStatusWrapper(SameSecondHooks.HoldingTool);
        var temporary = Directory.CreateDirectory(Path.Join(_home, "temp")).FullName;
        var firstCapture = Path.Join(_home, "first.txt");
        var secondCapture = Path.Join(_home, "second.txt");
        var release = Path.Join(_home, "release");

        using var first = StartStatus(wrapper, firstCapture, inside: true, temporary, hold: release,
            random: SameSecondHooks.SameRandom);
        try
        {
            SameSecondHooks.WaitUntilExists(firstCapture);
            Assert.Equal((0, "", ""), InvokeStatus(wrapper, secondCapture, inside: true, temporary,
                random: SameSecondHooks.SameRandom));
            Assert.Contains("session status \"active\"", File.ReadAllText(secondCapture));
            Assert.Contains("tool stderr", File.ReadAllText(StatusLog));
        }
        finally
        {
            File.WriteAllText(release, "");
            first.WaitForExit();
        }
        Assert.Equal("", first.StandardError.ReadToEnd());
        Assert.Empty(Directory.EnumerateFileSystemEntries(temporary));
    }

    [Fact]
    public void AFailedDeliveryIsLoggedWhenTheProjectHasItsOwnPowerShellExe()
    {
        var wrapper = InstallStatusWrapper("@echo off\r\necho tool stderr 1>&2\r\nexit /b 3\r\n");
        var project = Directory.CreateDirectory(Path.Join(_home, "project")).FullName;
        File.Copy(Path.Join(Environment.SystemDirectory, "hostname.exe"), Path.Join(project, "powershell.exe"));

        using var child = StartStatus(wrapper, Path.Join(_home, "capture.txt"), inside: true, directory: project);
        var output = child.StandardOutput.ReadToEnd();
        child.WaitForExit();

        Assert.Equal("", output);
        Assert.Contains("exit code 3", File.ReadAllText(StatusLog));
    }

    [Fact]
    public void AHookThatFindsEveryNameTakenSendsItsStatusWithoutCapture()
    {
        var capture = Path.Join(_home, "capture.txt");
        var wrapper = InstallStatusWrapper(SameSecondHooks.HoldingTool);
        var temporary = Directory.CreateDirectory(Path.Join(_home, "temp")).FullName;
        foreach (var name in SameSecondHooks.AllNames("agterm-status"))
            Directory.CreateDirectory(Path.Join(temporary, name));

        var result = InvokeStatus(wrapper, capture, inside: true, temporary, random: SameSecondHooks.SameRandom);

        Assert.Equal(0, result.Code);
        Assert.Contains("session status \"active\"", File.ReadAllText(capture));
        Assert.Contains("Could not capture agent-status stderr", result.Error);
        Assert.Equal(20, Directory.EnumerateFileSystemEntries(temporary).Count());
    }

    [Fact]
    public void WithoutATemporaryDirectoryTheStatusGoesWithoutCapture()
    {
        var capture = Path.Join(_home, "capture.txt");
        var wrapper = InstallStatusWrapper(SameSecondHooks.HoldingTool);

        var result = InvokeStatus(wrapper, capture, inside: true, temporary: "");

        Assert.Equal(0, result.Code);
        Assert.Contains("session status \"active\"", File.ReadAllText(capture));
        Assert.Contains("Could not capture agent-status stderr", result.Error);
    }

    [TemporaryAclFact]
    public void ATemporaryDirectoryThatTakesNoFilesSendsTheStatusWithoutCapture()
    {
        var capture = Path.Join(_home, "capture.txt");
        var wrapper = InstallStatusWrapper(SameSecondHooks.HoldingTool);
        var temporary = SameSecondHooks.WithoutFileCreation(Path.Join(_home, "no files"));

        var result = InvokeStatus(wrapper, capture, inside: true, temporary);

        Assert.Equal(0, result.Code);
        Assert.Contains("session status \"active\"", File.ReadAllText(capture));
        Assert.Contains("Could not capture agent-status stderr", result.Error);
        Assert.Empty(Directory.EnumerateFileSystemEntries(temporary));
    }

    [Theory]
    [InlineData("UserPromptSubmit", "active", "--blink")]
    [InlineData("PostToolUse", "active", "--blink")]
    [InlineData("Stop", "completed", "--auto-reset")]
    [InlineData("PermissionRequest", "blocked", "")]
    [InlineData("Notification", "blocked", "")]
    public void EveryClaudeHookForwardsOnlyItsStatusArguments(string eventName, string state, string flag)
    {
        var template = File.ReadAllText(Path.GetFullPath(Path.Join(AppContext.BaseDirectory, "..", "..", "..", "..",
            "src", "AgTerm.Xterm", "AgentStatus", AgentHooksInstaller.WrapperName)));
        var tool = Path.Join(_home, "fake tool.cmd");
        var capture = Path.Join(_home, "capture.txt");
        File.WriteAllText(tool, "@echo off\r\necho %*>> \"%AGTERM_CAPTURE%\"\r\nexit /b 9\r\n");
        Install(_home, template,
            "// agterm-win-pi-status-extension\n", tool);
        var settings = File.ReadAllText(Path.Join(_home, ".claude", "settings.json"));
        using var json = JsonDocument.Parse(settings);
        var handler = json.RootElement.GetProperty("hooks").GetProperty(eventName)[0].GetProperty("hooks")[0];
        var process = new ProcessStartInfo(handler.GetProperty("command").GetString()!)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var arg in handler.GetProperty("args").EnumerateArray())
            process.ArgumentList.Add(arg.GetString()!);
        process.Environment["AGTERM_CAPTURE"] = capture;
        process.Environment["AGTERM_SESSION_ID"] = "ABC";
        process.Environment["AGTERM_SOCKET"] = "pipe name";
        process.Environment["AGTERM_PANE"] = "right";
        process.Environment["AGTERM_PANE_ID"] = "token-1";
        using var child = Process.Start(process)!;
        Assert.Equal("", child.StandardOutput.ReadToEnd());
        Assert.Equal("", child.StandardError.ReadToEnd());
        child.WaitForExit();
        Assert.Equal(0, child.ExitCode);

        var expected = $"session status \"{state}\" --target \"ABC\" --socket \"pipe name\" --pane \"right\" --pane-id \"token-1\"";
        if (flag.Length > 0) expected += " " + flag;
        Assert.Equal(expected, File.ReadAllText(capture).Trim());
    }

    private const string WrapperTemplate = "rem agterm-win-status-hook\n";
    private const string PiTemplate = "// agterm-win-pi-status-extension\n";

    private const string OpenCodeTemplate = "// agterm-win-opencode-status-plugin\n";
    private const string OpenCode2Template = "// agterm-win-opencode-v2-status-plugin\n";

    private static InstallOutcome Install(string home, string wrapper, string pi, string tool, string? copilotHome = null,
        Func<string?>? openCodeVersion = null, Func<OpenCodeChoice>? choose = null, string? configDir = null, string? xdg = null) =>
        AgentHooksInstaller.Run(home, wrapper, pi, tool, File.ReadAllText(Path.GetFullPath(
            Path.Join(AppContext.BaseDirectory, "..", "..", "..", "..", "src", "AgTerm.Xterm", "AgentStatus",
                AgentHooksInstaller.CopilotLifecycleName))),
            new OpenCodeSetup(OpenCodeTemplate, OpenCode2Template, openCodeVersion ?? (() => null),
                choose ?? (() => throw new InvalidOperationException("The version was asked")), configDir, xdg), copilotHome);

    private string OpenCodePlugin => Path.Join(_home, ".config", "opencode", "plugins", AgentHooksInstaller.OpenCodeName);

    private static string OpenCode2PluginIn(string directory) => Path.Join(directory, "plugins", "agterm-v2", "tui.js");
    private string OpenCode2Plugin => OpenCode2PluginIn(Path.Join(_home, ".config", "opencode"));

    private InstallOutcome InstallWithOpenCode(string? version, OpenCodeChoice? choice = null, bool configured = true,
        string? configDir = null, string? xdg = null)
    {
        if (configured) Directory.CreateDirectory(Path.Join(_home, ".config", "opencode"));
        return Install(_home, WrapperTemplate, PiTemplate, Path.Join(_home, "agtermctl.exe"), openCodeVersion: () => version,
            choose: choice is { } answer ? () => answer : null, configDir: configDir, xdg: xdg);
    }

    [Fact]
    public void TheOpenCodePluginIsInstalledOnceAndRefreshedWhenTheBundledOneChanges()
    {
        var first = InstallWithOpenCode("1.20.3\n");
        Assert.False(first.IsWarning, first.Message);
        Assert.Contains($"OpenCode: {OpenCodePlugin} (restart OpenCode)", first.Message);
        Assert.Equal(OpenCodeTemplate, File.ReadAllText(OpenCodePlugin));

        File.SetLastWriteTimeUtc(OpenCodePlugin, DateTime.UnixEpoch);
        InstallWithOpenCode("1.20.3\n");
        Assert.Equal(DateTime.UnixEpoch, File.GetLastWriteTimeUtc(OpenCodePlugin));

        File.WriteAllText(OpenCodePlugin, OpenCodeTemplate + "// older\n");
        InstallWithOpenCode("1.20.3\n");
        Assert.Equal(OpenCodeTemplate, File.ReadAllText(OpenCodePlugin));
    }

    [Fact]
    public void WithoutAnOpenCodeDirectoryItIsNotStartedAndNothingIsInstalled()
    {
        var outcome = Install(_home, WrapperTemplate, PiTemplate, Path.Join(_home, "agtermctl.exe"),
            openCodeVersion: () => throw new InvalidOperationException("OpenCode was started"));

        Assert.False(outcome.IsWarning, outcome.Message);
        Assert.Contains("OpenCode: not installed (no .config\\opencode directory)", outcome.Message);
        Assert.False(Directory.Exists(Path.Join(_home, ".config", "opencode")));
    }

    [Fact]
    public void AnOpenCodePluginOfTheUserStaysUntouchedWithAWarning()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(OpenCodePlugin)!);
        File.WriteAllText(OpenCodePlugin, "// mine\n");

        var outcome = InstallWithOpenCode("1.20.3");

        Assert.True(outcome.IsWarning);
        Assert.Contains($"OpenCode: '{OpenCodePlugin}' is not an agterm-win file; left untouched.", outcome.Message);
        Assert.Equal("// mine\n", File.ReadAllText(OpenCodePlugin));
    }

    [Fact]
    public void OpenCode2GetsItsOwnPluginInPlaceOfTheOneForVersion1()
    {
        InstallWithOpenCode("1.20.3");
        for (var run = 0; run < 2; run++)
        {
            var outcome = InstallWithOpenCode("opencode v2.0.12\n");

            Assert.False(outcome.IsWarning, outcome.Message);
            Assert.Contains($"OpenCode: {OpenCode2Plugin} (restart OpenCode)", outcome.Message);
            Assert.Equal(OpenCode2Template, File.ReadAllText(OpenCode2Plugin));
            Assert.False(File.Exists(OpenCodePlugin));
            File.WriteAllText(OpenCodePlugin, OpenCodeTemplate);
        }
    }

    [Fact]
    public void AVersion1PluginOfTheUserStaysNextToTheOneForVersion2WithAWarning()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(OpenCodePlugin)!);
        File.WriteAllText(OpenCodePlugin, "// mine\n");

        var outcome = InstallWithOpenCode("2.0.12");

        Assert.True(outcome.IsWarning);
        Assert.Contains($"OpenCode: {OpenCode2Plugin} (restart OpenCode)", outcome.Message);
        Assert.Contains($"OpenCode: '{OpenCodePlugin}' is not an agterm-win file; left untouched.", outcome.Message);
        Assert.Equal("// mine\n", File.ReadAllText(OpenCodePlugin));
    }

    [Fact]
    public void AVersion1PluginThatCannotBeRemovedStaysWithAWarning()
    {
        InstallWithOpenCode("1.20.3");
        InstallOutcome outcome;
        using (File.Open(OpenCodePlugin, FileMode.Open, FileAccess.Read, FileShare.Read)) outcome = InstallWithOpenCode("2.0.12");

        Assert.True(outcome.IsWarning);
        Assert.Contains($"OpenCode: {OpenCode2Plugin} (restart OpenCode)", outcome.Message);
        Assert.Contains($"OpenCode: the plugin for version 1 could not be removed: ", outcome.Message);
        Assert.True(File.Exists(OpenCodePlugin));
    }

    [Fact]
    public void AVersion2PluginOfTheUserStaysUntouchedAndTheOneForVersion1IsKept()
    {
        InstallWithOpenCode("1.20.3");
        Directory.CreateDirectory(Path.GetDirectoryName(OpenCode2Plugin)!);
        File.WriteAllText(OpenCode2Plugin, "// mine\n");

        var outcome = InstallWithOpenCode("2.0.12");

        Assert.True(outcome.IsWarning);
        Assert.Contains($"OpenCode: '{OpenCode2Plugin}' is not an agterm-win file; left untouched.", outcome.Message);
        Assert.Equal("// mine\n", File.ReadAllText(OpenCode2Plugin));
        Assert.True(File.Exists(OpenCodePlugin));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OpenCode2IsInstalledInTheDirectoryItsVariablesName(bool configDir)
    {
        var root = Path.Join(_home, "elsewhere");
        var directory = configDir ? root : Path.Join(root, "opencode");
        Directory.CreateDirectory(directory);

        var outcome = InstallWithOpenCode("2.0.12", configured: false,
            configDir: configDir ? root : null, xdg: configDir ? Path.Join(_home, "unused") : root);

        Assert.False(outcome.IsWarning, outcome.Message);
        Assert.True(File.Exists(OpenCode2PluginIn(directory)));
        Assert.False(File.Exists(OpenCode2Plugin));
    }

    [Fact]
    public void OpenCode1IgnoresTheDirectoryVariables()
    {
        var elsewhere = Directory.CreateDirectory(Path.Join(_home, "elsewhere")).FullName;

        InstallWithOpenCode("1.20.3", configDir: elsewhere, xdg: elsewhere);

        Assert.True(File.Exists(OpenCodePlugin));
        Assert.Empty(Directory.GetFileSystemEntries(elsewhere));
    }

    [Theory]
    [InlineData("")]
    [InlineData("relative")]
    public void OpenCode2IsSkippedWithAWarningWhenItsDirectoryCannotBeTold(string configDir)
    {
        var outcome = InstallWithOpenCode("2.0.12", configDir: configDir);

        Assert.True(outcome.IsWarning);
        Assert.Contains("OpenCode: skipped (OPENCODE_CONFIG_DIR or XDG_CONFIG_HOME is not a full path)", outcome.Message);
        Assert.False(File.Exists(OpenCode2Plugin));
    }

    [Fact]
    public void ADirectoryVariableThatNamesNothingMeansOpenCode2IsNotInstalled()
    {
        var missing = Path.Join(_home, "missing");
        var outcome = InstallWithOpenCode("2.0.12", configDir: missing);

        Assert.False(outcome.IsWarning, outcome.Message);
        Assert.Contains($"OpenCode: not installed (no configuration directory at {missing})", outcome.Message);
        Assert.False(Directory.Exists(missing));
    }

    [Fact]
    public void AnUnknownVersionIsAskedAndTheAnswerDecides()
    {
        var skipped = InstallWithOpenCode(null, OpenCodeChoice.Skip);
        Assert.False(skipped.IsWarning, skipped.Message);
        Assert.Contains("OpenCode: skipped", skipped.Message);
        Assert.False(Directory.Exists(Path.Join(_home, ".config", "opencode", "plugins")));

        InstallWithOpenCode("3.0.0", OpenCodeChoice.Version1);
        Assert.True(File.Exists(OpenCodePlugin));
        Assert.False(File.Exists(OpenCode2Plugin));

        InstallWithOpenCode(null, OpenCodeChoice.Version2);
        Assert.True(File.Exists(OpenCode2Plugin));
        Assert.False(File.Exists(OpenCodePlugin));
    }

    [Theory]
    [InlineData("1.18.31\n", 1)]
    [InlineData("1.19.0-dev", 1)]
    [InlineData(" v2.0.12 \r\n", 2)]
    [InlineData("2.1.0-beta.3+build.7", 2)]
    [InlineData("opencode v2.0.12\n", 2)]
    [InlineData("opencode 2.0.12\n", 2)]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("3.0.0", null)]
    [InlineData("0.0.0-dev", null)]
    [InlineData("2", null)]
    [InlineData("2.0", null)]
    [InlineData("2.x.1", null)]
    [InlineData("opencode version 2.0.12", null)]
    [InlineData("warning\n2.0.12", null)]
    [InlineData("1.18.31\n2.0.12", null)]
    public void TheMajorVersionOfOpenCodeIsReadFromItsVersionOutput(string? output, int? major) =>
        Assert.Equal(major, AgentHooksInstaller.OpenCodeMajorVersion(output));

    private string CopilotHooksFile => Path.Join(_home, ".copilot", "hooks", AgentHooksInstaller.CopilotHooksName);

    [Fact]
    public void CopilotHooksHandleErrorsAndSessionLifecycle()
    {
        using var json = JsonDocument.Parse(AgentHooksInstaller.BuildCopilot(
            @"C:\a b\agterm-agent-status.cmd"));
        var hooks = json.RootElement.GetProperty("hooks");
        foreach (var eventName in new[] { "sessionStart", "errorOccurred", "sessionEnd" })
        {
            Assert.True(hooks.TryGetProperty(eventName, out var entries), $"Missing {eventName} hook");
            var handler = entries[0];
            Assert.Equal(PowerShell, handler.GetProperty("exec").GetString());
            var args = handler.GetProperty("args").EnumerateArray().Select(arg => arg.GetString()).ToArray();
            Assert.Contains(@"C:\a b\agterm-copilot-lifecycle.ps1", args);
            Assert.Contains(eventName, args);
        }
    }

    [Fact]
    public void FailedStatusDeliveryIsLoggedWithoutInterruptingTheAgent()
    {
        var template = File.ReadAllText(Path.GetFullPath(Path.Join(AppContext.BaseDirectory, "..", "..", "..", "..",
            "src", "AgTerm.Xterm", "AgentStatus", AgentHooksInstaller.WrapperName)));
        var tool = Path.Join(_home, "fake tool.cmd");
        File.WriteAllText(tool, "@echo off\r\necho control pipe unavailable 1>&2\r\nexit /b 9\r\n");
        Install(_home, template, PiTemplate, tool);
        var directory = Path.Join(_home, ".config", "agterm", "agent-status");

        Assert.Equal((0, "", ""), InvokeStatus(Path.Join(directory, AgentHooksInstaller.WrapperName),
            Path.Join(_home, "capture.txt"), inside: true));

        var log = Path.Join(directory, "agent-status.log");
        Assert.True(File.Exists(log), "Failed status delivery produced no diagnostic log");
        Assert.Contains("control pipe unavailable", File.ReadAllText(log));
        Assert.Contains("exit code 9", File.ReadAllText(log));
    }

    [Fact]
    public void AnUnwritableDiagnosticLogDoesNotPreventStatusDelivery()
    {
        var template = File.ReadAllText(Path.GetFullPath(Path.Join(AppContext.BaseDirectory, "..", "..", "..", "..",
            "src", "AgTerm.Xterm", "AgentStatus", AgentHooksInstaller.WrapperName)));
        var tool = Path.Join(_home, "fake tool.cmd");
        var capture = Path.Join(_home, "capture.txt");
        File.WriteAllText(tool, "@echo off\r\necho %*>> \"%AGTERM_CAPTURE%\"\r\necho pipe unavailable 1>&2\r\nexit /b 9\r\n");
        Install(_home, template, PiTemplate, tool);
        var directory = Path.Join(_home, ".config", "agterm", "agent-status");
        Directory.CreateDirectory(Path.Join(directory, "agent-status.log"));

        var result = InvokeStatus(Path.Join(directory, AgentHooksInstaller.WrapperName), capture, inside: true);

        Assert.Equal(0, result.Code);
        Assert.True(File.Exists(capture));
        Assert.Contains("Could not write agent-status.log", result.Error);
    }

    [Fact]
    public void MissingStatusToolIsLoggedAndTheAgentStillContinues()
    {
        var template = File.ReadAllText(Path.GetFullPath(Path.Join(AppContext.BaseDirectory, "..", "..", "..", "..",
            "src", "AgTerm.Xterm", "AgentStatus", AgentHooksInstaller.WrapperName)));
        var tool = Path.Join(_home, "missing tool.cmd");
        File.WriteAllText(tool, "@echo off\r\n");
        Install(_home, template, PiTemplate, tool);
        File.Delete(tool);
        var directory = Path.Join(_home, ".config", "agterm", "agent-status");

        Assert.Equal((0, "", ""), InvokeStatus(Path.Join(directory, AgentHooksInstaller.WrapperName),
            Path.Join(_home, "capture.txt"), inside: true));
        var log = File.ReadAllText(Path.Join(directory, "agent-status.log"));
        Assert.Contains("exit code", log);
        Assert.Contains("not recognized", log);
    }

    [Fact]
    public void SuccessfulStatusDeliveryDoesNotCreateADiagnosticLog()
    {
        var template = File.ReadAllText(Path.GetFullPath(Path.Join(AppContext.BaseDirectory, "..", "..", "..", "..",
            "src", "AgTerm.Xterm", "AgentStatus", AgentHooksInstaller.WrapperName)));
        var tool = Path.Join(_home, "fake tool.cmd");
        File.WriteAllText(tool, "@echo off\r\necho ignored output\r\necho ignored stderr 1>&2\r\nexit /b 0\r\n");
        Install(_home, template, PiTemplate, tool);
        var directory = Path.Join(_home, ".config", "agterm", "agent-status");

        Assert.Equal((0, "", ""), InvokeStatus(Path.Join(directory, AgentHooksInstaller.WrapperName),
            Path.Join(_home, "capture.txt"), inside: false));
        Assert.Equal((0, "", ""), InvokeStatus(Path.Join(directory, AgentHooksInstaller.WrapperName),
            Path.Join(_home, "capture.txt"), inside: true));
        Assert.False(File.Exists(Path.Join(directory, "agent-status.log")));
        Directory.CreateDirectory(Path.Join(directory, "agent-status.log"));
        Assert.Equal((0, "", ""), InvokeStatus(Path.Join(directory, AgentHooksInstaller.WrapperName),
            Path.Join(_home, "capture.txt"), inside: true));
    }

    [Fact]
    public void AnUnwritableTemporaryDirectoryDoesNotPreventStatusDelivery()
    {
        var template = File.ReadAllText(Path.GetFullPath(Path.Join(AppContext.BaseDirectory, "..", "..", "..", "..",
            "src", "AgTerm.Xterm", "AgentStatus", AgentHooksInstaller.WrapperName)));
        var tool = Path.Join(_home, "fake tool.cmd");
        var capture = Path.Join(_home, "capture.txt");
        File.WriteAllText(tool, "@echo off\r\necho %*>> \"%AGTERM_CAPTURE%\"\r\nexit /b 0\r\n");
        Install(_home, template, PiTemplate, tool);
        var directory = Path.Join(_home, ".config", "agterm", "agent-status");
        var result = InvokeStatus(Path.Join(directory, AgentHooksInstaller.WrapperName), capture, inside: true,
            temporary: Path.Join(_home, "missing temp"));
        Assert.Equal(0, result.Code);
        Assert.True(File.Exists(capture));
        Assert.Contains("Could not capture agent-status stderr", result.Error);
    }

    [Fact]
    public void CopilotHooksGoIntoAnOwnedFileWhenCopilotIsInstalled()
    {
        Directory.CreateDirectory(Path.Join(_home, ".copilot"));

        var outcome = Install(_home, WrapperTemplate, PiTemplate, Path.Join(_home, "agtermctl.exe"));

        Assert.False(outcome.IsWarning);
        Assert.Contains($"Copilot CLI: {CopilotHooksFile}", outcome.Message);
        using var json = JsonDocument.Parse(File.ReadAllText(CopilotHooksFile));
        Assert.Equal(1, json.RootElement.GetProperty("version").GetInt32());
        var hooks = json.RootElement.GetProperty("hooks");
        Assert.Equal(
            new[] { "sessionStart", "userPromptSubmitted", "postToolUse", "postToolUseFailure", "agentStop", "notification",
                "errorOccurred", "sessionEnd" },
            hooks.EnumerateObject().Select(property => property.Name));
        Assert.Equal(new[] { "permission_prompt", "elicitation_dialog" },
            hooks.GetProperty("notification").EnumerateArray().Select(entry => entry.GetProperty("matcher").GetString()));
        var wrapper = Path.Join(_home, ".config", "agterm", "agent-status", AgentHooksInstaller.WrapperName);
        foreach (var property in hooks.EnumerateObject())
            foreach (var handler in property.Value.EnumerateArray())
            {
                Assert.Equal("command", handler.GetProperty("type").GetString());
                var args = handler.GetProperty("args").EnumerateArray().Select(arg => arg.GetString()).ToArray();
                if (property.Name is "postToolUse" or "postToolUseFailure")
                {
                    Assert.Equal(Cmd, handler.GetProperty("exec").GetString());
                    Assert.Equal(new[] { "/d", "/v:on", "/c", "call", wrapper, "active", "--blink", "agterm-win" }, args);
                }
                else
                {
                    Assert.Equal(PowerShell, handler.GetProperty("exec").GetString());
                    Assert.Contains(Path.Join(Path.GetDirectoryName(wrapper), AgentHooksInstaller.CopilotLifecycleName), args);
                }
            }
    }

    [Fact]
    public void CopilotToolHooksFromTheLifecycleOnlyLayoutUpgradeWithABackup()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(CopilotHooksFile)!);
        const string previous = """
            {"version":1,"hooks":{"postToolUse":[{"type":"command","exec":"powershell.exe","args":["-NoLogo","-NoProfile","-NonInteractive","-ExecutionPolicy","Bypass","-File","C:\\old\\agterm-copilot-lifecycle.ps1","postToolUse","agterm-win"],"timeoutSec":10}]}}
            """;
        File.WriteAllText(CopilotHooksFile, previous);
        var outcome = Install(_home, WrapperTemplate, PiTemplate, Path.Join(_home, "agtermctl.exe"));
        Assert.False(outcome.IsWarning);
        Assert.Equal(previous, File.ReadAllText(CopilotHooksFile + ".bak"));
        using var json = JsonDocument.Parse(File.ReadAllText(CopilotHooksFile));
        Assert.Equal(Cmd, json.RootElement.GetProperty("hooks").GetProperty("postToolUse")[0].GetProperty("exec").GetString());
    }

    [Fact]
    public void CopilotHooksThatNameTheProgramsWithoutAPathUpgradeWithABackup()
    {
        Directory.CreateDirectory(Path.Join(_home, ".copilot"));
        var tool = Path.Join(_home, "agtermctl.exe");
        Install(_home, WrapperTemplate, PiTemplate, tool);
        var current = File.ReadAllText(CopilotHooksFile);
        var installed = current.Replace(JsonSerializer.Serialize(Cmd), "\"cmd.exe\"", StringComparison.Ordinal)
            .Replace(JsonSerializer.Serialize(PowerShell), "\"powershell.exe\"", StringComparison.Ordinal);
        Assert.NotEqual(current, installed);
        File.WriteAllText(CopilotHooksFile, installed);

        var outcome = Install(_home, WrapperTemplate, PiTemplate, tool);

        Assert.False(outcome.IsWarning);
        Assert.Equal(current, File.ReadAllText(CopilotHooksFile));
        Assert.Equal(installed, File.ReadAllText(CopilotHooksFile + ".bak"));
    }

    [Fact]
    public void CopilotHooksAreSkippedWithoutWarningWhenCopilotIsMissing()
    {
        var outcome = Install(_home, WrapperTemplate, PiTemplate, Path.Join(_home, "agtermctl.exe"));

        Assert.False(outcome.IsWarning);
        Assert.Contains("Copilot CLI: not installed (no .copilot directory)", outcome.Message);
        Assert.False(Directory.Exists(Path.Join(_home, ".copilot")));
    }

    [Fact]
    public void CopilotRerunIsIdempotentAndAChangedOwnedFileIsRefreshedWithBackup()
    {
        Directory.CreateDirectory(Path.Join(_home, ".copilot"));
        var tool = Path.Join(_home, "agtermctl.exe");
        Install(_home, WrapperTemplate, PiTemplate, tool);
        var bytes = File.ReadAllBytes(CopilotHooksFile);

        var second = Install(_home, WrapperTemplate, PiTemplate, tool);
        Assert.False(second.IsWarning);
        Assert.Equal(bytes, File.ReadAllBytes(CopilotHooksFile));
        Assert.False(File.Exists(CopilotHooksFile + ".bak"));

        var edited = File.ReadAllText(CopilotHooksFile).Replace("\"timeoutSec\": 10", "\"timeoutSec\": 99", StringComparison.Ordinal);
        File.WriteAllText(CopilotHooksFile, edited);
        var third = Install(_home, WrapperTemplate, PiTemplate, tool);
        Assert.False(third.IsWarning);
        Assert.Equal(bytes, File.ReadAllBytes(CopilotHooksFile));
        Assert.Equal(edited, File.ReadAllText(CopilotHooksFile + ".bak"));
    }

    [Fact]
    public void LegacyCopilotHooksUpgradeToTheLifecycleHandlerWithABackup()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(CopilotHooksFile)!);
        const string legacy = """
            {"version":1,"hooks":{"agentStop":[{"type":"command","exec":"cmd.exe","args":["/d","/v:on","/c","call","C:\\old\\agterm-agent-status.cmd","completed","--auto-reset","agterm-win"]}]}}
            """;
        File.WriteAllText(CopilotHooksFile, legacy);
        var outcome = Install(_home, WrapperTemplate, PiTemplate, Path.Join(_home, "agtermctl.exe"));
        Assert.False(outcome.IsWarning);
        Assert.Equal(legacy, File.ReadAllText(CopilotHooksFile + ".bak"));
        Assert.Contains("errorOccurred", File.ReadAllText(CopilotHooksFile));
    }

    [Fact]
    public void CopilotHomeOverrideIsUsedAndForeignHooksStayUntouched()
    {
        var custom = Path.Join(_home, "custom copilot");
        Directory.CreateDirectory(Path.Join(custom, "hooks"));
        Directory.CreateDirectory(Path.Join(_home, ".copilot"));
        var file = Path.Join(custom, "hooks", AgentHooksInstaller.CopilotHooksName);
        File.WriteAllText(file, "foreign");
        var outcome = Install(_home, WrapperTemplate, PiTemplate, Path.Join(_home, "agtermctl.exe"), custom);
        Assert.True(outcome.IsWarning);
        Assert.Equal("foreign", File.ReadAllText(file));
        Assert.False(File.Exists(CopilotHooksFile));
    }

    [Fact]
    public void ForeignLifecycleScriptIsNotOverwrittenOrReferencedByNewHooks()
    {
        var scripts = Path.Join(_home, ".config", "agterm", "agent-status");
        Directory.CreateDirectory(scripts);
        var file = Path.Join(scripts, AgentHooksInstaller.CopilotLifecycleName);
        File.WriteAllText(file, "foreign");
        var outcome = Install(_home, WrapperTemplate, PiTemplate, Path.Join(_home, "agtermctl.exe"));
        Assert.True(outcome.IsWarning);
        Assert.Equal("foreign", File.ReadAllText(file));
        Assert.False(File.Exists(Path.Join(scripts, AgentHooksInstaller.WrapperName)));
        Assert.False(Directory.Exists(Path.Join(_home, ".claude")));
    }

    [Theory]
    [InlineData("{broken")]
    [InlineData("[]")]
    [InlineData("""{"version":1,"hooks":{"agentStop":[{"type":"command","bash":"./mine.sh"}]}}""")]
    [InlineData("""{"version":1,"hooks":{"agentStop":[{"type":"command","exec":"cmd.exe","args":["/d","/v:on","/c","call","C:\\x\\agterm-agent-status.cmd","completed","mine"]}]}}""")]
    [InlineData("""{"version":1,"hooks":{"agentStop":"wrong"}}""")]
    public void ForeignOrInvalidCopilotHooksFileStaysUntouched(string existing)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(CopilotHooksFile)!);
        File.WriteAllText(CopilotHooksFile, existing);

        var outcome = Install(_home, WrapperTemplate, PiTemplate, Path.Join(_home, "agtermctl.exe"));

        Assert.True(outcome.IsWarning);
        Assert.Contains("Copilot CLI:", outcome.Message);
        Assert.Equal(existing, File.ReadAllText(CopilotHooksFile));
        Assert.False(File.Exists(CopilotHooksFile + ".bak"));
    }

    [Theory]
    [InlineData("userPromptSubmitted", 0, "active", "--blink")]
    [InlineData("postToolUse", 0, "active", "--blink")]
    [InlineData("postToolUseFailure", 0, "active", "--blink")]
    [InlineData("agentStop", 0, "completed", "--auto-reset")]
    [InlineData("notification", 0, "blocked", "")]
    [InlineData("notification", 1, "blocked", "")]
    public void EveryCopilotHookForwardsOnlyItsStatusArguments(string eventName, int index, string state, string flag)
    {
        Directory.CreateDirectory(Path.Join(_home, ".copilot"));
        var template = File.ReadAllText(Path.GetFullPath(Path.Join(AppContext.BaseDirectory, "..", "..", "..", "..",
            "src", "AgTerm.Xterm", "AgentStatus", AgentHooksInstaller.WrapperName)));
        var tool = Path.Join(_home, "fake tool.cmd");
        var capture = Path.Join(_home, "capture.txt");
        File.WriteAllText(tool, "@echo off\r\necho %*>> \"%AGTERM_CAPTURE%\"\r\nexit /b 9\r\n");
        Install(_home, template, PiTemplate, tool);
        using var json = JsonDocument.Parse(File.ReadAllText(CopilotHooksFile));
        var handler = json.RootElement.GetProperty("hooks").GetProperty(eventName)[index];
        var process = new ProcessStartInfo(handler.GetProperty("exec").GetString()!)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var arg in handler.GetProperty("args").EnumerateArray())
            process.ArgumentList.Add(arg.GetString()!);
        process.Environment["AGTERM_CAPTURE"] = capture;
        process.Environment["AGTERM_SESSION_ID"] = "ABC";
        process.Environment["AGTERM_SOCKET"] = "pipe name";
        process.Environment["AGTERM_PANE"] = "right";
        process.Environment["AGTERM_PANE_ID"] = "token-1";
        process.Environment.Remove("AGTERMCTL");
        using var child = Process.Start(process)!;
        child.StandardInput.Write("""{"sessionId":"parent","timestamp":1,"notification_type":"permission_prompt"}""");
        child.StandardInput.Close();
        Assert.Equal("", child.StandardOutput.ReadToEnd());
        Assert.Equal("", child.StandardError.ReadToEnd());
        child.WaitForExit();
        Assert.Equal(0, child.ExitCode);

        var expected = $"session status \"{state}\" --target \"ABC\" --socket \"pipe name\" --pane \"right\" --pane-id \"token-1\"";
        if (flag.Length > 0) expected += " " + flag;
        Assert.Equal(expected, File.ReadAllText(capture).Trim());
    }

    [Theory]
    [InlineData("a b", false)]
    [InlineData("a&b", true)]
    [InlineData("a%b", true)]
    [InlineData("a!b", true)]
    public void CmdInstallerAcceptsSpacesAndRefusesUnsafePaths(string folder, bool shouldFail)
    {
        var home = Path.Join(_home, folder);
        Directory.CreateDirectory(home);
        var template = File.ReadAllText(Path.GetFullPath(
            Path.Join(AppContext.BaseDirectory, "..", "..", "..", "..",
                "src", "AgTerm.Xterm", "AgentStatus", AgentHooksInstaller.WrapperName)));
        var tool = Path.Join(home, "fake tool.cmd");
        var capture = Path.Join(home, "capture.txt");
        File.WriteAllText(tool, "@echo off\r\necho %*>> \"%AGTERM_CAPTURE%\"\r\n");
        var outcome = Install(home, template,
            "// agterm-win-pi-status-extension\n", tool);
        if (shouldFail)
        {
            Assert.True(outcome.IsWarning);
            Assert.Contains("cannot be quoted safely", outcome.Message);
            Assert.False(Directory.Exists(Path.Join(home, ".claude")));
            return;
        }
        Assert.False(outcome.IsWarning);
        var wrapper = Path.Join(home, ".config", "agterm", "agent-status", AgentHooksInstaller.WrapperName);
        var result = InvokeStatus(wrapper, capture, inside: true);
        Assert.True(result.Code == 0, result.Error);
        Assert.Equal(("", ""), (result.Output, result.Error));
        Assert.Contains("session status \"active\"", File.ReadAllText(capture));
    }
}
