using System.Text.Json;
using AgTerm.Cli;
using AgTerm.ControlServer;
using AgTerm.Core.Protocol;
using Xunit;
using WireCommand = AgTerm.Core.Protocol.Command;

namespace AgTerm.Cli.Tests.Ported;

// Port of agtermctlKitTests/SocketClientTests.swift (1:1, names preserved).
//
// Transport mapping (see PLATFORM-NOTES): the unix-socket SocketClient became the named-pipe
// ControlPipeClient, SocketClientError became PipeClientException, and the in-process StubServer /
// ScriptedStubServer fixtures became ControlPipeServer with a canned/scripted dispatch delegate
// (ControlPipeServer accepts in a loop, so it covers both the one-shot and the multi-connection
// fixture). Swift's `--socket server.path` has no filesystem path on the pipe transport, so the
// AGTERM_CONTROL_SOCKET pipe-name override (injected via CliEnvironment.GetEnv) plays the --socket
// role. Formatting helpers map SocketClient.formatResponse → ClientOutput.FormatResponse.
//
// The Swift suite is @Suite(.serialized) because captureStdout redirects the process-global
// STDOUT_FILENO, so runSucceedsOnOkResponse/runThrowsExitCodeFailureOnErrorResponse race on stdout
// in parallel. The port injects a per-test writer (CliEnvironment.Out) instead — the captureStdout
// helper dissolves into the environment seam and no serialization is needed.
public class SocketClientTests
{
    private static string TestPipeName() => "agterm-test-" + Guid.NewGuid().ToString("N");

    private static ControlPipeServer StartServer(string pipeName,
        Func<ControlRequest, ControlResponse> responder)
    {
        var server = new ControlPipeServer(pipeName,
            request => Task.FromResult<ControlResponse?>(responder(request)));
        server.Start();
        return server;
    }

    /// <summary>The environment a ported run() test executes in: output captured (the port of
    /// captureStdout), the fixture pipe name injected (the port of --socket), sleeps elided so the
    /// --block poll does not pad the test wall clock.</summary>
    private static CliEnvironment ServerEnv(ControlPipeServer server, StringWriter output,
        StringWriter? error = null) => new()
    {
        GetEnv = key => key == "AGTERM_CONTROL_SOCKET" ? server.PipeName : null,
        Out = output,
        Error = error ?? new StringWriter(),
        Sleep = _ => { },
    };

    /// <summary>Pins the upstream "\n" line terminator regardless of the platform newline.</summary>
    private static StringWriter NewOutput() => new() { NewLine = "\n" };

    [Fact]
    public void ConsecutiveEventReadsUseIndependentOneShotConnections()
    {
        var run = Guid.Parse("CBB5E3D0-7A9B-4C96-9EA2-18B14380DDB1");
        var script = new EventReadScript(run);
        using var server = StartServer(TestPipeName(), script.Respond);
        var client = new ControlPipeClient(server.PipeName);

        var first = client.Send(new ControlRequest { Cmd = WireCommand.EventsRead });
        var anchor = first.Result?.Events;
        Assert.NotNull(anchor); // try #require
        var second = client.Send(new ControlRequest
        {
            Cmd = WireCommand.EventsRead,
            Args = new ControlArgs
            {
                After = anchor!.Next.ToString(),
                // Swift anchor.run.uuidString is the uppercase canonical form.
                Run = anchor.Run.ToString("D").ToUpperInvariant(),
            },
        });

        Assert.Equal((ulong?)8, second.Result?.Events?.Next);
        Assert.Equal(new string?[] { null, "7" },
            script.Requests().Select(r => r.Args?.After).ToArray());
    }

