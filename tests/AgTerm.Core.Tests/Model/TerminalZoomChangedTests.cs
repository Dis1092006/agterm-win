using AgTerm.Core.Model;
using AgTerm.Core.Protocol;

namespace AgTerm.Core.Tests.Model;

public sealed class TerminalZoomChangedTests
{
    [Fact]
    public void Changed_is_raised_only_when_the_target_changes()
    {
        var zoom = new TerminalZoomController();
        var target = new TerminalZoomTarget.Session(Guid.NewGuid(), TerminalZoomSurface.Primary);
        var raised = 0;
        zoom.Changed += () => raised++;

        zoom.Clear();
        Assert.Equal(0, raised);
        zoom.Set(ControlToggleMode.On, target);
        Assert.Equal(1, raised);
        zoom.Set(ControlToggleMode.On, target);
        Assert.Equal(1, raised);
        zoom.Clear();
        Assert.Equal(2, raised);
    }
}