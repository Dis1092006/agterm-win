namespace AgTerm.Xterm.Tests;

// SidebarRowViewModel and the views are WinUI types the test project does not compile, so these
// tests pin the wiring in their source. Upstream draws every workspace row alike, with a
// square.grid.2x2 icon, and its outline indents the sessions one level.
public sealed class SidebarRowNestingSourceTests
{
    [Fact]
    public void An_inactive_workspace_row_is_not_dimmed()
    {
        Assert.DoesNotContain("LabelOpacity", Source("SidebarRowViewModel.cs"), StringComparison.Ordinal);
        Assert.DoesNotContain("LabelOpacity", Source("SidebarView.xaml"), StringComparison.Ordinal);
    }

    [Fact]
    public void A_new_reveal_scrolls_the_selected_row_into_view_after_the_selection_sync()
    {
        var apply = Between(Source("SidebarView.xaml.cs"), "public void Apply(SidebarSnapshot snapshot)", "private void RefreshRealizedRowAutomationNames()");
        var sync = apply.IndexOf("SyncSelection(snapshot);", StringComparison.Ordinal);
        var reveal = apply.IndexOf("ScrollRevealedSelection(snapshot);", StringComparison.Ordinal);
        Assert.True(sync >= 0 && reveal > sync, "the reveal scroll follows the selection sync");

        var scroll = Between(Source("SidebarView.xaml.cs"), "private void ScrollRevealedSelection(SidebarSnapshot snapshot)", "\n    }");
        Assert.Contains("if (_revealGeneration == snapshot.RevealGeneration) return;", scroll, StringComparison.Ordinal);
        Assert.Contains("_revealGeneration = snapshot.RevealGeneration;", scroll, StringComparison.Ordinal);
        Assert.Contains("RowsList.ScrollIntoView(", scroll, StringComparison.Ordinal);
    }

    [Fact]
    public void A_drag_resting_on_a_collapsed_workspace_runs_the_spring_load()
    {
        var view = Source("SidebarView.xaml.cs");
        var over = Between(view, "private void OnListDragOver(object sender, DragEventArgs e)", "\n    }");
        Assert.Contains("SpringHover(", over, StringComparison.Ordinal);
        var hover = Between(view, "private void SpringHover(Guid? workspace)", "\n    }");
        Assert.Contains("_springLoad.Hover(", hover, StringComparison.Ordinal);

        // DragLeave bubbles up from the rows, so only a pointer outside the list ends the spring load
        var leave = Between(view, "private void OnListDragLeave(object sender, DragEventArgs e)", "\n    }");
        Assert.Contains("if (IsOutsideList(e.GetPosition(RowsList))) _springLoad.Cancel();", leave, StringComparison.Ordinal);

        var drop = Between(view, "private async void OnListDrop(object sender, DragEventArgs e)", "\n    }");
        Assert.Contains("_springLoad.Finish(", drop, StringComparison.Ordinal);

        var completed = Between(view, "private void OnDragItemsCompleted(ListViewBase sender, DragItemsCompletedEventArgs args)", "\n    }");
        Assert.Contains("_springLoad.Cancel();", completed, StringComparison.Ordinal);

        Assert.Contains("DispatcherQueue.CreateTimer()", view, StringComparison.Ordinal);
    }

    [Fact]
    public void Row_content_is_indented_by_the_kind_of_row_and_whether_it_nests()
    {
        var model = Source("SidebarRowViewModel.cs");
        var view = Source("SidebarView.xaml.cs");

        Assert.Contains("new(8 + SidebarRowIndent.Of(Kind, _nested, SidebarRowIcon.IsShown(Kind, _settings), _row.ParentId is not null), 0, 8, 0)",
            Between(model, "public Thickness ContentMargin =>", ";"), StringComparison.Ordinal);
        Assert.Contains("new SidebarRowViewModel(row, _settings, snapshot.Mode, snapshot.RendersWorkspaceRows,", view, StringComparison.Ordinal);
    }

    // upstream ae558e69: the parent row folds on its own chevron, since a click on the row selects it
    [Fact]
    public void A_parent_row_folds_its_companions_with_a_button_in_the_indent()
    {
        var chevron = Between(Source("SidebarView.xaml"), "<Button Click=\"OnCompanionsChevronClick\"", "</Button>");
        Assert.Contains("Visibility=\"{x:Bind CompanionsChevronVisibility, Mode=OneWay}\"", chevron, StringComparison.Ordinal);
        Assert.Contains("AutomationProperties.Name=\"{x:Bind ChevronAutomationName, Mode=OneWay}\"", chevron, StringComparison.Ordinal);
        Assert.Contains("Glyph=\"{x:Bind Chevron, Mode=OneWay}\"", chevron, StringComparison.Ordinal);

        var click = Between(Source("SidebarView.xaml.cs"), "private void OnCompanionsChevronClick(", "\n    }");
        Assert.Contains("ToggleCompanionsCollapse(row.Id)", click, StringComparison.Ordinal);
    }

