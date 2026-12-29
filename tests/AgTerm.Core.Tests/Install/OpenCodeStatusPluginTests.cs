using System.Diagnostics;
using System.Text.Json;
using AgTerm.Core.Install;

namespace AgTerm.Core.Tests.Install;

/// <summary>Runs the OpenCode 1.x plugin in Node, with a batch file in place of the status script that
/// records its arguments. Ported from upstream's OpenCodeStatusHookTests.</summary>
public sealed class OpenCodeStatusPluginTests : IDisposable
{
    private const string Active = "active --blink agterm-win";
    private const string Blocked = "blocked agterm-win";
    private const string Completed = "completed --auto-reset agterm-win";

    private readonly string _root = Path.Join(Path.GetTempPath(), $"agterm opencode {Guid.NewGuid():N}");
    private string Statuses => Path.Join(_root, "statuses.txt");
    private string Wrapper => Path.Join(_root, "status wrapper.cmd");
    private static string Plugin => Path.GetFullPath(Path.Join(AppContext.BaseDirectory, "..", "..", "..", "..",
        "src", "AgTerm.Xterm", "AgentStatus", "agterm-status.js"));

    private const string RecordArguments = "@echo off\r\n>>\"%AGTERM_CAPTURE%\" echo %*\r\n";

    private const string RunEvents = """
        import { readFileSync } from "node:fs";
        import { pathToFileURL } from "node:url";
        const { AgtermStatusPlugin } = await import(pathToFileURL(process.env.AGTERM_PLUGIN).href);
        const hooks = await AgtermStatusPlugin();
        if (typeof hooks.event !== "function") process.exit(0);
        for (const event of JSON.parse(readFileSync(process.env.AGTERM_EVENTS, "utf8"))) await hooks.event({ event });
        """;

    public OpenCodeStatusPluginTests()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(Wrapper, RecordArguments);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private void RunNode(string harness, object[]? events = null, bool inside = true, string? wrapper = null, string? home = null,
        bool planted = false)
    {
        var script = Path.Join(_root, "harness.mjs");
        var eventsFile = Path.Join(_root, "events.json");
        File.WriteAllText(script, harness);
        File.WriteAllText(eventsFile, JsonSerializer.Serialize(events ?? []));
        var start = new ProcessStartInfo("node")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        start.ArgumentList.Add(script);
        start.Environment["AGTERM_PLUGIN"] = Plugin;
        start.Environment["AGTERM_EVENTS"] = eventsFile;
        start.Environment["AGTERM_CAPTURE"] = Statuses;
        start.Environment["AGTERM_ROOT"] = _root;
        start.Environment.Remove("AGTERM_SESSION_ID");
        start.Environment.Remove("AGTERM_STATUS_WRAPPER");
        if (inside) start.Environment["AGTERM_SESSION_ID"] = "sid";
        if (home is null) start.Environment["AGTERM_STATUS_WRAPPER"] = wrapper ?? Wrapper;
        else start.Environment["USERPROFILE"] = home;
        if (planted)
        {
            start.WorkingDirectory = PlantSystemTools();
            start.Environment["PATH"] = start.WorkingDirectory + ";" + Environment.GetEnvironmentVariable("PATH");
        }
        using var child = Process.Start(start)!;
        var output = child.StandardOutput.ReadToEndAsync();
        var error = child.StandardError.ReadToEndAsync();
        if (!child.WaitForExit(60_000))
        {
            child.Kill(entireProcessTree: true);
            Assert.Fail("The plugin did not finish");
        }
        child.WaitForExit();
        Assert.True(child.ExitCode == 0, $"node exited with {child.ExitCode}\n{error.Result}{output.Result}");
    }

    /// <summary>A directory with harmless programs named like the system tools the plugin starts.</summary>
    private string PlantSystemTools()
    {
        var directory = Directory.CreateDirectory(Path.Join(_root, "planted")).FullName;
        foreach (var name in new[] { "cmd.exe", "taskkill.exe" })
            File.Copy(Path.Join(Environment.SystemDirectory, "hostname.exe"), Path.Join(directory, name));
        return directory;
    }