    [Fact]
    public void RoundTripOkResponse()
    {
        var canned = new ControlResponse { Ok = true, Result = new ControlResult { Id = "9f3c" } };
        ControlRequest? received = null;
        using var server = StartServer(TestPipeName(), request =>
        {
            received = request;
            return canned;
        });

        var client = new ControlPipeClient(server.PipeName);
        var response = client.Send(new ControlRequest
        {
            Cmd = WireCommand.SessionSelect, Target = "active",
        });

        Assert.True(response.Ok);
        Assert.Equal("9f3c", response.Result?.Id);
        // the server echoed the request it received — confirm the client wrote it correctly.
        Assert.Equal(WireCommand.SessionSelect, received?.Cmd);
        Assert.Equal("active", received?.Target);
    }

    [Fact]
    public void RoundTripErrorResponse()
    {
        var canned = new ControlResponse { Ok = false, Error = "cannot delete last workspace" };
        using var server = StartServer(TestPipeName(), _ => canned);

        var client = new ControlPipeClient(server.PipeName);
        var response = client.Send(new ControlRequest
        {
            Cmd = WireCommand.WorkspaceDelete, Target = "active",
        });

        Assert.False(response.Ok);
        Assert.Equal("cannot delete last workspace", response.Error);
    }

    /// <summary>A `session.text --all` response can exceed the old 1 MiB cap (full scrollback). A
    /// >1 MiB text payload must round-trip intact, not fail with "no response".</summary>
    [Fact]
    public void RoundTripLargeResponse()
    {
        var big = string.Concat(Enumerable.Repeat("scrollback line\n", 200_000)); // ~3 MiB, well over 1 MiB
        using var server = StartServer(TestPipeName(),
            _ => new ControlResponse { Ok = true, Result = new ControlResult { Text = big } });

        var client = new ControlPipeClient(server.PipeName);
        var response = client.Send(new ControlRequest
        {
            Cmd = WireCommand.SessionText, Target = "active",
        });

        Assert.True(response.Ok);
        Assert.Equal(big, response.Result?.Text);
    }

    [Fact]
    public void ConnectFailureToMissingSocketThrows()
    {
        // a short connect timeout: connecting to a nonexistent pipe waits the whole timeout on
        // Windows, and the default 5 s would only pad the test.
        var client = new ControlPipeClient("agterm-missing-" + Guid.NewGuid().ToString("N")[..8],
            connectTimeoutMs: 250);
        var error = Assert.Throws<PipeClientException>(
            () => client.Send(new ControlRequest { Cmd = WireCommand.Tree }));
        Assert.Contains("connect(", error.Message);
    }

    [Fact]
    public void AMissingSocketWithNoOwnershipLockStaysUncertainAndKeepsItsErrno()
    {
        // the pipe name is the whole ownership signal on Windows: no instance means no owner seen.
        var client = new ControlPipeClient("agterm-absent-" + Guid.NewGuid().ToString("N")[..8],
            connectTimeoutMs: 250);
        var error = Assert.Throws<PipeClientException>(
            () => client.Send(new ControlRequest { Cmd = WireCommand.Tree }));
        Assert.Contains("agterm may be stopped or unable to accept connections", error.Message);
        Assert.DoesNotContain("is agterm running?", error.Message);
        Assert.Equal(PipeConnectFailure.Missing, error.ConnectFailure);
    }

    [Fact]
    public async Task RefusedConnectWithAHeldOwnershipLockReportsThePresentOwner()
    {
        // a single-instance pipe already serving one client: the name exists and refuses the next
        // one, the Windows shape of a live listener that does not accept.
        var name = TestPipeName();
        using var server = new System.IO.Pipes.NamedPipeServerStream(name, System.IO.Pipes.PipeDirection.InOut,
            maxNumberOfServerInstances: 1, System.IO.Pipes.PipeTransmissionMode.Byte,
            System.IO.Pipes.PipeOptions.Asynchronous | System.IO.Pipes.PipeOptions.CurrentUserOnly);
        var accepted = server.WaitForConnectionAsync();
        using var holder = new System.IO.Pipes.NamedPipeClientStream(".", name, System.IO.Pipes.PipeDirection.InOut);
        await holder.ConnectAsync(5000);
        await accepted;

        var client = new ControlPipeClient(name, connectTimeoutMs: 250);
        var error = await Task.Run(() => Assert.Throws<PipeClientException>(
            () => client.Send(new ControlRequest { Cmd = WireCommand.Tree })));
        Assert.Contains("the socket owner is present but not accepting connections", error.Message);
        Assert.Equal(PipeConnectFailure.Busy, error.ConnectFailure);
    }

