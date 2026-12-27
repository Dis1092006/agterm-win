using AgTerm.Core.Model;

namespace AgTerm.ControlServer.Tests;

public sealed class HeadlessDashboardChangedTests
{
    [Fact]
    public void Changed_is_raised_when_the_dashboard_opens_and_when_it_closes()
    {
        var dashboard = new HeadlessDashboard();
        var first = new DashboardMember(Guid.NewGuid(), TerminalZoomSurface.Primary);
        var second = new DashboardMember(Guid.NewGuid(), TerminalZoomSurface.Primary);
        var states = new List<bool>();
        dashboard.Changed += () => states.Add(dashboard.IsOpen);

        dashboard.Close();
        Assert.Empty(states);
        dashboard.Open([first, second], new DashboardFontMode.Untouched());
        // one member gone, the dashboard stays open
        dashboard.Reconcile(new HashSet<DashboardMember> { first });
        Assert.Equal([true], states);
        dashboard.Reconcile(new HashSet<DashboardMember>());
        Assert.Equal([true, false], states);
    }
}