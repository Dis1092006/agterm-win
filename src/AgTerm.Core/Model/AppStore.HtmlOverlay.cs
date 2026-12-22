using AgTerm.Core.Protocol;

namespace AgTerm.Core.Model;

// A page in an overlay slot (upstream AppStore+HtmlOverlay.swift, 11fe64eb; pane pages c871d8ca): the
// session-wide slot or one pane's slot.
public sealed partial class AppStore
{
    /// <summary>Told once per page that it left its slot for good, so the app's web view goes with it
    /// (upstream HtmlOverlayReleases.onRelease).</summary>
    public Action<Guid>? HtmlOverlayReleased { get; set; }

    /// <summary>Told the page each time a reload of it is asked for, so the app's web view loads it
    /// again; upstream's view observes the page's revision instead.</summary>
    public Action<HtmlOverlay>? HtmlOverlayReloaded { get; set; }

    /// <summary>Opens a page in the session-wide slot (pane null) or one pane's slot, with the slot rules of
    /// OpenOverlay or OpenPaneOverlay: on the session slot a HUD yields and an occupied slot refuses; a pane
    /// slot refuses when occupied or not laid out, and leaves a HUD alone. NOT persisted.</summary>
    public HtmlOverlayOpenFailure? OpenHtmlOverlay(Guid sessionId, HtmlOverlay overlay, int? sizePercent,
                                                   OverlayPointSize points = default, string? backgroundColor = null,
                                                   OverlayPane? pane = null)
    {
        if (SessionWithId(sessionId) is not { } session) return HtmlOverlayOpenFailure.UnknownSession;
        if (pane is { } p)
        {
            if (session.PaneOverlay(p) is not null) return HtmlOverlayOpenFailure.AlreadyOpen;
            if (!session.RendersPane(p)) return HtmlOverlayOpenFailure.PaneNotVisible;
            session.SetPaneOverlayExitCode(null, p);
            session.SetPaneOverlay(new PaneOverlay("")
            {
                Html = overlay,
                BackgroundColor = backgroundColor,
                HoldsSessionCover = session.CoverOverlayActive,
            }, p);
            HtmlPageOutcomes.Shared.Register(overlay.Id);
            NotifySidebar();
            ScheduleTreeChanged();
            return null;
        }
        if (session.HudActive) CloseHudOf(session);
        if (session.OverlayActive) return HtmlOverlayOpenFailure.AlreadyOpen;
        session.OverlayExitCode = null;
        session.OverlaySizePercent = sizePercent is { } percent ? Math.Min(100, Math.Max(1, percent)) : null;
        session.OverlayPoints = sizePercent is null ? default : points;
        session.OverlayBackgroundColor = backgroundColor;
        session.HtmlOverlay = overlay;
        session.OverlayActive = true;
        HtmlPageOutcomes.Shared.Register(overlay.Id);
        NotifySidebar();
        ScheduleTreeChanged();
        return null;
    }

    /// <summary>Answers the page in the slot with value and closes it, as the page itself would
    /// (upstream submitHtmlOverlay, 8cfd0a54). The answer is recorded before the close, so the close
    /// does not record the page as dismissed.</summary>
    public HtmlOverlayCommandFailure? SubmitHtmlOverlay(Guid sessionId, OverlayPane? pane, string value)
    {
        var (page, failure) = PageIn(sessionId, pane);
        if (page is null) return failure;
        HtmlPageOutcomes.Shared.Submit(page.Id, value);
        if (pane is { } p) ClosePaneOverlay(sessionId, p);
        else CloseOverlay(sessionId);
        return null;
    }

    /// <summary>Why the slot pane addresses cannot take a page command; null when it holds a page.</summary>
    public HtmlOverlayCommandFailure? HtmlOverlayCommandFailure(Guid sessionId, OverlayPane? pane) =>
        PageIn(sessionId, pane).Failure;

    /// <summary>The page in the slot pane addresses, null when it holds none.</summary>
    public HtmlOverlay? HtmlOverlayPage(Guid sessionId, OverlayPane? pane) => PageIn(sessionId, pane).Page;

