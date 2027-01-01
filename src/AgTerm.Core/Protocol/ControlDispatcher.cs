using System.Globalization;
using System.Text;
using AgTerm.Core.Model;

namespace AgTerm.Core.Protocol;

/// <summary>
/// Routes control commands through a host-provided action seam. The dispatcher owns command parsing
/// and response shape; host actions keep target resolution, window state, and terminal-surface side
/// effects. The 1:1 port of the Swift ControlDispatcher.
/// </summary>
public sealed partial class ControlDispatcher
{
    private readonly IControlActions _actions;
    private readonly MessageDispatcher _messages;

    public ControlDispatcher(IControlActions actions, MessageBus? bus = null)
    {
        _actions = actions;
        _messages = new MessageDispatcher(actions, bus);
    }

    public async Task<ControlResponse?> Dispatch(ControlRequest request)
    {
        switch (request.Cmd)
        {
            case Command.Tree:
                return _actions.ControlTree(request.Args?.Window);
            case Command.EventsRead:
                return DispatchEventsRead(request);
            case Command.SessionCloseChecked:
                return DispatchCheckedClose(request);
            case Command.SessionNew or Command.SessionDuplicate or Command.SessionSelect
                or Command.SessionGo or Command.SessionClose or Command.SessionRename
                or Command.SessionReveal or Command.SessionMove or Command.SessionFlag
                or Command.SessionSeen or Command.SessionStatus or Command.SessionRestore
                or Command.SessionRestart
                or Command.SessionContext or Command.SessionInfo:
                return DispatchSessionCommand(request);
            case Command.SessionTint or Command.WorkspaceTint:
                return DispatchTint(request);
            case Command.SessionCompanionNew or Command.SessionCompanionPage or Command.SessionCompanionDuplicate
                or Command.SessionCollapse or Command.SessionExpand:
                return DispatchCompanionCommand(request);
            case Command.SessionSplit or Command.SessionSplitClose or Command.SessionSwap or Command.SessionScratch or Command.SessionFocus
                or Command.SessionResize or Command.SurfaceZoom or Command.SurfaceCursor or Command.SessionType
                or Command.SessionCopy or Command.SessionPaste or Command.SessionSelectAll
                or Command.SessionSearch or Command.SessionOverlayOpen or Command.SessionOverlayClose
                or Command.SessionOverlayResize or Command.SessionOverlayResult or Command.SessionOverlayCopy
                or Command.SessionOverlayText or Command.SessionOverlaySubmit
                or Command.SessionOverlayHide or Command.SessionOverlayShow or Command.SessionOverlayToggle
                or Command.SessionOverlayReload or Command.SessionOverlayNavigate
                or Command.SessionBackground or Command.SessionText:
                return await DispatchSessionSurfaceCommand(request);
            case Command.WorkspaceNew or Command.WorkspaceSelect or Command.WorkspaceRename
                or Command.WorkspaceDelete or Command.WorkspaceMove or Command.WorkspaceFocus or Command.WorkspaceFilter
                or Command.WorkspaceCollapse or Command.WorkspaceExpand or Command.WorkspaceTheme or Command.WorkspaceIcon
                or Command.WorkspaceGo or Command.WorkspaceFlag:
                return DispatchWorkspaceCommand(request);
            case Command.Quick or Command.FontInc or Command.FontDec or Command.FontReset
                or Command.KeymapReload or Command.KeymapList or Command.KeymapRun
                or Command.HooksReload or Command.HooksList
                or Command.ConfigReload or Command.Notify
                or Command.ThemeSet or Command.ThemeList or Command.IconList or Command.Sidebar or Command.SidebarMode
                or Command.SidebarFlaggedLayout
                or Command.SidebarExpand or Command.SidebarCollapse or Command.RestoreClear or Command.RestoreCapture
                or Command.Version or Command.SidebarWidth:
                return await DispatchAppCommand(request);
            case Command.QuickType or Command.QuickText:
                return await DispatchQuickCommand(request);
            case Command.WindowNew or Command.WindowList or Command.WindowSelect or Command.WindowClose
                or Command.WindowRename or Command.WindowDelete or Command.WindowResize
                or Command.WindowMove or Command.WindowZoom or Command.WindowFullscreen or Command.WindowGo
                or Command.WindowMinimize:
                return await DispatchWindowCommand(request);
            case Command.Dashboard:
                return DispatchDashboard(request);
            case Command.RecentList:
                return RecentRefusal(request) ?? _actions.ListRecentClosed();
            case Command.RecentClear:
                return RecentRefusal(request) ?? _actions.ClearRecentClosed();
            case Command.BrowserClear:
                // app-global: one saved store serves every window (upstream dispatchBrowserCommand)
                return RecentRefusal(request) ?? await _actions.ClearBrowser();
            case Command.BrowserLinks:
                return RecentRefusal(request) ?? DispatchBrowserLinks(request);
            case Command.RecentOpen:
                return _actions.OpenRecentClosed(request.Target, request.Args?.Window);
            case Command.PickOpen or Command.PickResult or Command.PickCancel:
                return DispatchPickCommand(request);
            case Command.AskOpen or Command.AskResult or Command.AskCancel:
                return DispatchAskCommand(request);
            case Command.SessionHudOpen or Command.SessionHudUpdate or Command.SessionHudClose:
                return DispatchHudCommand(request);
            case Command.MsgSend or Command.MsgRead or Command.MsgAck:
                return _messages.Dispatch(request);
            case Command.DebugAppearance:
                // UI-test-only seam handled host-side (out of the parity surface on Windows).
                return null;
            default:
                throw new ArgumentOutOfRangeException(nameof(request), $"unexpected command: {request.Cmd}");
        }
    }

    private static ControlResponse Err(string error) => new() { Ok = false, Error = error };

    /// <summary>recent.list and recent.clear take no target and no window; the refusal text for one
    /// given, or null when the request is clean. Shared so a host that routes these itself matches.</summary>
    public static ControlResponse? RecentRefusal(ControlRequest request) =>
        request.Target is not null || request.Args?.Window is not null
            ? Err($"{request.Cmd.ToWire()} takes no target or --window")
            : null;

    /// <summary>Checks a session.close.checked request without touching anything, so a host that picks a
    /// window first can refuse in the same words.</summary>
    public static (CheckedCloseRequest? Request, ControlResponse? Rejection) ParseCheckedClose(
        ControlRequest request)
    {
        static (CheckedCloseRequest?, ControlResponse?) Reject(string error) => (null, Err(error));

        if (!ControlResolve.TryParseFullId(request.Target, out var target))
            return Reject("session.close.checked requires one full target UUID");
        if (request.Args is not { ExpectCompanions: { } expected } args)
            return Reject("session.close.checked requires expectCompanions (use [] for none)");
        if (args.Targets is not null || args.Undoable == true)
            return Reject("session.close.checked does not support batch or undoable close");
        if (!ControlResolve.TryParseFullId(args.Window, out var window))
            return Reject("session.close.checked requires a full UUID for --window");
        var companions = new HashSet<Guid>();
        foreach (var value in expected)
        {
            if (!ControlResolve.TryParseFullId(value, out var id))
                return Reject("session.close.checked requires full UUIDs in expectCompanions");
            companions.Add(id);
        }
        return (new CheckedCloseRequest(target, window, companions), null);
    }

    private ControlResponse DispatchCheckedClose(ControlRequest request)
    {
        var (parsed, rejection) = ParseCheckedClose(request);
        if (parsed is null) return rejection!;
        var outcome = _actions.CloseSessionChecked(parsed.Target, parsed.Window, parsed.ExpectCompanions);
        if (outcome.Refusal is { } refusal) return Err(Wording(refusal, parsed));
        return new ControlResponse
        {
            Ok = true,
            Result = new ControlResult
            {
                Id = Upper(parsed.Target),
                Affected = outcome.Closed.Count > 1 ? outcome.Closed.Count : null,
                Closed = [.. outcome.Closed.Select(Upper)],
                RecentId = outcome.Recent is { } recent ? Upper(recent) : null,
            },
        };

        static string Upper(Guid id) => id.ToString("D").ToUpperInvariant();

        static string Wording(CheckedCloseRefusal refusal, CheckedCloseRequest parsed) => refusal switch
        {
            CheckedCloseRefusal.MissingSession => ControlResolve.NotFoundMessage("session", Upper(parsed.Target)),
            CheckedCloseRefusal.AmbiguousSession =>
                "a session or companion UUID is duplicated in the selected window",
            CheckedCloseRefusal.WindowNotFound => ControlResolve.NotFoundMessage("window", Upper(parsed.Window)),
            CheckedCloseRefusal.CompanionsChanged => "session companions changed; read tree before retrying",
            CheckedCloseRefusal.ParkedCompanions => "session group has companions pending undo",
            _ => throw new ArgumentOutOfRangeException(nameof(refusal)),
        };
    }

    private ControlResponse DispatchBrowserLinks(ControlRequest request)
    {
        if (request.Args?.Mode is not { } raw)
            return _actions.LinkOpenMode(null);
        return LinkOpenModes.FromRaw(raw) is { } mode
            ? _actions.LinkOpenMode(mode)
            : Err($"invalid link mode: {raw}");
    }