    [Fact(Skip = "PORT-GAP: sockaddr_un.sun_path capacity is Unix-socket-only; Windows uses named pipes.")]
    public void SocketPathLimitMatchesPlatformCapacity()
    {
        // The unix transport pre-validates the socket path against sockaddr_un.sun_path capacity and
        // throws "socket path too long ..." for an oversized one. The Windows pipe namespace is flat
        // (names, not filesystem paths) with no equivalent capacity arm. Original Swift body:
        //
        //     let addr = sockaddr_un()
        //     let capacity = MemoryLayout.size(ofValue: addr.sun_path)
        //     let fittingPath = "/" + String(repeating: "x", count: capacity - 2)
        //     let oversizedPath = "/" + String(repeating: "x", count: capacity - 1)
        //
        //     do {
        //         _ = try SocketClient(path: fittingPath).send(ControlRequest(cmd: .tree))
        //         Issue.record("expected connect to a missing socket to fail")
        //     } catch let error as SocketClientError {
        //         #expect(!error.description.hasPrefix("socket path too long"))
        //     } catch {
        //         Issue.record("unexpected error: \(error)")
        //     }
        //
        //     do {
        //         _ = try SocketClient(path: oversizedPath).send(ControlRequest(cmd: .tree))
        //         Issue.record("expected an oversized socket path to fail")
        //     } catch let error as SocketClientError {
        //         #expect(error.description.hasPrefix("socket path too long"))
        //     } catch {
        //         Issue.record("unexpected error: \(error)")
        //     }
    }

    /// <summary>A create command's `run()` returns without throwing on `{"ok":true}` and prints the
    /// new id.</summary>
    [Fact]
    public void RunEchoesNewIdForCreateCommand()
    {
        using var server = StartServer(TestPipeName(),
            _ => new ControlResponse { Ok = true, Result = new ControlResult { Id = "9f3c" } });

        var command = Agtermctl.ParseAsRoot(new[] { "session", "new" });
        var output = NewOutput();
        var exit = command.Execute(ServerEnv(server, output));
        Assert.Equal(0, exit); // run() returned without throwing
        Assert.Equal("9f3c\n", output.ToString());
    }

    /// <summary>A non-create command suppresses the id echo (prints `ok`) even when the response
    /// carries an id.</summary>
    [Fact]
    public void RunQuietsIdForNonCreateCommand()
    {
        using var server = StartServer(TestPipeName(),
            _ => new ControlResponse { Ok = true, Result = new ControlResult { Id = "9f3c" } });

        var command = Agtermctl.ParseAsRoot(new[] { "tree" });
        var output = NewOutput();
        var exit = command.Execute(ServerEnv(server, output));
        Assert.Equal(0, exit);
        Assert.Equal("ok\n", output.ToString());
    }

    // Swift's private captureStdout helper (dup2 of STDOUT_FILENO) has no port: run() writes to the
    // injected CliEnvironment.Out, so each test captures with a plain StringWriter.

    /// <summary>`RequestCommand.run()` throws `ExitCode.failure` on a `{"ok":false}` response —
    /// here: Execute returns exit code 1.</summary>
    [Fact]
    public void RunThrowsExitCodeFailureOnErrorResponse()
    {
        using var server = StartServer(TestPipeName(),
            _ => new ControlResponse { Ok = false, Error = "boom" });

        var command = Agtermctl.ParseAsRoot(new[] { "tree", "--json" });
        var exit = command.Execute(ServerEnv(server, NewOutput()));
        Assert.Equal(1, exit);
    }