    /// <summary>Asks the app to reload the page, keeping the slot, its identity and the web view.</summary>
    public HtmlOverlayCommandFailure? ReloadHtmlOverlay(Guid sessionId, OverlayPane? pane,
                                                        HtmlReloadTarget target = HtmlReloadTarget.Original)
    {
        var (page, failure) = PageIn(sessionId, pane);
        if (page is null) return failure;
        page.ReloadRevision += 1;
        page.ReloadTarget = target;
        page.LoadState = HtmlLoadState.Loading;
        page.LoadError = null;
        if (target == HtmlReloadTarget.Original) page.Current = null;
        HtmlOverlayReloaded?.Invoke(page);
        return null;
    }

    /// <summary>Records what the web view reported for page id wherever its slot now is, a session
    /// hidden by an undoable close included. No-op once the page has left its slot.</summary>
    public void SetHtmlLoadState(Guid id, HtmlLoadState state, string? error)
    {
        if (PageWithId(id) is not { } page) return;
        page.LoadState = state;
        page.LoadError = error;
    }

    /// <summary>Records what the web view now shows, as SetHtmlLoadState does.</summary>
    public void SetHtmlPage(Guid id, HtmlPageInfo? info)
    {
        if (PageWithId(id) is { } page) page.Current = info;
    }

    /// <summary>The visible session and the slot (pane null for the session-wide one) that hold page id;
    /// null once the page left its slot.</summary>
    public (Session Session, OverlayPane? Pane)? HtmlOverlaySlot(Guid id)
    {
        foreach (var session in Workspaces.SelectMany(w => w.Sessions))
        {
            if (session.HtmlOverlayActive && session.HtmlOverlay!.Id == id) return (session, null);
            foreach (var pane in Enum.GetValues<OverlayPane>())
            {
                if (session.PaneOverlay(pane)?.Html?.Id == id) return (session, pane);
            }
        }
        return null;
    }

    /// <summary>Closes page id wherever its slot now is: the strip's close button, whose view cannot
    /// trust the pane it was built for after a swap.</summary>
    public bool CloseHtmlOverlay(Guid id) =>
        HtmlOverlaySlot(id) is { } slot
        && (slot.Pane is { } pane ? ClosePaneOverlay(slot.Session.Id, pane) : CloseOverlay(slot.Session.Id));

    /// <summary>Hides page id from its own strip with a page's scope: a pane page hides its pane, a
    /// session-wide page the session's overlays. False once the page left its slot.</summary>
    public bool HideHtmlOverlay(Guid id) =>
        HtmlOverlaySlot(id) is { } slot && SetOverlaysHidden(slot.Session.Id, slot.Pane, hidden: true) is null;

    /// <summary>The page id took the keyboard: a page on a pane focuses the pane it covers (upstream
    /// HtmlOverlayPage webView.onFocus). True when the focus moved.</summary>
    public bool FocusHtmlOverlayPane(Guid id)
    {
        if (HtmlOverlaySlot(id) is not { Pane: { } pane } slot) return false;
        var right = pane == OverlayPane.Right;
        if (slot.Session.SplitFocused == right) return false;
        slot.Session.SplitFocused = right;
        NotifySidebar();
        return true;
    }

    /// <summary>The tree's htmlOverlays for session: the session-wide page, then the left and right pane
    /// pages, each as its web view last reported it, with the page zoom the host gives.</summary>
    private static ControlHtmlOverlayNode[]? HtmlOverlayNodes(Session session, double? zoom)
    {
        var nodes = new List<ControlHtmlOverlayNode>();
        if (session.HtmlOverlayActive && session.HtmlOverlay is { } wide)
            nodes.Add(HtmlOverlayNode(wide, null, zoom, session.OverlayOutOfSight(null)));
        foreach (var pane in Enum.GetValues<OverlayPane>())
        {
            if (session.PaneOverlay(pane)?.Html is { } page)
                nodes.Add(HtmlOverlayNode(page, pane, zoom, session.OverlayOutOfSight(pane)));
        }
        return nodes.Count == 0 ? null : [.. nodes];
    }

