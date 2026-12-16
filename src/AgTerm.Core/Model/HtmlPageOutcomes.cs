using System.Text.Json.Serialization;
using AgTerm.Core.Protocol;

namespace AgTerm.Core.Model;

/// <summary>Where a page stands: still open, answered, or closed without an answer.</summary>
[JsonConverter(typeof(HtmlPageOutcomeStateConverter))]
public enum HtmlPageOutcomeState { Pending, Submitted, Dismissed }

public sealed class HtmlPageOutcomeStateConverter : WireEnumConverter<HtmlPageOutcomeState>
{
    public HtmlPageOutcomeStateConverter() : base(
        (HtmlPageOutcomeState.Pending, "pending"), (HtmlPageOutcomeState.Submitted, "submitted"),
        (HtmlPageOutcomeState.Dismissed, "dismissed"))
    {
    }
}

/// <summary>The wire payload of session.overlay.result --page (upstream ControlHtmlPageOutcome, 8cfd0a54).
/// Value is set only when the page submitted, and may be empty.</summary>
public sealed record ControlHtmlPageOutcome(
    [property: JsonPropertyName("pageID")] string PageId,
    [property: JsonPropertyName("outcome")] HtmlPageOutcomeState Outcome,
    [property: JsonPropertyName("value")] string? Value = null);

/// <summary>
/// How each HTML page ended, keyed by page id rather than by slot, so a caller blocked on a page reads
/// the answer after the page, its session or its window are gone (upstream HtmlPageOutcomes, 8cfd0a54).
/// One per process, as upstream: every window's store writes here. Open pages bound the pending set;
/// finished outcomes keep the most recent RetainedLimit.
/// </summary>
public sealed class HtmlPageOutcomes
{
    public static HtmlPageOutcomes Shared { get; } = new();

    internal const int RetainedLimit = 32;

    private readonly Lock _gate = new();
    private readonly HashSet<Guid> _pending = [];
    private readonly List<(Guid Id, ControlHtmlPageOutcome Outcome)> _finished = [];

    internal void Register(Guid id)
    {
        lock (_gate) _pending.Add(id);
    }

    /// <summary>Answers a pending page; false when it is not waiting, so the first answer stands.</summary>
    internal bool Submit(Guid id, string value) =>
        Finish(id, new ControlHtmlPageOutcome(Wire(id), HtmlPageOutcomeState.Submitted, value));

    internal void Dismiss(Guid id) => Finish(id, new ControlHtmlPageOutcome(Wire(id), HtmlPageOutcomeState.Dismissed));

    public ControlHtmlPageOutcome? Outcome(Guid id)
    {
        lock (_gate)
        {
            if (_pending.Contains(id)) return new ControlHtmlPageOutcome(Wire(id), HtmlPageOutcomeState.Pending);
            for (var i = _finished.Count - 1; i >= 0; i--)
                if (_finished[i].Id == id) return _finished[i].Outcome;
            return null;
        }
    }

    /// <summary>The session.overlay.result --page reply for page id.</summary>
    public ControlResponse Response(Guid id) =>
        Outcome(id) is { } outcome
            ? new ControlResponse { Ok = true, Result = new ControlResult { PageOutcome = outcome } }
            : new ControlResponse { Ok = false, Error = OverlayHtmlError.UnknownPage };

    /// <summary>The reply for a page id as the wire carries it: an id that is not a hyphenated UUID is
    /// refused before any lookup.</summary>
    public ControlResponse Response(string pageId) =>
        Guid.TryParseExact(pageId, "D", out var id)
            ? Response(id)
            : new ControlResponse { Ok = false, Error = OverlayHtmlError.InvalidPageId };

    private bool Finish(Guid id, ControlHtmlPageOutcome outcome)
    {
        lock (_gate)
        {
            if (!_pending.Remove(id)) return false;
            _finished.Add((id, outcome));
            if (_finished.Count > RetainedLimit) _finished.RemoveRange(0, _finished.Count - RetainedLimit);
            return true;
        }
    }

    private static string Wire(Guid id) => id.ToString("D").ToUpperInvariant();
}