    private string[] Calls => File.Exists(Statuses) ? File.ReadAllLines(Statuses) : [];

    private string[] Report(params object[] events)
    {
        RunNode(RunEvents, events);
        return Calls;
    }

    private static object Event(string type, object? properties = null) => new { type, properties = properties ?? new { } };

    private static object Status(string kind, string session = "ses_root") =>
        Event("session.status", new { sessionID = session, status = new { type = kind } });

    private static object Asked(string kind, string id) =>
        Event($"{kind}.asked", new { sessionID = "ses_root", id });

    private static object Answered(string type, string id) =>
        Event(type, new { sessionID = "ses_root", requestID = id });

    private static object Error(string name, string session = "ses_root") =>
        Event("session.error", new { sessionID = session, error = new { name } });

    [NodeFact]
    public void ThePluginFunctionIsTheOnlyExport() =>
        RunNode("""
            import { pathToFileURL } from "node:url";
            const plugin = await import(pathToFileURL(process.env.AGTERM_PLUGIN).href);
            const names = Object.keys(plugin);
            if (names.length !== 1 || typeof plugin.AgtermStatusPlugin !== "function") throw new Error(names.join());
            """);

    [NodeFact]
    public void LifecycleEventsBecomeStatuses() =>
        Assert.Equal([Active, Active, Completed, Blocked, Blocked, Active, Active, Active], Report(
            Status("busy"), Status("retry"), Status("idle"),
            Event("permission.asked"), Event("question.asked"),
            Event("permission.replied"), Event("question.replied"), Event("question.rejected")));

    [NodeFact]
    public void AnAnswerKeepsBlockedWhileAnotherPromptWaits() =>
        Assert.Equal([Active, Blocked, Blocked, Blocked, Blocked, Blocked, Active], Report(
            Status("busy"),
            Asked("permission", "per_1"), Asked("question", "que_1"), Asked("permission", "per_2"),
            Answered("permission.replied", "per_1"),
            Answered("question.rejected", "que_1"),
            Answered("permission.replied", "per_2")));

    [NodeFact]
    public void APromptLeftAtIdleDoesNotHoldBackLaterAnswers() =>
        Assert.Equal([Active, Blocked, Completed, Active, Blocked, Active], Report(
            Status("busy"), Asked("permission", "per_1"), Status("idle"),
            Status("busy"), Asked("permission", "per_2"), Answered("permission.replied", "per_2")));

    [NodeFact]
    public void AnErrorStaysBlockedThroughTheIdleThatFollows() =>
        Assert.Equal([Active, Blocked], Report(Status("busy"), Error("ProviderError"), Status("idle")));

    [NodeFact]
    public void AnInterruptedTurnCompletes() =>
        Assert.Equal([Active, Completed], Report(Status("busy"), Error("MessageAbortedError"), Status("idle")));

    [NodeFact]
    public void AContextOverflowThatResumesIsNotAnError() =>
        Assert.Equal([Active, Active, Completed], Report(
            Status("busy"), Error("ContextOverflowError"), Status("busy"), Status("idle")));

    [NodeFact]
    public void AContextOverflowThatEndsTheTurnIsBlocked() =>
        Assert.Equal([Active, Blocked], Report(Status("busy"), Error("ContextOverflowError"), Status("idle")));

    [NodeFact]
    public void AnIdleWithoutABusyBeforeItAndUnrelatedEventsReportNothing() =>
        Assert.Empty(Report(
            Status("idle"),
            Event("session.idle", new { sessionID = "ses_root" }),
            Event("session.compacted"),
            Event("session.created", new { info = new { id = "child", parentID = "root" } })));

    [NodeFact]
    public void ASubagentThatIdlesDoesNotCompleteItsBusyParent() =>
        Assert.Equal([Active, Active, Blocked, Completed], Report(
            Status("busy", "ses_parent"), Status("busy", "ses_child"), Status("idle", "ses_child"),
            Event("permission.asked", new { sessionID = "ses_parent" }), Status("idle", "ses_parent")));