    private static ControlResponse? NulRejection(string text) =>
        text.Contains('\0') ? Err("text must not contain a NUL byte") : null;

    /// <summary>The --pane check of the commands that act on one terminal (session.type,
    /// session.text, font.*). It runs before the action, so a bad pane wins over target errors.</summary>
    private static ControlResponse? SurfacePaneRejection(string? raw) =>
        raw is not null && StatusPanes.FromControlName(raw) is null ? Err($"invalid pane: {raw}") : null;

    /// <summary>The canonical left|right|scratch name of a pane that already passed
    /// SurfacePaneRejection, so hosts only ever see the three wire names.</summary>
    private static string? CanonicalSurfacePane(string? raw) =>
        raw is null ? null : StatusPanes.Wire(StatusPanes.FromControlName(raw)!.Value);

    /// <summary>Reads the page a request names, shared by an overlay and a page companion. Answers the
    /// refusal, or null with the page, which stays null for a program.</summary>
    private static ControlResponse? OverlayContent(string command, ControlArgs? args, out HtmlSource? page)
    {
        var html = args?.Html;
        var url = args?.Url;
        page = null;
        if (args?.Image is { } image)
        {
            if (command.Length > 0 || html is not null || url is not null || args.MarkdownFile is not null)
                return Err(OverlayHtmlError.OneSource);
            if (ImageContent(image, args, out var imageError) is not { } picture) return Err(imageError);
            page = picture;
        }
        else if (args?.MarkdownFile is { } markdown)
        {
            if (command.Length > 0 || html is not null || url is not null) return Err(OverlayHtmlError.OneSource);
            if (MarkdownContent(markdown, args, out var markdownError) is not { } document)
                return Err(markdownError);
            page = document;
        }
        else if (html is null && url is null)
        {
            if (args?.Navigation == true) return Err(OverlayHtmlError.NavigationWithoutPage);
            if (args?.Javascript == true) return Err(OverlayHtmlError.JavascriptWithoutPage);
            if (args?.Chromeless == true) return Err(OverlayHtmlError.ChromelessRequiresFile);
            if (args?.Persistent == true) return Err(OverlayHtmlError.PersistentRequiresUrl);
            if (args?.Browse == true) return Err(OverlayHtmlError.BrowseRequiresUrl);
            if (command.Length == 0) return Err("session.overlay.open requires a command");
        }
        if (html is not null && url is not null) return Err(OverlayHtmlError.HtmlAndUrl);
        if (html is not null)
        {
            if (command.Length > 0) return Err(OverlayHtmlError.CommandAndHtml);
            if (args?.Wait == true) return Err(OverlayHtmlError.WaitWithHtml);
            if (args?.Chromeless == true && args.Navigation == true)
                return Err(OverlayHtmlError.ChromelessWithNavigation);
            if (args?.Persistent == true) return Err(OverlayHtmlError.PersistentRequiresUrl);
            if (args?.Browse == true) return Err(OverlayHtmlError.BrowseRequiresUrl);
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (HtmlOverlay.GrantError(html, args?.Cwd, home) is { } grantError)
                return Err("session.overlay.open: " + grantError);
            page = new HtmlSource.File(html, args?.Cwd);
        }
        if (url is not null)
        {
            if (command.Length > 0) return Err(OverlayHtmlError.CommandAndUrl);
            if (args?.Wait == true) return Err(OverlayHtmlError.WaitWithUrl);
            if (args?.Cwd is not null) return Err(OverlayHtmlError.CwdWithUrl);
            if (args?.Chromeless == true && args.Navigation == true)
                return Err(OverlayHtmlError.ChromelessWithNavigation);
            if (args?.Chromeless == true && args.Browse == true)
                return Err(OverlayHtmlError.ChromelessWithBrowse);
            if (HtmlSource.WebUrl(url) is not { } address) return Err(OverlayHtmlError.InvalidUrl);
            if (args?.Chromeless == true && !HtmlSource.IsLoopback(url))
                return Err(OverlayHtmlError.ChromelessRequiresLoopback);
            page = new HtmlSource.Url(address);
        }
        return null;
    }

    /// <summary>The picture page --image names, or why it cannot open (upstream imageContent, #844).</summary>
    private static HtmlSource.Image? ImageContent(string path, ControlArgs? args, out string error)
    {
        error = "";
        if (args?.Cwd is not null || args?.Wait == true || args?.Navigation == true || args?.Javascript == true
            || args?.Chromeless == true || args?.Persistent == true || args?.Browse == true)
            error = OverlayHtmlError.ImageOptions;
        else if (!Path.IsPathFullyQualified(path))
            error = OverlayHtmlError.ImageNotAbsolute;
        else if (!LinkPolicy.IsImagePath(Path.GetFullPath(path)))
            error = OverlayHtmlError.ImageType;
        else
            return new HtmlSource.Image(Path.GetFullPath(path));
        return null;
    }

    /// <summary>The markdown page --markdown names, or why it cannot open (upstream markdownContent,
    /// #866).</summary>
    private static HtmlSource.Markdown? MarkdownContent(string path, ControlArgs? args, out string error)
    {
        error = "";
        if (args?.Cwd is not null || args?.Wait == true || args?.Navigation == true || args?.Javascript == true
            || args?.Chromeless == true || args?.Persistent == true || args?.Browse == true)
            error = OverlayHtmlError.MarkdownOptions;
        else if (!Path.IsPathFullyQualified(path))
            error = OverlayHtmlError.MarkdownNotAbsolute;
        else if (!LinkPolicy.IsMarkdownPath(Path.GetFullPath(path)))
            error = OverlayHtmlError.MarkdownType;
        else
            return new HtmlSource.Markdown(Path.GetFullPath(path));
        return null;
    }

    private const string InvalidPickItem = "invalid request: pick item requires id and label";

    /// <summary>Port of upstream ControlDispatcher+Pick: host-free validation in upstream's order,
    /// then the window-scoped state goes to the host.</summary>
    private ControlResponse DispatchPickCommand(ControlRequest request)
    {
        switch (request.Cmd)
        {
            case Command.PickOpen:
            {
                if (request.Args?.Items is not { } items)
                    return Err("pick.open requires items");
                var allowCustom = request.Args?.AllowCustom == true;
                // an empty list is a text prompt, which only makes sense when a custom answer is accepted
                if (items.Length == 0 && !allowCustom)
                    return Err("pick.open requires at least one item");
                if (items.Length > ControlPickItem.MaxItems)
                    return Err($"too many items (max {ControlPickItem.MaxItems})");
                // System.Text.Json binds an explicit null to a required string; Swift fails the decode
                if (items.Any(item => item is null || item.Id is null || item.Label is null))
                    return Err(InvalidPickItem);
                if (items.Any(item => item.Label.Length == 0))
                    return Err("pick item label must not be empty");
                // Swift String equality treats canonically equivalent strings as equal
                var ids = items.Select(item => item.Id.Normalize(NormalizationForm.FormC)).ToArray();
                if (ids.Distinct(StringComparer.Ordinal).Count() != ids.Length)
                    return Err("pick item ids must be unique");
                if (items.Any(item => CommandRestore.HasControlCharacter(item.Label)
                        || (item.Subtitle is { } subtitle && CommandRestore.HasControlCharacter(subtitle))))
                    return Err("item text must not contain control characters");
                foreach (var item in items)
                {
                    if (item.Status is { } status && AgentStatuses.FromWire(status) is null)
                        return Err("invalid pick item status (idle|active|completed|blocked)");
                    if (item.StatusColor is { } color && !WatermarkConfig.IsValidColorHex(color))
                        return Err("invalid pick item color (expected #rrggbb)");
                    if (item.StatusShape is { } shape && StatusShapes.FromWire(shape) is null)
                        return Err($"invalid pick item shape ({StatusShapes.ValidNamesList})");
                }
                string? selection = null;
                if (request.Args?.Selection is { } wanted)
                {
                    var index = Array.IndexOf(ids, wanted.Normalize(NormalizationForm.FormC));
                    if (index < 0)
                        return Err("pick select must name an item id");
                    selection = items[index].Id;
                }
                var pick = new PendingPick(
                    Guid.NewGuid().ToString("D").ToUpperInvariant(),
                    items,
                    request.Args?.Prompt,
                    request.Args?.Query,
                    allowCustom,
                    selection);
                return _actions.OpenPick(pick, request.Args?.Window, request.Args?.Follow == true);
            }
            case Command.PickResult:
                return request.Target is { } resultTarget
                    ? _actions.PickResult(resultTarget, request.Args?.Window)
                    : Err("pick.result requires a pick id");
            case Command.PickCancel:
                return request.Target is { } cancelTarget
                    ? _actions.CancelPick(cancelTarget, request.Args?.Window)
                    : Err("pick.cancel requires a pick id");
            default:
                throw new InvalidOperationException($"unexpected pick command: {request.Cmd}");
        }
    }

    private const string InvalidAskButton = "invalid request: ask button requires id and label";

