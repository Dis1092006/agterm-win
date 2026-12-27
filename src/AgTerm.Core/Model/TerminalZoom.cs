using AgTerm.Core.Protocol;

namespace AgTerm.Core.Model;

/// <summary>A session's addressable terminal surfaces. Wire raw values: left, right, scratch, overlay,
/// overlay-left, overlay-right (the primary/split panes report their user-facing side names).</summary>
public enum TerminalZoomSurface { Primary, Split, Scratch, Overlay, OverlayLeft, OverlayRight }

public static class TerminalZoomSurfaces
{
    /// <summary>Declaration order, mirroring Swift CaseIterable.allCases.</summary>
    public static readonly IReadOnlyList<TerminalZoomSurface> AllCases = new[]
    {
        TerminalZoomSurface.Primary, TerminalZoomSurface.Split,
        TerminalZoomSurface.Scratch, TerminalZoomSurface.Overlay,
        TerminalZoomSurface.OverlayLeft, TerminalZoomSurface.OverlayRight,
    };

    /// <summary>The zoom surface of the overlay over this pane.</summary>
    public static TerminalZoomSurface ZoomSurface(this OverlayPane pane) =>
        pane == OverlayPane.Left ? TerminalZoomSurface.OverlayLeft : TerminalZoomSurface.OverlayRight;

    /// <summary>The Swift rawValue.</summary>
    public static string WireName(this TerminalZoomSurface surface) => surface switch
    {
        TerminalZoomSurface.Primary => "left",
        TerminalZoomSurface.Split => "right",
        TerminalZoomSurface.Scratch => "scratch",
        TerminalZoomSurface.Overlay => "overlay",
        TerminalZoomSurface.OverlayLeft => "overlay-left",
        TerminalZoomSurface.OverlayRight => "overlay-right",
        _ => throw new ArgumentOutOfRangeException(nameof(surface)),
    };

    /// <summary>The pane role whose slot the surface names; null for the overlays, which have no pane id.</summary>
    public static StatusPane? PaneRole(this TerminalZoomSurface surface) => surface switch
    {
        TerminalZoomSurface.Primary => StatusPane.Left,
        TerminalZoomSurface.Split => StatusPane.Right,
        TerminalZoomSurface.Scratch => StatusPane.Scratch,
        _ => null,
    };

    /// <summary>The control-name parse, accepting both the side names and the role aliases.</summary>
    public static TerminalZoomSurface? FromControlName(string controlName) => controlName switch
    {
        "left" or "top" or "primary" => TerminalZoomSurface.Primary,
        "right" or "bottom" or "split" => TerminalZoomSurface.Split,
        "scratch" => TerminalZoomSurface.Scratch,
        "overlay" => TerminalZoomSurface.Overlay,
        "overlay-left" => TerminalZoomSurface.OverlayLeft,
        "overlay-right" => TerminalZoomSurface.OverlayRight,
        _ => null,
    };

    /// <summary>Whether the surface slot is addressable in this session (a hidden scratch or split
    /// included). A hidden overlay is not, so hiding a zoomed one ends the zoom.</summary>
    public static bool IsAvailable(this TerminalZoomSurface surface, Session session) => surface switch
    {
        TerminalZoomSurface.Primary =>
            !(session.Surface is null && session.SplitSurface is not null && session.SplitFocused),
        TerminalZoomSurface.Split => session.HasSplit || session.SplitSurface is not null,
        TerminalZoomSurface.Scratch => session.ScratchActive || session.ScratchSurface is not null,
        TerminalZoomSurface.Overlay => session.ProgramOverlayVisible,
        TerminalZoomSurface.OverlayLeft =>
            session.PaneOverlayVisible(OverlayPane.Left) && !session.PaneOverlayIsHtml(OverlayPane.Left),
        TerminalZoomSurface.OverlayRight =>
            session.PaneOverlayVisible(OverlayPane.Right) && !session.PaneOverlayIsHtml(OverlayPane.Right),
        _ => throw new ArgumentOutOfRangeException(nameof(surface)),
    };

    /// <summary>Whether the surface is the one holding keyboard focus. The predicates are mutually
    /// exclusive per case; under a page none holds.</summary>
    public static bool IsActive(this TerminalZoomSurface surface, Session session)
    {
        var uncovered = !session.CoverOverlayVisible && !session.ScratchActive;
        return surface switch
        {
            TerminalZoomSurface.Primary =>
                uncovered && session.FocusedPane == OverlayPane.Left && !session.PaneOverlayVisible(OverlayPane.Left),
            TerminalZoomSurface.Split =>
                uncovered && session.FocusedPane == OverlayPane.Right && !session.PaneOverlayVisible(OverlayPane.Right),
            TerminalZoomSurface.Scratch => !session.CoverOverlayVisible && session.ScratchActive,
            TerminalZoomSurface.Overlay => session.ProgramOverlayVisible,
            TerminalZoomSurface.OverlayLeft =>
                uncovered && session.FocusedPane == OverlayPane.Left && session.PaneOverlayVisible(OverlayPane.Left)
                && !session.PaneOverlayIsHtml(OverlayPane.Left),
            TerminalZoomSurface.OverlayRight =>
                uncovered && session.FocusedPane == OverlayPane.Right && session.PaneOverlayVisible(OverlayPane.Right)
                && !session.PaneOverlayIsHtml(OverlayPane.Right),
            _ => throw new ArgumentOutOfRangeException(nameof(surface)),
        };
    }