    // the --block path: open → poll session.overlay.result (retry while still running) → exit with the
    // captured status. drives the real run() against a scripted multi-connection server.
    [Fact]
    public void BlockPollsResultThenExitsWithStatus()
    {
        var script = new OverlayResultScript(stillRunningTimes: 1,
            finalResult: new ControlResponse
            {
                Ok = true, Result = new ControlResult { Id = "abc", ExitCode = 7 },
            });
        using var server = StartServer(TestPipeName(), script.Respond);

        var command = Agtermctl.ParseAsRoot(new[] { "session", "overlay", "open", "echo", "--block" });
        // Swift expects a thrown ExitCode(7); here --block's status is Execute's return value.
        var exit = command.Execute(ServerEnv(server, NewOutput()));
        Assert.Equal(7, exit);
    }

    // an ok result with no exitCode is a protocol violation → --block fails, never exits 0.
    [Fact]
    public void BlockFailsWhenResultMissingExitCode()
    {
        var script = new OverlayResultScript(stillRunningTimes: 0,
            finalResult: new ControlResponse
            {
                Ok = true, Result = new ControlResult { Id = "abc" },
            });
        using var server = StartServer(TestPipeName(), script.Respond);

        var command = Agtermctl.ParseAsRoot(new[] { "session", "overlay", "open", "echo", "--block" });
        Assert.Equal(1, command.Execute(ServerEnv(server, NewOutput())));
    }

    // a failed open short-circuits --block before any poll.
    [Fact]
    public void BlockFailsWhenOpenFails()
    {
        using var server = StartServer(TestPipeName(), request =>
            request.Cmd == WireCommand.SessionOverlayOpen
                ? new ControlResponse { Ok = false, Error = "overlay already open" }
                : new ControlResponse { Ok = false, Error = "unexpected" });

        var command = Agtermctl.ParseAsRoot(new[] { "session", "overlay", "open", "echo", "--block" });
        Assert.Equal(1, command.Execute(ServerEnv(server, NewOutput())));
    }

    [Fact]
    public void FormatResponseBareOk()
    {
        Assert.Equal("ok", ClientOutput.FormatResponse(new ControlResponse { Ok = true }));
    }

    [Fact]
    public void FormatResponseEchoesIdWhenRequested()
    {
        var response = new ControlResponse { Ok = true, Result = new ControlResult { Id = "9f3c" } };
        Assert.Equal("9f3c", ClientOutput.FormatResponse(response, echoId: true));
    }

    [Fact]
    public void FormatResponseSuppressesIdByDefault()
    {
        var response = new ControlResponse { Ok = true, Result = new ControlResult { Id = "9f3c" } };
        Assert.Equal("ok", ClientOutput.FormatResponse(response));
    }

    [Fact]
    public void FormatResponseText()
    {
        var response = new ControlResponse
        {
            Ok = true, Result = new ControlResult { Text = "selected\nlines" },
        };
        Assert.Equal("selected\nlines", ClientOutput.FormatResponse(response));
    }

    [Fact]
    public void FormatResponseZeroCountIsOk()
    {
        // keymap.reload reports a parse-diagnostic count; 0 reads as a clean reload.
        var response = new ControlResponse { Ok = true, Result = new ControlResult { Count = 0 } };
        Assert.Equal("ok", ClientOutput.FormatResponse(response));
    }

    [Fact]
    public void FormatResponseNonZeroCountPluralizes()
    {
        var response = new ControlResponse { Ok = true, Result = new ControlResult { Count = 3 } };
        Assert.Equal("3 diagnostic(s)", ClientOutput.FormatResponse(response));
    }