    private ControlResponse DispatchAskCommand(ControlRequest request)
    {
        switch (request.Cmd)
        {
            case Command.AskOpen:
                return DispatchAskOpen(request);
            case Command.AskResult:
                return request.Target is { } resultTarget
                    ? _actions.AskResult(resultTarget, request.Args?.Window)
                    : Err("ask.result requires an ask id");
            case Command.AskCancel:
                return request.Target is { } cancelTarget
                    ? _actions.CancelAsk(cancelTarget, request.Args?.Window)
                    : Err("ask.cancel requires an ask id");
            default:
                throw new InvalidOperationException($"unexpected ask command: {request.Cmd}");
        }
    }

    /// <summary>Port of upstream ControlDispatcher+Ask: host-free validation in upstream's order,
    /// before the host resolves placement or touches a slot.</summary>
    private ControlResponse DispatchAskOpen(ControlRequest request)
    {
        var args = request.Args;
        if (args?.Title is not { } title || string.IsNullOrWhiteSpace(title))
            return Err("ask.open requires a title");
        var (form, formError) = ParseAskForm(args);
        if (formError is not null)
            return Err(formError);
        var generated = args.Buttons is null && form is not null;
        if ((args.Buttons ?? (generated ? AskFormButtons : null)) is not { } buttons)
            return Err("ask.open requires buttons");
        var defaultButton = args.DefaultButton ?? (generated ? "ok" : null);
        var cancelButton = args.CancelButton ?? (generated ? "cancel" : null);
        if (buttons.Length == 0)
            return Err("ask.open requires at least one button");
        if (buttons.Length > ControlAskButton.MaxButtons)
            return Err($"too many buttons (max {ControlAskButton.MaxButtons})");
        // System.Text.Json binds an explicit null to a required string; Swift fails the decode
        if (buttons.Any(button => button is null || button.Id is null || button.Label is null))
            return Err(InvalidAskButton);
        if (buttons.Any(button => button.Label.Length == 0))
            return Err("ask button label must not be empty");
        var ids = buttons.Select(button => button.Id.Normalize(NormalizationForm.FormC)).ToArray();
        if (ids.Distinct(StringComparer.Ordinal).Count() != ids.Length)
            return Err("ask button ids must be unique");
        if (CommandRestore.HasControlCharacter(title) || CommandRestore.HasControlCharacter(args.Message ?? "")
            || buttons.Any(button => CommandRestore.HasControlCharacter(button.Label)))
            return Err("ask text must not contain control characters");
        foreach (var (role, id) in new[] { ("default", defaultButton), ("destructive", args.DestructiveButton), ("cancel", cancelButton) })
        {
            if (id is not null && Array.IndexOf(ids, id.Normalize(NormalizationForm.FormC)) < 0)
                return Err($"unknown {role} button: {id}");
        }
        if (args.DestructiveButton is not null && AskIds.Same(defaultButton, args.DestructiveButton))
            return Err("default button must not be destructive");
        if (form is AskForm.Input && buttons.Any(button => button.Hotkey is not null))
            return Err("ask input does not take hotkeys");
        if (ControlAskStyles.FromWire(args.Style ?? "terminal") is not { } style)
            return Err("unknown style");
        if (ControlAskAlignments.FromWire(args.Align ?? "right") is not { } align)
            return Err("unknown align");
        if (args.Width is { } width && (width < 10 || width > 100))
            return Err("width must be 10 to 100");
        if (HotkeyRejection(buttons) is { } hotkeyError)
            return Err(hotkeyError);
        if (style == ControlAskStyle.Gui && (args.Pane is not null || args.PaneId is not null) && request.Target is null)
            return Err("--pane requires a session");
        OverlayPane? pane = null;
        if (args.Pane is { } rawPane && (pane = OverlayPanes.FromControlName(rawPane)) is null)
            return Err("--pane must be left or right");
        var ask = new PendingAsk(
            Guid.NewGuid().ToString("D").ToUpperInvariant(),
            title,
            args.Message,
            buttons.Select(button => button with { Hotkey = button.Hotkey?.ToLowerInvariant() }).ToArray(),
            defaultButton,
            args.DestructiveButton,
            style,
            align,
            args.Width,
            Form: form,
            CancelId: cancelButton);
        return _actions.OpenAsk(ask, request.Target, args.Window, new ControlAskPlacement(pane, args.PaneId), args.Follow == true);
    }

    private static readonly ControlAskButton[] AskFormButtons =
    {
        new() { Id = "ok", Label = "OK" },
        new() { Id = "cancel", Label = "Cancel" },
    };

    /// <summary>Port of upstream parseAskForm: the optional text field or choice list, refusing
    /// the arguments of the other form. Returns no form and no error for a plain button ask.</summary>
    private static (AskForm? Form, string? Error) ParseAskForm(ControlArgs args)
    {
        if (args.Input is not null && args.Choices is not null) return (null, "input and choices are exclusive");
        if (args.Input is null)
        {
            if (args.Value is not null) return (null, "value requires input");
            if (args.Placeholder is not null) return (null, "placeholder requires input");
        }
        if (args.Choices is null)
        {
            if (args.Checked is not null) return (null, "checked requires choices");
            if (args.Multiple is not null) return (null, "multiple requires choices");
            if (args.Other is not null) return (null, "other requires choices");
        }
        if (args.Choices is { } choices) return ParseAskChoices(choices, args.Checked ?? [], args.Multiple ?? false, args.Other);
        if (args.Input is not { } input) return (null, null);
        if (ControlAskInputModes.FromWire(input) is not { } mode)
            return (null, "unknown input");
        var value = args.Value ?? "";
        if (Encoding.UTF8.GetByteCount(value) > AskInputForm.MaxTextBytes)
            return (null, $"ask text too long (max {AskInputForm.MaxTextBytes} bytes)");
        if (CommandRestore.HasControlCharacter(args.Placeholder ?? "") || AskInputForm.HasForbiddenControls(value, mode))
            return (null, "ask text must not contain control characters");
        return (new AskForm.Input(new AskInputForm(mode, value, args.Placeholder)), null);
    }

    private static (AskForm? Form, string? Error) ParseAskChoices(ControlAskChoice[] choices, string[] checkedIds, bool multiple, string? other)
    {
        if (choices.Length is < 1 or > ControlAskChoice.MaxChoices)
            return (null, $"ask choices must be 1 to {ControlAskChoice.MaxChoices}");
        // System.Text.Json binds an explicit null to a required string; Swift fails the decode
        if (choices.Any(choice => choice is null || choice.Id is null || choice.Label is null))
            return (null, "invalid request: ask choice requires id and label");
        if (choices.Any(choice => choice.Label.Length == 0))
            return (null, "ask choice label must not be empty");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        if (!choices.All(choice => ids.Add(choice.Id.Normalize(NormalizationForm.FormC))))
            return (null, "ask choice ids must be unique");
        if (choices.Any(choice => CommandRestore.HasControlCharacter(choice.Label)
                || CommandRestore.HasControlCharacter((choice.Subtitle ?? "").Replace("\n", ""))))
            return (null, "ask text must not contain control characters");
        if (checkedIds.Any(id => id is null))
            return (null, "invalid request: ask checked id must be a string");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (!checkedIds.All(id => seen.Add(id.Normalize(NormalizationForm.FormC))))
            return (null, "ask checked ids must be unique");
        if (checkedIds.FirstOrDefault(id => !ids.Contains(id.Normalize(NormalizationForm.FormC))) is { } unknown)
            return (null, $"unknown checked choice: {unknown}");
        if (!multiple && checkedIds.Length > 1)
            return (null, "radio choices accept one checked id");
        if (other is not null)
        {
            if (AskChoiceForm.IsBlank(other)) return (null, "ask other placeholder must not be blank");
            if (CommandRestore.HasControlCharacter(other)) return (null, "ask text must not contain control characters");
        }
        return (new AskForm.Choices(new AskChoiceForm(choices, multiple, checkedIds, other)), null);
    }