    private static ControlHtmlOverlayNode HtmlOverlayNode(HtmlOverlay page, OverlayPane? pane, double? zoom, bool hidden)
    {
        string? file = null, cwd = null, url = null, image = null, markdown = null;
        switch (page.Source)
        {
            case HtmlSource.File source:
                (file, cwd) = (source.Path, source.GrantRoot);
                break;
            case HtmlSource.Url source:
                url = source.Address.OriginalString;
                break;
            case HtmlSource.Image source:
                image = source.Path;
                break;
            case HtmlSource.Markdown source:
                markdown = source.Path;
                break;
        }
        return new ControlHtmlOverlayNode
        {
            Pane = pane is { } p ? OverlayPanes.Wire(p) : null,
            File = file,
            Cwd = cwd,
            Url = url,
            Image = image,
            Markdown = markdown,
            State = page.LoadState.ToString().ToLowerInvariant(),
            Error = page.LoadError,
            Page = page.Current?.Page,
            Title = page.Current?.Title,
            CanGoBack = page.Current?.CanGoBack,
            CanGoForward = page.Current?.CanGoForward,
            Navigation = page.Navigation ? true : null,
            Javascript = page.Javascript,
            Chromeless = page.Chromeless,
            Persistent = page.Persistent,
            Browse = page.Browse,
            Zoom = zoom,
            Id = page.Id.ToString("D").ToUpperInvariant(),
            Hidden = hidden ? true : null,
        };
    }

    /// <summary>Empties the session-wide slot of its page, telling HtmlOverlayReleased once.</summary>
    private void ReleaseHtmlOverlayOf(Session session)
    {
        if (session.HtmlOverlay is not { } page) return;
        session.HtmlOverlay = null;
        ReleasePage(page);
    }

    /// <summary>Tells the app that the page in pane's slot is gone, before the slot is cleared. A page
    /// that moves with a swap or a promotion is not released.</summary>
    private void ReleasePanePageOf(Session session, OverlayPane pane)
    {
        if (session.PaneOverlay(pane)?.Html is { } page) ReleasePage(page);
    }

    private void ReleasePanePagesOf(Session session)
    {
        foreach (var pane in Enum.GetValues<OverlayPane>()) ReleasePanePageOf(session, pane);
    }

    private void ReleasePage(HtmlOverlay page)
    {
        HtmlPageOutcomes.Shared.Dismiss(page.Id);
        HtmlOverlayReleased?.Invoke(page.Id);
    }

    /// <summary>The --persistent pages on the saved browser store, a just-closed session that can
    /// still be restored included: browser.clear refuses while any is open.</summary>
    public int PersistentHtmlOverlayCount() =>
        Workspaces.SelectMany(w => w.Sessions)
                  .Concat(PendingCloseMemberSessions())
                  .SelectMany(PagesOf)
                  .Count(page => page is { Persistent: true, Source: HtmlSource.Url });

    private HtmlOverlay? PageWithId(Guid id) =>
        Workspaces.SelectMany(w => w.Sessions)
                  .Concat(PendingCloseMemberSessions())
                  .SelectMany(PagesOf)
                  .FirstOrDefault(page => page.Id == id);

    /// <summary>Every page a session holds: the session-wide one, then the left and right pane pages.</summary>
    private static IEnumerable<HtmlOverlay> PagesOf(Session session)
    {
        if (session.HtmlOverlay is { } wide) yield return wide;
        foreach (var pane in Enum.GetValues<OverlayPane>())
        {
            if (session.PaneOverlay(pane)?.Html is { } page) yield return page;
        }
    }

    private (HtmlOverlay? Page, HtmlOverlayCommandFailure? Failure) PageIn(Guid sessionId, OverlayPane? pane)
    {
        if (SessionWithId(sessionId) is not { } session) return (null, Model.HtmlOverlayCommandFailure.UnknownSession);
        if (pane is { } p)
        {
            if (session.PaneOverlay(p) is not { } slot) return (null, Model.HtmlOverlayCommandFailure.NoOverlay);
            return slot.Html is { } panePage ? (panePage, null) : (null, Model.HtmlOverlayCommandFailure.NotHtml);
        }
        if (!session.OverlayActive || session.HudActive)
            return (null, Model.HtmlOverlayCommandFailure.NoOverlay);
        return session.HtmlOverlay is { } page ? (page, null) : (null, Model.HtmlOverlayCommandFailure.NotHtml);
    }
}
