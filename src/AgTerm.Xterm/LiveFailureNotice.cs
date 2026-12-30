namespace AgTerm.Xterm;

/// <summary>A failure for the window's error banner. <paramref name="Terminal"/> is set when the failure
/// is one terminal that did not start: the banner closes when that terminal starts after all.</summary>
public sealed record LiveFailureNotice(string Title, string Message, LiveTerminalKey? Terminal = null);

/// <summary>One terminal of a session: its main pane, split, scratch or an overlay.</summary>
public readonly record struct LiveTerminalKey(Guid SessionId, LiveSurfaceKind Kind);
