using System.CommandLine;
using AgTerm.Core.Model;
using AgTerm.Core.Protocol;
using WireCommand = AgTerm.Core.Protocol.Command;

namespace AgTerm.Cli;

// Port of agtermctlKit SessionCommands.swift — the `session` command group.

internal static class SessionCommands
{
    /// <summary>Shared `--pane` validation for the commands that accept `left|right|scratch` (session
    /// type, text, status, and font). Rejects any other value with a clean usage error before the
    /// socket round-trip, matching the server-side switch (so the CLI and server can't drift, and a
    /// raw socket client still hits the same check server-side). These commands intentionally reuse
    /// `StatusPane`'s `left|right|scratch` value set as the shared pane-addressing vocabulary — the
    /// enum is named for agent status but its cases are the pane names.</summary>
    internal static void ValidatePaneArgument(string? pane)
    {
        if (pane is { } value && StatusPanes.FromControlName(value) is null)
            throw new CliValidationException("--pane must be left, right, or scratch");
    }

    /// <summary>The overlay and the HUD share one accepted range for --size-percent. 1...100 is the
    /// input both document; the narrower HUD bound is a clamp the app applies, not a rejection, so a
    /// HUD's 5 must pass here.</summary>
    internal static void ValidateSizePercent(int? sizePercent)
    {
        if (sizePercent is < 1 or > 100)
            throw new CliValidationException("--size-percent must be between 1 and 100");
    }

    /// <summary>The two pane roles only, unlike ValidatePaneArgument: a panel cannot be anchored to
    /// the scratch, and accepting it would send `scratch` to the socket instead of failing here.</summary>
    internal static void ValidateOverlayPane(string? pane)
    {
        if (pane is not null && OverlayPanes.FromControlName(pane) is null)
            throw new CliValidationException("--pane must be left or right");
    }

    public static System.CommandLine.Command Build(CommandBindings bindings)
    {
        var session = new System.CommandLine.Command("session", "Session commands.");
        session.Subcommands.Add(BuildNew(bindings));
        session.Subcommands.Add(BuildDuplicate(bindings));
        session.Subcommands.Add(BuildClose(bindings));
        session.Subcommands.Add(BuildSelect(bindings));
        session.Subcommands.Add(BuildGo(bindings));
        session.Subcommands.Add(BuildRename(bindings));
        session.Subcommands.Add(BuildReveal(bindings));
        session.Subcommands.Add(BuildMove(bindings));
        session.Subcommands.Add(BuildCollapse(bindings));
        session.Subcommands.Add(BuildExpand(bindings));
        session.Subcommands.Add(BuildType(bindings));
        session.Subcommands.Add(BuildSplit(bindings));
        session.Subcommands.Add(BuildSwap(bindings));
        session.Subcommands.Add(BuildScratch(bindings));
        session.Subcommands.Add(BuildFocus(bindings));
        session.Subcommands.Add(BuildResize(bindings));
        session.Subcommands.Add(BuildCopy(bindings));
        session.Subcommands.Add(BuildPaste(bindings));
        session.Subcommands.Add(BuildSelectAll(bindings));
        session.Subcommands.Add(BuildText(bindings));
        session.Subcommands.Add(BuildStatus(bindings));
        session.Subcommands.Add(SessionWaitCommands.Build(bindings));
        session.Subcommands.Add(BuildRestore(bindings));
        session.Subcommands.Add(BuildRestart(bindings));
        session.Subcommands.Add(BuildFlag(bindings));
        session.Subcommands.Add(BuildContext(bindings));
        session.Subcommands.Add(BuildInfo(bindings));
        session.Subcommands.Add(TintCommands.BuildSessionTint(bindings));
        session.Subcommands.Add(BuildSeen(bindings));
        session.Subcommands.Add(BuildSearch(bindings));
        session.Subcommands.Add(BuildBackground(bindings));
        session.Subcommands.Add(BuildOverlay(bindings));
        session.Subcommands.Add(HudCommands.Build(bindings));
        return session;
    }

    internal sealed class New : IRequestCommand
    {
        public string? Cwd { get; init; }
        public string? Workspace { get; init; }
        public string? WorkspaceName { get; init; }
        public bool CreateWorkspace { get; init; }
        public string? Command { get; init; }
        public bool Wait { get; init; }
        public string? Name { get; init; }
        public string? After { get; init; }
        public string? Before { get; init; }
        public string? Parent { get; init; }
        public bool NoSelect { get; init; }
        public required TintCreateOptions Tint { get; init; }
        public required ClientOptions Client { get; init; }
        public IConnectionOptions Options => Client;
        public bool EchoesResultId => true;

        public void Validate()
        {
            Tint.Validate();
            if (Parent is not null
                && (Workspace is not null || WorkspaceName is not null || CreateWorkspace
                    || After is not null || Before is not null))
                throw new CliValidationException(
                    "--parent takes no --workspace, --workspace-name, --create-workspace, --after or --before");
            if (After is not null && Before is not null)
                throw new CliValidationException("use either --after or --before, not both");
            // the anchor sid already names the workspace, so placement can't also address one.
            if ((After is not null || Before is not null) && (Workspace is not null || WorkspaceName is not null))
                throw new CliValidationException("session.new takes --after/--before or a workspace, not both");
            if (Workspace is not null && WorkspaceName is not null)
                throw new CliValidationException("use either --workspace or --workspace-name, not both");
            if (CreateWorkspace && WorkspaceName is null)
                throw new CliValidationException("--create-workspace requires --workspace-name");
            if (Wait && Command is null)
                throw new CliValidationException("--wait requires --command");
        }

        public int Execute(CliEnvironment env) =>
            Parent is null ? this.DefaultRun(env) : CompanionRequest.Run(env, Options, MakeRequest());

        public ControlRequest MakeRequest() => Parent is { } parent
            ? new ControlRequest
            {
                Cmd = WireCommand.SessionCompanionNew,
                Target = parent,
                Args = Client.WithWindow(Tint.Apply(new ControlArgs
                {
                    Name = Name, Cwd = Cwd, NoSelect = NoSelect ? true : null,
                    Command = Command, Wait = Wait ? true : null,
                })),
            }
            : new ControlRequest
            {
                Cmd = WireCommand.SessionNew,
                Args = Client.WithWindow(Tint.Apply(new ControlArgs
                {
                    Name = Name, Cwd = Cwd, Workspace = Workspace, WorkspaceName = WorkspaceName,
                    CreateWorkspace = CreateWorkspace ? true : null, NoSelect = NoSelect ? true : null,
                    Command = Command, Wait = Wait ? true : null, After = After, Before = Before,
                })),
            };
    }

    private static System.CommandLine.Command BuildNew(CommandBindings bindings)
    {
        var cmd = new System.CommandLine.Command("new", "Create a session.");
        var cwd = new Option<string?>("--cwd")
        {
            Description = "Working directory (defaults to $HOME).",
        };
        var workspace = new Option<string?>("--workspace")
        {
            Description = "Target workspace by id/prefix/active, or 'root' for top-level sessions (defaults to the current one). Excludes --workspace-name.",
        };
        var workspaceName = new Option<string?>("--workspace-name")
        {
            Description = "Target workspace by name; errors if not found unless --create-workspace. Mutually exclusive with --workspace.",
        };
        var createWorkspace = new Option<bool>("--create-workspace")
        {
            Description = "With --workspace-name, create the workspace when it does not exist (reuse it otherwise).",
        };
        var command = new Option<string?>("--command")
        {
            Description = "Run this command as the session's process instead of the login shell (no echoed command line; the session closes when it exits).",
        };
        var wait = new Option<bool>("--wait")
        {
            Description = "With --command, hold the session open after the command exits (press any key to close) instead of closing immediately.",
        };
        var name = new Option<string?>("--name")
        {
            Description = "Initial session name (defaults to the auto basename).",
        };
        var after = new Option<string?>("--after")
        {
            Description = "Place the new session right AFTER this anchor session (id/prefix/active); the anchor carries its own workspace, replacing --workspace.",
        };
        var before = new Option<string?>("--before")
        {
            Description = "Place the new session right BEFORE this anchor session (id/prefix/active); mirror of --after.",
        };
        var parent = new Option<string?>("--parent")
        {
            Description = "Create a companion of this session (id/prefix/active), placed under it in the sidebar; a companion target means its parent.",
        };
        var noSelect = new Option<bool>("--no-select")
        {
            Description = "Create the session in the background without selecting or focusing it (leaves the current selection untouched).",
        };
        var tint = new TintCreateOptions.Binder(session: true);
        var options = new ClientOptions.Binder();
        cmd.Options.Add(cwd);
        cmd.Options.Add(workspace);
        cmd.Options.Add(workspaceName);
        cmd.Options.Add(createWorkspace);
        cmd.Options.Add(command);
        cmd.Options.Add(wait);
        cmd.Options.Add(name);
        cmd.Options.Add(after);
        cmd.Options.Add(before);
        cmd.Options.Add(parent);
        cmd.Options.Add(noSelect);
        tint.AddTo(cmd);
        options.AddTo(cmd);
        bindings.Register(cmd, result => new New
        {
            Cwd = result.GetValue(cwd),
            Workspace = result.GetValue(workspace),
            WorkspaceName = result.GetValue(workspaceName),
            CreateWorkspace = result.GetValue(createWorkspace),
            Command = result.GetValue(command),
            Wait = result.GetValue(wait),
            Name = result.GetValue(name),
            After = result.GetValue(after),
            Before = result.GetValue(before),
            Parent = result.GetValue(parent),
            NoSelect = result.GetValue(noSelect),
            Tint = tint.Read(result),
            Client = options.Read(result),
        });
        return cmd;
    }

    /// <summary>`session collapse` and `session expand`: fold or unfold a parent's companions.</summary>
    internal sealed class SetExpansion : IRequestCommand
    {
        public required bool Expanded { get; init; }
        public required TargetOptions Target { get; init; }
        public required ClientOptions Client { get; init; }
        public IConnectionOptions Options => Client;

        public ControlRequest MakeRequest() => new()
        {
            Cmd = Expanded ? WireCommand.SessionExpand : WireCommand.SessionCollapse,
            Target = Target.Target,
            Args = Client.WithWindow(),
        };
    }

    private static System.CommandLine.Command BuildCollapse(CommandBindings bindings) => BuildExpansion(
        bindings, "collapse", "Fold a parent session's companions in the sidebar tree.", expanded: false);

    private static System.CommandLine.Command BuildExpand(CommandBindings bindings) => BuildExpansion(
        bindings, "expand", "Unfold a parent session's companions in the sidebar tree.", expanded: true);

    private static System.CommandLine.Command BuildExpansion(
        CommandBindings bindings, string name, string description, bool expanded)
    {
        var cmd = new System.CommandLine.Command(name, description);
        var target = new TargetOptions.Binder();
        var options = new ClientOptions.Binder();
        target.AddTo(cmd);
        options.AddTo(cmd);
        bindings.Register(cmd, result => new SetExpansion
        {
            Expanded = expanded,
            Target = target.Read(result),
            Client = options.Read(result),
        });
        return cmd;
    }

    /// <summary>The target session names both the destination workspace and the cwd, so a plain duplicate
    /// is fully described by `--target` (the GUI half is the sidebar row's "Duplicate").</summary>
    internal sealed class Duplicate : IRequestCommand
    {
        public required TargetOptions Target { get; init; }
        public bool Companion { get; init; }
        public bool NoSelect { get; init; }
        public required ClientOptions Client { get; init; }
        public IConnectionOptions Options => Client;
        public bool EchoesResultId => true;

        public void Validate()
        {
            if (NoSelect && !Companion) throw new CliValidationException("--no-select needs --companion");
        }

        public int Execute(CliEnvironment env) =>
            Companion ? CompanionRequest.Run(env, Options, MakeRequest()) : this.DefaultRun(env);

        public ControlRequest MakeRequest() => new()
        {
            Cmd = Companion ? WireCommand.SessionCompanionDuplicate : WireCommand.SessionDuplicate,
            Target = Target.Target,
            Args = NoSelect ? Client.WithWindow(new ControlArgs { NoSelect = true }) : Client.WithWindow(),
        };
    }

    private static System.CommandLine.Command BuildDuplicate(CommandBindings bindings)
    {
        var cmd = new System.CommandLine.Command("duplicate",
            "Duplicate a session: a fresh shell in its directory, placed right after it.");
        var companion = new Option<bool>("--companion")
        {
            Description = "Create a companion copying the session's split layout and starting another copy of each pane's program.",
        };
        var noSelect = new Option<bool>("--no-select")
        {
            Description = "With --companion: create it without selecting or focusing it.",
        };
        var target = new TargetOptions.Binder();
        var options = new ClientOptions.Binder();
        target.AddTo(cmd);
        cmd.Options.Add(companion);
        cmd.Options.Add(noSelect);
        options.AddTo(cmd);
        bindings.Register(cmd, result => new Duplicate
        {
            Target = target.Read(result),
            Companion = result.GetValue(companion),
            NoSelect = result.GetValue(noSelect),
            Client = options.Read(result),
        });
        return cmd;
    }

    internal sealed class Close : IRequestCommand
    {
        public required BatchTargetOptions Target { get; init; }
        public bool Undoable { get; init; }
        public string? ExpectCompanions { get; init; }
        public required ClientOptions Client { get; init; }
        public IConnectionOptions Options => Client;

        public void Validate()
        {
            if (ExpectCompanions is not null) CheckedRequest(ExpectCompanions);
        }