    [Fact]
    public void A_folded_parent_shows_the_companion_marker_next_to_its_own_badge()
    {
        var marker = Between(Source("SidebarView.xaml"), "AutomationProperties.AutomationId=\"companion-marker\"", ">");
        Assert.Contains("Visibility=\"{x:Bind CompanionMarkerVisibility, Mode=OneWay}\"", marker, StringComparison.Ordinal);
        Assert.Contains("ToolTipService.ToolTip=\"{x:Bind CompanionMarkerText, Mode=OneWay}\"", marker, StringComparison.Ordinal);

        var raised = Between(Source("SidebarRowViewModel.cs"), "public void Update(", "internal static SolidColorBrush BrushFrom");
        foreach (var name in new[] { "CompanionsChevronVisibility", "CompanionMarkerVisibility", "CompanionMarkerText" })
            Assert.Contains($"nameof({name})", raised, StringComparison.Ordinal);
    }

    [Fact]
    public void The_row_menu_offers_a_companion_and_the_view_reads_moves_from_the_drop_model()
    {
        var view = Source("SidebarView.xaml.cs");
        Assert.Contains("Item(\"New Companion\", () => _controller?.NewCompanion(row.Id))", view, StringComparison.Ordinal);
        Assert.Contains("if (!row.IsPage)\n                flyout.Items.Add(Item(\"Duplicate as Companion\", " +
            "() => DuplicateAsCompanionRequested?.Invoke(row.Id)));", view.ReplaceLineEndings("\n"), StringComparison.Ordinal);
        var window = Source("MainWindow.xaml.cs");
        Assert.Contains("[BuiltinAction.DuplicateCompanion] = Async(\n                HasSelectedTerminal,",
            window.ReplaceLineEndings("\n"), StringComparison.Ordinal);
        Assert.Contains("Sidebar.DuplicateAsCompanionRequested +=", window, StringComparison.Ordinal);
        Assert.Contains("DropModel.MoveTargets(targets)", view, StringComparison.Ordinal);
        Assert.Contains("point, _draggedSessions)", view, StringComparison.Ordinal);
    }

    [Fact]
    public void A_workspace_row_shows_a_grid_icon_before_its_name_in_the_theme_foreground()
    {
        var xaml = Source("SidebarView.xaml");
        var label = Between(xaml, "<Grid Grid.Column=\"1\" HorizontalAlignment=\"Left\" VerticalAlignment=\"Center\">",
            "Background=\"{x:Bind LabelBlockBackground, Mode=OneWay}\"");
        var icon = Between(label, "<Path Data=\"" + WorkspaceIconData + "\"", "</Path>");

        Assert.Contains("local:SidebarRowBrushes.Foreground=\"{x:Bind IconForeground, Mode=OneWay}\"", icon, StringComparison.Ordinal);
        Assert.Contains("Visibility=\"{x:Bind GridIconVisibility, Mode=OneWay}\"", icon, StringComparison.Ordinal);
        Assert.Contains("Margin=\"0,0,6,0\"", icon, StringComparison.Ordinal);
        Assert.Contains("<Setter Property=\"Stroke\" Value=\"{StaticResource SidebarSecondaryBrush}\" />", icon, StringComparison.Ordinal);
    }

    [Fact]
    public void A_workspace_icon_draws_in_the_slot_of_the_grid_with_the_secondary_text_color()
    {
        var xaml = Source("SidebarView.xaml");
        var label = Between(xaml, "<Grid Grid.Column=\"1\" HorizontalAlignment=\"Left\" VerticalAlignment=\"Center\">",
            "Background=\"{x:Bind LabelBlockBackground, Mode=OneWay}\"");
        var icon = Between(label, "<FontIcon", "</FontIcon>");

        Assert.Contains("Glyph=\"{x:Bind WorkspaceGlyph, Mode=OneWay}\"", icon, StringComparison.Ordinal);
        Assert.Contains("Visibility=\"{x:Bind WorkspaceGlyphVisibility, Mode=OneWay}\"", icon, StringComparison.Ordinal);
        Assert.Contains("FontFamily=\"{ThemeResource SymbolThemeFontFamily}\"", icon, StringComparison.Ordinal);
        Assert.Contains("FontSize=\"14\"", icon, StringComparison.Ordinal);
        Assert.Contains("Width=\"16\"", icon, StringComparison.Ordinal);
        Assert.Contains("Margin=\"0,0,6,0\"", icon, StringComparison.Ordinal);
        Assert.Contains("local:SidebarRowBrushes.Foreground=\"{x:Bind IconForeground, Mode=OneWay}\"", icon, StringComparison.Ordinal);
        Assert.Contains("<Setter Property=\"Foreground\" Value=\"{StaticResource SidebarSecondaryBrush}\" />", icon, StringComparison.Ordinal);
    }

