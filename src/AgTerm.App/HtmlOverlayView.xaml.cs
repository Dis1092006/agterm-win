using AgTerm.Core.Model;
using AgTerm.Xterm;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace AgTerm.App;

/// <summary>A page on a pane to show, at the pane's rectangle in the overlay area. Wash is the opacity of
/// the wash over a page that is not in use.</summary>
public sealed record PaneFrameRequest(Guid Id, HtmlOverlayStrip Strip, HtmlOverlayTheme Theme, PaneRect Rect, double Wash);

/// <summary>
/// The selected session's pages: the page in the session's overlay slot, in one frame sized as the slot
/// asks, and the pages on its panes, each in its own frame over its pane. It holds a web view control
/// for every live page, so a page survives session switches. A page on a pane keeps its own frame for
/// life: when the pane moves, the frame moves with it. It only draws; the window wires its buttons to
/// the store and the page registry.
/// </summary>
public sealed partial class HtmlOverlayView : UserControl
{
    private readonly Dictionary<Guid, HtmlPageFrame> _paneFrames = [];
    private Dictionary<Guid, PaneFrameRequest> _panes = [];
    private bool _hideShown;
    private bool _canHide = true;
    private int? _sizePercent;
    private OverlayPointSize _points;
    private double _chrome;

    public HtmlOverlayView()
    {
        InitializeComponent();
        Wire(SessionFrame);
        SizeChanged += (_, _) => PlaceSession();
    }

    /// <summary>A strip button asked for a history or hand-off action on its page.</summary>
    public event Action<Guid, HtmlNavigation>? NavigateRequested;

    public event Action<Guid>? ReloadRequested;

    public event Action<Guid>? CopyLinkRequested;

    public event Action<Guid>? HideRequested;

    public event Action<Guid>? CloseRequested;

    /// <summary>A press on a strip outside its buttons.</summary>
    public event Action? StripPressed;

    /// <summary>A page control took or lost the keyboard focus.</summary>
    public event Action? PageFocusChanged;

    /// <summary>Whether the strips offer Hide. It follows the title bar's overlay button, which is the
    /// way back to a hidden page.</summary>
    public bool HideShown
    {
        get => _hideShown;
        set
        {
            _hideShown = value;
            SessionFrame.HideShown = value && _canHide;
            foreach (var frame in _paneFrames.Values) frame.HideShown = value;
        }
    }

    /// <summary>The page in the session's frame, or null while that frame is hidden.</summary>
    public Guid? ShownPage => SessionFrame.ShownPage;

    /// <summary>Whether page id is on screen, in the session's frame or over a pane.</summary>
    public bool IsOnScreen(Guid id) => SessionFrame.ShownPage == id || _panes.ContainsKey(id);

    /// <summary>A new control for page id, in its frame and in the tree, for the page view to take over.
    /// A page on a pane gets a frame of its own. A web page keeps the browser's opaque canvas: a web app
    /// styled against it would lose its background on the theme's.</summary>
    public WebView2 AddControl(Guid id, HtmlOverlayTheme theme, bool opaque, bool pane)
    {
        var control = new WebView2
        {
            DefaultBackgroundColor = opaque ? Colors.White : HtmlPageFrame.Parse(theme.Background),
        };
        AutomationProperties.SetAutomationId(control, "htmlOverlay.page");
        control.GotFocus += (_, _) => PageFocusChanged?.Invoke();
        control.LostFocus += (_, _) => PageFocusChanged?.Invoke();
        if (!pane)
        {
            SessionFrame.Host(id, control, opaque);
            return control;
        }
        var frame = new HtmlPageFrame { Visibility = Visibility.Collapsed, HideShown = _hideShown };
        Wire(frame);
        frame.Host(id, control, opaque);
        _paneFrames[id] = frame;
        // under the session's frame, which covers the panes
        Area.Children.Insert(0, frame);
        if (_panes.TryGetValue(id, out var request)) ShowPane(frame, request);
        RefreshVisibility();
        return control;
    }