        public int Execute(CliEnvironment env) => ExpectCompanions is null
            ? this.DefaultRun(env)
            : CompanionRequest.Run(env, Options, MakeRequest(), echoId: false,
                tooOld: "the running app is too old for checked close");

        private ControlRequest CheckedRequest(string list)
        {
            if (Target.Targets is not [var target] || !ControlResolve.TryParseFullId(target, out _))
                throw new CliValidationException("--expect-companions requires one --target with a full session UUID");
            if (!ControlResolve.TryParseFullId(Client.Window, out _))
                throw new CliValidationException("--expect-companions requires a full UUID for --window");
            if (Undoable)
                throw new CliValidationException("--expect-companions cannot be combined with --undoable or --terminate");
            var companions = (list.Length == 0 ? [] : list.Split(',')).Select(part =>
                ControlResolve.TryParseFullId(part.Trim(), out var id)
                    ? id.ToString("D").ToUpperInvariant()
                    : throw new CliValidationException("--expect-companions takes full companion UUIDs separated by commas"));
            return new ControlRequest
            {
                Cmd = WireCommand.SessionCloseChecked,
                Target = target,
                Args = Client.WithWindow(new ControlArgs { ExpectCompanions = [.. companions] }),
            };
        }

        public ControlRequest MakeRequest()
        {
            if (ExpectCompanions is not null) return CheckedRequest(ExpectCompanions);
            var closeArgs = Target.BatchTargets is null && !Undoable
                ? null
                : new ControlArgs { Targets = Target.BatchTargets, Undoable = Undoable ? true : null };
            return new ControlRequest
            {
                Cmd = WireCommand.SessionClose,
                Target = Target.Targets.Count > 0 ? Target.Targets[0] : "active",
                Args = Client.WithWindow(closeArgs),
            };
        }
    }

    private static System.CommandLine.Command BuildClose(CommandBindings bindings)
    {
        var cmd = new System.CommandLine.Command("close", "Close a session.");
        var undoable = new Option<bool>("--undoable")
        {
            Description = "Give a single close Ctrl+W's undo grace, so undo inside it brings the running shell back; closes at once when Settings turns undo off.",
        };
        var expectCompanions = new Option<string?>("--expect-companions")
        {
            Description = "Close one local session if these comma-separated companion UUIDs match. Pass an empty string for none. Use one full UUID for --target and one for --window.",
        };
        var target = new BatchTargetOptions.Binder();
        var options = new ClientOptions.Binder();
        target.AddTo(cmd);
        cmd.Options.Add(undoable);
        cmd.Options.Add(expectCompanions);
        options.AddTo(cmd);
        bindings.Register(cmd, result => new Close
        {
            Target = target.Read(result),
            Undoable = result.GetValue(undoable),
            ExpectCompanions = result.GetValue(expectCompanions),
            Client = options.Read(result),
        });
        return cmd;
    }

    internal sealed class Select : IRequestCommand
    {
        public required TargetOptions Target { get; init; }
        public required ClientOptions Client { get; init; }
        public IConnectionOptions Options => Client;

        public ControlRequest MakeRequest() => new()
        {
            Cmd = WireCommand.SessionSelect,
            Target = Target.Target,
            Args = Client.WithWindow(),
        };
    }

    private static System.CommandLine.Command BuildSelect(CommandBindings bindings)
    {
        var cmd = new System.CommandLine.Command("select", "Select a session.");
        var target = new TargetOptions.Binder();
        var options = new ClientOptions.Binder();
        target.AddTo(cmd);
        options.AddTo(cmd);
        bindings.Register(cmd, result => new Select
        {
            Target = target.Read(result),
            Client = options.Read(result),
        });
        return cmd;
    }

    internal sealed class Go : IRequestCommand
    {
        public required string To { get; init; }
        public required ClientOptions Client { get; init; }
        public IConnectionOptions Options => Client;

        public ControlRequest MakeRequest() => new()
        {
            Cmd = WireCommand.SessionGo,
            Args = Client.WithWindow(new ControlArgs { To = To }),
        };
    }

    private static System.CommandLine.Command BuildGo(CommandBindings bindings)
    {
        var cmd = new System.CommandLine.Command("go",
            "Navigate sessions: next|prev|first|last|next-attention|prev-attention.");
        var to = new Option<string>("--to")
        {
            Description = "Direction: next, prev, first, last, next-attention, or prev-attention (attention = blocked/completed).",
            Required = true,
        };
        var options = new ClientOptions.Binder();
        cmd.Options.Add(to);
        options.AddTo(cmd);
        bindings.Register(cmd, result => new Go
        {
            To = result.GetValue(to)!,
            Client = options.Read(result),
        });
        return cmd;
    }

    internal sealed class Rename : IRequestCommand
    {
        public required string Name { get; init; }
        public required TargetOptions Target { get; init; }
        public required ClientOptions Client { get; init; }
        public IConnectionOptions Options => Client;

        public ControlRequest MakeRequest() => new()
        {
            Cmd = WireCommand.SessionRename,
            Target = Target.Target,
            Args = Client.WithWindow(new ControlArgs { Name = Name }),
        };
    }

    private static System.CommandLine.Command BuildRename(CommandBindings bindings)
    {
        var cmd = new System.CommandLine.Command("rename", "Rename a session.");
        var name = new Argument<string>("name") { Description = "New session name." };
        var target = new TargetOptions.Binder();
        var options = new ClientOptions.Binder();
        cmd.Arguments.Add(name);
        target.AddTo(cmd);
        options.AddTo(cmd);
        bindings.Register(cmd, result => new Rename
        {
            Name = result.GetValue(name)!,
            Target = target.Read(result),
            Client = options.Read(result),
        });
        return cmd;
    }

    internal sealed class Reveal : IRequestCommand
    {
        public required TargetOptions Target { get; init; }
        public required ClientOptions Client { get; init; }
        public IConnectionOptions Options => Client;

        public ControlRequest MakeRequest() => new()
        {
            Cmd = WireCommand.SessionReveal,
            Target = Target.Target,
            Args = Client.WithWindow(),
        };
    }

    private static System.CommandLine.Command BuildReveal(CommandBindings bindings)
    {
        var cmd = new System.CommandLine.Command("reveal",
            "Open a session's focused working directory in File Explorer.");
        var target = new TargetOptions.Binder();
        var options = new ClientOptions.Binder();
        target.AddTo(cmd);
        options.AddTo(cmd);
        bindings.Register(cmd, result => new Reveal
        {
            Target = target.Read(result),
            Client = options.Read(result),
        });
        return cmd;
    }

    internal sealed class Move : IRequestCommand
    {
        public string? Workspace { get; init; }
        public string? To { get; init; }
        public string? After { get; init; }
        public string? Before { get; init; }
        public required BatchTargetOptions Target { get; init; }
        public required ClientOptions Client { get; init; }
        public IConnectionOptions Options => Client;

        // exactly one placement intent among {workspace positional (relocate), --to (reorder),
        // --after/--before (anchor-relative place)}; reject the empty/conflicting cases at parse time so
        // it's a clean usage error, unit-testable without a socket. The anchor carries its own workspace,
        // so placement is mutually exclusive with both --to and a destination workspace.
        public void Validate()
        {
            if (After is not null && Before is not null)
                throw new CliValidationException("use either --after or --before, not both");
            if (After is not null || Before is not null)
            {
                if (To is not null)
                    throw new CliValidationException("session.move takes --after/--before or --to, not both");
                if (Workspace is not null)
                    throw new CliValidationException("session.move takes --after/--before or a workspace, not both");
                return;
            }
            if (Target.Targets.Count > 1 && To is not null)
                throw new CliValidationException("session.move --target can be repeated only with a workspace or --after/--before");
            switch (Workspace, To)
            {
                case (null, null):
                    throw new CliValidationException("provide a destination workspace, --to, or --after/--before");
                case (not null, not null):
                    throw new CliValidationException("provide a destination workspace or --to, not both");
            }
        }

        public ControlRequest MakeRequest()
        {
            ControlArgs args;
            if (After is { } after)
                args = new ControlArgs { After = after };
            else if (Before is { } before)
                args = new ControlArgs { Before = before };
            else if (Workspace is { } workspace)
                args = new ControlArgs { Workspace = workspace };
            else
                args = new ControlArgs { To = To };
            var withTargets = args with { Targets = Target.BatchTargets };
            return new ControlRequest
            {
                Cmd = WireCommand.SessionMove,
                Target = Target.Targets.Count > 0 ? Target.Targets[0] : "active",
                Args = Client.WithWindow(withTargets),
            };
        }
    }

    private static System.CommandLine.Command BuildMove(CommandBindings bindings)
    {
        var cmd = new System.CommandLine.Command("move",
            "Move a session: to another workspace, reorder with --to, or place relative to an anchor with --after/--before.");
        var workspace = new Argument<string?>("workspace")
        {
            Description = "Destination workspace id/prefix, or root for the top-level sessions (relocate). Omit with --to or --after/--before.",
            Arity = ArgumentArity.ZeroOrOne,
        };
        var to = new Option<string?>("--to")
        {
            Description = "Reorder within the workspace: up, down, top, or bottom.",
        };
        var after = new Option<string?>("--after")
        {
            Description = "Place right AFTER this anchor session (id/prefix/active); the anchor carries its own workspace (relocates + positions in one shot).",
        };
        var before = new Option<string?>("--before")
        {
            Description = "Place right BEFORE this anchor session (id/prefix/active); mirror of --after.",
        };
        var target = new BatchTargetOptions.Binder();
        var options = new ClientOptions.Binder();
        cmd.Arguments.Add(workspace);
        cmd.Options.Add(to);
        cmd.Options.Add(after);
        cmd.Options.Add(before);
        target.AddTo(cmd);
        options.AddTo(cmd);
        bindings.Register(cmd, result => new Move
        {
            Workspace = result.GetValue(workspace),
            To = result.GetValue(to),
            After = result.GetValue(after),
            Before = result.GetValue(before),
            Target = target.Read(result),
            Client = options.Read(result),
        });
        return cmd;
    }

    internal sealed class TypeText : IRequestCommand
    {
        public string? Text { get; init; }
        public bool Stdin { get; init; }
        public bool Select { get; init; }
        public string? Pane { get; init; }
        public string? PaneId { get; init; }
        public required TargetOptions Target { get; init; }
        public required ClientOptions Client { get; init; }
        public IConnectionOptions Options => Client;

        /// <summary>Stdin source. Upstream reads FileHandle.standardInput inside makeRequest, so the
        /// read happens here too; injectable for tests.</summary>
        public Func<Stream> StdinStream { get; init; } = Console.OpenStandardInput;

        public void Validate() => ValidatePaneArgument(Pane);

        public ControlRequest MakeRequest() =>
            MakeRequest(Stdin ? TypedStdin.ReadAll(StdinStream()) : null);

        internal ControlRequest MakeRequest(byte[]? stdin)
        {
            string payload;
            if (Stdin)
                payload = TypedStdin.Decode(stdin ?? Array.Empty<byte>());
            else if (Text is { } text)
                payload = text;
            else
                throw new CliValidationException("provide TEXT or --stdin");
            return new ControlRequest
            {
                Cmd = WireCommand.SessionType,
                Target = Target.Target,
                Args = Client.WithWindow(new ControlArgs { Text = payload, Select = Select, Pane = Pane, PaneId = PaneId }),
            };
        }
    }

    private static System.CommandLine.Command BuildType(CommandBindings bindings)
    {
        var cmd = new System.CommandLine.Command("type", "Inject text into a session.");
        var text = new Argument<string?>("text")
        {
            Description = "Text to inject (omit with --stdin).",
            Arity = ArgumentArity.ZeroOrOne,
        };
        var stdin = new Option<bool>("--stdin")
        {
            Description = "Read the text from stdin instead of an argument.",
        };
        var select = new Option<bool>("--select")
        {
            Description = "Select the session first if its surface is not ready (main pane only; a split pane must already exist).",
        };
        var pane = new Option<string?>("--pane")
        {
            Description = "Which pane to type into: left (main), right (split), or scratch (the session's scratch terminal, even when hidden). Defaults to the left pane.",
        };
        var paneId = new Option<string?>("--pane-id")
        {
            Description = "Stable pane token ($AGTERM_PANE_ID); overrides --pane, and unknown without --pane is an error.",
        };
        var target = new TargetOptions.Binder();
        var options = new ClientOptions.Binder();
        cmd.Arguments.Add(text);
        cmd.Options.Add(stdin);
        cmd.Options.Add(select);
        cmd.Options.Add(pane);
        cmd.Options.Add(paneId);
        target.AddTo(cmd);
        options.AddTo(cmd);
        bindings.Register(cmd, result => new TypeText
        {
            Text = result.GetValue(text),
            Stdin = result.GetValue(stdin),
            Select = result.GetValue(select),
            Pane = result.GetValue(pane),
            PaneId = result.GetValue(paneId),
            Target = target.Read(result),
            Client = options.Read(result),
        });
        return cmd;
    }

    internal sealed class Split : IRequestCommand
    {
        public string Mode { get; init; } = "toggle";
        public string? Axis { get; init; }
        public required TargetOptions Target { get; init; }
        public required ClientOptions Client { get; init; }
        public IConnectionOptions Options => Client;

        public void Validate()
        {
            if (Axis is not null && Axis is not ("vertical" or "horizontal"))
                throw new CliValidationException("--axis must be vertical or horizontal");
        }