    [Fact]
    public void The_view_model_asks_the_symbol_fonts_for_the_glyph_and_raises_the_three_names()
    {
        var model = Source("SidebarRowViewModel.cs");

        Assert.Contains("SidebarWorkspaceIcon.Glyph(_iconName, SymbolGlyphs.Has)", model, StringComparison.Ordinal);
        var raised = Between(model, "public void Update(", "internal static SolidColorBrush BrushFrom");
        Assert.Contains("nameof(WorkspaceGlyph)", raised, StringComparison.Ordinal);
        Assert.Contains("nameof(WorkspaceGlyphVisibility)", raised, StringComparison.Ordinal);
        Assert.Contains("nameof(GridIconVisibility)", raised, StringComparison.Ordinal);
    }

    [Fact]
    public void A_workspace_image_file_draws_in_the_slot_of_the_grid_at_16_px()
    {
        var xaml = Source("SidebarView.xaml");
        var label = Between(xaml, "<Grid Grid.Column=\"1\" HorizontalAlignment=\"Left\" VerticalAlignment=\"Center\">",
            "Background=\"{x:Bind LabelBlockBackground, Mode=OneWay}\"");
        var image = Between(label, "<Image", "/>");

        Assert.Contains("Source=\"{x:Bind WorkspaceImage, Mode=OneWay}\"", image, StringComparison.Ordinal);
        Assert.Contains("Visibility=\"{x:Bind WorkspaceImageVisibility, Mode=OneWay}\"", image, StringComparison.Ordinal);
        Assert.Contains("Width=\"16\"", image, StringComparison.Ordinal);
        Assert.Contains("Height=\"16\"", image, StringComparison.Ordinal);
        Assert.Contains("Margin=\"0,0,6,0\"", image, StringComparison.Ordinal);
    }

    [Fact]
    public void The_view_model_loads_the_image_at_16_px_and_draws_the_grid_when_it_fails()
    {
        var model = Source("SidebarRowViewModel.cs");

        Assert.Contains("SidebarWorkspaceIcon.KindOf(_iconName, SymbolGlyphs.Has, _imageFailed)", model, StringComparison.Ordinal);
        Assert.Contains("DecodePixelWidth = 16", model, StringComparison.Ordinal);
        // an SVG renders at the Image's size, which follows the display scale
        Assert.DoesNotContain("RasterizePixel", model, StringComparison.Ordinal);
        // a hand-edited snapshot can hold a URL; the row reads local files only
        Assert.Contains("|| !uri.IsFile", model, StringComparison.Ordinal);
        Assert.Contains(".ImageFailed +=", model, StringComparison.Ordinal);
        Assert.Contains(".OpenFailed +=", model, StringComparison.Ordinal);
        var raised = Between(model, "public void Update(", "internal static SolidColorBrush BrushFrom");
        Assert.Contains("nameof(WorkspaceImage)", raised, StringComparison.Ordinal);
        Assert.Contains("nameof(WorkspaceImageVisibility)", raised, StringComparison.Ordinal);
    }

    [Fact]
    public void The_session_icon_fill_follows_the_sidebar_mode()
    {
        Assert.Contains("SidebarSessionIcon.IsFilled(_row.Flagged, _mode)",
            Between(Source("SidebarRowViewModel.cs"), "public Brush IconFill =>", ";"), StringComparison.Ordinal);
    }

    [Fact]
    public void The_session_icon_shape_follows_the_split_its_axis_and_a_page()
    {
        Assert.Contains("SidebarSessionIcon.PathData(_row.HasSplit, _row.SplitAxis, _row.IsPage)",
            Between(Source("SidebarRowViewModel.cs"), "public string IconData =>", ";"), StringComparison.Ordinal);
    }

    [Fact]
    public void A_focused_workspace_grid_is_drawn_heavier_and_not_filled()
    {
        var model = Source("SidebarRowViewModel.cs");
        var icon = Between(Source("SidebarView.xaml"), "<Path Data=\"" + WorkspaceIconData + "\"", "</Path>");

        Assert.Contains("StrokeThickness=\"{x:Bind GridIconStrokeThickness, Mode=OneWay}\"", icon, StringComparison.Ordinal);
        Assert.DoesNotContain("Fill=", icon, StringComparison.Ordinal);
        Assert.DoesNotContain("GridIconFill", model, StringComparison.Ordinal);
        Assert.Contains("SidebarWorkspaceIcon.GridStrokeThickness(IsWorkspace && _row.Focused)",
            Between(model, "public double GridIconStrokeThickness =>", ";"), StringComparison.Ordinal);
        Assert.Contains("nameof(GridIconStrokeThickness)",
            Between(model, "public void Update(", "internal static SolidColorBrush BrushFrom"), StringComparison.Ordinal);
    }

