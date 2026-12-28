using AgTerm.Core.Model;

namespace AgTerm.Xterm.Tests;

public sealed class InterfaceElementIconTests
{
    [Fact]
    public void Every_element_that_is_not_text_has_one_icon_and_a_text_element_has_none()
    {
        foreach (var element in Enum.GetValues<InterfaceElement>())
        {
            var icons = new[] { InterfaceElementIcon.Glyph(element), InterfaceElementIcon.PathData(element) }
                .Count(icon => !string.IsNullOrEmpty(icon));
            Assert.True(icons == (element.IsText() ? 0 : 1), $"{element} has {icons} icons.");
        }
    }

    [Fact]
    public void The_icons_are_the_ones_the_title_bar_and_the_sidebar_draw()
    {
        foreach (var element in Enum.GetValues<InterfaceElement>())
        {
            // the pane toggle's glyph is in the TitleBar control, and these three are built in code
            if (element.IsText() || element is InterfaceElement.SidebarToggle or InterfaceElement.SessionIcons
                or InterfaceElement.AgentIcons) continue;
            var xaml = Source(element.Section() == InterfaceElementSection.TitleBar ? "MainWindow.xaml" : "SidebarView.xaml");
            var expected = InterfaceElementIcon.PathData(element) is { } data
                ? $"Data=\"{data}\"" : $"Glyph=\"&#x{(int)InterfaceElementIcon.Glyph(element)![0]:X4};\"";
            Assert.True(xaml.Contains(expected, StringComparison.Ordinal), $"{element}: {expected}");
        }
    }

    private static string Source(string file)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "AgTerm.slnx")))
                return File.ReadAllText(Path.Combine(directory.FullName, "src", "AgTerm.App", file));
        throw new DirectoryNotFoundException("Repository root not found.");
    }
}