    /// <summary>Whether the surface is currently rendered on screen.</summary>
    public static bool IsVisible(this TerminalZoomSurface surface, Session session) => surface switch
    {
        TerminalZoomSurface.Primary =>
            PaneVisible(OverlayPane.Left, session) && !session.PaneOverlayVisible(OverlayPane.Left),
        TerminalZoomSurface.Split =>
            PaneVisible(OverlayPane.Right, session) && !session.PaneOverlayVisible(OverlayPane.Right),
        TerminalZoomSurface.Scratch => !session.CoverOverlayVisible && session.ScratchActive,
        TerminalZoomSurface.Overlay => session.ProgramOverlayVisible,
        TerminalZoomSurface.OverlayLeft =>
            PaneVisible(OverlayPane.Left, session) && session.PaneOverlayVisible(OverlayPane.Left)
            && !session.PaneOverlayIsHtml(OverlayPane.Left),
        TerminalZoomSurface.OverlayRight =>
            PaneVisible(OverlayPane.Right, session) && session.PaneOverlayVisible(OverlayPane.Right)
            && !session.PaneOverlayIsHtml(OverlayPane.Right),
        _ => throw new ArgumentOutOfRangeException(nameof(surface)),
    };

    private static bool PaneVisible(OverlayPane pane, Session session) =>
        !session.CoverOverlayVisible && !session.ScratchActive && session.RendersPane(pane);
}

/// <summary>The stable control address of one surface: surface:&lt;SESSION-UUID&gt;:&lt;kind&gt;.</summary>
public readonly record struct TerminalSurfaceId(Guid SessionId, TerminalZoomSurface Surface)
{
    public string RawValue =>
        $"surface:{SessionId.ToString("D").ToUpperInvariant()}:{Surface.WireName()}";

    public override string ToString() => RawValue;

    /// <summary>Parses the surface:&lt;uuid&gt;:&lt;kind&gt; form; null for anything else.</summary>
    public static TerminalSurfaceId? FromRawValue(string rawValue)
    {
        var parts = rawValue.Split(':');
        if (parts.Length != 3 || parts[0] != "surface") return null;
        if (!Guid.TryParseExact(parts[1], "D", out var sessionId)) return null;
        var surface = TerminalZoomSurfaces.FromControlName(parts[2]);
        if (surface is null) return null;
        return new TerminalSurfaceId(sessionId, surface.Value);
    }
}

/// <summary>The zoom target: one session surface, or the quick terminal.</summary>
public abstract record TerminalZoomTarget
{
    private TerminalZoomTarget()
    {
    }

    public sealed record Session(Guid SessionId, TerminalZoomSurface Surface) : TerminalZoomTarget;

    public sealed record Quick : TerminalZoomTarget;

    public string ControlId => this switch
    {
        Session s => new TerminalSurfaceId(s.SessionId, s.Surface).RawValue,
        Quick => "quick",
        _ => throw new InvalidOperationException(),
    };
}

/// <summary>Per-window zoom state: which surface (if any) is maximized over the whole window.</summary>
public sealed class TerminalZoomController
{
    private TerminalZoomTarget? _target;

    public TerminalZoomTarget? Target
    {
        get => _target;
        private set
        {
            if (_target == value) return;
            _target = value;
            Changed?.Invoke();
        }
    }

    /// <summary>Raised when the target changes, under the window's lock.</summary>
    public event Action? Changed;

    public Func<TerminalZoomTarget?>? TargetResolver { get; set; }

    public void Toggle()
    {
        Target = Target is not null ? null : TargetResolver?.Invoke();
    }

    public void Set(ControlToggleMode mode, TerminalZoomTarget? newTarget)
    {
        switch (mode)
        {
            case ControlToggleMode.On:
                if (newTarget is not null) Target = newTarget;
                break;
            case ControlToggleMode.Off:
                if (newTarget is not null)
                {
                    if (Target == newTarget) Target = null;
                }
                else
                {
                    Target = null;
                }
                break;
            case ControlToggleMode.Toggle:
                if (newTarget is null)
                {
                    Target = null;
                    return;
                }
                Target = Target == newTarget ? null : newTarget;
                break;
        }
    }

    public void Clear() => Target = null;

    /// <summary>A bare zoom resolves inside its window, never to the detached quick panel.</summary>
    public static TerminalZoomTarget? ResolveTarget(AppStore store, bool quickTerminalVisible)
    {
        if (store.ActiveSession is not { } session) return null;
        // isActive holds for at most one case; under a page none does, so a page leaves nothing to zoom
        foreach (var surface in TerminalZoomSurfaces.AllCases)
        {
            if (surface.IsActive(session)) return new TerminalZoomTarget.Session(session.Id, surface);
        }
        return null;
    }

    public static bool IsTargetValid(TerminalZoomTarget target, AppStore store, bool quickTerminalVisible)
    {
        switch (target)
        {
            case TerminalZoomTarget.Quick:
                return false;
            case TerminalZoomTarget.Session s:
                var session = store.SessionWithId(s.SessionId);
                return session is not null && s.Surface.IsAvailable(session);
            default:
                return false;
        }
    }
}