    [NodeFact]
    public void AnIdleSiblingDoesNotCompleteOverTheErrorOfAnotherSession() =>
        Assert.Equal([Active, Active, Blocked], Report(
            Status("busy", "ses_a"), Status("busy", "ses_b"), Error("ProviderAuthError", "ses_a"),
            Status("idle", "ses_a"), Status("idle", "ses_b")));

    [NodeFact]
    public void TheTurnAfterAnErrorCompletes() =>
        Assert.Equal([Active, Blocked, Active, Completed], Report(
            Status("busy"), Error("ProviderAuthError"), Status("idle"), Status("busy"), Status("idle")));

    [NodeFact]
    public void OutsideAgtermNothingIsReported()
    {
        RunNode(RunEvents, [Status("busy")], inside: false);
        Assert.Empty(Calls);
    }

    [NodeFact]
    public void WithoutAnOverrideTheInstalledStatusScriptIsUsed()
    {
        var installed = Path.Join(_root, "home", ".config", "agterm", "agent-status", AgentHooksInstaller.WrapperName);
        Directory.CreateDirectory(Path.GetDirectoryName(installed)!);
        File.WriteAllText(installed, RecordArguments);

        RunNode(RunEvents, [Event("permission.asked")], home: Path.Join(_root, "home"));

        Assert.Equal([Blocked], Calls);
    }

    [NodeFact]
    public void ALaterReportWaitsForTheOneBeforeIt()
    {
        var wrapper = Path.Join(_root, "held.cmd");
        File.WriteAllText(wrapper, "@echo off\r\n>>\"%AGTERM_ROOT%\\started.txt\" echo %1\r\n" +
            "if not \"%1\"==\"blocked\" goto report\r\n:wait\r\n" +
            "if not exist \"%AGTERM_ROOT%\\release.txt\" goto wait\r\n:report\r\n" +
            ">>\"%AGTERM_CAPTURE%\" echo %*\r\n");

        RunNode("""
            import { existsSync, readFileSync, writeFileSync } from "node:fs";
            import { join } from "node:path";
            import { pathToFileURL } from "node:url";
            import { setTimeout as sleep } from "node:timers/promises";
            const { AgtermStatusPlugin } = await import(pathToFileURL(process.env.AGTERM_PLUGIN).href);
            const hooks = await AgtermStatusPlugin();
            const started = join(process.env.AGTERM_ROOT, "started.txt");
            const reports = ["permission.asked", "permission.replied"].map(type => hooks.event({ event: { type } }));
            for (let i = 0; i < 1000 && !existsSync(started); i++) await sleep(10);
            await sleep(200);
            const seen = readFileSync(started, "utf8");
            writeFileSync(join(process.env.AGTERM_ROOT, "release.txt"), "");
            await Promise.all(reports);
            if (seen.includes("active")) throw new Error("the second report did not wait");
            """, wrapper: wrapper);

        Assert.Equal([Blocked, Active], Calls);
    }

    // `opencode run` exits as soon as the turn ends, and Windows ends the child processes of Node and Bun with it.
    private const string RunEventsAndExit = """
        import { readFileSync } from "node:fs";
        import { pathToFileURL } from "node:url";
        import { setImmediate as turn } from "node:timers/promises";
        const { AgtermStatusPlugin } = await import(pathToFileURL(process.env.AGTERM_PLUGIN).href);
        const hooks = await AgtermStatusPlugin();
        for (const event of JSON.parse(readFileSync(process.env.AGTERM_EVENTS, "utf8"))) hooks.event({ event });
        await turn();
        process.exit(0);
        """;

    [NodeFact]
    public void TheLastStatusArrivesWhenOpenCodeExitsRightAfterIt()
    {
        RunNode(RunEventsAndExit, [Event("permission.asked")]);
        Assert.Equal(Blocked, Calls.LastOrDefault());
    }

