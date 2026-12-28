using AgTerm.Core.Model;

namespace AgTerm.Xterm;

/// <summary>A surface whose process does not live in the terminal page, so it can move to a new page
/// when the old one is gone.</summary>
public interface IReattachableSurface
{
    string? PaneToken { get; }

    /// <summary>False once the surface is being torn down.</summary>
    bool CanReattach { get; }

    /// <summary>Opens the pane on <paramref name="page"/> under the same token and shows its output
    /// there. Must run on the WebView2 UI thread.</summary>
    Task ReattachAsync(XtermPage page, TerminalTheme? theme);
}