    [Theory]
    [InlineData("9F3C", null, true, "ok (undoable)")]
    [InlineData("9F3C", null, false, "ok (not undoable)")]
    [InlineData(null, 2, true, "2 sessions (undoable)")]
    [InlineData(null, 1, false, "1 session (not undoable)")]
    public void FormatResponseUndoableClose(string? id, int? affected, bool undoable, string expected)
    {
        var response = new ControlResponse
        {
            Ok = true, Result = new ControlResult { Id = id, Affected = affected, Undoable = undoable },
        };
        Assert.Equal(expected, ClientOutput.FormatResponse(response));
    }

    [Theory] // @Test(arguments:) — the one parameterized test in the Swift suite
    [InlineData(1, "1 session")]
    [InlineData(2, "2 sessions")]
    [InlineData(0, "0 sessions")]
    public void FormatResponseAffectedSessions(int affected, string expected)
    {
        var response = new ControlResponse
        {
            Ok = true, Result = new ControlResult { Affected = affected },
        };
        Assert.Equal(expected, ClientOutput.FormatResponse(response));
    }

    [Fact]
    public void FormatResponseError()
    {
        Assert.Equal("error: boom",
            ClientOutput.FormatResponse(new ControlResponse { Ok = false, Error = "boom" }));
    }

    [Fact]
    public void FormatResponseRatio()
    {
        // session.resize echoes the applied (clamped) left-pane fraction as a bare 3-decimal number.
        var response = new ControlResponse
        {
            Ok = true, Result = new ControlResult { Id = "9f3c", Ratio = 0.85 },
        };
        Assert.Equal("0.850", ClientOutput.FormatResponse(response));
    }

    [Fact]
    public void FormatWindowResizeReportsAppliedWidthAndHeight()
    {
        var response = ControlJson.Deserialize<ControlResponse>("""{"ok":true,"result":{"id":"w","width":1200,"height":800}}""")!;
        Assert.Equal("1200 800", ClientOutput.FormatResponse(response));
    }

    [Fact]
    public void FormatResponseCursorIsTheBareColumn()
    {
        var response = new ControlResponse
        {
            Ok = true,
            Result = new ControlResult { Id = "surface:X:left", Cursor = new ControlCursor { Column = 12 } },
        };
        Assert.Equal("12", ClientOutput.FormatResponse(response));
    }

    [Fact]
    public void FormatResponseErrorFallback()
    {
        // an error response with no message falls back to a generic line.
        Assert.Equal("error: unknown error",
            ClientOutput.FormatResponse(new ControlResponse { Ok = false }));
    }

    [Fact]
    public void FormatResponseTree()
    {
        var session = new ControlSessionNode
        {
            Id = "s1", Name = "shell", Cwd = "/tmp", Active = true, Split = true,
        };
        var workspace = new ControlWorkspaceNode
        {
            Id = "w1", Name = "work", Active = true, Sessions = new[] { session },
        };
        var tree = new ControlTree { Workspaces = new[] { workspace } };
        var @out = ClientOutput.FormatResponse(new ControlResponse
        {
            Ok = true, Result = new ControlResult { Tree = tree },
        });
        var lines = @out.Split('\n');
        Assert.Equal(2, lines.Length);
        Assert.Equal("* work  [w1]", lines[0]);
        // active session (*), the (split) suffix, id and cwd columns.
        Assert.Equal("  * shell (split)  [s1]  /tmp", lines[1]);
    }