        public ControlRequest MakeRequest() => new()
        {
            Cmd = WireCommand.SessionSplit,
            Target = Target.Target,
            Args = Client.WithWindow(new ControlArgs { Mode = Mode, Axis = Axis }),
        };
    }

    private static Option<string?> SplitAxisOption() =>
        new("--axis") { Description = "Divider direction: vertical (left/right) or horizontal (top/bottom)." };

    private static System.CommandLine.Command BuildSplit(CommandBindings bindings)
    {
        var cmd = new System.CommandLine.Command("split", "Show or hide a session split (on|off|toggle), or close it.");
        cmd.Subcommands.Add(BuildSplitVisibility(bindings));
        cmd.Subcommands.Add(BuildSplitClose(bindings));
        var mode = new Argument<string>("mode")
        {
            Description = "Mode: on (show), off (hide), or toggle (default). Hidden panes stay alive.",
            Arity = ArgumentArity.ZeroOrOne,
            DefaultValueFactory = _ => "toggle",
        };
        var target = new TargetOptions.Binder();
        var options = new ClientOptions.Binder();
        var axis = SplitAxisOption();
        cmd.Arguments.Add(mode);
        cmd.Options.Add(axis);
        target.AddTo(cmd);
        options.AddTo(cmd);
        bindings.Register(cmd, result => new Split
        {
            Mode = result.GetValue(mode) ?? "toggle",
            Axis = result.GetValue(axis),
            Target = target.Read(result),
            Client = options.Read(result),
        });
        return cmd;
    }

    private static System.CommandLine.Command BuildSplitVisibility(CommandBindings bindings)
    {
        var cmd = new System.CommandLine.Command("visibility", "Show or hide a session split (on|off|toggle). The default for `session split`.");
        var mode = new Argument<string>("mode")
        {
            Description = "Mode: on (show), off (hide), or toggle (default). Hidden panes stay alive.",
            Arity = ArgumentArity.ZeroOrOne,
            DefaultValueFactory = _ => "toggle",
        };
        var target = new TargetOptions.Binder();
        var options = new ClientOptions.Binder();
        var axis = SplitAxisOption();
        cmd.Arguments.Add(mode);
        cmd.Options.Add(axis);
        target.AddTo(cmd);
        options.AddTo(cmd);
        bindings.Register(cmd, result => new Split
        {
            Mode = result.GetValue(mode) ?? "toggle",
            Axis = result.GetValue(axis),
            Target = target.Read(result),
            Client = options.Read(result),
        });
        return cmd;
    }

    internal sealed class SplitClose : IRequestCommand
    {
        public required TargetOptions Target { get; init; }
        public required ClientOptions Client { get; init; }
        public IConnectionOptions Options => Client;

        public ControlRequest MakeRequest() => new()
        {
            Cmd = WireCommand.SessionSplitClose,
            Target = Target.Target,
            Args = Client.WithWindow(null),
        };
    }

    private static System.CommandLine.Command BuildSplitClose(CommandBindings bindings)
    {
        var cmd = new System.CommandLine.Command("close", "Close the session's split pane (destroys it). Does nothing when there is none.");
        var target = new TargetOptions.Binder();
        var options = new ClientOptions.Binder();
        target.AddTo(cmd);
        options.AddTo(cmd);
        bindings.Register(cmd, result => new SplitClose
        {
            Target = target.Read(result),
            Client = options.Read(result),
        });
        return cmd;
    }

    internal sealed class Swap : IRequestCommand
    {
        public required TargetOptions Target { get; init; }
        public required ClientOptions Client { get; init; }
        public IConnectionOptions Options => Client;

        public ControlRequest MakeRequest() => new()
        {
            Cmd = WireCommand.SessionSwap,
            Target = Target.Target,
            Args = Client.WithWindow(null),
        };
    }

    private static System.CommandLine.Command BuildSwap(CommandBindings bindings)
    {
        var cmd = new System.CommandLine.Command("swap", "Exchange a split session's two panes, including their live roles and state.");
        var target = new TargetOptions.Binder();
        var options = new ClientOptions.Binder();
        target.AddTo(cmd);
        options.AddTo(cmd);
        bindings.Register(cmd, result => new Swap
        {
            Target = target.Read(result),
            Client = options.Read(result),
        });
        return cmd;
    }

    internal sealed class Scratch : IRequestCommand
    {
        public string Mode { get; init; } = "toggle";
        public string? Command { get; init; }
        public bool Follow { get; init; }
        public required TargetOptions Target { get; init; }
        public required ClientOptions Client { get; init; }
        public IConnectionOptions Options => Client;

        public ControlRequest MakeRequest() => new()
        {
            Cmd = WireCommand.SessionScratch,
            Target = Target.Target,
            Args = Client.WithWindow(new ControlArgs
            {
                Mode = Mode, Command = Command, Follow = Follow ? true : null,
            }),
        };
    }

    private static System.CommandLine.Command BuildScratch(CommandBindings bindings)
    {
        var cmd = new System.CommandLine.Command("scratch",
            "Show or hide a session scratch terminal (on|off|toggle).");
        var mode = new Argument<string>("mode")
        {
            Description = "Mode: on (show), off (hide), or toggle (default). The hidden scratch shell stays alive.",
            Arity = ArgumentArity.ZeroOrOne,
            DefaultValueFactory = _ => "toggle",
        };
        var command = new Option<string?>("--command")
        {
            Description = "When showing, run this command as the scratch's process instead of a login shell (run-once; respawns the scratch if one is already open).",
        };
        var follow = new Option<bool>("--follow")
        {
            Description = "Select (switch to) the target session when showing its scratch (default: show without switching).",
        };
        var target = new TargetOptions.Binder();
        var options = new ClientOptions.Binder();
        cmd.Arguments.Add(mode);
        cmd.Options.Add(command);
        cmd.Options.Add(follow);
        target.AddTo(cmd);
        options.AddTo(cmd);
        bindings.Register(cmd, result => new Scratch
        {
            Mode = result.GetValue(mode) ?? "toggle",
            Command = result.GetValue(command),
            Follow = result.GetValue(follow),
            Target = target.Read(result),
            Client = options.Read(result),
        });
        return cmd;
    }

    internal sealed class Focus : IRequestCommand
    {
        public string Pane { get; init; } = "other";
        public required TargetOptions Target { get; init; }
        public required ClientOptions Client { get; init; }
        public IConnectionOptions Options => Client;

        public ControlRequest MakeRequest() => new()
        {
            Cmd = WireCommand.SessionFocus,
            Target = Target.Target,
            Args = Client.WithWindow(new ControlArgs { Pane = Pane }),
        };
    }

    private static System.CommandLine.Command BuildFocus(CommandBindings bindings)
    {
        var cmd = new System.CommandLine.Command("focus", "Focus a split session's pane (left|right|other).");
        var pane = new Argument<string>("pane")
        {
            Description = "Pane: left, right, or other (toggle, default).",
            Arity = ArgumentArity.ZeroOrOne,
            DefaultValueFactory = _ => "other",
        };
        var target = new TargetOptions.Binder();
        var options = new ClientOptions.Binder();
        cmd.Arguments.Add(pane);
        target.AddTo(cmd);
        options.AddTo(cmd);
        bindings.Register(cmd, result => new Focus
        {
            Pane = result.GetValue(pane) ?? "other",
            Target = target.Read(result),
            Client = options.Read(result),
        });
        return cmd;
    }

    internal sealed class Resize : IRequestCommand
    {
        public double? SplitRatio { get; init; }
        public double? GrowLeft { get; init; }
        public double? GrowRight { get; init; }
        public double? GrowPrimary { get; init; }
        public double? GrowSplit { get; init; }
        public double? GrowTop { get; init; }
        public double? GrowBottom { get; init; }
        public required TargetOptions Target { get; init; }
        public required ClientOptions Client { get; init; }
        public IConnectionOptions Options => Client;

        // exactly one of the three forms must be set; reject neither/multiple at parse time so it's a clean
        // usage error, unit-testable without a socket. Prints the applied (clamped) fraction.
        public void Validate()
        {
            var values = new[] { SplitRatio, GrowLeft, GrowRight, GrowPrimary, GrowSplit, GrowTop, GrowBottom }
                .Where(v => v.HasValue).Select(v => v!.Value).ToArray();
            if (values.Length != 1)
                throw new CliValidationException("provide exactly one split ratio or grow option");
            // nan/inf parse as Double but fail to JSON-encode (a generic error after the socket opens), so
            // reject non-finite input here with a clean usage error.
            if (!double.IsFinite(values[0]))
                throw new CliValidationException("the resize value must be a finite number");
        }

        public ControlRequest MakeRequest()
        {
            // the left/right and role/axis aliases map to the same signed primary-pane delta; split-ratio is absolute.
            ControlArgs args;
            if (SplitRatio is { } splitRatio)
                args = new ControlArgs { Ratio = splitRatio };
            else if ((GrowLeft ?? GrowPrimary ?? GrowTop) is { } grow)
                args = new ControlArgs { RatioDelta = grow };
            else
                args = new ControlArgs { RatioDelta = -(GrowRight ?? GrowSplit ?? GrowBottom ?? 0) };
            return new ControlRequest
            {
                Cmd = WireCommand.SessionResize,
                Target = Target.Target,
                Args = Client.WithWindow(args),
            };
        }
    }

    private static System.CommandLine.Command BuildResize(CommandBindings bindings)
    {
        var cmd = new System.CommandLine.Command("resize",
            "Resize a split session's divider (set or nudge the primary-pane fraction).");
        var splitRatio = CliOptions.LenientDouble("--split-ratio",
            "Absolute primary-pane fraction 0..1 of the area below the titlebar (left or top; e.g. 0.7). Clamped to 0.05..0.95.");
        var growLeft = CliOptions.LenientDouble("--grow-left",
            "Grow the left pane by this fraction (e.g. 0.05); shrinks the right.");
        var growRight = CliOptions.LenientDouble("--grow-right",
            "Grow the right pane by this fraction (e.g. 0.05); shrinks the left.");
        var growPrimary = CliOptions.LenientDouble("--grow-primary", "Grow the primary pane by this fraction.");
        var growSplit = CliOptions.LenientDouble("--grow-split", "Grow the split pane by this fraction.");
        var growTop = CliOptions.LenientDouble("--grow-top", "Alias for --grow-primary in a horizontal split.");
        var growBottom = CliOptions.LenientDouble("--grow-bottom", "Alias for --grow-split in a horizontal split.");
        var target = new TargetOptions.Binder();
        var options = new ClientOptions.Binder();
        cmd.Options.Add(splitRatio);
        cmd.Options.Add(growLeft);
        cmd.Options.Add(growRight);
        cmd.Options.Add(growPrimary);
        cmd.Options.Add(growSplit);
        cmd.Options.Add(growTop);
        cmd.Options.Add(growBottom);
        target.AddTo(cmd);
        options.AddTo(cmd);
        bindings.Register(cmd, result => new Resize
        {
            SplitRatio = result.GetValue(splitRatio),
            GrowLeft = result.GetValue(growLeft),
            GrowRight = result.GetValue(growRight),
            GrowPrimary = result.GetValue(growPrimary),
            GrowSplit = result.GetValue(growSplit),
            GrowTop = result.GetValue(growTop),
            GrowBottom = result.GetValue(growBottom),
            Target = target.Read(result),
            Client = options.Read(result),
        });
        return cmd;
    }

    internal sealed class Copy : IRequestCommand
    {
        public required TargetOptions Target { get; init; }
        public required ClientOptions Client { get; init; }
        public IConnectionOptions Options => Client;

        public ControlRequest MakeRequest() => new()
        {
            Cmd = WireCommand.SessionCopy,
            Target = Target.Target,
            Args = Client.WithWindow(),
        };
    }

    private static System.CommandLine.Command BuildCopy(CommandBindings bindings)
    {
        var cmd = new System.CommandLine.Command("copy",
            "Print a session's selected text (does not touch the system clipboard).");
        var target = new TargetOptions.Binder();
        var options = new ClientOptions.Binder();
        target.AddTo(cmd);
        options.AddTo(cmd);
        bindings.Register(cmd, result => new Copy
        {
            Target = target.Read(result),
            Client = options.Read(result),
        });
        return cmd;
    }

    internal sealed class Paste : IRequestCommand
    {
        public string? Pane { get; init; }
        public required TargetOptions Target { get; init; }
        public required ClientOptions Client { get; init; }
        public IConnectionOptions Options => Client;

        public void Validate() => ValidatePaneArgument(Pane);

        public ControlRequest MakeRequest() => new()
        {
            Cmd = WireCommand.SessionPaste,
            Target = Target.Target,
            Args = Client.WithWindow(Pane is null ? null : new ControlArgs { Pane = Pane }),
        };
    }

    private static System.CommandLine.Command BuildPaste(CommandBindings bindings)
    {
        var cmd = new System.CommandLine.Command("paste",
            "Paste the system clipboard into a session (like Ctrl+V).");
        var pane = new Option<string?>("--pane")
        {
            Description = "Which pane to paste into: primary/left/top, split/right/bottom, or scratch (even when hidden). Defaults to primary.",
        };
        var target = new TargetOptions.Binder();
        var options = new ClientOptions.Binder();
        cmd.Options.Add(pane);
        target.AddTo(cmd);
        options.AddTo(cmd);
        bindings.Register(cmd, result => new Paste
        {
            Pane = result.GetValue(pane),
            Target = target.Read(result),
            Client = options.Read(result),
        });
        return cmd;
    }