    [NodeFact]
    public void TheLastStatusArrivesWhenOpenCodeExitsWithEarlierReportsWaiting()
    {
        RunNode(RunEventsAndExit, [Status("busy"), Status("retry"), Status("idle")]);
        Assert.Equal(Completed, Calls.LastOrDefault());
    }

    [NodeFact]
    public void AReportDoesNotStartACmdFromTheWorkingDirectoryOrPath()
    {
        RunNode(RunEvents, [Event("permission.asked")], planted: true);
        Assert.Equal([Blocked], Calls);
    }

    [NodeFact]
    public void TheReportOnExitDoesNotStartACmdFromTheWorkingDirectoryOrPath()
    {
        RunNode(RunEventsAndExit, [Event("permission.asked")], planted: true);
        Assert.Equal(Blocked, Calls.LastOrDefault());
    }

    [NodeFact]
    public void ARepeatedStatusArrivesOnExitAfterTheFirstOneWasDelivered()
    {
        RunNode("""
            import { pathToFileURL } from "node:url";
            const { AgtermStatusPlugin } = await import(pathToFileURL(process.env.AGTERM_PLUGIN).href);
            const hooks = await AgtermStatusPlugin();
            const [first] = ["permission.asked", "permission.replied", "permission.asked"]
              .map(type => hooks.event({ event: { type } }));
            await first;
            process.exit(0);
            """);
        Assert.Equal(2, Calls.Count(call => call == Blocked));
        Assert.Equal(Blocked, Calls[^1]);
    }

    [NodeFact]
    public void AnEarlierReportCannotLandAfterTheOneSentOnExit()
    {
        var wrapper = Path.Join(_root, "late.cmd");
        File.WriteAllText(wrapper, "@echo off\r\nif \"%1\"==\"blocked\" goto late\r\n" +
            ">>\"%AGTERM_CAPTURE%\" echo %*\r\nping -n 3 127.0.0.1 >nul\r\nexit /b\r\n" +
            ":late\r\necho.>\"%AGTERM_ROOT%\\started.txt\"\r\n:wait\r\n" +
            "if not exist \"%AGTERM_CAPTURE%\" goto wait\r\n>>\"%AGTERM_CAPTURE%\" echo %*\r\n");

        RunNode("""
            import { existsSync } from "node:fs";
            import { join } from "node:path";
            import { pathToFileURL } from "node:url";
            import { setTimeout as sleep } from "node:timers/promises";
            const { AgtermStatusPlugin } = await import(pathToFileURL(process.env.AGTERM_PLUGIN).href);
            const hooks = await AgtermStatusPlugin();
            for (const type of ["permission.asked", "permission.replied"]) hooks.event({ event: { type } });
            for (let i = 0; i < 1000 && !existsSync(join(process.env.AGTERM_ROOT, "started.txt")); i++) await sleep(10);
            process.exit(0);
            """, wrapper: wrapper);

        Assert.Equal([Active], Calls);
    }

    [NodeFact]
    public void PluginsOfSeveralDirectoriesShareOneExitHandler() =>
        RunNode("""
            import { pathToFileURL } from "node:url";
            const { AgtermStatusPlugin } = await import(pathToFileURL(process.env.AGTERM_PLUGIN).href);
            const before = process.listenerCount("exit");
            for (let i = 0; i < 12; i++) await AgtermStatusPlugin();
            const added = process.listenerCount("exit") - before;
            if (added !== 1) throw new Error(`${added} exit handlers`);
            """);

    [NodeFact]
    public void ADeliveredStatusIsNotSentAgainOnExit()
    {
        RunNode(RunEvents + "\nprocess.exit(0);", [Status("busy"), Status("idle")]);
        Assert.Equal([Active, Completed], Calls);
    }

