namespace AgTerm.Xterm.Tests;

// MainWindow is a WinUI type the test project does not compile, so these tests pin in its source that a
// workspace palette closes with its workspace, also when the workspace goes while the palette opens: the
// snapshot that drops it can arrive before the window records the palette's target.
public sealed class WorkspacePaletteCloseSourceTests
{
    private const string Check = "CloseWorkspacePalettesWithoutWorkspace();";

    [Fact]
    public void Each_selection_snapshot_closes_a_workspace_palette_whose_workspace_is_gone()
    {
        var window = Source();
        var check = MethodBody(window, "private void CloseWorkspacePalettesWithoutWorkspace()");

        Assert.Contains(Check, MethodBody(window, "private void PresentPaneThemes("), StringComparison.Ordinal);
        Assert.Contains("!_paneThemes.HasWorkspace(workspaceId)", check, StringComparison.Ordinal);
        Assert.Contains("_paletteTransitions.RunAsync(() => CloseWorkspaceThemePaletteAsync(workspaceId))", check, StringComparison.Ordinal);
        Assert.Contains("!_paneThemes.HasWorkspace(iconWorkspaceId)", check, StringComparison.Ordinal);
        Assert.Contains("_paletteTransitions.RunAsync(() => CloseWorkspaceIconPaletteAsync(iconWorkspaceId))", check, StringComparison.Ordinal);
    }

    [Fact]
    public void The_theme_palette_checks_its_workspace_again_once_it_is_open()
    {
        var open = MethodBody(Source(), "private async Task OpenWorkspaceThemePaletteAsync(");

        AssertAfter(open, "await PresentPaletteAsync(host, snapshot, workspaceId, CancellationToken.None);", Check);
    }

    [Fact]
    public void The_icon_palette_checks_its_workspace_again_once_it_is_open()
    {
        var open = MethodBody(Source(), "private async Task OpenWorkspaceIconPaletteAsync(");

        AssertAfter(open, "IconPaletteOverlay.Open(opening.CurrentIcon);", Check);
    }

    private static void AssertAfter(string body, string first, string then)
    {
        var at = body.IndexOf(first, StringComparison.Ordinal);
        Assert.True(at >= 0, $"{first} not found");
        Assert.True(body.IndexOf(then, at, StringComparison.Ordinal) > at, $"{then} not found after {first}");
    }

    private static string MethodBody(string source, string signature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, $"{signature} not found");
        var end = source.IndexOf("\n    }", start, StringComparison.Ordinal);
        return source[start..end];
    }

    private static string Source()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AgTerm.slnx"))) dir = dir.Parent;
        var root = dir?.FullName ?? throw new InvalidOperationException("repo root not found");
        return File.ReadAllText(Path.Combine(root, "src", "AgTerm.App", "MainWindow.xaml.cs"));
    }
}