    internal sealed class SelectAll : IRequestCommand
    {
        public required TargetOptions Target { get; init; }
        public required ClientOptions Client { get; init; }
        public IConnectionOptions Options => Client;

        public ControlRequest MakeRequest() => new()
        {
            Cmd = WireCommand.SessionSelectAll,
            Target = Target.Target,
            Args = Client.WithWindow(),
        };
    }

    private static System.CommandLine.Command BuildSelectAll(CommandBindings bindings)
    {
        var cmd = new System.CommandLine.Command("select-all",
            "Select a session's entire terminal buffer (no default shortcut).");
        var target = new TargetOptions.Binder();
        var options = new ClientOptions.Binder();
        target.AddTo(cmd);
        options.AddTo(cmd);
        bindings.Register(cmd, result => new SelectAll
        {
            Target = target.Read(result),
            Client = options.Read(result),
        });
        return cmd;
    }

    internal sealed class Text : IRequestCommand
    {
        public bool All { get; init; }
        public int? Lines { get; init; }
        public string? Pane { get; init; }
        public string? PaneId { get; init; }
        public required TargetOptions Target { get; init; }
        public required ClientOptions Client { get; init; }
        public IConnectionOptions Options => Client;

        public void Validate()
        {
            if (All && Lines is not null)
                throw new CliValidationException("use either --all or --lines, not both");
            if (Lines is { } lines && lines <= 0)
                throw new CliValidationException("--lines must be greater than 0");
            ValidatePaneArgument(Pane);
        }

        public ControlRequest MakeRequest() => new()
        {
            Cmd = WireCommand.SessionText,
            Target = Target.Target,
            Args = Client.WithWindow(new ControlArgs { Pane = Pane, PaneId = PaneId, All = All ? true : null, Lines = Lines }),
        };
    }

    private static System.CommandLine.Command BuildText(CommandBindings bindings)
    {
        var cmd = new System.CommandLine.Command("text",
            "Print a session's terminal buffer as plain text (does not touch the system clipboard).");
        var all = new Option<bool>("--all")
        {
            Description = "Read the full screen + scrollback instead of just the visible screen.",
        };
        var lines = new Option<int?>("--lines")
        {
            Description = "Keep only the last N lines of the full buffer.",
        };
        var pane = new Option<string?>("--pane")
        {
            Description = "Which pane to read: left (main), right (split), or scratch (the session's scratch terminal, even when hidden). Defaults to the on-screen pane.",
        };
        var paneId = new Option<string?>("--pane-id")
        {
            Description = "Stable pane token ($AGTERM_PANE_ID); overrides --pane when it resolves, and an unknown token without --pane is an error.",
        };
        var target = new TargetOptions.Binder();
        var options = new ClientOptions.Binder();
        cmd.Options.Add(all);
        cmd.Options.Add(lines);
        cmd.Options.Add(pane);
        cmd.Options.Add(paneId);
        target.AddTo(cmd);
        options.AddTo(cmd);
        bindings.Register(cmd, result => new Text
        {
            All = result.GetValue(all),
            Lines = result.GetValue(lines),
            Pane = result.GetValue(pane),
            PaneId = result.GetValue(paneId),
            Target = target.Read(result),
            Client = options.Read(result),
        });
        return cmd;
    }

    internal sealed class Status : IRequestCommand
    {
        public required string State { get; init; }
        public bool Blink { get; init; }
        public bool AutoReset { get; init; }
        public string? Sound { get; init; }
        public string? Color { get; init; }
        public string? Shape { get; init; }
        public string? Pane { get; init; }
        public string? PaneId { get; init; }
        public required TargetOptions Target { get; init; }
        public required ClientOptions Client { get; init; }
        public IConnectionOptions Options => Client;

        public void Validate()
        {
            if (Color is { } color && !WatermarkConfig.IsValidColorHex(color))
                throw new CliValidationException("color must be a #rrggbb hex value");
            if (Shape is { } shape && StatusShapes.FromWire(shape) is null)
                throw new CliValidationException($"shape must be one of: {StatusShapes.ValidNamesPhrase}");
            ValidatePaneArgument(Pane);
        }

        public ControlRequest MakeRequest() => new()
        {
            Cmd = WireCommand.SessionStatus,
            Target = Target.Target,
            Args = Client.WithWindow(new ControlArgs
            {
                Pane = Pane, PaneId = PaneId, Status = State,
                Blink = Blink ? true : null,
                AutoReset = AutoReset ? true : null, Sound = Sound,
                Color = Color, Shape = Shape,
            }),
        };
    }

    private static System.CommandLine.Command BuildStatus(CommandBindings bindings)
    {
        var cmd = new System.CommandLine.Command("status", "Set a session's agent status indicator.");
        var state = new Argument<string>("state")
        {
            Description = "State: idle, active, completed, or blocked.",
        };
        var blink = new Option<bool>("--blink")
        {
            Description = "Pulse the indicator for attention.",
        };
        var autoReset = new Option<bool>("--auto-reset")
        {
            Description = "Reset the indicator to idle once the session is visited.",
        };
        var sound = new Option<string?>("--sound")
        {
            Description = "Play a sound when set: 'default' (or 'beep') for the Windows system alert, or a "
                + "Windows/user WAV sound name. See Settings for available names.",
        };
        var color = new Option<string?>("--color")
        {
            Description = "Override the glyph tint for this call only (#rrggbb); reverts on the next status set without it.",
        };
        var shape = new Option<string?>("--shape")
        {
            Description = "Override the glyph silhouette for this call only: "
                + $"{StatusShapes.ValidNamesPhrase}; reverts on the next status set without it.",
        };
        var pane = new Option<string?>("--pane")
        {
            Description = "Which pane set this status: left (main), right (split), or scratch. Records the blocked pane so nav lands on it. Defaults to the left pane.",
        };
        var paneId = new Option<string?>("--pane-id")
        {
            Description = "A surface's stable token (the shell's $AGTERM_PANE_ID) — the agent-status hook "
                + "forwards it so a status set from a promoted-then-re-split pane lands on the pane's "
                + "current slot. Overrides --pane when it resolves; falls back to --pane otherwise.",
        };
        var target = new TargetOptions.Binder();
        var options = new ClientOptions.Binder();
        cmd.Arguments.Add(state);
        cmd.Options.Add(blink);
        cmd.Options.Add(autoReset);
        cmd.Options.Add(sound);
        cmd.Options.Add(color);
        cmd.Options.Add(shape);
        cmd.Options.Add(pane);
        cmd.Options.Add(paneId);
        target.AddTo(cmd);
        options.AddTo(cmd);
        bindings.Register(cmd, result => new Status
        {
            State = result.GetValue(state)!,
            Blink = result.GetValue(blink),
            AutoReset = result.GetValue(autoReset),
            Sound = result.GetValue(sound),
            Color = result.GetValue(color),
            Shape = result.GetValue(shape),
            Pane = result.GetValue(pane),
            PaneId = result.GetValue(paneId),
            Target = target.Read(result),
            Client = options.Read(result),
        });
        return cmd;
    }

    /// <summary>The per-session, per-pane restore-command override. Nested under `session`, so it is a
    /// different verb from the top-level `restore clear` in MiscCommands — that one is app-global and
    /// capture-scoped, this one is per-session and override-scoped.</summary>
    internal sealed class Restore : IRequestCommand
    {
        public string? Command { get; init; }
        public bool None { get; init; }
        public bool Clear { get; init; }
        public string? Pane { get; init; }
        public string? PaneId { get; init; }
        public required TargetOptions Target { get; init; }
        public required ClientOptions Client { get; init; }
        public IConnectionOptions Options => Client;

        // exactly one of the three forms; reject neither/multiple at parse time so it's a clean usage
        // error, unit-testable without a socket (the dispatcher enforces the same modes server-side).
        public void Validate()
        {
            if (new[] { Command is not null, None, Clear }.Count(set => set) != 1)
                throw new CliValidationException("provide exactly one of a COMMAND, --none, or --clear");
            ValidatePaneArgument(Pane);
        }

        public ControlRequest MakeRequest()
        {
            // Validate() guarantees the forms are exclusive, so Command is null for none/clear.
            var mode = None ? "none" : Clear ? "clear" : "set";
            return new ControlRequest
            {
                Cmd = WireCommand.SessionRestore,
                Target = Target.Target,
                Args = Client.WithWindow(new ControlArgs
                {
                    Mode = mode, Command = Command, Pane = Pane, PaneId = PaneId,
                }),
            };
        }
    }

    private static System.CommandLine.Command BuildRestore(CommandBindings bindings)
    {
        // the abstract plus the upstream discussion, so `--help` carries the same guidance.
        var cmd = new System.CommandLine.Command("restore",
            "Pin the command a session's pane re-runs on the next launch.\n\n"
            + "session restore \"claude --resume ID\"   pin a shell line for the next launch\n"
            + "session restore --none                 pin to nothing (the pane restores a plain shell)\n"
            + "session restore --clear                drop the override, back to auto-capture\n\n"
            + "The override is written now and consumed on the NEXT launch — it never touches the running "
            + "session. It wins over the pane's captured foreground command, is gated on the "
            + "restore-running-command setting, and reads back on `tree` as restoreCommand (main pane) or "
            + "splitRestoreCommand (split pane). It is STICKY: it fires again on every launch until cleared.\n\n"
            + "COMMAND is shell code, stored verbatim in the window's state file and readable via `tree`, so "
            + "it must not carry secrets.\n\n"
            + "Not to be confused with `agtermctl restore clear`, which is app-global and clears every "
            + "session's CAPTURED foreground command; this one is per-session and clears only the override.");
        var command = new Argument<string?>("command")
        {
            Description = "Shell line to run on the next launch (omit with --none or --clear).",
            Arity = ArgumentArity.ZeroOrOne,
        };
        var none = new Option<bool>("--none")
        {
            Description = "Pin the pane to nothing: it restores a plain shell, suppressing the captured command.",
        };
        var clear = new Option<bool>("--clear")
        {
            Description = "Drop the override so the pane goes back to restoring its captured foreground command.",
        };
        var pane = new Option<string?>("--pane")
        {
            Description = "Which pane to pin: left (main), right (split), or scratch (rejected — the scratch is never restored). Defaults to the left pane.",
        };
        var paneId = new Option<string?>("--pane-id")
        {
            Description = "A surface's stable token (the shell's $AGTERM_PANE_ID) — resolves to the pane's "
                + "CURRENT slot, so a hook in a promoted-then-re-split pane still pins the right one. Unlike "
                + "`session status`, a token that does not resolve is an error unless --pane is also given "
                + "as the fallback.",
        };
        var target = new TargetOptions.Binder();
        var options = new ClientOptions.Binder();
        cmd.Arguments.Add(command);
        cmd.Options.Add(none);
        cmd.Options.Add(clear);
        cmd.Options.Add(pane);
        cmd.Options.Add(paneId);
        target.AddTo(cmd);
        options.AddTo(cmd);
        bindings.Register(cmd, result => new Restore
        {
            Command = result.GetValue(command),
            None = result.GetValue(none),
            Clear = result.GetValue(clear),
            Pane = result.GetValue(pane),
            PaneId = result.GetValue(paneId),
            Target = target.Read(result),
            Client = options.Read(result),
        });
        return cmd;
    }

    /// <summary>A new shell in one live pane, for a line or for the program running there.</summary>
    internal sealed class Restart : IRequestCommand
    {
        public string? Command { get; init; }
        public string? Pane { get; init; }
        public string? PaneId { get; init; }
        public required TargetOptions Target { get; init; }
        public required ClientOptions Client { get; init; }
        public IConnectionOptions Options => Client;

        public void Validate()
        {
            if (Pane is null && string.IsNullOrEmpty(PaneId))
                throw new CliValidationException("provide --pane-id or --pane");
            ValidatePaneArgument(Pane);
        }

        public ControlRequest MakeRequest() => new()
        {
            Cmd = WireCommand.SessionRestart,
            Target = Target.Target,
            Args = Client.WithWindow(new ControlArgs { Command = Command, Pane = Pane, PaneId = PaneId }),
        };
    }

