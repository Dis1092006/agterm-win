using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using AgTerm.Core.Input;
using AgTerm.Core.Model;

namespace AgTerm.Xterm;

public enum SearchDirection
{
    Next,
    Prev,
}

/// <summary>One search step's result: whether a match was selected, and the "N of M" numbers
/// (index is 0-based from the search addon; -1 when unknown).</summary>
public readonly record struct SearchOutcome(bool Found, int Index, int Count);

/// <summary>
/// One pane's handle on the shared terminal page (bridge v2): pty output feeds in, keystrokes/
/// resizes/OSC reports come out as events, and buffer reads (text/selection/search) run as script
/// evaluations — all addressed by this pane's id. Created by XtermPage.OpenTerminalAsync; thread-
/// affine to the WebView2 UI thread, like the seam itself.
/// </summary>
public sealed class XtermTerminal
{
    /// <summary>For strings embedded in scripts: plain \" instead of &#92;u0022 — both are valid JS,
    /// this one stays readable in logs/tests.</summary>
    internal static readonly JsonSerializerOptions ScriptLiteral = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private XtermPage _page;
    private readonly string _pane;

    internal XtermTerminal(XtermPage page, string paneId, int cols, int rows)
    {
        _page = page;
        _pane = JsonSerializer.Serialize(paneId, ScriptLiteral); // pre-quoted script literal
        PaneId = paneId;
        Cols = cols;
        Rows = rows;
    }

    /// <summary>The page that renders this terminal now.</summary>
    internal XtermPage Page => _page;

    /// <summary>From now on this handle addresses the pane of the same id on another page.</summary>
    internal void MoveTo(XtermPage page) => _page = page;

    /// <summary>The pane id addressing this terminal in the page (also the surface's spawn token).</summary>
    public string PaneId { get; }

    public int Cols { get; private set; }

    public int Rows { get; private set; }

    /// <summary>User keystrokes from xterm (onData), verbatim — already encoded by the engine:
    /// Enter is CR, and under a pushed kitty keyboard protocol keys carry their CSI u form
    /// (Shift+Enter becomes ESC [13;2u), which is what makes it distinguishable from Enter.</summary>
    public event Action<string>? DataReceived;

    /// <summary>A keydown that the pane passed to xterm, classified as an interrupt, a submit or plain typing.</summary>
    public event Action<StatusKeystroke>? UserKeystroke;

    /// <summary>A keydown passed to xterm, as the page read it. The journal pairs it with the next data message.</summary>
    public event Action<string, string, bool, bool, bool, bool>? KeyTyped;

    /// <summary>The page is about to send the data of a paste.</summary>
    public event Action? Pasted;

    /// <summary>The terminal switched between the normal and the alternate screen; the argument is true for the alternate one.</summary>
    public event Action<bool>? BufferChanged;

    /// <summary>The layout chord of the current manifest generation was pressed, with the line as the page read it.</summary>
    public event Action<LayoutStep, LineSnapshot>? LayoutStepRequested;

    /// <summary>The fit addon recomputed cols/rows — forward to ConPTY resize.</summary>
    public event Action<int, int>? Resized;

    /// <summary>OSC 0/1/2 title report.</summary>
    public event Action<string>? TitleChanged;

    /// <summary>OSC 7 / OSC 9;9 cwd report, already parsed to a local path.</summary>
    public event Action<string>? CwdChanged;

    /// <summary>The pane's directory: the last cwd report, else the directory it started in.</summary>
    public string? Cwd { get; private set; }

    /// <summary>Records the directory the pane's program starts in, which stands until the shell reports one
    /// (upstream seeds scratchCwd the same way, 82910bb8, #981).</summary>
    public void SetStartDirectory(string? directory) => Cwd ??= directory;

    public event Action<TerminalOscReport>? TerminalNotificationReceived;

    public event Action? TerminalFocused;