    [Fact]
    public void A_palette_mark_binds_the_heavier_stroke_of_a_focused_workspace()
    {
        var mark = Between(Source("PaletteView.xaml"), "AutomationProperties.AutomationId=\"palette-mark\"", "</Grid>");

        Assert.Contains("StrokeThickness=\"{x:Bind MarkStrokeThickness, Mode=OneWay}\"", mark, StringComparison.Ordinal);
    }

    [Fact]
    public void A_rename_seeds_the_bare_name()
    {
        Assert.Contains("SidebarRenameSeed.Of(row.Row, _settings)",
            Between(Source("SidebarView.xaml.cs"), "private void BeginRename(SidebarRowViewModel row)", "row.IsEditing = true;"),
            StringComparison.Ordinal);
    }

    // Windows-only: a filled flag after the name, in the flag tint or the icon's untinted color
    [Fact]
    public void A_flagged_session_row_draws_a_flag_after_its_name()
    {
        var model = Source("SidebarRowViewModel.cs");
        var label = Between(Source("SidebarView.xaml"), "<Grid Grid.Column=\"1\" HorizontalAlignment=\"Left\" VerticalAlignment=\"Center\">",
            "<!-- lifecycle status");
        var flag = Between(label, "<Path Grid.Column=\"2\"", "</Path>");

        Assert.Contains("Data=\"" + FlagData + "\"", flag, StringComparison.Ordinal);
        Assert.Contains("local:SidebarRowBrushes.Foreground=\"{x:Bind FlagForeground, Mode=OneWay}\"", flag, StringComparison.Ordinal);
        Assert.Contains("local:SidebarRowBrushes.Fill=\"{x:Bind FlagForeground, Mode=OneWay}\"", flag, StringComparison.Ordinal);
        Assert.Contains("Visibility=\"{x:Bind FlagVisibility, Mode=OneWay}\"", flag, StringComparison.Ordinal);
        Assert.Contains("<Setter Property=\"Stroke\" Value=\"{StaticResource SidebarSecondaryBrush}\" />", flag, StringComparison.Ordinal);
        Assert.Contains("<Setter Property=\"Fill\" Value=\"{StaticResource SidebarSecondaryBrush}\" />", flag, StringComparison.Ordinal);
        Assert.Contains("SidebarSessionFlag.IsShown(Kind, _row.Flagged, _settings)",
            Between(model, "public Visibility FlagVisibility =>", ";"), StringComparison.Ordinal);
        Assert.Contains("_look.Tint.Flag is { } ink ? BrushFrom(ink) : RowForeground",
            Between(model, "public Brush? FlagForeground =>", ";"), StringComparison.Ordinal);
        var raised = Between(model, "public void Update(", "internal static SolidColorBrush BrushFrom");
        Assert.Contains("nameof(FlagVisibility)", raised, StringComparison.Ordinal);
        Assert.Contains("nameof(FlagForeground)", raised, StringComparison.Ordinal);
    }

    [Fact]
    public void The_row_brushes_set_and_clear_a_shape_fill()
    {
        var brushes = Source("SidebarRowBrushes.cs");

        Assert.Contains("\"Fill\",", brushes, StringComparison.Ordinal);
        Assert.Contains("Shape.FillProperty", brushes, StringComparison.Ordinal);
    }

    private const string FlagData = "M3.5,0.5 V14.5 M3.5,1.5 H13 L10.5,5 L13,8.5 H3.5 Z";

    private const string WorkspaceIconData =
        "M1.5,1.5 H6.5 V6.5 H1.5 Z M9.5,1.5 H14.5 V6.5 H9.5 Z M1.5,8.5 H6.5 V13.5 H1.5 Z M9.5,8.5 H14.5 V13.5 H9.5 Z";

    // the text from the first marker to the first end marker after it
    private static string Between(string source, string start, string end)
    {
        var from = source.IndexOf(start, StringComparison.Ordinal);
        Assert.True(from >= 0, $"{start} not found");
        var to = source.IndexOf(end, from, StringComparison.Ordinal);
        Assert.True(to >= 0, $"{end} not found after {start}");
        return source[from..to];
    }

    private static string Source(string appFile) =>
        File.ReadAllText(Path.Combine(FindRepoRoot(), "src", "AgTerm.App", appFile));

    private static string FindRepoRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory);
             directory is not null;
             directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "AgTerm.slnx")))
                return directory.FullName;
        }

        throw new DirectoryNotFoundException("Could not find the repository root.");
    }
}
