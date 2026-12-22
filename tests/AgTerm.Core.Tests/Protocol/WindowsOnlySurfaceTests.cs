using System.Text.Json;
using AgTerm.Core.Keymap;
using AgTerm.Core.Tests.TestSupport;

namespace AgTerm.Core.Tests.Protocol;

// parity/windows-only.json lists what the port adds that upstream does not have. If a later
// upstream version adds the same name, the reverse checks fail at that pin update and the owner
// decides.
public class WindowsOnlySurfaceTests
{
    [Fact]
    public void The_list_names_the_workspace_theme_and_icon_and_the_windows_only_settings()
    {
        Assert.Equal(["workspace.theme", "workspace.icon", "icon.list"], ParitySurface.WindowsOnly("commands"));
        Assert.Equal(["theme", "icon"], ParitySurface.WindowsOnly("workspaceNode"));
        Assert.Equal(["icons"], ParitySurface.WindowsOnly("result"));
        Assert.Equal(["theme", "icon"], ParitySurface.WindowsOnly("workspaceSnapshot"));
        Assert.Equal(["sidebarThemeStyle", "restoreScrollback", "overlayOpacity", "closeOnShellExit", "copyOnSelect", "resumeAgentSessions", "layoutConversionPair"], ParitySurface.WindowsOnly("settings"));
        Assert.Equal(["agent-hook resume"], ParitySurface.WindowsOnly("cli"));
        Assert.Equal(["pause"], ParitySurface.WindowsOnly("keymapKeys"));
        Assert.Equal(["convert_layout", "revert_layout", "quit"], ParitySurface.WindowsOnly("keymapActions"));
    }

    [Fact]
    public void No_windows_only_keymap_action_is_declared_upstream()
    {
        Assert.All(ParitySurface.WindowsOnly("keymapActions"),
            name => Assert.DoesNotContain(name, ParitySurface.UpstreamKeymapActions().Select(a => a.Wire)));
        Assert.All(ParitySurface.WindowsOnly("keymapActions"),
            name => Assert.False(ParitySurface.UpstreamDeclares(name)));
    }

    [Fact]
    public void Every_windows_only_keymap_action_is_a_builtin_action()
    {
        Assert.All(ParitySurface.WindowsOnly("keymapActions"),
            name => Assert.True(BuiltinActions.TryParse(name, out _)));
    }

    [Fact]
    public void The_bindable_named_keys_are_the_pin_plus_the_windows_only_keys()
    {
        // upstream agtermCore/Sources/agtermCore/Keybind.swift at 7df70fe: bindableNamedKeys, which
        // folds in bindableArrowKeys. parity/surface.json does not carry this list.
        string[] pin = ["tab", "space", "return", "delete", "left", "right", "up", "down"];

        Assert.Equal(
            pin.Concat(ParitySurface.WindowsOnly("keymapKeys")).Order(),
            Keybinds.BindableNamedKeys.Order());
    }

    [Fact]
    public void No_windows_only_keymap_key_is_declared_upstream()
    {
        Assert.All(ParitySurface.WindowsOnly("keymapKeys"),
            name => Assert.False(ParitySurface.UpstreamDeclares(name)));
    }

    [Theory]
    [InlineData("commands")]
    [InlineData("workspaceNode")]
    [InlineData("result")]
    public void No_windows_only_control_entry_exists_upstream(string section)
    {
        Assert.All(ParitySurface.WindowsOnly(section),
            name => Assert.DoesNotContain(name, ParitySurface.Upstream(section)));
    }

    [Fact]
    public void No_windows_only_snapshot_field_exists_upstream()
    {
        Assert.All(ParitySurface.WindowsOnly("workspaceSnapshot"),
            name => Assert.DoesNotContain(name, ParitySurface.UpstreamPersistence("workspaceSnapshot")));
    }

    [Fact]
    public void No_windows_only_setting_exists_upstream()
    {
        Assert.NotEmpty(ParitySurface.UpstreamSettings());
        Assert.All(ParitySurface.WindowsOnly("settings"),
            name => Assert.DoesNotContain(name, ParitySurface.UpstreamSettings()));
    }

    [Fact]
    public void Every_windows_only_entry_says_why()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Repo.File("parity/windows-only.json")));
        var entries = doc.RootElement.EnumerateObject()
            .Where(section => section.Value.ValueKind == JsonValueKind.Array)
            .SelectMany(section => section.Value.EnumerateArray())
            .ToList();

        Assert.NotEmpty(entries);
        Assert.All(entries, entry =>
            Assert.False(string.IsNullOrWhiteSpace(entry.GetProperty("reason").GetString())));
    }
}
