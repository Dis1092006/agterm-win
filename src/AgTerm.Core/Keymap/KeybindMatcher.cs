namespace AgTerm.Core.Keymap;

/// <summary>The outcome kind of feeding one chord to a <see cref="KeybindMatcher"/>.</summary>
public enum MatchResultKind
{
    /// <summary>The pending prefix plus this chord exactly matches a bound keybind; the matcher has reset.</summary>
    Fired,
    /// <summary>The pending prefix plus this chord is a strict prefix of some longer bind; the
    /// matcher is now waiting for the next chord (the leader is armed).</summary>
    Armed,
    /// <summary>No bind starts with the pending prefix plus this chord; the matcher has reset.</summary>
    Unmatched,
}

/// <summary>The outcome of feeding one chord: the kind plus the fired bind's id (Fired only).</summary>
public readonly record struct MatchResult(MatchResultKind Kind, Guid Id = default)
{
    public static MatchResult Fired(Guid id) => new(MatchResultKind.Fired, id);
    public static readonly MatchResult Armed = new(MatchResultKind.Armed);
    public static readonly MatchResult Unmatched = new(MatchResultKind.Unmatched);
}

/// <summary>
/// The leader/sequence state machine that turns a stream of chords into command fires. Built from a
/// list of (keybind, id) pairs, it holds the chords typed so far as a pending prefix. Deadline-free:
/// the leader timeout that abandons a half-typed sequence is driven host-side via Reset() (the same
/// call Esc makes). No timers, no UI.
///
/// A sequence whose id is in the repeating set leaves its prefix live after it fires: the last chord of any
/// repeating sequence under that prefix fires again alone. The window is not <see cref="IsArmed"/>, because
/// a chord it does not know is matched afresh instead of being swallowed. Reset() closes it too.
/// </summary>
public sealed class KeybindMatcher
{
    private readonly List<(Chord[] Keybind, Guid Id)> _binds;
    private readonly HashSet<Guid> _repeating;
    private List<Chord> _pending = new();
    private Chord[] _repeatPrefix = [];

    public KeybindMatcher(IEnumerable<(Chord[] Keybind, Guid Id)> binds, IEnumerable<Guid>? repeating = null)
    {
        _binds = binds.ToList();
        _repeating = (repeating ?? []).ToHashSet();
    }

    /// <summary>Whether a sequence is partway through (a leader is armed) — gates the host's timeout
    /// timer and on-screen hint.</summary>
    public bool IsArmed => _pending.Count > 0;

    /// <summary>Whether a fired repeating sequence still holds its prefix live.</summary>
    public bool IsRepeating => _repeatPrefix.Length > 0;

    /// <summary>Whether this chord would fire a repeating sequence through the live prefix.</summary>
    public bool IsRepeatTail(Chord chord) => RepeatTarget(_repeatPrefix, chord) is not null;

    /// <summary>
    /// Feed one chord. An exact match fires (and resets); a strict prefix arms (keeps the pending
    /// prefix); anything else is unmatched (and resets). When armed, a chord that completes no bind
    /// resets so the caller can pass it through to the terminal — UNLESS that chord is itself a
    /// fresh leader, in which case the matcher re-arms on it (re-pressing a leader mid-sequence
    /// restarts the sequence rather than abandoning it).
    /// </summary>
    public MatchResult Advance(Chord chord)
    {
        if (IsRepeating)
        {
            if (RepeatTarget(_repeatPrefix, chord) is { } again) return MatchResult.Fired(again);
            _repeatPrefix = [];
        }

        var candidate = _pending.Append(chord).ToArray();

        foreach (var bind in _binds)
        {
            if (bind.Keybind.SequenceEqual(candidate))
            {
                _pending = new List<Chord>();
                if (candidate.Length > 1 && _repeating.Contains(bind.Id)) _repeatPrefix = candidate[..^1];
                return MatchResult.Fired(bind.Id);
            }
        }

        if (_binds.Any(b => IsStrictPrefix(candidate, b.Keybind)))
        {
            _pending = candidate.ToList();
            return MatchResult.Armed;
        }

        // the extended prefix matches nothing; if the chord on its own is a fresh leader (or an
        // exact single-chord bind), restart from it instead of dropping the press.
        if (IsArmed)
        {
            _pending = new List<Chord>();
            return Advance(chord);
        }

        _pending = new List<Chord>();
        return MatchResult.Unmatched;
    }

    /// <summary>Clear the pending prefix and the repeat window (Esc or the host-side timeout).</summary>
    public void Reset()
    {
        _pending = new List<Chord>();
        _repeatPrefix = [];
    }

    private Guid? RepeatTarget(Chord[] prefix, Chord chord)
    {
        if (prefix.Length == 0) return null;
        Chord[] candidate = [.. prefix, chord];
        foreach (var bind in _binds)
        {
            if (_repeating.Contains(bind.Id) && bind.Keybind.SequenceEqual(candidate)) return bind.Id;
        }
        return null;
    }

    private static bool IsStrictPrefix(Chord[] prefix, Chord[] keybind) =>
        prefix.Length < keybind.Length && keybind.Take(prefix.Length).SequenceEqual(prefix);
}