    private static System.CommandLine.Command BuildRestart(CommandBindings bindings)
    {
        var cmd = new System.CommandLine.Command("restart",
            "Replace the shell of one live pane and run a shell line, or the same program again, in the new one.\n\n"
            + "session restart --target ID --pane-id TOKEN --command \"cld brief.md\"\n"
            + "session restart --target ID --pane-id TOKEN\n\n"
            + "Ends the pane's shell and its foreground program, then starts a new shell in the same pane that runs "
            + "COMMAND and stays as an interactive shell afterwards. The pane keeps its place, its stable id and its "
            + "AGTERM_* environment, and starts with an empty screen. A hidden split and a pane in a background "
            + "window are restarted like any other.\n\n"
            + "Without --command the new shell runs the pane's current foreground program again, with the arguments "
            + "`tree` reports as foreground or splitForeground, in the directory that program is running in. That is "
            + "the program as it runs now, not the line that started it: environment assignments, redirections and "
            + "the other parts of a pipeline are not reconstructed. It is refused, with nothing changed, when a shell "
            + "holds the pane, when the program cannot be read, when it is listed in restore-denylist.conf, when its "
            + "directory is unavailable or when the new shell would change one of its arguments. The reply carries the argv as restart.replayedArgv.\n\n"
            + "The reply comes once a new shell exists in the pane, and carries the ended shell's pid and the new "
            + "one's as restart.oldPid and restart.newPid. They are the pane's shells, not the program COMMAND "
            + "starts; read that from `tree`. An error names the step that did not happen.\n\n"
            + $"COMMAND is one shell line of at most {ControlSessionRestartOptions.MaxCommandBytes} bytes.");
        var command = new Option<string?>("--command")
        {
            Description = "Shell line the new shell runs. Omit to run the pane's foreground program again.",
        };
        var pane = new Option<string?>("--pane")
        {
            Description = "Which pane to restart: primary/left/top or split/right/bottom.",
        };
        var paneId = new Option<string?>("--pane-id")
        {
            Description = "The pane's stable token (the shell's $AGTERM_PANE_ID). It resolves to the pane's current "
                + "slot and wins over --pane; a token that does not resolve is an error, with or without --pane.",
        };
        var target = new TargetOptions.Binder();
        var options = new ClientOptions.Binder();
        cmd.Options.Add(command);
        cmd.Options.Add(pane);
        cmd.Options.Add(paneId);
        target.AddTo(cmd);
        options.AddTo(cmd);
        bindings.Register(cmd, result => new Restart
        {
            Command = result.GetValue(command),
            Pane = result.GetValue(pane),
            PaneId = result.GetValue(paneId),
            Target = target.Read(result),
            Client = options.Read(result),
        });
        return cmd;
    }

    // named `FlagCommand` upstream (not `Flag`) so it doesn't shadow ArgumentParser's `@Flag` wrapper
    // within the `Session` namespace; the name is kept 1:1 and the user-facing verb stays `flag`.
    internal sealed class FlagCommand : IRequestCommand
    {
        public string Mode { get; init; } = "toggle";
        public string? Before { get; init; }
        public string? After { get; init; }
        public required TargetOptions Target { get; init; }
        public required ClientOptions Client { get; init; }
        public IConnectionOptions Options => Client;

        public void Validate()
        {
            if (Mode is not ("on" or "off" or "toggle" or "clear" or "move"))
                throw new CliValidationException("mode must be on, off, toggle, clear, or move");
            if (Mode != "move")
            {
                if (Before is not null || After is not null)
                    throw new CliValidationException("--before and --after apply only to move");
            }
            else if ((Before is null) == (After is null))
            {
                throw new CliValidationException("move requires exactly one of --before or --after");
            }
        }

        public ControlRequest MakeRequest() => new()
        {
            Cmd = WireCommand.SessionFlag,
            Target = Target.Target,
            Args = Client.WithWindow(new ControlArgs { Mode = Mode, Before = Before, After = After }),
        };
    }

    private static System.CommandLine.Command BuildFlag(CommandBindings bindings)
    {
        var cmd = new System.CommandLine.Command("flag",
            "Flag a session for the flagged working-set view (on|off|toggle|clear|move).");
        var mode = new Argument<string>("mode")
        {
            Description = "Mode: on, off, toggle (default), clear (unflag all; ignores --target), or move (reorder the flagged target with --before or --after).",
            Arity = ArgumentArity.ZeroOrOne,
            DefaultValueFactory = _ => "toggle",
        };
        var before = new Option<string?>("--before")
        {
            Description = "With move: the flagged session to place the target right before.",
        };
        var after = new Option<string?>("--after")
        {
            Description = "With move: the flagged session to place the target right after.",
        };
        var target = new TargetOptions.Binder();
        var options = new ClientOptions.Binder();
        cmd.Arguments.Add(mode);
        cmd.Options.Add(before);
        cmd.Options.Add(after);
        target.AddTo(cmd);
        options.AddTo(cmd);
        bindings.Register(cmd, result => new FlagCommand
        {
            Mode = result.GetValue(mode) ?? "toggle",
            Before = result.GetValue(before),
            After = result.GetValue(after),
            Target = target.Read(result),
            Client = options.Read(result),
        });
        return cmd;
    }

    /// <summary>What a session is about, shown in the title bar. Nested under `session`; exactly one of
    /// TEXT or --clear.</summary>
    internal sealed class ContextCommand : IRequestCommand
    {
        public string? Text { get; init; }
        public bool Clear { get; init; }
        public required TargetOptions Target { get; init; }
        public required ClientOptions Client { get; init; }
        public IConnectionOptions Options => Client;

        // the text goes to the wire as typed: the dispatcher trims and validates it, so the rules live
        // in one place and a client-side trim cannot hide an edge control character.
        public void Validate()
        {
            if ((Text is not null) == Clear)
                throw new CliValidationException("provide exactly one of a TEXT or --clear");
        }

        public ControlRequest MakeRequest() => new()
        {
            Cmd = WireCommand.SessionContext,
            Target = Target.Target,
            Args = Client.WithWindow(new ControlArgs { Mode = Clear ? "clear" : "set", Text = Text }),
        };
    }

    private static System.CommandLine.Command BuildContext(CommandBindings bindings)
    {
        var cmd = new System.CommandLine.Command("context",
            "Set or clear what a session is about, shown in the title bar.\n\n"
            + "The text says what the session is FOR - a PR, an issue, a task. It persists across a "
            + "relaunch and stays until --clear; nothing expires it.");
        var text = new Argument<string?>("text")
        {
            Description = "The context text (omit with --clear). Trimmed; max 256 UTF-8 bytes; no control "
                + "characters or line breaks.",
            Arity = ArgumentArity.ZeroOrOne,
        };
        var clear = new Option<bool>("--clear")
        {
            Description = "Remove the context.",
        };
        var target = new TargetOptions.Binder();
        var options = new ClientOptions.Binder();
        cmd.Arguments.Add(text);
        cmd.Options.Add(clear);
        target.AddTo(cmd);
        options.AddTo(cmd);
        bindings.Register(cmd, result => new ContextCommand
        {
            Text = result.GetValue(text),
            Clear = result.GetValue(clear),
            Target = target.Read(result),
            Client = options.Read(result),
        });
        return cmd;
    }

    /// <summary>The info line under a session's sidebar row (upstream 80f822bf). Nested under
    /// `session`; exactly one of TEXT or --clear.</summary>
    internal sealed class InfoCommand : IRequestCommand
    {
        public string? Text { get; init; }
        public bool Clear { get; init; }
        public bool Markdown { get; init; }
        public double? HideAfter { get; init; }
        public required TargetOptions Target { get; init; }
        public required ClientOptions Client { get; init; }
        public IConnectionOptions Options => Client;

        // the text goes to the wire as typed: the dispatcher parses it, so the line rules live in one place
        public void Validate()
        {
            if ((Text is not null) == Clear)
                throw new CliValidationException("provide exactly one of a TEXT or --clear");
            if (Clear && (Markdown || HideAfter is not null))
                throw new CliValidationException("--clear takes no --markdown or --hide-after");
            HudCommands.ValidateHideAfter(HideAfter);
        }

        public ControlRequest MakeRequest() => new()
        {
            Cmd = WireCommand.SessionInfo,
            Target = Target.Target,
            Args = Client.WithWindow(new ControlArgs
            {
                Mode = Clear ? "clear" : "set",
                Text = Text,
                Markdown = Markdown ? true : null,
                HideAfter = HideAfter,
            }),
        };
    }

    private static System.CommandLine.Command BuildInfo(CommandBindings bindings)
    {
        var cmd = new System.CommandLine.Command("info",
            "Set or clear the info line drawn under a session's sidebar row.\n\n"
            + "The line shows current activity, such as a status or a count. Each set replaces the whole line: "
            + "omitting --markdown sends plain text and omitting --hide-after cancels an earlier expiry. It is not "
            + "kept across a relaunch. Settings > Interface > Session info picks where it shows: Always (default), "
            + "Flagged (the flagged view only) or Off; that hides it, never clears it.\n"
            + "Markdown example: '**3** agents ^[running](color: \"green\") ^[idle](dim: true)'. Colors: "
            + $"{TintColors.ValidNamesList}; the value must be quoted.");
        var text = new Argument<string?>("text")
        {
            Description = $"The line (omit with --clear); max {SessionInfo.MaxSourceBytes} UTF-8 bytes, one visible line.",
            Arity = ArgumentArity.ZeroOrOne,
        };
        var clear = new Option<bool>("--clear") { Description = "Remove the line." };
        var markdown = new Option<bool>("--markdown")
        {
            Description = "Read TEXT as inline markdown with ^[text](color: \"NAME\") and ^[text](dim: true).",
        };
        var hideAfter = CliOptions.LenientDouble("--hide-after",
            $"Clear the line by itself after SECONDS, 0...{(int)HudSpec.MaxHideAfter}, 0 for never; each set restarts it. "
            + "Use a positive value and refresh activity lines so they expire if the caller stops.");
        var target = new TargetOptions.Binder();
        var options = new ClientOptions.Binder();
        cmd.Arguments.Add(text);
        cmd.Options.Add(clear);
        cmd.Options.Add(markdown);
        cmd.Options.Add(hideAfter);
        target.AddTo(cmd);
        options.AddTo(cmd);
        bindings.Register(cmd, result => new InfoCommand
        {
            Text = result.GetValue(text),
            Clear = result.GetValue(clear),
            Markdown = result.GetValue(markdown),
            HideAfter = result.GetValue(hideAfter),
            Target = target.Read(result),
            Client = options.Read(result),
        });
        return cmd;
    }

    internal sealed class Seen : IRequestCommand
    {
        public required TargetOptions Target { get; init; }
        public required ClientOptions Client { get; init; }
        public IConnectionOptions Options => Client;

        public ControlRequest MakeRequest() => new()
        {
            Cmd = WireCommand.SessionSeen,
            Target = Target.Target,
            Args = Client.WithWindow(),
        };
    }

    private static System.CommandLine.Command BuildSeen(CommandBindings bindings)
    {
        var cmd = new System.CommandLine.Command("seen",
            "Clear a session's unseen-notification badge without changing the selection or focus (idempotent).");
        var target = new TargetOptions.Binder();
        var options = new ClientOptions.Binder();
        target.AddTo(cmd);
        options.AddTo(cmd);
        bindings.Register(cmd, result => new Seen
        {
            Target = target.Read(result),
            Client = options.Read(result),
        });
        return cmd;
    }

    internal sealed class Search : IRequestCommand
    {
        public string? Needle { get; init; }
        public bool Next { get; init; }
        public bool Prev { get; init; }
        public bool Close { get; init; }
        public required TargetOptions Target { get; init; }
        public required ClientOptions Client { get; init; }
        public IConnectionOptions Options => Client;

        // the three navigation flags are mutually exclusive; reject 2+ at parse time so it's a clean
        // usage error, unit-testable without a socket. a needle alongside --close is also rejected: close
        // ignores the needle, so the combo is a usage error rather than a silent no-op.
        public void Validate()
        {
            if (new[] { Next, Prev, Close }.Count(set => set) > 1)
                throw new CliValidationException("--next, --prev, and --close are mutually exclusive");
            if (Close && Needle is not null)
                throw new CliValidationException("--close cannot be combined with a needle");
        }

        public ControlRequest MakeRequest()
        {
            var to = Next ? "next" : Prev ? "prev" : Close ? "close" : null;
            return new ControlRequest
            {
                Cmd = WireCommand.SessionSearch,
                Target = Target.Target,
                Args = Client.WithWindow(new ControlArgs { Text = Needle, To = to }),
            };
        }
    }

    private static System.CommandLine.Command BuildSearch(CommandBindings bindings)
    {
        var cmd = new System.CommandLine.Command("search",
            "Search a session's terminal output (open the bar, set a needle, or step matches).");
        var needle = new Argument<string?>("needle")
        {
            Description = "Needle to search for (omit to just open the bar).",
            Arity = ArgumentArity.ZeroOrOne,
        };
        var next = new Option<bool>("--next")
        {
            Description = "Step to the next match.",
        };
        var prev = new Option<bool>("--prev")
        {
            Description = "Step to the previous match.",
        };
        var close = new Option<bool>("--close")
        {
            Description = "Close the search bar.",
        };
        var target = new TargetOptions.Binder();
        var options = new ClientOptions.Binder();
        cmd.Arguments.Add(needle);
        cmd.Options.Add(next);
        cmd.Options.Add(prev);
        cmd.Options.Add(close);
        target.AddTo(cmd);
        options.AddTo(cmd);
        bindings.Register(cmd, result => new Search
        {
            Needle = result.GetValue(needle),
            Next = result.GetValue(next),
            Prev = result.GetValue(prev),
            Close = result.GetValue(close),
            Target = target.Read(result),
            Client = options.Read(result),
        });
        return cmd;
    }

    // MARK: - session background

    internal static class Background
    {
        /// <summary>Shared input validation against the host-free `WatermarkConfig`, so a bad value is a
        /// clean parse error before any socket round-trip, matching the server's rejection exactly. The
        /// enum checks reject `""` too, so no separate empty-string special-case is needed.</summary>
        internal static void Validate(string? fit = null, string? position = null, double? opacity = null,
                                      string? color = null, string? text = null, string? path = null)
        {
            if (fit is { } f && !WatermarkConfig.IsValidFit(f))
                throw new CliValidationException(
                    "fit must be one of: " + string.Join(", ", WatermarkConfig.ValidFits));
            if (position is { } p && !WatermarkConfig.IsValidPosition(p))
                throw new CliValidationException(
                    "position must be one of: " + string.Join(", ", WatermarkConfig.ValidPositions));
            if (opacity is { } o && !WatermarkConfig.IsValidOpacity(o))
                throw new CliValidationException("opacity must be between 0.0 and 1.0");
            if (color is { } c && !WatermarkConfig.IsValidColorHex(c))
                throw new CliValidationException("color must be a #rrggbb hex value");
            if (text is { } t && !WatermarkConfig.IsValidText(t))
                throw new CliValidationException($"text must be 1–{WatermarkConfig.MaxTextLength} characters");
            if (path is { } pa && !WatermarkConfig.IsValidImagePath(pa))
                throw new CliValidationException("image path must not contain control characters");
        }