    [Fact]
    public void FormatTreeTagsAHiddenSplitAndNotAnAbsentOne()
    {
        ControlSessionNode Node(bool split, bool? hasSplit) => new()
        {
            Id = "s4", Name = "shell", Cwd = "/tmp", Active = true, Split = split, HasSplit = hasSplit,
        };
        string Line(ControlSessionNode session) => ClientOutput.FormatResponse(new ControlResponse
        {
            Ok = true,
            Result = new ControlResult
            {
                Tree = new ControlTree
                {
                    Workspaces = new[] { new ControlWorkspaceNode { Id = "w4", Name = "work", Active = true, Sessions = new[] { session } } },
                },
            },
        }).Split('\n')[1];

        Assert.Equal("  * shell (split hidden)  [s4]  /tmp", Line(Node(split: false, hasSplit: true)));
        Assert.Equal("  * shell (split)  [s4]  /tmp", Line(Node(split: true, hasSplit: true)));
        Assert.Equal("  * shell  [s4]  /tmp", Line(Node(split: false, hasSplit: null)));
    }

    [Fact]
    public void FormatTreeShowsScratchTag()
    {
        var session = new ControlSessionNode
        {
            Id = "s3", Name = "shell", Cwd = "/tmp", Active = true, Split = false,
            Overlay = false, Scratch = true,
        };
        var workspace = new ControlWorkspaceNode
        {
            Id = "w3", Name = "work", Active = true, Sessions = new[] { session },
        };
        var tree = new ControlTree { Workspaces = new[] { workspace } };
        var @out = ClientOutput.FormatResponse(new ControlResponse
        {
            Ok = true, Result = new ControlResult { Tree = tree },
        });
        var lines = @out.Split('\n');
        Assert.Equal("  * shell (scratch)  [s3]  /tmp", lines[1]);
    }

    [Fact]
    public void FormatTreeMarksInactive()
    {
        var session = new ControlSessionNode
        {
            Id = "s2", Name = "logs", Cwd = "/var", Active = false, Split = false,
        };
        var workspace = new ControlWorkspaceNode
        {
            Id = "w2", Name = "other", Active = false, Sessions = new[] { session },
        };
        var tree = new ControlTree { Workspaces = new[] { workspace } };
        var @out = ClientOutput.FormatResponse(new ControlResponse
        {
            Ok = true, Result = new ControlResult { Tree = tree },
        });
        var lines = @out.Split('\n');
        Assert.Equal("  other  [w2]", lines[0]);
        Assert.Equal("    logs  [s2]  /var", lines[1]);
    }

    [Fact]
    public void FormatTreePrintsTheRootBlockFirstUnderItsLabel()
    {
        var session = ControlJson.Deserialize<ControlSessionNode>(
            "{\"id\":\"s\",\"name\":\"shell\",\"cwd\":\"/top\",\"active\":true,\"split\":false,\"overlay\":false,\"scratch\":false,\"flagged\":false}")!;
        var tree = new ControlTree
        {
            Workspaces = new[]
            {
                new ControlWorkspaceNode { Id = "w", Name = "work", Active = false, Sessions = Array.Empty<ControlSessionNode>() },
                new ControlWorkspaceNode { Id = "r", Name = "", Active = true, Root = true, Sessions = new[] { session } },
            },
        };
        var output = ClientOutput.FormatResponse(new ControlResponse { Ok = true, Result = new ControlResult { Tree = tree } });
        Assert.Equal("* Top-Level Sessions  [r]\n  * shell  [s]  /top\n  work  [w]", output);
    }

    [Fact]
    public void FormatResponseWindows()
    {
        var windows = new[]
        {
            new ControlWindowNode { Id = "w1", Name = "work", Open = true, Active = true },
            new ControlWindowNode { Id = "w2", Name = "personal", Open = true, Active = false },
            new ControlWindowNode { Id = "w3", Name = "archive", Open = false, Active = false },
            // a closed-but-active window (frontmost id pointing at a window not yet loaded) still
            // renders the [active] tag without [open].
            new ControlWindowNode { Id = "w4", Name = "pending", Open = false, Active = true },
        };
        var @out = ClientOutput.FormatResponse(new ControlResponse
        {
            Ok = true, Result = new ControlResult { Windows = windows },
        });
        var lines = @out.Split('\n');
        Assert.Equal(4, lines.Length);
        Assert.Equal("w1  work [open] [active]", lines[0]);
        Assert.Equal("w2  personal [open]", lines[1]);
        Assert.Equal("w3  archive", lines[2]);
        Assert.Equal("w4  pending [active]", lines[3]);
    }

