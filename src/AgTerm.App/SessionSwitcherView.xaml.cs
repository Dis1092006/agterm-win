using AgTerm.Xterm;
using AgTerm.Core.Model;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace AgTerm.App;

/// <summary>The Ctrl-Tab switcher's overlay: the candidates as name over "workspace · detail" rows, the
/// highlighted one marked. It only draws; SessionSwitcher holds the state.</summary>
public sealed partial class SessionSwitcherView : UserControl
{
    private const double IdealWidth = 460;
    private const double TopFraction = 0.12;

    private InterfaceMetrics _metrics = new(AppSettings.DefaultInterfaceFontSize);
    private double _terminalAreaInset;

    public SessionSwitcherView()
    {
        InitializeComponent();
        SizeChanged += (_, e) => ApplyLayout(e.NewSize.Width, e.NewSize.Height);
    }

    /// <summary>The width a sidebar takes from the left of the window; the panel sits in the middle of the rest.</summary>
    public void SetTerminalAreaInset(double inset)
    {
        _terminalAreaInset = inset;
        ApplyLayout(ActualWidth, ActualHeight);
    }

    private void ApplyLayout(double availableWidth, double availableHeight)
    {
        var width = _metrics.FittedPanelWidth(IdealWidth, availableWidth, _terminalAreaInset);
        SwitcherPanel.Width = width;
        SwitcherPanel.Margin = new Thickness(
            PaletteLayout.PanelLeft(width, availableWidth, _terminalAreaInset), availableHeight * TopFraction, 0, 0);
        RowsScroller.MaxHeight = InterfaceMetrics.FittedPanelHeight(availableHeight, TopFraction)
            - SwitcherPanel.Padding.Top - SwitcherPanel.Padding.Bottom;
    }

    public void SetPanelBackground(Brush? background)
    {
        if (background is null)
            SwitcherPanel.ClearValue(Border.BackgroundProperty);
        else
            SwitcherPanel.Background = background;
    }

    public void Show(IReadOnlyList<TitleBarRecentSession> candidates, int index, AppSettings settings)
    {
        _metrics = new InterfaceMetrics(settings.EffectiveInterfaceFontSize);
        Rows.Children.Clear();
        for (var i = 0; i < candidates.Count; i++)
            Rows.Children.Add(Row(candidates[i], selected: i == index, settings));
        Visibility = Visibility.Visible;
        ApplyLayout(ActualWidth, ActualHeight);
        if (index < 0 || index >= Rows.Children.Count)
            return;
        // a row has no position to scroll to before the layout runs
        UpdateLayout();
        Rows.Children[index].StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false });
    }

    public void Hide()
    {
        Visibility = Visibility.Collapsed;
        Rows.Children.Clear();
    }

    private Border Row(TitleBarRecentSession session, bool selected, AppSettings settings)
    {
        var text = new StackPanel { Spacing = 1 };
        text.Children.Add(new TextBlock
        {
            Text = session.Title,
            FontSize = _metrics.Base,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        text.Children.Add(new TextBlock
        {
            Text = session.Subtitle,
            FontSize = _metrics.Secondary,
            Opacity = 0.7,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        var indicator = session.Indicator;
        var presentation = new PaletteItemViewModel(session.Id.ToString("D"), session.Title, session.Subtitle,
            status: indicator.Status, statusColor: indicator.Color, statusShape: indicator.Shape);
        presentation.RefreshIndicator(indicator, settings);
        var content = new Grid { ColumnSpacing = 10 };
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        content.Children.Add(text);
        var glyph = new SessionStatusGlyph
        {
            ShapeData = presentation.GlyphData,
            ColorHex = presentation.StatusColor,
            Shown = presentation.HasStatusGlyph,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(glyph, 1);
        content.Children.Add(glyph);
        var row = new Border
        {
            Style = (Style)Resources[selected ? "SwitcherSelectedRowStyle" : "SwitcherRowStyle"],
            Padding = new Thickness(_metrics.Scaled(12), _metrics.Scaled(6), _metrics.Scaled(12), _metrics.Scaled(6)),
            Child = content,
        };
        AutomationProperties.SetName(row, presentation.AutomationName);
        if (selected)
            AutomationProperties.SetItemStatus(row, "Selected");
        return row;
    }
}