    [NodeFact]
    public void AReportThatHangsIsStoppedWithItsChildrenAndTheNextOneGoesOut()
    {
        var wrapper = Path.Join(_root, "hung.cmd");
        File.WriteAllText(Path.Join(_root, "hang.mjs"), """
            import { renameSync, writeFileSync } from "node:fs";
            import { join } from "node:path";
            const pid = join(process.env.AGTERM_ROOT, "pid.txt");
            writeFileSync(pid + ".tmp", String(process.pid));
            renameSync(pid + ".tmp", pid);
            setTimeout(() => {}, 60_000);
            """);
        File.WriteAllText(wrapper, "@echo off\r\nif \"%1\"==\"blocked\" node \"%AGTERM_ROOT%\\hang.mjs\"\r\n" +
            ">>\"%AGTERM_CAPTURE%\" echo %*\r\n");

        RunNode("""
            import { existsSync, readFileSync } from "node:fs";
            import { join } from "node:path";
            import { mock } from "node:test";
            import { pathToFileURL } from "node:url";
            mock.timers.enable({ apis: ["setTimeout"] });
            const { AgtermStatusPlugin } = await import(pathToFileURL(process.env.AGTERM_PLUGIN).href);
            const hooks = await AgtermStatusPlugin();
            const reports = ["permission.asked", "permission.replied"].map(type => hooks.event({ event: { type } }));
            const file = join(process.env.AGTERM_ROOT, "pid.txt");
            const realSleep = ms => new Promise(resolve => { const end = Date.now() + ms;
              (function poll() { Date.now() >= end ? resolve() : setImmediate(poll); })(); });
            for (let i = 0; i < 1000 && !existsSync(file); i++) await realSleep(10);
            const pid = Number(readFileSync(file, "utf8"));
            process.kill(pid, 0);
            mock.timers.tick(10_000);
            await Promise.all(reports);
            // Windows ends a killed process a moment later. A child that was not killed sleeps for 60 seconds.
            let alive = true;
            for (let i = 0; i < 1000 && alive; i++) {
              try { process.kill(pid, 0); await realSleep(10); } catch { alive = false; }
            }
            if (alive) { process.kill(pid); throw new Error("the child of the hung report is still running"); }
            """, wrapper: wrapper, planted: true);

        Assert.Equal([Active], Calls);
    }

    [NodeFact]
    public void TheOpenCode2PluginPassesItsNodeTests()
    {
        var start = new ProcessStartInfo("node")
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
        };
        start.ArgumentList.Add("--test");
        start.ArgumentList.Add("--test-reporter=tap");
        start.ArgumentList.Add(Path.GetFullPath(Path.Join(AppContext.BaseDirectory, "..", "..", "..", "..",
            "tests", "AgTerm.Core.Tests", "Install", "opencode-v2-status.test.mjs")));
        using var child = Process.Start(start)!;
        var output = child.StandardOutput.ReadToEndAsync();
        var error = child.StandardError.ReadToEndAsync();
        if (!child.WaitForExit(180_000))
        {
            child.Kill(entireProcessTree: true);
            Assert.Fail("The tests did not finish");
        }
        child.WaitForExit();
        Assert.True(child.ExitCode == 0, $"node exited with {child.ExitCode}\n{error.Result}{output.Result}");
    }

    private sealed class NodeFactAttribute : FactAttribute
    {
        private static readonly string? Missing = Check();

        public NodeFactAttribute() => Skip = Missing;

        // Node 22.7 (20.19 on the 20.x line) is the first that loads a bare .js file as an ES module.
        private static string? Check()
        {
            const string reason = "Node.js 22.7 or later (20.19 on the 20.x line) is needed to run the OpenCode plugin";
            try
            {
                using var node = Process.Start(new ProcessStartInfo("node", "--version")
                    { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true })!;
                var text = node.StandardOutput.ReadToEnd().Trim().TrimStart('v');
                node.WaitForExit();
                return Version.TryParse(text, out var version) && (version >= new Version(22, 7) ||
                    version.Major == 20 && version.Minor >= 19) ? null : reason;
            }
            catch (System.ComponentModel.Win32Exception) { return reason; }
        }
    }
}