        internal sealed class Image : IRequestCommand
        {
            public required string Path { get; init; }
            public double? Opacity { get; init; }
            public string? Fit { get; init; }
            public string? Position { get; init; }
            public bool RepeatImage { get; init; }
            public string? Pane { get; init; }
            public required TargetOptions Target { get; init; }
            public required ClientOptions Client { get; init; }
            public IConnectionOptions Options => Client;

            public void Validate()
            {
                Background.Validate(fit: Fit, position: Position, opacity: Opacity, path: Path);
                ValidatePaneArgument(Pane);
            }

            public ControlRequest MakeRequest() => new()
            {
                Cmd = WireCommand.SessionBackground,
                Target = Target.Target,
                Args = Client.WithWindow(new ControlArgs
                {
                    Mode = "image", Path = Path, Opacity = Opacity,
                    Fit = Fit, Position = Position,
                    Repeats = RepeatImage ? true : null, Pane = Pane,
                }),
            };
        }

        internal sealed class Text : IRequestCommand
        {
            public required string WatermarkText { get; init; }
            public string? Color { get; init; }
            public double? Opacity { get; init; }
            public string? Fit { get; init; }
            public string? Position { get; init; }
            public string? Pane { get; init; }
            public required TargetOptions Target { get; init; }
            public required ClientOptions Client { get; init; }
            public IConnectionOptions Options => Client;

            public void Validate()
            {
                Background.Validate(fit: Fit, position: Position, opacity: Opacity, color: Color,
                                    text: WatermarkText);
                ValidatePaneArgument(Pane);
            }

            public ControlRequest MakeRequest() => new()
            {
                Cmd = WireCommand.SessionBackground,
                Target = Target.Target,
                Args = Client.WithWindow(new ControlArgs
                {
                    Text = WatermarkText, Mode = "text", Color = Color,
                    Opacity = Opacity, Fit = Fit, Position = Position, Pane = Pane,
                }),
            };
        }

        internal sealed class Color : IRequestCommand
        {
            public required string BackgroundColor { get; init; }
            public string? Pane { get; init; }
            public required TargetOptions Target { get; init; }
            public required ClientOptions Client { get; init; }
            public IConnectionOptions Options => Client;

            public void Validate()
            {
                Background.Validate(color: BackgroundColor);
                ValidatePaneArgument(Pane);
            }

            public ControlRequest MakeRequest() => new()
            {
                Cmd = WireCommand.SessionBackground,
                Target = Target.Target,
                Args = Client.WithWindow(new ControlArgs { Mode = "color", Color = BackgroundColor, Pane = Pane }),
            };
        }

        internal sealed class Clear : IRequestCommand
        {
            public string? Pane { get; init; }
            public required TargetOptions Target { get; init; }
            public required ClientOptions Client { get; init; }
            public IConnectionOptions Options => Client;

            public void Validate() => ValidatePaneArgument(Pane);

            public ControlRequest MakeRequest() => new()
            {
                Cmd = WireCommand.SessionBackground,
                Target = Target.Target,
                Args = Client.WithWindow(new ControlArgs { Mode = "clear", Pane = Pane }),
            };
        }
    }

    private static System.CommandLine.Command BuildBackground(CommandBindings bindings)
    {
        var background = new System.CommandLine.Command("background",
            "Set or clear a session's background (image, rasterized text, or solid color).");
        background.Subcommands.Add(BuildBackgroundImage(bindings));
        background.Subcommands.Add(BuildBackgroundText(bindings));
        background.Subcommands.Add(BuildBackgroundColor(bindings));
        background.Subcommands.Add(BuildBackgroundClear(bindings));
        return background;
    }

    private static Option<string?> BackgroundPaneOption() => new("--pane")
    {
        Description = "Set only this pane's override: left, right, or scratch (primary/top and split/bottom are aliases). " +
                      "Omitted sets the session default, which every pane without an override inherits; " +
                      "`clear --pane` returns that pane to the default.",
    };

    private static System.CommandLine.Command BuildBackgroundImage(CommandBindings bindings)
    {
        var cmd = new System.CommandLine.Command("image",
            "Show a PNG or JPEG image behind the terminal (auto-fits the window).");
        var path = new Argument<string>("path")
        {
            Description = "Path to a PNG or JPEG image file.",
        };
        var opacity = new Option<double?>("--opacity")
        {
            Description = "Image opacity 0.0-1.0 (default 1.0).",
        };
        var fit = new Option<string?>("--fit")
        {
            Description = "Fit: contain (default), cover, stretch, or none.",
        };
        var position = new Option<string?>("--position")
        {
            Description = "Position: center (default) or an edge/corner anchor (top-left, bottom-right, …).",
        };
        var repeatImage = new Option<bool>("--repeat")
        {
            Description = "Tile the image to fill blank space.",
        };
        var target = new TargetOptions.Binder();
        var options = new ClientOptions.Binder();
        cmd.Arguments.Add(path);
        cmd.Options.Add(opacity);
        cmd.Options.Add(fit);
        cmd.Options.Add(position);
        cmd.Options.Add(repeatImage);
        var pane = BackgroundPaneOption();
        cmd.Options.Add(pane);
        target.AddTo(cmd);
        options.AddTo(cmd);
        bindings.Register(cmd, result => new Background.Image
        {
            Path = result.GetValue(path)!,
            Opacity = result.GetValue(opacity),
            Fit = result.GetValue(fit),
            Position = result.GetValue(position),
            RepeatImage = result.GetValue(repeatImage),
            Pane = result.GetValue(pane),
            Target = target.Read(result),
            Client = options.Read(result),
        });
        return cmd;
    }

    private static System.CommandLine.Command BuildBackgroundText(CommandBindings bindings)
    {
        var cmd = new System.CommandLine.Command("text",
            "Render TEXT as a watermark behind the terminal (auto-fits the window).");
        var text = new Argument<string>("text")
        {
            Description = "Watermark text.",
        };
        var color = new Option<string?>("--color")
        {
            Description = "Text color as #rrggbb (default: the terminal foreground color).",
        };
        var opacity = new Option<double?>("--opacity")
        {
            Description = "Opacity 0.0-1.0 (default 1.0).",
        };
        var fit = new Option<string?>("--fit")
        {
            Description = "Fit: contain (default), cover, stretch, or none.",
        };
        var position = new Option<string?>("--position")
        {
            Description = "Position: center (default) or an edge/corner anchor (top-left, bottom-right, …).",
        };
        var target = new TargetOptions.Binder();
        var options = new ClientOptions.Binder();
        cmd.Arguments.Add(text);
        cmd.Options.Add(color);
        cmd.Options.Add(opacity);
        cmd.Options.Add(fit);
        cmd.Options.Add(position);
        var pane = BackgroundPaneOption();
        cmd.Options.Add(pane);
        target.AddTo(cmd);
        options.AddTo(cmd);
        bindings.Register(cmd, result => new Background.Text
        {
            WatermarkText = result.GetValue(text)!,
            Color = result.GetValue(color),
            Opacity = result.GetValue(opacity),
            Fit = result.GetValue(fit),
            Position = result.GetValue(position),
            Pane = result.GetValue(pane),
            Target = target.Read(result),
            Client = options.Read(result),
        });
        return cmd;
    }

    private static System.CommandLine.Command BuildBackgroundColor(CommandBindings bindings)
    {
        var cmd = new System.CommandLine.Command("color",
            "Set a solid background color for the terminal (honors the Settings window translucency).");
        var color = new Argument<string>("color")
        {
            Description = "Background color as #rrggbb.",
        };
        var target = new TargetOptions.Binder();
        var options = new ClientOptions.Binder();
        cmd.Arguments.Add(color);
        var pane = BackgroundPaneOption();
        cmd.Options.Add(pane);
        target.AddTo(cmd);
        options.AddTo(cmd);
        bindings.Register(cmd, result => new Background.Color
        {
            BackgroundColor = result.GetValue(color)!,
            Pane = result.GetValue(pane),
            Target = target.Read(result),
            Client = options.Read(result),
        });
        return cmd;
    }

    private static System.CommandLine.Command BuildBackgroundClear(CommandBindings bindings)
    {
        var cmd = new System.CommandLine.Command("clear",
            "Remove the session's background (watermark or solid color).");
        var pane = BackgroundPaneOption();
        cmd.Options.Add(pane);
        var target = new TargetOptions.Binder();
        var options = new ClientOptions.Binder();
        target.AddTo(cmd);
        options.AddTo(cmd);
        bindings.Register(cmd, result => new Background.Clear
        {
            Pane = result.GetValue(pane),
            Target = target.Read(result),
            Client = options.Read(result),
        });
        return cmd;
    }

    // MARK: - session overlay

    internal static class Overlay
    {
        internal sealed class Open : IRequestCommand
        {
            public string? Command { get; init; }
            public string? Html { get; init; }
            public string? Url { get; init; }
            public string? Image { get; init; }
            public string? Markdown { get; init; }
            public bool Navigation { get; init; }
            public bool Javascript { get; init; }
            public bool Chromeless { get; init; }
            public bool Persistent { get; init; }
            public bool Browse { get; init; }
            public string? Cwd { get; init; }
            public bool Wait { get; init; }
            public bool Block { get; init; }
            public bool Companion { get; init; }
            public bool Follow { get; init; }
            public int? SizePercent { get; init; }
            public int? Width { get; init; }
            public int? Height { get; init; }
            public string? BackgroundColor { get; init; }
            public string? Pane { get; init; }
            public required TargetOptions Target { get; init; }
            public required ClientOptions Client { get; init; }
            public IConnectionOptions Options => Client;

            // reject the mutually-exclusive combo + a malformed color at parse time (before any connection),
            // so it's a clean usage error and is unit-testable without a socket.
            public void Validate()
            {
                if (Companion && Html is null && Url is null)
                    throw new CliValidationException("--companion requires --html or --url");
                if (Companion && (Pane is not null || SizePercent is not null || Width is not null || Height is not null))
                    throw new CliValidationException("--companion is full size: it takes no --pane, --size-percent, --width or --height");
                if (Block && Wait)
                    throw new CliValidationException("--block cannot be combined with --wait");
                if (new[] { Command, Html, Url, Image, Markdown }.Count(value => value is not null) != 1)
                    throw new CliValidationException("provide exactly one of COMMAND, --html, --url, --image or --markdown");
                if (Image is not null && (Block || Wait || Navigation || Javascript || Chromeless || Persistent || Browse || Cwd is not null))
                    throw new CliValidationException("--image takes no --companion, --block, --wait, --navigation, --js, --chromeless, --persistent, --browse or --cwd");
                if (Markdown is not null && (Block || Wait || Navigation || Javascript || Chromeless || Persistent || Browse || Cwd is not null))
                    throw new CliValidationException("--markdown takes no --companion, --block, --wait, --navigation, --js, --chromeless, --persistent, --browse or --cwd");
                if (Command is null && (Wait || (Url is not null && Block)))
                    throw new CliValidationException("a page takes no --wait, and a --url page no --block");
                if (Navigation && Command is not null)
                    throw new CliValidationException("--navigation requires --html or --url");
                if (Javascript && Command is not null)
                    throw new CliValidationException("--js requires --html or --url");
                if (Chromeless && Command is not null)
                    throw new CliValidationException("--chromeless requires --html or a loopback --url");
                if (Chromeless && Navigation)
                    throw new CliValidationException("--chromeless cannot be combined with --navigation");
                if (Chromeless && Browse)
                    throw new CliValidationException("--chromeless cannot be combined with --browse");
                // a malformed address is the server's to refuse
                if (Chromeless && Url is not null && HtmlSource.WebUrl(Url) is not null && !HtmlSource.IsLoopback(Url))
                    throw new CliValidationException("--chromeless with --url requires a loopback host: 127.0.0.1, ::1 or localhost");
                if (Persistent && Url is null)
                    throw new CliValidationException("--persistent requires --url");
                if (Browse && Url is null)
                    throw new CliValidationException("--browse requires --url");
                if (Url is not null && Cwd is not null)
                    throw new CliValidationException("--cwd cannot be combined with --url");
                if (BackgroundColor is { } backgroundColor && !WatermarkConfig.IsValidColorHex(backgroundColor))
                    throw new CliValidationException("background-color must be a #rrggbb hex value");
                ValidateOverlayPane(Pane);
                if (Pane is not null && SizePercent is not null)
                    throw new CliValidationException("--pane cannot be combined with --size-percent (pane overlays are always full)");
                if (Pane is not null && (Width is not null || Height is not null))
                    throw new CliValidationException("--pane cannot be combined with --width/--height (pane overlays are always full)");
                ValidateSizePercent(SizePercent);
                ValidatePoints(Width, Height);
                if ((Width is not null || Height is not null) && SizePercent is null)
                    throw new CliValidationException("--width/--height need --size-percent");
            }