    /// <summary>Raw VT output from the pty → xterm.write (base64 over the message channel;
    /// xterm decodes UTF-8 itself, so chunk boundaries inside a rune are safe).</summary>
    public void FeedOutput(ReadOnlyMemory<byte> chunk) =>
        _page.PostJson(JsonSerializer.Serialize(new
        {
            type = "output",
            paneId = PaneId,
            data = Convert.ToBase64String(chunk.Span),
        }));

    /// <summary>Shows recorded output on a page that just opened this pane, each part at the grid
    /// it was written for. The page repeats no reply to the program's queries and no notification; it reports
    /// the last title and directory and the screen in use, which may have changed while no page was alive.</summary>
    internal void Replay(IReadOnlyList<ReplaySegment> segments) =>
        _page.PostJson(JsonSerializer.Serialize(new
        {
            type = "replay",
            paneId = PaneId,
            cols = Cols,
            rows = Rows,
            segments = segments.Select(segment => new
            {
                cols = segment.Cols,
                rows = segment.Rows,
                data = Convert.ToBase64String(segment.Output),
            }),
        }));

    public void SetFontSize(double px) =>
        _page.PostJson(JsonSerializer.Serialize(new { type = "options", paneId = PaneId, fontSize = px }));

    public async Task<string> ReadTextAsync(bool all, int? lines)
    {
        var result = await _page.ExecuteScriptAsync(
            $"agterm.text({_pane}, {(all ? "true" : "false")}, {(lines?.ToString() ?? "null")})")
            .ConfigureAwait(false);
        return DecodeString(result) ?? "";
    }

    /// <summary>The cursor's zero-based column (xterm buffer.active.cursorX); null for an unknown pane.</summary>
    public async Task<int?> ReadCursorColumnAsync()
    {
        var result = await _page.ExecuteScriptAsync($"agterm.cursorColumn({_pane})").ConfigureAwait(false);
        return result == "null" ? null : JsonSerializer.Deserialize<int>(result);
    }

    public async Task<string> GetSelectionAsync() =>
        DecodeString(await _page.ExecuteScriptAsync($"agterm.selection({_pane})").ConfigureAwait(false)) ?? "";

    public Task SelectAllAsync() => _page.ExecuteScriptAsync($"agterm.selectAll({_pane})");

    /// <summary>The full buffer as VT sequences (serialize addon) — the restore/persistence read.</summary>
    public async Task<string> SerializeAsync() =>
        DecodeString(await _page.ExecuteScriptAsync($"agterm.serialize({_pane})").ConfigureAwait(false)) ?? "";

    /// <summary>The normal-screen buffer as VT sequences without terminal modes — what is saved at
    /// shutdown and written back into the pane after a relaunch.</summary>
    public async Task<string> SerializeForRestoreAsync() =>
        DecodeString(await _page.ExecuteScriptAsync($"agterm.serializeForRestore({_pane})").ConfigureAwait(false)) ?? "";

    public async Task<SearchOutcome> SearchAsync(string needle, SearchDirection direction)
    {
        var script = $"agterm.search({_pane}, {JsonSerializer.Serialize(needle, ScriptLiteral)}, " +
                     $"{JsonSerializer.Serialize(direction == SearchDirection.Prev ? "prev" : "next", ScriptLiteral)})";
        var result = await _page.ExecuteScriptAsync(script).ConfigureAwait(false);
        var outcome = JsonSerializer.Deserialize<SearchResultDto>(result);
        return new SearchOutcome(outcome?.Found ?? false, outcome?.Index ?? -1, outcome?.Count ?? 0);
    }

    public Task SearchCloseAsync() => _page.ExecuteScriptAsync($"agterm.searchClose({_pane})");

    /// <summary>Paste text through xterm (bracketed-paste aware — the terminal-mode-correct route,
    /// unlike raw pty writes).</summary>
    public Task PasteAsync(string text) =>
        _page.ExecuteScriptAsync($"agterm.paste({_pane}, {JsonSerializer.Serialize(text, ScriptLiteral)})");

