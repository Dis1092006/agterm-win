using AgTerm.Core.Model;

namespace AgTerm.Core.Tests.Model;

// upstream InterfaceMetricsTests (6b74787a); the default size is 14 here, so the scale is anchored at 14
public sealed class InterfaceMetricsTests
{
    [Fact]
    public void The_default_size_keeps_the_sizes_the_panels_had()
    {
        var metrics = new InterfaceMetrics(AppSettings.DefaultInterfaceFontSize);
        Assert.Equal((14, 12, 12, 11), (metrics.Base, metrics.Secondary, metrics.Shortcut, metrics.Badge));
        Assert.Equal(520, metrics.Scaled(520));
    }

    [Theory]
    [InlineData(99, 20)]
    [InlineData(2, 9)]
    public void A_stray_size_is_clamped(double size, double expected) =>
        Assert.Equal(expected, new InterfaceMetrics(size).Base);

    [Fact]
    public void Smaller_text_never_outgrows_the_title_or_drops_under_8()
    {
        for (var size = 9; size <= 20; size++)
        {
            var metrics = new InterfaceMetrics(size);
            Assert.All([metrics.Secondary, metrics.Shortcut, metrics.Badge], small => Assert.InRange(small, 8, metrics.Base));
        }
    }

    [Theory]
    [InlineData(14, 640, 221)]
    [InlineData(14, 740, 221)]
    [InlineData(14, 900, 451)]
    [InlineData(20, 900, 221)]
    [InlineData(20, 900, 561)]
    [InlineData(14, 900, 0)]
    public void A_fitted_panel_stays_inside_the_window(double size, double window, double inset)
    {
        var metrics = new InterfaceMetrics(size);
        foreach (var ideal in new[] { 520d, 460d })
        {
            var width = metrics.FittedPanelWidth(ideal, window, inset);
            var center = window / 2 + InterfaceMetrics.PanelOffset(width, window, inset);
            Assert.True(center - width / 2 >= 0);
            Assert.True(center + width / 2 <= window);
        }
    }

    [Fact]
    public void A_panel_moves_to_the_middle_of_the_terminal_area_as_far_as_the_window_allows()
    {
        var metrics = new InterfaceMetrics(14);
        Assert.Equal(520, metrics.FittedPanelWidth(520, 900, 221));
        Assert.Equal(110.5, InterfaceMetrics.PanelOffset(520, 900, 221));
        Assert.Equal(0, InterfaceMetrics.PanelOffset(900, 900, 400));
        Assert.Equal(100, InterfaceMetrics.PanelOffset(700, 900, 400));
        Assert.Equal(0, InterfaceMetrics.PanelOffset(700, 900, 0));
    }

    [Fact]
    public void A_panel_keeps_a_usable_width_beside_a_wide_sidebar()
    {
        var metrics = new InterfaceMetrics(14);
        Assert.Equal(280, metrics.FittedPanelWidth(520, 640, 561));
        Assert.Equal(268, metrics.FittedPanelWidth(520, 300, 561));
        Assert.Equal(0, metrics.FittedPanelWidth(520, 20, 0));
    }

    [Theory]
    [InlineData(1000, 864)]
    [InlineData(100, 160)]
    [InlineData(0, 160)]
    public void A_fitted_height_leaves_the_bottom_margin(double window, double expected) =>
        Assert.Equal(expected, InterfaceMetrics.FittedPanelHeight(window, 0.12), 6);
}