    [Fact]
    public void FormatResponseEmptyWindows()
    {
        var @out = ClientOutput.FormatResponse(new ControlResponse
        {
            Ok = true, Result = new ControlResult { Windows = Array.Empty<ControlWindowNode>() },
        });
        // an empty window list renders an empty string (no per-window lines), not the bare ok line —
        // a present-but-empty `windows` payload still takes the windows branch.
        Assert.Equal("", @out);
    }

    [Fact]
    public void FormatResponseThemesMarksCurrent()
    {
        var response = new ControlResponse
        {
            Ok = true, Result = new ControlResult
            {
                Theme = "Nord", Themes = new[] { "Dracula", "Nord" },
            },
        };
        var @out = ClientOutput.FormatResponse(response);
        Assert.Equal(new[] { "  default terminal", "  Dracula", "* Nord" }, @out.Split('\n'));
    }

    [Fact]
    public void FormatResponseThemesMarksDefaultTerminalWhenCurrent()
    {
        // A missing current theme uses the terminal's built-in colors.
        var response = new ControlResponse
        {
            Ok = true, Result = new ControlResult { Theme = null, Themes = new[] { "Dracula" } },
        };
        var @out = ClientOutput.FormatResponse(response);
        Assert.Equal(new[] { "* default terminal", "  Dracula" }, @out.Split('\n'));
    }

    [Fact]
    public void FormatResponseThemeSetIsBareOk()
    {
        // theme.set returns only `theme` (no `themes` array), so it prints `ok` like other mutations.
        var response = new ControlResponse
        {
            Ok = true, Result = new ControlResult { Theme = "Dracula" },
        };
        Assert.Equal("ok", ClientOutput.FormatResponse(response));
    }

    [Fact]
    public void FormatResponseThemesMarksBothSyncedSides()
    {
        // when syncing, both the light and dark themes are marked and a header notes the pair.
        var response = new ControlResponse
        {
            Ok = true, Result = new ControlResult
            {
                Theme = null, Themes = new[] { "agterm", "Builtin Light", "Nord" },
                Sync = true, Light = "Builtin Light", Dark = "agterm",
            },
        };
        var @out = ClientOutput.FormatResponse(response);
        var lines = @out.Split('\n');
        Assert.Equal("syncing with Windows appearance — light: Builtin Light, dark: agterm", lines.First());
        Assert.Contains("* agterm", lines);
        Assert.Contains("* Builtin Light", lines);
        Assert.Contains("  Nord", lines);
        Assert.Contains("  default terminal", lines); // unmarked while syncing
    }

    /// <summary>Records every request and answers events.read with an empty page whose cursor
    /// advances (7, then 8) — the port of the Swift EventReadScript.</summary>
    /// <summary>Fields this build does not model, at both levels, plus spelling the encoder would
    /// never produce: boundary and separator spaces, a `\u0020` escape and a decomposed é. #625: a
    /// re-encode drops the fields and rewrites the rest.</summary>
    private const string UnmodeledLine =
        " {\"ok\": true, \"result\": {\"tree\": {\"idleMs\": 1, \"sidebarMode\": \"tree\", \"workspaces\": []}, "
        + "\"futureField\": {\"a\": 1}}, \"warning\": \"deprecated\\u0020flag e\u0301\"} ";

    private static CliEnvironment RawEnv(string pipe, StringWriter output) => new()
    {
        GetEnv = key => key == "AGTERM_CONTROL_SOCKET" ? pipe : null,
        Out = output,
        Error = new StringWriter(),
        Sleep = _ => { },
        ClientPath = () => @"C:\tools\agtermctl.exe",
    };