            // the app never learns the caller's directory, so a page and its grant go absolute here
            public ControlRequest MakeRequest() => new()
            {
                Cmd = Companion ? WireCommand.SessionCompanionPage : WireCommand.SessionOverlayOpen,
                Target = Target.Target,
                Args = Client.WithWindow(new ControlArgs
                {
                    Cwd = Html is null || Cwd is null ? Cwd : Path.GetFullPath(Cwd),
                    Command = Command, Wait = Wait ? true : null,
                    SizePercent = SizePercent, Follow = Follow ? true : null,
                    Pane = Pane, Width = Width, Height = Height,
                    Color = BackgroundColor,
                    Html = Html is null ? null : Path.GetFullPath(Html),
                    Navigation = Navigation ? true : null,
                    Url = Url,
                    Javascript = Javascript ? true : null,
                    Chromeless = Chromeless ? true : null,
                    Persistent = Persistent ? true : null,
                    Browse = Browse ? true : null,
                    Image = Image is null ? null : Path.GetFullPath(Image),
                    MarkdownFile = Markdown is null ? null : Path.GetFullPath(Markdown),
                }),
            };

            public int Execute(CliEnvironment env)
            {
                if (Companion && !Block) return CompanionRequest.Run(env, Options, MakeRequest());
                if (!Block) return this.DefaultRun(env);
                if (Html is not null) return HtmlPageRunner.Block(env, Options, MakeRequest());
                var pipeName = Options.PipeName(env.GetEnv);
                // open via the same `MakeRequest()` the non-block path uses (DRY): in block mode `Validate()`
                // guarantees `!Wait`, so its `wait` is null — identical to opening non-wait, and the floating
                // `--size-percent` is carried through the single source instead of a duplicated ControlArgs.
                var opened = env.Send(pipeName, MakeRequest());
                if (!opened.Response.Ok || opened.Response.Result?.Id is not { } id)
                {
                    ClientOutput.PrintResponse(env, opened, Options.Json);
                    return 1;
                }
                // poll session.overlay.result until the program exits
                while (true)
                {
                    var reply = env.Send(pipeName, ResultRequest(id));
                    var res = reply.Response;
                    if (res.Ok)
                    {
                        if (Options.Json) ClientOutput.PrintResponse(env, reply, json: true);
                        // a successful result must carry the status; its absence is a protocol violation, not success.
                        if (res.Result?.ExitCode is not { } code)
                        {
                            env.Error.WriteLine("error: result missing exit code");
                            return 1;
                        }
                        return code;
                    }
                    if (res.Error == OverlayResultError.StillRunning)
                    {
                        env.Sleep(TimeSpan.FromSeconds(0.1));
                        continue;
                    }
                    ClientOutput.PrintResponse(env, reply, Options.Json);
                    return 1;
                }
            }

            /// <summary>The --block poll request. Polling a pane overlay without its pane would read the
            /// session-wide slot and block forever. No window scope: the returned id is globally unique and
            /// resolves cross-window, so a frontmost-window change during the run cannot make the poll miss
            /// the session.</summary>
            internal ControlRequest ResultRequest(string id) => new()
            {
                Cmd = WireCommand.SessionOverlayResult,
                Target = id,
                Args = Pane is null ? null : new ControlArgs { Pane = Pane },
            };
        }

        internal sealed class Close : IRequestCommand
        {
            public string? Pane { get; init; }
            public required TargetOptions Target { get; init; }
            public required ClientOptions Client { get; init; }
            public IConnectionOptions Options => Client;

            public void Validate() => ValidateOverlayPane(Pane);

            public ControlRequest MakeRequest() => new()
            {
                Cmd = WireCommand.SessionOverlayClose,
                Target = Target.Target,
                Args = Client.WithWindow(Pane is null ? null : new ControlArgs { Pane = Pane }),
            };
        }

        internal sealed class Resize : IRequestCommand
        {
            public int? SizePercent { get; init; }
            public int? Width { get; init; }
            public int? Height { get; init; }
            public bool Full { get; init; }
            public required TargetOptions Target { get; init; }
            public required ClientOptions Client { get; init; }
            public IConnectionOptions Options => Client;

            // the dispatcher re-checks the same rules; here they are a clean usage error before any connection
            public void Validate()
            {
                var points = Width is not null || Height is not null;
                if (Full && SizePercent is not null)
                    throw new CliValidationException("--full cannot be combined with --size-percent");
                if (Full && points)
                    throw new CliValidationException("--full cannot be combined with --width/--height");
                if (!Full && SizePercent is null && !points)
                    throw new CliValidationException("provide --size-percent PERCENT, --width/--height POINTS or --full");
                ValidateSizePercent(SizePercent);
                ValidatePoints(Width, Height);
            }

            public ControlRequest MakeRequest() => new()
            {
                Cmd = WireCommand.SessionOverlayResize,
                Target = Target.Target,
                Args = Client.WithWindow(new ControlArgs
                {
                    SizePercent = SizePercent, Full = Full ? true : null, Width = Width, Height = Height,
                }),
            };
        }

        private static void ValidatePoints(int? width, int? height)
        {
            if (width is <= 0 || height is <= 0)
                throw new CliValidationException("--width/--height must be positive");
        }

        // a page read prints its outcome and exits like pick; a program read keeps the plain request output
        internal sealed class Result : IRequestCommand
        {
            public string? Page { get; init; }
            public string? Pane { get; init; }
            public required TargetOptions Target { get; init; }
            public required ClientOptions Client { get; init; }
            public IConnectionOptions Options => Client;

            public void Validate()
            {
                ValidateOverlayPane(Pane);
                if (Page is not null && Pane is not null)
                    throw new CliValidationException("--page cannot be combined with --pane");
            }

            public ControlRequest MakeRequest() => Page is not null
                ? new ControlRequest { Cmd = WireCommand.SessionOverlayResult, Args = new ControlArgs { Page = Page } }
                : new ControlRequest
                {
                    Cmd = WireCommand.SessionOverlayResult,
                    Target = Target.Target,
                    Args = Client.WithWindow(Pane is null ? null : new ControlArgs { Pane = Pane }),
                };

            public int Execute(CliEnvironment env) =>
                Page is null ? this.DefaultRun(env) : HtmlPageRunner.Read(env, Options, Page);
        }

        internal sealed class Submit : IRequestCommand
        {
            public required string Value { get; init; }
            public string? Pane { get; init; }
            public required TargetOptions Target { get; init; }
            public required ClientOptions Client { get; init; }
            public IConnectionOptions Options => Client;

            public void Validate() => ValidateOverlayPane(Pane);

            public ControlRequest MakeRequest() => new()
            {
                Cmd = WireCommand.SessionOverlaySubmit,
                Target = Target.Target,
                Args = Client.WithWindow(new ControlArgs { Pane = Pane, Value = Value }),
            };
        }

        /// <summary>session overlay hide, show and toggle: one request shape, three commands.</summary>
        internal sealed class Visibility : IRequestCommand
        {
            public required WireCommand Cmd { get; init; }
            public string? Pane { get; init; }
            public required TargetOptions Target { get; init; }
            public required ClientOptions Client { get; init; }
            public IConnectionOptions Options => Client;

            public void Validate() => ValidateOverlayPane(Pane);

            public ControlRequest MakeRequest() => new()
            {
                Cmd = Cmd,
                Target = Target.Target,
                Args = Client.WithWindow(Pane is null ? null : new ControlArgs { Pane = Pane }),
            };
        }

        internal sealed class Reload : IRequestCommand
        {
            public bool Current { get; init; }
            public string? Pane { get; init; }
            public required TargetOptions Target { get; init; }
            public required ClientOptions Client { get; init; }
            public IConnectionOptions Options => Client;

            public void Validate() => ValidateOverlayPane(Pane);

            public ControlRequest MakeRequest() => new()
            {
                Cmd = WireCommand.SessionOverlayReload,
                Target = Target.Target,
                Args = Client.WithWindow(Pane is null && !Current
                    ? null
                    : new ControlArgs { Pane = Pane, Current = Current ? true : null }),
            };
        }

        internal sealed class Navigate : IRequestCommand
        {
            public required string Step { get; init; }
            public string? Pane { get; init; }
            public required TargetOptions Target { get; init; }
            public required ClientOptions Client { get; init; }
            public IConnectionOptions Options => Client;

            public void Validate()
            {
                if (HtmlNavigations.Parse(Step) is null)
                    throw new CliValidationException("step must be back, forward, browser, or finder");
                ValidateOverlayPane(Pane);
            }

            public ControlRequest MakeRequest() => new()
            {
                Cmd = WireCommand.SessionOverlayNavigate,
                Target = Target.Target,
                Args = Client.WithWindow(new ControlArgs { Pane = Pane, To = Step }),
            };
        }

        internal sealed class Copy : IRequestCommand
        {
            public string? Pane { get; init; }
            public required TargetOptions Target { get; init; }
            public required ClientOptions Client { get; init; }
            public IConnectionOptions Options => Client;

            public void Validate() => ValidateOverlayPane(Pane);

            public ControlRequest MakeRequest() => new()
            {
                Cmd = WireCommand.SessionOverlayCopy,
                Target = Target.Target,
                Args = Client.WithWindow(Pane is null ? null : new ControlArgs { Pane = Pane }),
            };
        }

        internal sealed class Text : IRequestCommand
        {
            public bool All { get; init; }
            public int? Lines { get; init; }
            public string? Pane { get; init; }
            public required TargetOptions Target { get; init; }
            public required ClientOptions Client { get; init; }
            public IConnectionOptions Options => Client;

            // same order as the dispatcher, so the CLI and the pipe reject the same call the same way
            public void Validate()
            {
                if (All && Lines is not null)
                    throw new CliValidationException("use either --all or --lines, not both");
                if (Lines is { } lines && lines <= 0)
                    throw new CliValidationException("--lines must be greater than 0");
                ValidateOverlayPane(Pane);
            }

            public ControlRequest MakeRequest() => new()
            {
                Cmd = WireCommand.SessionOverlayText,
                Target = Target.Target,
                Args = Client.WithWindow(new ControlArgs { Pane = Pane, All = All ? true : null, Lines = Lines }),
            };
        }
    }

    private const string OverlayPaneReadHelp =
        "Read that split pane's overlay (primary/left/top or split/right/bottom); omit for the session-wide overlay.";

    private static System.CommandLine.Command BuildOverlayCopy(CommandBindings bindings)
    {
        var cmd = new System.CommandLine.Command("copy",
            "Print the selection made INSIDE the overlay (session copy reads the pane underneath).");
        var pane = new Option<string?>("--pane") { Description = OverlayPaneReadHelp };
        var target = new TargetOptions.Binder();
        var options = new ClientOptions.Binder();
        cmd.Options.Add(pane);
        target.AddTo(cmd);
        options.AddTo(cmd);
        bindings.Register(cmd, result => new Overlay.Copy
        {
            Pane = result.GetValue(pane),
            Target = target.Read(result),
            Client = options.Read(result),
        });
        return cmd;
    }

    private static System.CommandLine.Command BuildOverlayText(CommandBindings bindings)
    {
        var cmd = new System.CommandLine.Command("text",
            "Print the overlay's terminal buffer as plain text (a TUI's drawn screen, wrapped as rendered).");
        var all = new Option<bool>("--all")
        {
            Description = "Read the full screen + scrollback instead of just the visible screen.",
        };
        var lines = new Option<int?>("--lines")
        {
            Description = "Keep only the last N lines of the full buffer.",
        };
        var pane = new Option<string?>("--pane") { Description = OverlayPaneReadHelp };
        var target = new TargetOptions.Binder();
        var options = new ClientOptions.Binder();
        cmd.Options.Add(all);
        cmd.Options.Add(lines);
        cmd.Options.Add(pane);
        target.AddTo(cmd);
        options.AddTo(cmd);
        bindings.Register(cmd, result => new Overlay.Text
        {
            All = result.GetValue(all),
            Lines = result.GetValue(lines),
            Pane = result.GetValue(pane),
            Target = target.Read(result),
            Client = options.Read(result),
        });
        return cmd;
    }

    private const string OverlayVisibilityScope =
        "Without --pane this acts on every overlay of the session: the session-wide one and both pane overlays.";

    private static System.CommandLine.Command BuildOverlay(CommandBindings bindings)
    {
        var overlay = new System.CommandLine.Command("overlay",
            "Open, read, resize, or close an ephemeral overlay terminal on a session.");
        overlay.Subcommands.Add(BuildOverlayOpen(bindings));
        overlay.Subcommands.Add(BuildOverlayClose(bindings));
        overlay.Subcommands.Add(BuildOverlayVisibility(bindings, "hide", WireCommand.SessionOverlayHide,
            "Hide the session's overlays without closing them.\n\n"
            + "A hidden overlay keeps running and stays in `tree` (hiddenOverlays); the terminal under it takes input. "
            + OverlayVisibilityScope));
        overlay.Subcommands.Add(BuildOverlayVisibility(bindings, "show", WireCommand.SessionOverlayShow,
            "Show the session's hidden overlays again.\n\n" + OverlayVisibilityScope));
        overlay.Subcommands.Add(BuildOverlayVisibility(bindings, "toggle", WireCommand.SessionOverlayToggle,
            "Hide the session's overlays if any is shown, otherwise show them all.\n\n"
            + "Prints the state left behind, hidden or shown. " + OverlayVisibilityScope));
        overlay.Subcommands.Add(BuildOverlayResize(bindings));
        overlay.Subcommands.Add(BuildOverlayReload(bindings));
        overlay.Subcommands.Add(BuildOverlayNavigate(bindings));
        overlay.Subcommands.Add(BuildOverlayResult(bindings));
        overlay.Subcommands.Add(BuildOverlaySubmit(bindings));
        overlay.Subcommands.Add(BuildOverlayCopy(bindings));
        overlay.Subcommands.Add(BuildOverlayText(bindings));
        return overlay;
    }

