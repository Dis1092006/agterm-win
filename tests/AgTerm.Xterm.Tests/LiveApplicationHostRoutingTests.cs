using AgTerm.Core.Protocol;
using Xunit;

namespace AgTerm.Xterm.Tests;

/// <summary>A command with a target goes to the window that owns the target, not to the frontmost one.</summary>
public class LiveApplicationHostRoutingTests
{
    /// <summary>Answered by the application before any window is chosen: app-wide state, or an id that
    /// is looked up across every window.</summary>
    private static readonly Command[] AppWide =
    [
        Command.Version, Command.Quick, Command.QuickType, Command.QuickText,
        Command.BrowserClear, Command.BrowserLinks, Command.HooksReload, Command.HooksList,
        Command.RecentList, Command.RecentOpen, Command.RecentClear,
        Command.MsgSend, Command.MsgRead, Command.MsgAck,
        Command.PickResult, Command.PickCancel, Command.AskResult, Command.AskCancel,
    ];

    /// <summary>Go to the window named by --window, else the frontmost one, as upstream's
    /// resolvePlacementStore does: they place something new, act on the window itself, or read it.</summary>
    private static readonly Command[] ActiveWindow =
    [
        Command.Tree, Command.EventsRead, Command.SessionNew, Command.SessionGo, Command.SessionCloseChecked,
        Command.WorkspaceNew, Command.WorkspaceFilter, Command.WorkspaceGo,
        Command.Sidebar, Command.SidebarMode, Command.SidebarFlaggedLayout, Command.SidebarExpand,
        Command.SidebarCollapse, Command.SidebarWidth,
        Command.KeymapList, Command.ThemeList, Command.IconList, Command.PickOpen, Command.DebugAppearance,
    ];

    /// <summary>Routed by the session of their first pane ref, in LiveApplicationHost.DispatchAsync.</summary>
    private static readonly Command[] OwnRouting = [Command.Dashboard];

    public static TheoryData<Command> AllCommands()
    {
        var data = new TheoryData<Command>();
        foreach (var command in Enum.GetValues<Command>()) data.Add(command);
        return data;
    }

    [Theory]
    [MemberData(nameof(AllCommands))]
    public void EveryCommandHasExactlyOneRoute(Command command)
    {
        var routes = new (string Name, bool Member)[]
        {
            ("session target", LiveApplicationHost.UsesSingleSessionTarget(command)),
            ("workspace target", LiveApplicationHost.UsesWorkspaceTarget(command)),
            ("window command", LiveApplicationHost.IsWindowCommand(command)),
            ("app-global mutation", LiveApplicationHost.IsAppGlobalMutation(command)),
            ("app-wide", AppWide.Contains(command)),
            ("active window", ActiveWindow.Contains(command)),
            ("own routing", OwnRouting.Contains(command)),
        }.Where(route => route.Member).Select(route => route.Name).ToArray();

        Assert.True(routes.Length == 1,
            $"{command.ToWire()} has routes [{string.Join(", ", routes)}]; a command with a session or workspace target "
            + "goes into UsesSingleSessionTarget or UsesWorkspaceTarget, anything else into one list of this test");
    }

    [Theory]
    [InlineData(Command.WorkspaceFlag)]
    [InlineData(Command.WorkspaceTint)]
    public void WorkspaceCommandsRouteByTheirWorkspaceTarget(Command command)
    {
        Assert.True(LiveApplicationHost.UsesWorkspaceTarget(command));
    }

    [Theory]
    [InlineData(Command.SessionTint)]
    [InlineData(Command.SessionOverlayHide)]
    [InlineData(Command.SessionOverlayShow)]
    [InlineData(Command.SessionOverlayToggle)]
    [InlineData(Command.SessionOverlayReload)]
    [InlineData(Command.SessionOverlayNavigate)]
    [InlineData(Command.SessionOverlaySubmit)]
    [InlineData(Command.SessionOverlayCopy)]
    [InlineData(Command.SessionOverlayText)]
    public void SessionCommandsRouteByTheirSessionTarget(Command command)
    {
        Assert.True(LiveApplicationHost.UsesSingleSessionTarget(command));
    }
}