    private static string? HotkeyRejection(IEnumerable<ControlAskButton> buttons)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var button in buttons)
        {
            if (button.Hotkey is not { } hotkey) continue;
            if (hotkey.Length != 1 || !char.IsAsciiLetter(hotkey[0]))
                return "ask button hotkey must be one ASCII letter";
            if (!seen.Add(hotkey.ToLowerInvariant()))
                return "ask button hotkeys must be unique";
        }
        return null;
    }

    /// <summary>Port of upstream ControlDispatcher+Hud: host-free validation in upstream's order.
    /// Slot occupancy, pane identity and sizing need the store and stay with the host.</summary>
    private ControlResponse DispatchHudCommand(ControlRequest request)
    {
        if (request.Cmd == Command.SessionHudClose)
            return _actions.CloseHud(request.Target, request.Args?.Window);
        var args = request.Args;
        var cmd = request.Cmd.ToWire();
        OverlayPane? pane = null;
        if (args?.Pane is { } rawPane && (pane = OverlayPanes.FromControlName(rawPane)) is null)
            return Err("--pane must be left or right");
        // blank joins absent: Wrap drops whitespace-only text, so the panel would paint an empty
        // frame while tree reported a live HUD
        if (args?.Message is not { } message || string.IsNullOrWhiteSpace(message))
            return Err($"{cmd} requires a message");
        var markdown = args.Markdown == true;
        var messageRefused = markdown ? HudText.HasMarkdownControlCharacters(message) : HudText.HasControlCharacters(message);
        if (messageRefused || HudText.HasControlCharacters(args.Detail ?? ""))
            return Err(HudErrors.TextControlCharacters);
        var cap = markdown ? HudSpec.MaxMarkdownLength : HudSpec.MaxTextLength;
        if (HudLayout.TextLength(message) > cap)
            return Err($"hud message too long (max {cap} characters)");
        // spec 1.2 rule 5: a markdown source that lays out to nothing is no message (upstream ControlDispatcher+Hud.swift)
        if (markdown && !HudMarkdown.RendersVisibleText(message))
            return Err($"{cmd} requires a message");
        if (HudLayout.TextLength(args.Detail ?? "") > HudSpec.MaxTextLength)
            return Err($"hud detail too long (max {HudSpec.MaxTextLength} characters)");
        if (args.Color is { } color && !WatermarkConfig.IsValidColorHex(color))
            return Err($"invalid color: {color} (#rrggbb)");
        if (args.TextColor is { } textColor && !WatermarkConfig.IsValidColorHex(textColor))
            return Err($"invalid text color: {textColor} (#rrggbb)");
        if (args.FontSize is { } fontSize)
        {
            if (request.Cmd != Command.SessionHudOpen)
                return Err("session.hud.update: --font-size is fixed at open; reopen the hud to change it");
            if (!HudSpec.IsValidFontSize(fontSize))
                return Err("session.hud.open: --font-size must be 6...72 points");
        }
        if (args.SizePercent is { } percent && (percent < 1 || percent > 100))
            return Err($"{cmd}: --size-percent must be 1...100");
        // refused rather than clamped, so a caller who asked for a duration nothing can schedule is told
        if (args.HideAfter is { } hideAfter && !HudSpec.IsValidHideAfter(hideAfter))
            return Err($"{cmd}: --hide-after must be 0...86400 seconds");
        var position = HudPositions.Default;
        if (args.Position is { } rawPosition)
        {
            if (HudPositions.Parse(rawPosition) is not { } parsedPosition)
                return Err($"invalid position: {rawPosition} ({HudPositions.AcceptedNamesList})");
            position = parsedPosition;
        }
        HudSpinner? spinner = null;
        // none is tree's spelling of a static panel, so a caller echoing tree back must not be refused
        if (args.Spinner is { } rawSpinner && rawSpinner != HudSpinners.NoneName)
        {
            if (HudSpinners.FromWire(rawSpinner) is not { } parsedSpinner)
                return Err($"invalid spinner: {rawSpinner} ({HudSpinners.AcceptedNamesList})");
            spinner = parsedSpinner;
        }
        var spec = new HudSpec(
            message,
            Detail: args.Detail,
            Spinner: spinner,
            BackgroundColor: args.Color,
            TextColor: args.TextColor,
            SizePercent: args.SizePercent,
            Position: position,
            HideAfter: args.HideAfter,
            Markdown: markdown,
            FontSize: args.FontSize,
            Sticky: args.Sticky == true,
            Frame: args.Frame ?? true);
        var placement = new ControlHudPlacement(pane, args.PaneId);
        return request.Cmd == Command.SessionHudOpen
            ? _actions.OpenHud(request.Target, args.Window, spec, placement)
            : _actions.UpdateHud(request.Target, args.Window, spec, placement);
    }

    private ControlResponse DispatchEventsRead(ControlRequest request)
    {
        var args = request.Args;
        ControlEventCursor? cursor;
        switch (args?.Run, args?.After)
        {
            case (null, null):
                cursor = null;
                break;
            case (not null, null) or (null, not null):
                return Err(ControlEventRequestError.CursorPair);
            case ({ } runText, { } afterText):
                if (!Guid.TryParseExact(runText, "D", out var run))
                    return Err(ControlEventRequestError.InvalidRun);
                if (!ulong.TryParse(afterText, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture,
                        out var after))
                    return Err(ControlEventRequestError.InvalidCursor);
                cursor = new ControlEventCursor(run, after);
                break;
        }

        var limit = args?.Limit ?? 100;
        if (limit is < 1 or > 1_000)
            return Err(ControlEventRequestError.InvalidLimit);

        var parsedKinds = new HashSet<ControlEventKind>();
        foreach (var field in args?.Kinds ?? Array.Empty<string>())
        {
            foreach (var component in field.Split(','))
            {
                var rawKind = component.Trim();
                var kind = ControlEventKinds.FromWire(rawKind);
                if (kind is null)
                    return Err(ControlEventRequestError.InvalidKind(rawKind));
                parsedKinds.Add(kind.Value);
            }
        }
        var kinds = parsedKinds.Count == 0 ? null : parsedKinds;
        return _actions.ReadEvents(new ControlEventReadOptions(cursor, kinds, limit));
    }

    private ControlResponse DispatchSessionCommand(ControlRequest request)
    {
        switch (request.Cmd)
        {
            case Command.SessionNew:
            {
                var args = request.Args;
                if (args?.After is not null && args?.Before is not null)
                    return Err("use either --after or --before, not both");
                // The anchor sid carries its own workspace, so placement can't also name one.
                if ((args?.After is not null || args?.Before is not null)
                    && (args?.Workspace is not null || args?.WorkspaceName is not null))
                    return Err("session.new takes --after/--before or a workspace, not both");
                if (args?.Workspace is not null && args?.WorkspaceName is not null)
                    return Err("use either --workspace or --workspace-name, not both");
                if (args?.CreateWorkspace == true && args?.WorkspaceName is null)
                    return Err("--create-workspace requires --workspace-name");
                // --wait holds the surface after the command exits, so it is meaningless without a command.
                if (args?.Wait == true && args?.Command is null)
                    return Err("--wait requires --command");
                if (CreationTint(args, session: true, out var tint) is { } badTint)
                    return badTint;
                return _actions.CreateSession(new ControlSessionCreateOptions(
                    Window: args?.Window,
                    Cwd: args?.Cwd,
                    Workspace: args?.Workspace,
                    WorkspaceName: args?.WorkspaceName,
                    CreateWorkspace: args?.CreateWorkspace,
                    Command: args?.Command,
                    Wait: args?.Wait,
                    Name: args?.Name,
                    After: args?.After,
                    Before: args?.Before,
                    NoSelect: args?.NoSelect == true), tint);
            }
            case Command.SessionDuplicate:
                // no options: the source session names its own workspace AND its cwd, so a duplicate is
                // fully described by the target.
                return _actions.DuplicateSession(request.Target, request.Args?.Window);
            case Command.SessionSelect:
                return _actions.SelectSession(request.Target, request.Args?.Window);
            case Command.SessionGo:
            {
                // unknown/missing to is a structured error.
                var dir = request.Args?.To is { } to ? SessionNavigations.FromWire(to) : null;
                if (dir is null)
                    return Err("session.go requires --to next|prev|first|last|next-attention|prev-attention");
                return _actions.GoSession(request.Args?.Window, dir.Value);
            }
            case Command.SessionClose:
            {
                if (request.Args?.Targets is { } targets)
                {
                    if (targets.Length == 0)
                        return Err("session.close requires at least one --target");
                    return _actions.CloseSessions(targets, request.Args?.Window, request.Args?.Undoable == true);
                }
                return _actions.CloseSession(request.Target, request.Args?.Window, request.Args?.Undoable == true);
            }
            case Command.SessionRename:
            {
                if (request.Args?.Name is not { } name)
                    return Err("session.rename requires a name");
                return _actions.RenameSession(request.Target, request.Args?.Window, name);
            }
            case Command.SessionReveal:
                return _actions.RevealSession(request.Target, request.Args?.Window);
            case Command.SessionMove:
                return DispatchSessionMoveCommand(request);
            case Command.SessionFlag:
                return DispatchSessionFlag(request);
            case Command.SessionContext:
                return DispatchSessionContext(request);
            case Command.SessionInfo:
                return DispatchSessionInfo(request);
            case Command.SessionSeen:
                return _actions.MarkSessionSeen(request.Target, request.Args?.Window);
            case Command.SessionStatus:
                return DispatchSessionStatus(request);
            case Command.SessionRestore:
                return DispatchSessionRestore(request);
            case Command.SessionRestart:
                return DispatchSessionRestart(request);
            default:
                throw new InvalidOperationException($"unexpected session command: {request.Cmd}");
        }
    }

    // session.flag passes on|off|toggle|clear through unchanged; move needs exactly one of
    // --before/--after, and either anchor outside move is refused (upstream 8088e146)
    private ControlResponse DispatchSessionFlag(ControlRequest request)
    {
        var args = request.Args;
        var anchors = new[] { args?.Before, args?.After }.OfType<string>().ToList();
        if (args?.Mode != "move")
        {
            if (anchors.Count > 0) return Err("--before and --after apply only to session.flag move");
            return _actions.SetSessionFlag(request.Target, args?.Window, args?.Mode);
        }
        if (anchors.Count != 1) return Err("session.flag move requires exactly one of --before or --after");
        return _actions.MoveFlaggedSession(request.Target, args.Window, anchors[0],
            args.Before is not null ? FlaggedOrderPlacement.Before : FlaggedOrderPlacement.After);
    }

    private ControlResponse DispatchSessionMoveCommand(ControlRequest request)
    {
        var args = request.Args;
        if (args?.After is not null && args?.Before is not null)
            return Err("use either --after or --before, not both");
        // Placement mode: the anchor sid self-identifies the destination workspace, so it's mutually
        // exclusive with --to and with a workspace parameter.
        if ((args?.After ?? args?.Before) is { } anchor)
        {
            if (args?.To is not null)
                return Err("session.move takes --after/--before or --to, not both");
            if (args?.Workspace is not null)
                return Err("session.move takes --after/--before or a workspace, not both");
            var placeMove = new ControlSessionMove.Place(anchor, After: args?.After is not null);
            if (args?.Targets is { } placeTargets)
                return DispatchSessionMove(placeTargets, args?.Window, placeMove);
            return _actions.MoveSession(request.Target, args?.Window, placeMove);
        }
        if (args?.To is not null && args?.Workspace is not null)
            return Err("session.move takes either --to or a workspace, not both");
        if (args?.To is { } to)
        {
            var direction = ReorderDirections.FromWire(to);
            if (direction is null)
                return Err("session.move --to must be up|down|top|bottom");
            if (args?.Targets is not null)
                return Err("session.move --target can be repeated only with a workspace or --after/--before");
            return _actions.MoveSession(request.Target, args?.Window,
                new ControlSessionMove.Reorder(direction.Value));
        }
        if (args?.Workspace is not { } workspace)
            return Err("session.move requires --to or a workspace");
        var move = new ControlSessionMove.Workspace(workspace);
        if (args?.Targets is { } workspaceTargets)
            return DispatchSessionMove(workspaceTargets, args?.Window, move);
        return _actions.MoveSession(request.Target, args?.Window, move);
    }

    private ControlResponse DispatchSessionStatus(ControlRequest request)
    {
        var (update, rejection) = ParseSessionStatus(request);
        return rejection ?? _actions.SetSessionStatus(request.Target, request.Args?.Window,
            update ?? throw new InvalidOperationException("Status parsing returned neither an update nor an error."));
    }

    public static (ControlSessionStatusUpdate? Update, ControlResponse? Rejection) ParseSessionStatus(ControlRequest request)
    {
        var status = AgentStatuses.FromWire(request.Args?.Status ?? "");
        if (status is null)
            return (null, Err("invalid status"));
        if (request.Args?.Color is { } color && !WatermarkConfig.IsValidColorHex(color))
            return (null, Err("invalid color (expected #rrggbb)"));
        StatusShape? shape = null;
        if (request.Args?.Shape is { } rawShape)
        {
            var parsed = StatusShapes.FromWire(rawShape);
            if (parsed is null)
                return (null, Err($"invalid shape: {rawShape} ({StatusShapes.ValidNamesList})"));
            shape = parsed;
        }
        if (!TryParsePane(request.Args?.Pane, out var pane, out var rejection))
            return (null, rejection);
        var update = new ControlSessionStatusUpdate(status.Value, Blink: request.Args?.Blink,
            AutoReset: request.Args?.AutoReset,
            Sound: request.Args?.Sound, Color: request.Args?.Color,
            Shape: shape,
            Pane: pane, PaneId: request.Args?.PaneId);
        return (update, null);
    }

    /// <summary>
    /// session.restore: parse the set|none|clear mode into a ControlRestoreOverride and the pane
    /// selector into a StatusPane, then hand both to the host. A pinned command is validated but NEVER
    /// rewritten — it is a shell line, so metacharacters are the point; it is rejected only for being
    /// absent, carrying control characters, or exceeding the storage cap. An EMPTY command is the same
    /// pinned-to-nothing state as none. paneID rides through opaquely (the dispatcher has no session
    /// to resolve it against).
    /// </summary>
    private ControlResponse DispatchSessionRestore(ControlRequest request)
    {
        var args = request.Args;
        ControlRestoreOverride pin;
        switch (args?.Mode ?? "")
        {
            case "set":
            {
                if (args?.Command is not { } command)
                    return Err("session.restore set requires a command");
                // a control character would smuggle an extra line (or an escape sequence) into the
                // shell the override is typed into, so the whole class is rejected — tab included.
                if (CommandRestore.HasControlCharacter(command))
                    return Err("command must not contain control characters");
                if (System.Text.Encoding.UTF8.GetByteCount(command) > ControlRestoreOverride.MaxCommandBytes)
                    return Err($"command too long (max {ControlRestoreOverride.MaxCommandBytes} bytes)");
                pin = new ControlRestoreOverride.Pin(command);
                break;
            }
            case "none":
                pin = new ControlRestoreOverride.PinNone();
                break;
            case "clear":
                pin = new ControlRestoreOverride.Unpin();
                break;
            default:
                return Err($"invalid restore mode: {args?.Mode ?? ""} (set|none|clear)");
        }
        if (!TryParsePane(args?.Pane, out var pane, out var rejection))
            return rejection;
        var update = new ControlSessionRestoreUpdate(pin, Pane: pane, PaneId: args?.PaneId);
        return _actions.SetSessionRestore(request.Target, args?.Window, update);
    }

    /// <summary>session.restart: no command means "run the foreground program again". A restart ends a
    /// shell, so the pane is always named: there is no default one.</summary>
    private ControlResponse DispatchSessionRestart(ControlRequest request)
    {
        var args = request.Args;
        if (args?.Command is { } command)
        {
            if (string.IsNullOrWhiteSpace(command))
                return Err("session.restart takes a non-empty command, or none to replay");
            if (CommandRestore.HasControlCharacter(command))
                return Err("command must not contain control characters");
            if (System.Text.Encoding.UTF8.GetByteCount(command) > ControlSessionRestartOptions.MaxCommandBytes)
                return Err($"command too long (max {ControlSessionRestartOptions.MaxCommandBytes} bytes)");
        }
        if (!TryParsePane(args?.Pane, out var pane, out var rejection))
            return rejection;
        if (pane == StatusPane.Scratch)
            return Err("session.restart does not address the scratch pane");
        if (pane is null && string.IsNullOrEmpty(args?.PaneId))
            return Err("session.restart requires --pane-id or --pane");
        return _actions.RestartSession(request.Target, args?.Window,
            new ControlSessionRestartOptions(args?.Command, pane, args?.PaneId));
    }

    /// <summary>session.context: mode set|clear. Set trims and validates the text here, so a rejected
    /// request never reaches the host; clear takes no text and reaches the host as null.</summary>
    private ControlResponse DispatchSessionContext(ControlRequest request)
    {
        var args = request.Args;
        switch (args?.Mode ?? "")
        {
            case "set":
            {
                if (args?.Text is not { } text)
                    return Err("session.context set requires text");
                var checkedText = Session.ValidateContext(text);
                if (checkedText.Error is { } error)
                    return Err(error);
                return _actions.SetSessionContext(request.Target, args.Window, checkedText.Value);
            }
            case "clear":
                if (args?.Text is not null)
                    return Err("session.context clear takes no text");
                return _actions.SetSessionContext(request.Target, args?.Window, null);
            default:
                return Err($"invalid context mode: {args?.Mode ?? ""} (set|clear)");
        }
    }

    /// <summary>session.info: set takes text plus optional markdown and hideAfter, clear takes none of
    /// them. The whole line is built and validated here, so a refused set reaches no action and leaves the
    /// line and its timer standing.</summary>
    private ControlResponse DispatchSessionInfo(ControlRequest request)
    {
        var args = request.Args;
        switch (args?.Mode ?? "")
        {
            case "set":
            {
                if (args?.Text is not { } text)
                    return Err("session.info set requires text");
                if (SessionInfo.Make(text, args.Markdown ?? false, args.HideAfter ?? 0, out var rejection) is not { } info)
                    return Err($"session.info: {rejection}");
                return _actions.SetSessionInfo(request.Target, args.Window, info);
            }
            case "clear":
                if (args?.Text is not null || args?.Markdown is not null || args?.HideAfter is not null)
                    return Err("session.info clear takes no text, markdown or hide-after");
                return _actions.SetSessionInfo(request.Target, args?.Window, null);
            default:
                return Err($"invalid info mode: {args?.Mode ?? ""} (set|clear)");
        }
    }

    /// <summary>
    /// The shared --pane role selector (session.status, session.restore): pane is null when the
    /// selector was absent, the parsed pane when valid; returns false with the pinned rejection when
    /// the token names no pane.
    /// </summary>
    private static bool TryParsePane(string? raw, out StatusPane? pane,
                                     out ControlResponse rejection)
    {
        rejection = Err("--pane must be left, right, or scratch");
        pane = null;
        if (raw is null) return true;
        var parsed = StatusPanes.FromControlName(raw);
        if (parsed is null) return false;
        pane = parsed;
        return true;
    }

    private ControlResponse DispatchSessionMove(IReadOnlyList<string> targets, string? window,
                                                ControlSessionMove move)
    {
        if (targets.Count == 0)
            return Err("session.move requires at least one --target");
        if (targets.Count == 1)
            return _actions.MoveSession(targets[0], window, move);
        return _actions.MoveSessions(targets, window, move);
    }

    private ControlResponse DispatchWorkspaceCommand(ControlRequest request)
    {
        switch (request.Cmd)
        {
            case Command.WorkspaceNew:
            {
                if (CreationTint(request.Args, session: false, out var tint) is { } badTint)
                    return badTint;
                return _actions.CreateWorkspace(request.Args?.Window, request.Args?.Name,
                    request.Args?.Collapsed ?? false, tint);
            }
            case Command.WorkspaceSelect:
                return _actions.SelectWorkspace(request.Target, request.Args?.Window);
            case Command.WorkspaceRename:
            {
                if (Session.TrimmedOrNull(request.Args?.Name) is not { } name)
                    return Err("workspace.rename requires a name");
                return _actions.RenameWorkspace(request.Target, request.Args?.Window, name);
            }
            case Command.WorkspaceTheme:
                return _actions.SetWorkspaceTheme(request.Target, request.Args?.Window, request.Args?.Name);
            case Command.WorkspaceIcon:
                return _actions.SetWorkspaceIcon(request.Target, request.Args?.Window, request.Args?.Name);
            case Command.WorkspaceDelete:
                return _actions.DeleteWorkspace(request.Target, request.Args?.Window);
            case Command.WorkspaceMove:
            {
                if (request.Args?.To is not { } to)
                    return Err("workspace.move requires --to");
                var direction = ReorderDirections.FromWire(to);
                if (direction is null)
                    return Err("workspace.move --to must be up|down|top|bottom");
                return _actions.MoveWorkspace(request.Target, request.Args?.Window, direction.Value);
            }
            case Command.WorkspaceFocus:
            {
                // parsed and rejected BEFORE the host runs, so an unknown mode can never half-apply; the
                // accepted list is derived from the mode table, so it cannot go stale when a mode is added
                var raw = request.Args?.Mode ?? "toggle";
                if (ControlWorkspaceFocusModes.Parse(raw) is not { } mode)
                    return Err($"invalid focus mode: {raw} ({ControlWorkspaceFocusModes.ValidNamesList})");
                return _actions.FocusWorkspace(request.Target, request.Args?.Window, mode);
            }
            case Command.WorkspaceFilter:
            {
                // window-scoped: no workspace target, only the flag; the same on/off/toggle vocabulary as
                // sidebar, defaulting to toggle
                if (ControlToggleModes.Parse(request.Args?.Mode) is not { } mode)
                    return Err($"invalid workspace filter mode: {request.Args?.Mode ?? "toggle"}");
                return _actions.SetWorkspaceFilter(request.Args?.Window, mode);
            }
            case Command.WorkspaceCollapse:
                return _actions.SetWorkspaceExpansion(request.Target, request.Args?.Window, expanded: false);
            case Command.WorkspaceExpand:
                return _actions.SetWorkspaceExpansion(request.Target, request.Args?.Window, expanded: true);
            case Command.WorkspaceFlag:
            {
                if (ControlToggleModes.Parse(request.Args?.Mode) is not { } mode)
                    return Err($"invalid workspace flag mode: {request.Args?.Mode ?? "toggle"}");
                return _actions.SetWorkspaceFlag(request.Target, request.Args?.Window, mode);
            }
            case Command.WorkspaceGo:
            {
                if (WorkspaceNavigations.FromWire(request.Args?.To) is not { } direction)
                    return Err("workspace.go requires --to next|prev");
                return _actions.GoWorkspace(request.Args?.Window, direction);
            }
            default:
                throw new InvalidOperationException($"unexpected workspace command: {request.Cmd}");
        }
    }

    private async Task<ControlResponse> DispatchSessionSurfaceCommand(ControlRequest request)
    {
        switch (request.Cmd)
        {
            case Command.SessionSplit:
            {
                SplitAxis? axis = null;
                if (request.Args?.Axis is { } rawAxis)
                {
                    if (!SplitAxes.TryParse(rawAxis, out var parsedAxis))
                        return Err($"invalid split axis: {rawAxis} (vertical|horizontal)");
                    axis = parsedAxis;
                }
                return _actions.SplitSession(request.Target, request.Args?.Window, request.Args?.Mode, axis);
            }
            case Command.SessionSplitClose:
                return _actions.CloseSessionSplit(request.Target, request.Args?.Window);
            case Command.SessionSwap:
                return await _actions.SwapSessionPanes(request.Target, request.Args?.Window);
            case Command.SessionScratch:
                return _actions.ScratchSession(request.Target, request.Args?.Window, request.Args?.Mode,
                    request.Args?.Command, request.Args?.Follow == true);
            case Command.SessionFocus:
                return _actions.FocusSessionPane(request.Target, request.Args?.Window, request.Args?.Pane);
            case Command.SessionResize:
                return (request.Args?.Ratio, request.Args?.RatioDelta) switch
                {
                    (null, null) => Err("session.resize requires --split-ratio, --grow-left, or --grow-right"),
                    (not null, not null) =>
                        Err("session.resize: --split-ratio is mutually exclusive with --grow-left/--grow-right"),
                    ({ } ratio, null) => _actions.ResizeSplit(request.Target, request.Args?.Window,
                        new ControlSplitResize.Ratio(ratio)),
                    (null, { } delta) => _actions.ResizeSplit(request.Target, request.Args?.Window,
                        new ControlSplitResize.Delta(delta)),
                };
            case Command.SurfaceZoom:
            {
                var mode = ControlToggleModes.Parse(request.Args?.Mode, onToken: "show", offToken: "hide");
                if (mode is null)
                    return Err($"invalid surface zoom mode: {request.Args?.Mode ?? "toggle"}");
                return _actions.SetSurfaceZoom(request.Target, request.Args?.Window, mode.Value);
            }
            case Command.SurfaceCursor:
                return _actions.ReadSurfaceCursor(request.Target, request.Args?.Window, request.Args?.PaneId);
            case Command.SessionType:
            {
                if (request.Args?.Text is not { } text)
                    return Err("session.type requires text");
                if (NulRejection(text) is { } nul)
                    return nul;
                if (SurfacePaneRejection(request.Args?.Pane) is { } badPane)
                    return badPane;
                return await _actions.TypeSession(request.Target, request.Args?.Window,
                    new ControlSessionTypeOptions(text,
                        Select: request.Args?.Select ?? false,
                        Pane: CanonicalSurfacePane(request.Args?.Pane),
                        PaneId: request.Args?.PaneId));
            }
            case Command.SessionCopy:
                return _actions.CopySessionSelection(request.Target, request.Args?.Window);
            case Command.SessionPaste:
            {
                if (!TryParsePane(request.Args?.Pane, out var pane, out var rejection))
                    return rejection;
                return _actions.PasteSession(request.Target, request.Args?.Window, pane);
            }
            case Command.SessionSelectAll:
                return _actions.SelectAllSession(request.Target, request.Args?.Window);
            case Command.SessionSearch:
                return await _actions.SearchSession(request.Target, request.Args?.Window,
                    request.Args?.Text, request.Args?.To);
            case Command.SessionOverlayOpen:
            {
                var command = request.Args?.Command ?? "";
                if (OverlayContent(command, request.Args, out var page) is { } badContent) return badContent;
                if (request.Args?.Color is { } color && !WatermarkConfig.IsValidColorHex(color))
                    return Err($"invalid color: {color} (#rrggbb)");
                OverlayPane? openPane = null;
                if (request.Args?.Pane is { } rawOpenPane && (openPane = OverlayPanes.FromControlName(rawOpenPane)) is null)
                    return Err(PaneOverlayError.InvalidPane);
                if (openPane is not null && request.Args?.SizePercent is not null)
                    return Err(PaneOverlayError.SizePercentConflict);
                var openPoints = new OverlayPointSize(request.Args?.Width, request.Args?.Height);
                if (openPane is not null && !openPoints.IsEmpty) return Err(PaneOverlayError.PointsConflict);
                if (request.Args?.SizePercent is < 1 or > 100)
                    return Err("session.overlay.open: --size-percent must be 1...100");
                if (openPoints.Width is <= 0 || openPoints.Height is <= 0) return Err(OverlayPointError.NotPositive);
                if (!openPoints.IsEmpty && request.Args?.SizePercent is null) return Err(OverlayPointError.NeedsPercent);
                return _actions.OpenSessionOverlay(request.Target, request.Args?.Window,
                    new ControlSessionOverlayOpenOptions(page is null ? command : "",
                        Cwd: page is null ? request.Args?.Cwd : null,
                        Wait: request.Args?.Wait ?? false,
                        SizePercent: request.Args?.SizePercent,
                        BackgroundColor: request.Args?.Color,
                        Follow: request.Args?.Follow ?? false,
                        Points: openPoints,
                        Page: page,
                        Navigation: page is not null && request.Args?.Navigation == true,
                        Javascript: page is not null && request.Args?.Javascript == true,
                        Browse: page is HtmlSource.Url && request.Args?.Browse == true,
                        Persistent: page is HtmlSource.Url && request.Args?.Persistent == true,
                        Chromeless: page is HtmlSource.File or HtmlSource.Url && request.Args?.Chromeless == true,
                        Pane: openPane));
            }
            case Command.SessionOverlayReload:
            {
                OverlayPane? pane = null;
                if (request.Args?.Pane is { } rawPane && (pane = OverlayPanes.FromControlName(rawPane)) is null)
                    return Err(PaneOverlayError.InvalidPane);
                return _actions.ReloadSessionOverlay(request.Target, request.Args?.Window, pane,
                    request.Args?.Current ?? false);
            }
            case Command.SessionOverlayNavigate:
            {
                if (HtmlNavigations.Parse(request.Args?.To) is not { } navigation)
                    return Err(OverlayHtmlError.Navigation);
                OverlayPane? pane = null;
                if (request.Args?.Pane is { } rawPane && (pane = OverlayPanes.FromControlName(rawPane)) is null)
                    return Err(PaneOverlayError.InvalidPane);
                return _actions.NavigateSessionOverlay(request.Target, request.Args?.Window, pane, navigation);
            }
            case Command.SessionOverlayClose:
            {
                OverlayPane? pane = null;
                if (request.Args?.Pane is { } rawPane && (pane = OverlayPanes.FromControlName(rawPane)) is null)
                    return Err(PaneOverlayError.InvalidPane);
                return _actions.CloseSessionOverlay(request.Target, request.Args?.Window, pane);
            }
            case Command.SessionOverlayResize:
            {
                // Pane overlays are always full, so any --pane is refused here, valid spelling or not.
                if (request.Args?.Pane is not null) return Err(PaneOverlayError.ResizeUnsupported);
                var wantsFull = request.Args?.Full == true;
                var percent = request.Args?.SizePercent;
                var points = new OverlayPointSize(request.Args?.Width, request.Args?.Height);
                if (wantsFull && percent is not null)
                    return Err("session.overlay.resize: --full is mutually exclusive with --size-percent");
                if (wantsFull && !points.IsEmpty) return Err(OverlayPointError.FullConflict);
                if (!wantsFull && percent is null && points.IsEmpty)
                    return Err("session.overlay.resize requires --size-percent, --width/--height or --full");
                if (percent is < 1 or > 100)
                    return Err("session.overlay.resize: --size-percent must be 1...100");
                if (points.Width is <= 0 || points.Height is <= 0) return Err(OverlayPointError.NotPositive);
                if (!points.IsEmpty)
                    return _actions.ResizeSessionOverlay(request.Target, request.Args?.Window, percent, points);
                return _actions.ResizeSessionOverlay(request.Target, request.Args?.Window,
                    wantsFull ? null : percent);
            }
            case Command.SessionOverlayResult:
            {
                if (request.Args?.Page is { } pageId) return HtmlPageOutcomes.Shared.Response(pageId);
                OverlayPane? pane = null;
                if (request.Args?.Pane is { } rawPane && (pane = OverlayPanes.FromControlName(rawPane)) is null)
                    return Err(PaneOverlayError.InvalidPane);
                return _actions.SessionOverlayResult(request.Target, request.Args?.Window, pane);
            }
            case Command.SessionOverlayCopy:
            {
                OverlayPane? pane = null;
                if (request.Args?.Pane is { } rawPane && (pane = OverlayPanes.FromControlName(rawPane)) is null)
                    return Err(PaneOverlayError.InvalidPane);
                return _actions.CopySessionOverlaySelection(request.Target, request.Args?.Window, pane);
            }
            case Command.SessionOverlayText:
                return DispatchSessionOverlayText(request);
            case Command.SessionOverlaySubmit:
            {
                if (request.Args?.Value is not { } value) return Err(OverlayHtmlError.SubmitValue);
                OverlayPane? pane = null;
                if (request.Args.Pane is { } rawPane && (pane = OverlayPanes.FromControlName(rawPane)) is null)
                    return Err(PaneOverlayError.InvalidPane);
                return _actions.SubmitSessionOverlay(request.Target, request.Args.Window, pane, value);
            }
            case Command.SessionOverlayHide or Command.SessionOverlayShow or Command.SessionOverlayToggle:
            {
                var mode = request.Cmd switch
                {
                    Command.SessionOverlayHide => OverlayVisibilityMode.Hide,
                    Command.SessionOverlayShow => OverlayVisibilityMode.Show,
                    _ => OverlayVisibilityMode.Toggle,
                };
                OverlayPane? pane = null;
                if (request.Args?.Pane is { } rawPane && (pane = OverlayPanes.FromControlName(rawPane)) is null)
                    return Err(PaneOverlayError.InvalidPane);
                return _actions.SetSessionOverlayVisibility(request.Target, request.Args?.Window, pane, mode);
            }
            case Command.SessionBackground:
                return DispatchSessionBackground(request);
            case Command.SessionText:
                return DispatchSessionText(request);
            default:
                throw new InvalidOperationException($"unexpected session surface command: {request.Cmd}");
        }
    }

    private async Task<ControlResponse> DispatchAppCommand(ControlRequest request)
    {
        switch (request.Cmd)
        {
            case Command.FontInc:
                return DispatchFont(request, "increase_font_size:1");
            case Command.FontDec:
                return DispatchFont(request, "decrease_font_size:1");
            case Command.FontReset:
                return DispatchFont(request, "reset_font_size");
            case Command.Quick:
                return _actions.SetQuickTerminal(request.Args?.Mode);
            case Command.KeymapReload:
                return _actions.ReloadKeymap();
            case Command.KeymapList:
                return _actions.ListKeymap();
            case Command.HooksReload:
                return RecentRefusal(request) ?? _actions.ReloadHooks();
            case Command.HooksList:
                return RecentRefusal(request) ?? _actions.ListHooks();
            case Command.KeymapRun:
                return request.Args?.Name is { Length: > 0 } name
                    ? await _actions.RunCustomCommand(name, request.Target, request.Args.Window)
                    : Err("keymap.run requires a command name");
            case Command.ConfigReload:
                return _actions.ReloadGhosttyConfig();
            case Command.Notify:
            {
                if (request.Args?.Body is not { Length: > 0 } body)
                    return Err("notify requires a body");
                return _actions.SendNotification(request.Target, request.Args?.Window,
                    request.Args?.Title, body);
            }
            case Command.ThemeSet:
                return _actions.SetTheme(request.Args);
            case Command.ThemeList:
                return _actions.ListThemes();
            case Command.IconList:
                return _actions.ListIcons();
            case Command.Sidebar:
            {
                var mode = ControlToggleModes.Parse(request.Args?.Mode, onToken: "show", offToken: "hide");
                if (mode is null)
                    return Err($"invalid sidebar mode: {request.Args?.Mode ?? "toggle"}");
                return _actions.SetSidebarVisibility(mode.Value);
            }
            case Command.SidebarMode:
            {
                var mode = ControlSidebarViewModes.Parse(request.Args?.Mode);
                if (mode is null)
                    return Err($"invalid sidebar mode: {request.Args?.Mode ?? "toggle"}");
                return _actions.SetSidebarViewMode(mode.Value);
            }
            case Command.SidebarFlaggedLayout:
            {
                var mode = ControlFlaggedLayoutModes.Parse(request.Args?.Mode);
                if (mode is null)
                    return Err($"invalid flagged layout: {request.Args?.Mode ?? "toggle"}");
                return _actions.SetFlaggedViewLayout(mode.Value);
            }
            case Command.SidebarExpand:
                return _actions.ExpandSidebar(request.Args?.Window);
            case Command.SidebarCollapse:
                return _actions.CollapseSidebar(request.Args?.Window);
            case Command.RestoreClear:
                return _actions.ClearRestoreCommands();
            case Command.RestoreCapture:
                return _actions.CaptureRestoreCommands();
            case Command.Version:
                return _actions.AppVersion();
            case Command.SidebarWidth:
            {
                if (request.Args?.SidebarWidth is not { } points || !double.IsFinite(points))
                    return Err("sidebar.width requires a width in points");
                return _actions.SetSidebarWidth(points, request.Args?.Window);
            }
            default:
                throw new InvalidOperationException($"unexpected app command: {request.Cmd}");
        }
    }

    /// <summary>The quick-terminal input/read commands, async because the app side polls briefly for
    /// the surface to mount + realize after quick show (the twin of session.type/session.text).</summary>
    private async Task<ControlResponse> DispatchQuickCommand(ControlRequest request)
    {
        switch (request.Cmd)
        {
            case Command.QuickType:
            {
                if (request.Args?.Text is not { } text)
                    return Err("quick.type requires text");
                if (NulRejection(text) is { } nul)
                    return nul;
                return await _actions.TypeQuick(text);
            }
            case Command.QuickText:
            {
                var all = request.Args?.All ?? false;
                var lines = request.Args?.Lines;
                if (all && lines is not null)
                    return Err("use either --all or --lines, not both");
                if (lines is <= 0)
                    return Err("--lines must be greater than 0");
                return await _actions.ReadQuickText(all, lines);
            }
            default:
                throw new InvalidOperationException($"unexpected quick command: {request.Cmd}");
        }
    }

    private ControlResponse DispatchSessionBackground(ControlRequest request)
    {
        // The args bag is normalized into the option struct here so the app-side adapter stays a small
        // fixed-arity signature rather than a 10-parameter dispatch.
        if (request.Args?.Fit is { } fit && !WatermarkConfig.IsValidFit(fit))
            return Err($"invalid fit: {fit} (contain|cover|stretch|none)");
        if (request.Args?.Position is { } position && !WatermarkConfig.IsValidPosition(position))
            return Err($"invalid position: {position}");
        if (request.Args?.Opacity is { } opacity && !WatermarkConfig.IsValidOpacity(opacity))
            return Err($"invalid opacity: {SwiftDouble(opacity)} (0.0-1.0)");
        BackgroundWatermark? watermark;
        switch (request.Args?.Mode)
        {
            case "image":
            {
                if (request.Args?.Path is not { Length: > 0 } path)
                    return Err("session.background image requires a path");
                if (!WatermarkConfig.IsValidImagePath(path))
                    return Err("image path must not contain control characters");
                watermark = new BackgroundWatermark
                {
                    Kind = WatermarkKind.Image, ImagePath = path, Opacity = request.Args?.Opacity,
                    Fit = request.Args?.Fit is { } f ? WatermarkFits.FromWire(f) : null,
                    Position = request.Args?.Position is { } p ? WatermarkPositions.FromWire(p) : null,
                    Repeats = request.Args?.Repeats,
                };
                break;
            }
            case "text":
            {
                if (request.Args?.Text is not { Length: > 0 } text)
                    return Err("session.background text requires text");
                if (WatermarkConfig.TextElementCount(text) > WatermarkConfig.MaxTextLength)
                    return Err($"session.background text too long (max {WatermarkConfig.MaxTextLength} characters)");
                if (request.Args?.Color is { } textColor && !WatermarkConfig.IsValidColorHex(textColor))
                    return Err($"invalid color: {textColor} (#rrggbb)");
                watermark = new BackgroundWatermark
                {
                    Kind = WatermarkKind.Text, Text = text, ColorHex = request.Args?.Color,
                    Opacity = request.Args?.Opacity,
                    Fit = request.Args?.Fit is { } f ? WatermarkFits.FromWire(f) : null,
                    Position = request.Args?.Position is { } p ? WatermarkPositions.FromWire(p) : null,
                };
                break;
            }
            case "color":
            {
                // No per-call opacity: a solid color honors the window translucency set in Settings.
                if (request.Args?.Color is not { Length: > 0 } color)
                    return Err("session.background color requires a color");
                if (!WatermarkConfig.IsValidColorHex(color))
                    return Err($"invalid color: {color} (#rrggbb)");
                watermark = new BackgroundWatermark { Kind = WatermarkKind.Color, ColorHex = color };
                break;
            }
            case "clear":
            case null:
                watermark = null;
                break;
            default:
                return Err($"invalid background mode: {request.Args?.Mode} (image|text|color|clear)");
        }
        if (!TryParsePane(request.Args?.Pane, out var pane, out var paneRejection))
            return paneRejection;
        return _actions.SetSessionBackground(request.Target, request.Args?.Window,
            new ControlSessionBackgroundOptions(watermark, pane));
    }

    private ControlResponse DispatchFont(ControlRequest request, string action)
    {
        if (SurfacePaneRejection(request.Args?.Pane) is { } badPane)
            return badPane;
        return _actions.Font(request.Target, request.Args?.Window, CanonicalSurfacePane(request.Args?.Pane), action);
    }

    private ControlResponse DispatchSessionText(ControlRequest request)
    {
        if (BufferExtentRejection(request) is { } badExtent)
            return badExtent;
        if (SurfacePaneRejection(request.Args?.Pane) is { } badPane)
            return badPane;
        return _actions.ReadSessionText(request.Target, request.Args?.Window,
            new ControlSessionTextOptions(CanonicalSurfacePane(request.Args?.Pane), request.Args?.All ?? false,
                request.Args?.Lines, request.Args?.PaneId));
    }

    private ControlResponse DispatchSessionOverlayText(ControlRequest request)
    {
        if (BufferExtentRejection(request) is { } badExtent)
            return badExtent;
        OverlayPane? pane = null;
        if (request.Args?.Pane is { } rawPane && (pane = OverlayPanes.FromControlName(rawPane)) is null)
            return Err(PaneOverlayError.InvalidPane);
        return _actions.ReadSessionOverlayText(request.Target, request.Args?.Window,
            new ControlSessionOverlayTextOptions(pane, request.Args?.All ?? false, request.Args?.Lines));
    }

    /// <summary>The --all/--lines checks shared by session.text and session.overlay.text.</summary>
    private static ControlResponse? BufferExtentRejection(ControlRequest request)
    {
        if ((request.Args?.All ?? false) && request.Args?.Lines is not null)
            return Err("use either --all or --lines, not both");
        if (request.Args?.Lines is <= 0)
            return Err("--lines must be greater than 0");
        return null;
    }

    private async Task<ControlResponse> DispatchWindowCommand(ControlRequest request)
    {
        switch (request.Cmd)
        {
            case Command.WindowNew:
                return _actions.WindowNew(request.Args?.Name, request.Args?.Minimized ?? false);
            case Command.WindowList:
                return _actions.WindowList();
            case Command.WindowSelect:
                return await _actions.WindowSelect(request.Target);
            case Command.WindowClose:
                return await _actions.WindowClose(request.Target);
            case Command.WindowRename:
            {
                if (Session.TrimmedOrNull(request.Args?.Name) is not { } name)
                    return Err("window.rename requires a name");
                return _actions.WindowRename(request.Target, name);
            }
            case Command.WindowDelete:
                return _actions.WindowDelete(request.Target);
            case Command.WindowResize:
            {
                if (request.Args?.Width is not { } width || request.Args?.Height is not { } height
                    || width <= 0 || height <= 0)
                    return Err("window.resize requires positive width and height");
                return _actions.WindowResize(request.Target, width, height);
            }
            case Command.WindowMove:
            {
                if (request.Args?.X is not { } x || request.Args?.Y is not { } y)
                    return Err("window.move requires x and y");
                return _actions.WindowMove(request.Target, x, y, request.Args?.Display);
            }
            case Command.WindowZoom:
                return _actions.WindowZoom(request.Target);
            case Command.WindowFullscreen:
                return _actions.WindowFullscreen(request.Target);
            case Command.WindowMinimize:
            {
                if (ControlToggleModes.Parse(request.Args?.Mode) is not { } mode)
                    return Err($"invalid window minimize mode: {request.Args?.Mode ?? "toggle"}");
                return _actions.WindowMinimize(request.Target, mode);
            }
            case Command.WindowGo:
            {
                if (WorkspaceNavigations.FromWire(request.Args?.To) is not { } direction)
                    return Err("window.go requires --to next|prev");
                return await _actions.WindowGo(direction);
            }
            default:
                throw new InvalidOperationException($"unexpected window command: {request.Cmd}");
        }
    }

    /// <summary>
    /// The dashboard overlay is host-free-validated here. The open path needs at least one id (or
    /// --mru) and at most one font flag; --close takes no id, --mru, or font flag; a --font-size must
    /// be finite and positive; --mru cannot be combined with explicit ids (but composes with the font
    /// flags). The 9-cell cap is NOT applied here: the cap counts PANES, which needs the store, so it
    /// lives host-side behind SetDashboard; this only forwards the raw ids.
    /// </summary>
    private ControlResponse DispatchDashboard(ControlRequest request)
    {
        var args = request.Args;
        var targets = args?.Targets ?? Array.Empty<string>();
        var fontSize = args?.FontSize;
        var autoSize = args?.AutoSize ?? false;
        var mru = args?.Mru ?? false;

        if (args?.Close == true)
        {
            if (targets.Length != 0 || mru || fontSize is not null || autoSize)
                return Err("dashboard --close takes no ids, --mru, or font options");
            return _actions.SetDashboard(Array.Empty<string>(), args?.Window, close: true,
                new DashboardFontMode.Untouched(), mru: false);
        }

        if (fontSize is not null && autoSize)
            return Err("dashboard: --font-size is mutually exclusive with --auto-size");
        if (fontSize is { } size && (!double.IsFinite(size) || size <= 0))
            return Err("dashboard --font-size must be a positive number");
        DashboardFontMode fontMode = autoSize
            ? new DashboardFontMode.Auto()
            : fontSize is { } fixedSize
                ? new DashboardFontMode.Fixed(fixedSize)
                : new DashboardFontMode.Untouched();
        if (mru)
        {
            // --mru supplies the members host-side from the window's recency, so it takes no explicit
            // ids; the font flags still apply.
            if (targets.Length != 0)
                return Err("dashboard --mru cannot be combined with explicit session ids");
            return _actions.SetDashboard(Array.Empty<string>(), args?.Window, close: false, fontMode, mru: true);
        }
        if (targets.Length == 0)
            return Err("dashboard requires at least one session id");
        // Malformed pane grammar fails the whole request; a well-formed ref that misses is a soft
        // unresolved note host-side.
        if (targets.FirstOrDefault(t => DashboardTarget.Parse(t) is null) is { } invalid)
            return Err($"dashboard: invalid session id '{invalid}' — use <id>, <id>:left, or <id>:right");
        return _actions.SetDashboard(targets, args?.Window, close: false, fontMode, mru: false);
    }

    /// <summary>Swift's default Double interpolation for error messages: an integral value keeps a
    /// trailing .0 (2 → "2.0"), a fractional one prints the shortest round-trip form.</summary>
    private static string SwiftDouble(double value)
    {
        if (double.IsFinite(value) && value == Math.Truncate(value) && Math.Abs(value) < 1e15)
            return ((long)value).ToString(CultureInfo.InvariantCulture) + ".0";
        return value.ToString("R", CultureInfo.InvariantCulture);
    }
}