    /// <summary>Apply a font size and refit; returns the size xterm actually holds.</summary>
    public async Task<double> SetFontSizeAsync(double px)
    {
        var result = await _page.ExecuteScriptAsync(
            $"agterm.setFontSize({_pane}, {px.ToString(System.Globalization.CultureInfo.InvariantCulture)})")
            .ConfigureAwait(false);
        return result == "null" ? 0 : JsonSerializer.Deserialize<double>(result);
    }

    public Task FocusAsync() => _page.ExecuteScriptAsync($"agterm.focus({_pane})");

    internal void HandleMessage(BridgeMessage msg)
    {
        switch (msg.Type)
        {
            case "userKeystroke" when msg is { Key: { } key, Code: { } code }:
                var modifiers = KeyModifiers.None;
                if (msg.Ctrl == true) modifiers |= KeyModifiers.Control;
                if (msg.Meta == true) modifiers |= KeyModifiers.Command;
                if (msg.Alt == true) modifiers |= KeyModifiers.Option;
                if (msg.Shift == true) modifiers |= KeyModifiers.Shift;
                KeyTyped?.Invoke(code, key, msg.Shift == true, msg.Ctrl == true, msg.Alt == true, msg.Meta == true);
                UserKeystroke?.Invoke(InterruptKeystroke.Classify(code, key, modifiers));
                break;
            case "pasted":
                Pasted?.Invoke();
                break;
            case "bufferChanged" when msg.Alternate is { } alternate:
                BufferChanged?.Invoke(alternate);
                break;
            case "layoutStep" when IsCurrentGeneration(msg.Generation)
                    && ParseStep(msg.Step) is { } step && msg.TextBeforeCursor is { } textBeforeCursor
                    && msg.LineWrapped is { } lineWrapped:
                LayoutStepRequested?.Invoke(step, new LineSnapshot(textBeforeCursor, lineWrapped));
                break;
            case "data" when msg.Data is not null:
                DataReceived?.Invoke(msg.Data);
                break;
            case "resize" when msg is { Cols: { } cols, Rows: { } rows }:
                Cols = cols;
                Rows = rows;
                Resized?.Invoke(cols, rows);
                break;
            case "title" when msg.Title is not null:
                TitleChanged?.Invoke(msg.Title);
                break;
            case "cwd" when msg.Uri is not null:
                ReportDirectory(CwdReport.Parse(msg.Uri));
                break;
            case "replayedCwds" when msg.Uris is { } uris:
                ReportDirectory(uris.Select(CwdReport.Parse).LastOrDefault(path => path is not null));
                break;
            case "terminalNotification" when msg is { Identifier: { } identifier, Data: { } data, Focused: { } focused }:
                TerminalNotificationReceived?.Invoke(new(identifier, data, focused, msg.Oversized == true));
                break;
            case "terminalFocused":
                TerminalFocused?.Invoke();
                break;
        }
    }

    private void ReportDirectory(string? path)
    {
        if (path is null) return;
        Cwd = path;
        CwdChanged?.Invoke(path);
    }

    /// <summary>A step from a manifest the page has since replaced was chosen by chords that no longer mean it.</summary>
    private bool IsCurrentGeneration(long? generation) => generation == _page.HotkeyGeneration;

    private static LayoutStep? ParseStep(string? step) => step switch
    {
        "convert" => LayoutStep.Convert,
        "revert" => LayoutStep.Revert,
        _ => null,
    };

    /// <summary>ExecuteScriptAsync returns the value JSON-encoded; a JS string arrives quoted.</summary>
    private static string? DecodeString(string jsonResult) =>
        jsonResult == "null" ? null : JsonSerializer.Deserialize<string>(jsonResult);

    private sealed record SearchResultDto
    {
        [JsonPropertyName("found")] public bool Found { get; init; }
        [JsonPropertyName("index")] public int Index { get; init; }
        [JsonPropertyName("count")] public int Count { get; init; }
    }
}