    private static System.CommandLine.Command BuildOverlayReload(CommandBindings bindings)
    {
        var cmd = new System.CommandLine.Command("reload",
            "Reload an HTML overlay: the file or URL it was opened with, or with --current the page shown now.");
        var current = new Option<bool>("--current")
        {
            Description = "Reload the page the overlay shows now instead of the original file or URL.",
        };
        var pane = new Option<string?>("--pane")
        {
            Description = "Reload that split pane's page (primary/left/top or split/right/bottom); omit for the session-wide overlay.",
        };
        var target = new TargetOptions.Binder();
        var options = new ClientOptions.Binder();
        cmd.Options.Add(current);
        cmd.Options.Add(pane);
        target.AddTo(cmd);
        options.AddTo(cmd);
        bindings.Register(cmd, result => new Overlay.Reload
        {
            Current = result.GetValue(current),
            Pane = result.GetValue(pane),
            Target = target.Read(result),
            Client = options.Read(result),
        });
        return cmd;
    }

    private static System.CommandLine.Command BuildOverlayNavigate(CommandBindings bindings)
    {
        var cmd = new System.CommandLine.Command("navigate",
            "Step an HTML overlay's history, open it in the browser, or reveal its current file in Explorer.");
        var step = new Argument<string>("step")
        {
            Description = "back, forward, browser, or finder (file pages only; reveals the file in Explorer).",
        };
        var pane = new Option<string?>("--pane")
        {
            Description = "Navigate that split pane's page (primary/left/top or split/right/bottom); omit for the session-wide overlay.",
        };
        var target = new TargetOptions.Binder();
        var options = new ClientOptions.Binder();
        cmd.Arguments.Add(step);
        cmd.Options.Add(pane);
        target.AddTo(cmd);
        options.AddTo(cmd);
        bindings.Register(cmd, result => new Overlay.Navigate
        {
            Step = result.GetValue(step)!,
            Pane = result.GetValue(pane),
            Target = target.Read(result),
            Client = options.Read(result),
        });
        return cmd;
    }

    private static System.CommandLine.Command BuildOverlayVisibility(
        CommandBindings bindings, string name, WireCommand wire, string description)
    {
        var cmd = new System.CommandLine.Command(name, description);
        var pane = new Option<string?>("--pane")
        {
            Description = "Only that split pane's overlay (primary/left/top or split/right/bottom).",
        };
        var target = new TargetOptions.Binder();
        var options = new ClientOptions.Binder();
        cmd.Options.Add(pane);
        target.AddTo(cmd);
        options.AddTo(cmd);
        bindings.Register(cmd, result => new Overlay.Visibility
        {
            Cmd = wire,
            Pane = result.GetValue(pane),
            Target = target.Read(result),
            Client = options.Read(result),
        });
        return cmd;
    }

    private static System.CommandLine.Command BuildOverlayOpen(CommandBindings bindings)
    {
        var cmd = new System.CommandLine.Command("open",
            "Open an overlay running COMMAND (it closes when COMMAND exits), or showing a page with --html, --url, --image or --markdown.");
        var command = new Argument<string?>("command")
        {
            Description = "Program to run in the overlay (e.g. revdiff); omit with --html, --url, --image or --markdown.",
            Arity = ArgumentArity.ZeroOrOne,
        };
        var html = new Option<string?>("--html")
        {
            Description = "Show this local HTML file instead of running COMMAND.",
        };
        var url = new Option<string?>("--url")
        {
            Description = "Show this http or https URL instead of running COMMAND; links to its own origin load in place. "
                + "localhost means the PC running agterm.",
        };
        var image = new Option<string?>("--image")
        {
            Description = "Show this png, jpg, gif or webp picture instead of running COMMAND. Without --size-percent the panel "
                + "fits the picture, up to 80% of the session; a larger picture is scaled down.",
        };
        var markdown = new Option<string?>("--markdown")
        {
            Description = "Show this .md or .markdown file rendered with the terminal theme instead of running COMMAND; pictures "
                + "in its own folder are shown, and a web link opens in the browser after a confirmation.",
        };
        var navigation = new Option<bool>("--navigation")
        {
            Description = "With --html or --url, add back, forward, reload and open in browser buttons, and Show in Explorer for a file.",
        };
        var javascript = new Option<bool>("--js")
        {
            Description = "With --html or --url, let the page run its own JavaScript (off by default).",
        };
        var chromeless = new Option<bool>("--chromeless")
        {
            Description = "With --html, or --url on 127.0.0.1, ::1 or localhost, show the page without agterm's strip naming it; "
                + "Alt+W or session overlay close closes it.",
        };
        var persistent = new Option<bool>("--persistent")
        {
            Description = "With --url, keep cookies and site data in the saved browser store shared by all persistent pages, "
                + "so a login can outlive the overlay and an app restart; without it each page has its own in-memory store. "
                + "`browser clear` empties it.",
        };
        var browse = new Option<bool>("--browse")
        {
            Description = "With --url, let the page leave its first site: links, redirects and scripts may take it to any http "
                + "or https address, and the strip names the site shown. Without it the page stays on the site it opened.",
        };
        var cwd = new Option<string?>("--cwd")
        {
            Description = "Working directory (default: the session's current directory). With --html, grants read access "
                + "inside this directory; relative links resolve beside FILE. Without --cwd, the page has no file access.",
        };
        var wait = new Option<bool>("--wait")
        {
            Description = "Keep the overlay open after COMMAND exits (press any key to close).",
        };
        var block = new Option<bool>("--block")
        {
            Description = "Block until COMMAND exits and exit with its status (the program renders normally; capture its output via the "
                + "program's own output file). With --html, wait for the page to submit or close, print its outcome JSON, and "
                + "exit 0 when submitted, 2 when dismissed, 1 on error.",
        };
        var companion = new Option<bool>("--companion")
        {
            Description = "Open the --html/--url page as a page companion under the target session: a sidebar row of its own, "
                + "full size, that closes with its page. Refuses --pane, --size-percent, --width and --height.",
        };
        var follow = new Option<bool>("--follow")
        {
            Description = "Select (switch to) the target session after opening the overlay (default: open without switching).",
        };
        var sizePercent = new Option<int?>("--size-percent")
        {
            Description = "Render a floating, framed panel at PERCENT (1-100) of the pane instead of full-size.",
        };
        var width = OverlayWidthOption();
        var height = OverlayHeightOption();
        var backgroundColor = new Option<string?>("--background-color")
        {
            Description = "Solid background color (#rrggbb) for the overlay pane, independent of the session's own.",
        };
        var pane = new Option<string?>("--pane")
        {
            Description = "Scope the overlay to ONE split pane (primary/left/top or split/right/bottom), leaving the sibling pane "
                + "live and visible; omit for the session-wide overlay. A pane overlay is always full-pane, so this cannot be "
                + "combined with --size-percent.",
        };
        var target = new TargetOptions.Binder();
        var options = new ClientOptions.Binder();
        cmd.Arguments.Add(command);
        cmd.Options.Add(html);
        cmd.Options.Add(url);
        cmd.Options.Add(image);
        cmd.Options.Add(markdown);
        cmd.Options.Add(navigation);
        cmd.Options.Add(javascript);
        cmd.Options.Add(chromeless);
        cmd.Options.Add(persistent);
        cmd.Options.Add(browse);
        cmd.Options.Add(cwd);
        cmd.Options.Add(wait);
        cmd.Options.Add(block);
        cmd.Options.Add(companion);
        cmd.Options.Add(follow);
        cmd.Options.Add(sizePercent);
        cmd.Options.Add(width);
        cmd.Options.Add(height);
        cmd.Options.Add(backgroundColor);
        cmd.Options.Add(pane);
        target.AddTo(cmd);
        options.AddTo(cmd);
        bindings.Register(cmd, result => new Overlay.Open
        {
            Command = result.GetValue(command),
            Html = result.GetValue(html),
            Url = result.GetValue(url),
            Image = result.GetValue(image),
            Markdown = result.GetValue(markdown),
            Navigation = result.GetValue(navigation),
            Javascript = result.GetValue(javascript),
            Chromeless = result.GetValue(chromeless),
            Persistent = result.GetValue(persistent),
            Browse = result.GetValue(browse),
            Cwd = result.GetValue(cwd),
            Wait = result.GetValue(wait),
            Block = result.GetValue(block),
            Companion = result.GetValue(companion),
            Follow = result.GetValue(follow),
            SizePercent = result.GetValue(sizePercent),
            Width = result.GetValue(width),
            Height = result.GetValue(height),
            BackgroundColor = result.GetValue(backgroundColor),
            Pane = result.GetValue(pane),
            Target = target.Read(result),
            Client = options.Read(result),
        });
        return cmd;
    }

    private static Option<int?> OverlayWidthOption() => new("--width")
    {
        Description = "Panel content width in points, in place of --size-percent's width (at most 80% of the session).",
    };

    private static Option<int?> OverlayHeightOption() => new("--height")
    {
        Description = "Panel content height in points, in place of --size-percent's height (at most 80% of the session); a page's title strip is added on top.",
    };

    private static System.CommandLine.Command BuildOverlayClose(CommandBindings bindings)
    {
        var cmd = new System.CommandLine.Command("close", "Close the overlay terminal (destroys it).");
        var pane = new Option<string?>("--pane")
        {
            Description = "Close that split pane's overlay (primary/left/top or split/right/bottom); omit for the session-wide overlay.",
        };
        var target = new TargetOptions.Binder();
        var options = new ClientOptions.Binder();
        cmd.Options.Add(pane);
        target.AddTo(cmd);
        options.AddTo(cmd);
        bindings.Register(cmd, result => new Overlay.Close
        {
            Pane = result.GetValue(pane),
            Target = target.Read(result),
            Client = options.Read(result),
        });
        return cmd;
    }

    private static System.CommandLine.Command BuildOverlayResize(CommandBindings bindings)
    {
        // the abstract plus the upstream discussion, so `--help` carries the same guidance.
        var cmd = new System.CommandLine.Command("resize",
            "Resize an open overlay: floating at a percent or in points, or back to full-pane.\n\n"
            + "--size-percent re-sizes from that percent, keeping only the --width/--height given with it. "
            + "--width/--height alone change those axes of an overlay that is already floating.");
        var sizePercent = new Option<int?>("--size-percent")
        {
            Description = "Resize to a floating, framed panel at PERCENT (1-100) of the pane.",
        };
        var width = OverlayWidthOption();
        var height = OverlayHeightOption();
        var full = new Option<bool>("--full")
        {
            Description = "Resize to full-pane (translucent, hides the session).",
        };
        var target = new TargetOptions.Binder();
        var options = new ClientOptions.Binder();
        cmd.Options.Add(sizePercent);
        cmd.Options.Add(width);
        cmd.Options.Add(height);
        cmd.Options.Add(full);
        target.AddTo(cmd);
        options.AddTo(cmd);
        bindings.Register(cmd, result => new Overlay.Resize
        {
            SizePercent = result.GetValue(sizePercent),
            Width = result.GetValue(width),
            Height = result.GetValue(height),
            Full = result.GetValue(full),
            Target = target.Read(result),
            Client = options.Read(result),
        });
        return cmd;
    }

    private static System.CommandLine.Command BuildOverlayResult(CommandBindings bindings)
    {
        var cmd = new System.CommandLine.Command("result",
            "Print the overlay program's exit status, or with --page an HTML page's outcome.");
        var pane = new Option<string?>("--pane")
        {
            Description = "Read that split pane's overlay status (primary/left/top or split/right/bottom); omit for the session-wide overlay.",
        };
        var page = new Option<string?>("--page")
        {
            Description = "Read the outcome of the HTML page with this id, as a --block open prints it.",
        };
        var target = new TargetOptions.Binder();
        var options = new ClientOptions.Binder();
        cmd.Options.Add(pane);
        cmd.Options.Add(page);
        target.AddTo(cmd);
        options.AddTo(cmd);
        bindings.Register(cmd, result => new Overlay.Result
        {
            Page = result.GetValue(page),
            Pane = result.GetValue(pane),
            Target = target.Read(result),
            Client = options.Read(result),
        });
        return cmd;
    }

    private static System.CommandLine.Command BuildOverlaySubmit(CommandBindings bindings)
    {
        var cmd = new System.CommandLine.Command("submit",
            "Answer an HTML overlay with a value and close it, as its page would; a waiting --block prints the value.");
        var value = new Option<string>("--value")
        {
            Description = "The answer handed back to the caller; empty is a real answer.",
            Required = true,
        };
        var pane = new Option<string?>("--pane")
        {
            Description = "Answer that split pane's page (primary/left/top or split/right/bottom); omit for the session-wide overlay.",
        };
        var target = new TargetOptions.Binder();
        var options = new ClientOptions.Binder();
        cmd.Options.Add(value);
        cmd.Options.Add(pane);
        target.AddTo(cmd);
        options.AddTo(cmd);
        bindings.Register(cmd, result => new Overlay.Submit
        {
            Value = result.GetValue(value)!,
            Pane = result.GetValue(pane),
            Target = target.Read(result),
            Client = options.Read(result),
        });
        return cmd;
    }
}