    [Fact]
    public async Task JsonPrintsTheServerLineUnchanged()
    {
        var pipe = TestPipeName();
        var server = RawLineServer.Start(pipe, UnmodeledLine);
        var output = NewOutput();

        Assert.Equal(0, await Task.Run(() => Agtermctl.ParseAsRoot(new[] { "tree", "--json" }).Execute(RawEnv(pipe, output))));

        await server;
        Assert.Equal(UnmodeledLine + "\n", output.ToString());
    }

    [Fact]
    public async Task JsonPrintsAnErrorLineUnchangedBeforeFailing()
    {
        const string line = "{\"ok\": false, \"error\": \"boom\", \"hint\": \"unmodeled e\u0301\"} ";
        var pipe = TestPipeName();
        var server = RawLineServer.Start(pipe, line);
        var output = NewOutput();

        Assert.Equal(1, await Task.Run(() => Agtermctl.ParseAsRoot(new[] { "tree", "--json" }).Execute(RawEnv(pipe, output))));

        await server;
        Assert.Equal(line + "\n", output.ToString());
    }

    [Fact]
    public async Task VersionJsonCarriesTheRawResponseWithoutTheClientPath()
    {
        const string line = "{\"ok\": true, \"result\": {\"app\": {\"version\": \"0.24.0\", \"commit\": \"a1b2c3d\\u0020\"}}} ";
        var pipe = TestPipeName();
        var server = RawLineServer.Start(pipe, line);
        var output = NewOutput();

        Assert.Equal(0, await Task.Run(() => Agtermctl.ParseAsRoot(new[] { "version", "--json" }).Execute(RawEnv(pipe, output))));

        await server;
        Assert.Equal(line + "\n", output.ToString());
        Assert.DoesNotContain("client", output.ToString());
    }

    private sealed class EventReadScript
    {
        private readonly object _lock = new();
        private readonly List<ControlRequest> _seen = new();
        private readonly Guid _run;

        public EventReadScript(Guid run) => _run = run;

        public ControlResponse Respond(ControlRequest request)
        {
            int count;
            lock (_lock)
            {
                _seen.Add(request);
                count = _seen.Count;
            }
            ulong next = count == 1 ? 7UL : 8UL;
            return new ControlResponse
            {
                Ok = true,
                Result = new ControlResult
                {
                    Events = new ControlEventBatch
                    {
                        Run = _run, Next = next, Items = Array.Empty<ControlEvent>(),
                    },
                },
            };
        }

        public IReadOnlyList<ControlRequest> Requests()
        {
            lock (_lock)
            {
                return _seen.ToList();
            }
        }
    }

    /// <summary>Scripts the `--block` round trips: `session.overlay.open` returns a fixed id;
    /// `session.overlay.result` errors `stillRunning` for the first `stillRunningTimes` calls, then
    /// returns `finalResult`.</summary>
    private sealed class OverlayResultScript
    {
        private readonly object _lock = new();
        private int _resultCalls;
        private readonly int _stillRunningTimes;
        private readonly ControlResponse _finalResult;

        public OverlayResultScript(int stillRunningTimes, ControlResponse finalResult)
        {
            _stillRunningTimes = stillRunningTimes;
            _finalResult = finalResult;
        }

        public ControlResponse Respond(ControlRequest request)
        {
            switch (request.Cmd)
            {
                case WireCommand.SessionOverlayOpen:
                    return new ControlResponse { Ok = true, Result = new ControlResult { Id = "abc" } };
                case WireCommand.SessionOverlayResult:
                    int n;
                    lock (_lock)
                    {
                        n = ++_resultCalls;
                    }
                    return n <= _stillRunningTimes
                        ? new ControlResponse { Ok = false, Error = OverlayResultError.StillRunning }
                        : _finalResult;
                default:
                    return new ControlResponse { Ok = false, Error = $"unexpected cmd {request.Cmd}" };
            }
        }
    }
}