    public void RemoveControl(Guid id)
    {
        if (_paneFrames.Remove(id, out var frame))
        {
            frame.Unhost(id);
            Area.Children.Remove(frame);
        }
        else
        {
            SessionFrame.Unhost(id);
        }
        RefreshVisibility();
    }

    /// <summary>Whether focused is one of the page controls.</summary>
    public bool HoldsFocus(object? focused) => FocusedPage(focused) is not null;

    /// <summary>The page whose control is focused.</summary>
    public Guid? FocusedPage(object? focused)
    {
        if (focused is not WebView2) return null;
        if (SessionFrame.PageOf(focused) is { } id) return id;
        foreach (var frame in _paneFrames.Values)
            if (frame.PageOf(focused) is { } paneId) return paneId;
        return null;
    }

    /// <summary>Gives the keyboard to page id, once its control exists.</summary>
    public void FocusPage(Guid id) => SessionFrame.FocusPage(id);

    /// <summary>Shows page id in the session's frame, sized as the overlay slot asks. A page companion's
    /// page cannot hide: nothing is under it.</summary>
    public void Present(Guid id, HtmlOverlayStrip strip, HtmlOverlayTheme theme, int? sizePercent,
                        OverlayPointSize points, double chrome, bool canHide)
    {
        _canHide = canHide;
        SessionFrame.HideShown = _hideShown && canHide;
        (_sizePercent, _points, _chrome) = (sizePercent, points, chrome);
        SessionFrame.Show(id, strip, theme);
        RefreshVisibility();
        PlaceSession();
    }

    public void Conceal()
    {
        SessionFrame.Conceal();
        RefreshVisibility();
    }

    /// <summary>Shows the listed pages over their panes and hides every other page on a pane.</summary>
    public void PresentPanes(IReadOnlyList<PaneFrameRequest> panes)
    {
        _panes = panes.ToDictionary(request => request.Id);
        foreach (var (id, frame) in _paneFrames)
        {
            if (_panes.TryGetValue(id, out var request))
                ShowPane(frame, request);
            else if (frame.ShownPage is not null)
                frame.Conceal();
        }
        RefreshVisibility();
    }

    /// <summary>Redraws page id's strip and failure view from its latest report, wherever it is shown.</summary>
    public void Update(Guid id, HtmlOverlayStrip strip)
    {
        if (SessionFrame.ShownPage == id)
            SessionFrame.Update(strip);
        else if (_paneFrames.TryGetValue(id, out var frame) && frame.ShownPage == id)
            frame.Update(strip);
    }

    private static void ShowPane(HtmlPageFrame frame, PaneFrameRequest request)
    {
        frame.Show(request.Id, request.Strip, request.Theme, request.Wash);
        frame.Place(request.Rect.X, request.Rect.Y, request.Rect.Width, request.Rect.Height, floating: false);
    }

    private void RefreshVisibility() =>
        Visibility = SessionFrame.ShownPage is not null || _paneFrames.Values.Any(frame => frame.ShownPage is not null)
            ? Visibility.Visible
            : Visibility.Collapsed;

    private void PlaceSession()
    {
        if (SessionFrame.ShownPage is null) return;
        var (x, y, width, height) = HtmlOverlayStrip.PanelFrame((ActualWidth, ActualHeight), _sizePercent, _points, _chrome);
        SessionFrame.Place(x, y, width, height, floating: _sizePercent is not null);
    }

    private void Wire(HtmlPageFrame frame)
    {
        frame.NavigateRequested += (id, navigation) => NavigateRequested?.Invoke(id, navigation);
        frame.ReloadRequested += id => ReloadRequested?.Invoke(id);
        frame.CopyLinkRequested += id => CopyLinkRequested?.Invoke(id);
        frame.HideRequested += id => HideRequested?.Invoke(id);
        frame.CloseRequested += id => CloseRequested?.Invoke(id);
        frame.StripPressed += () => StripPressed?.Invoke();
    }
}