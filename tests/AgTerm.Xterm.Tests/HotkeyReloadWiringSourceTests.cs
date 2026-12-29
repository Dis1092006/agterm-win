using System.Text.RegularExpressions;

namespace AgTerm.Xterm.Tests;

// Reload Terminal View boots a new XtermPage, and ArmHotkeysAsync runs once per window (#113)
public sealed class HotkeyReloadWiringSourceTests
{
    private static readonly string[] HotkeyEvents =
    [
        "KeyboardShortcutsRequested",
        "BuiltinHotkeyPressed",
        "BuiltinSequencePressed",
        "SwitcherKeyPressed",
        "CustomCommandPressed",
    ];

    [Fact]
    public void Every_booted_page_gets_the_hotkey_handlers()
    {
        var source = Window();
        var boot = Method(source, "private async Task<XtermPage> BootPageAsync()");
        foreach (var name in HotkeyEvents)
        {
            Assert.Contains($"page.{name} +=", boot, StringComparison.Ordinal);
            Assert.Single(Regex.Matches(source, $@"\.{name} \+="));
        }
    }

    [Fact]
    public void Arming_the_hotkeys_does_not_hold_on_to_the_first_page()
    {
        var arm = Method(Window(), "private async Task ArmHotkeysAsync(LiveControlHost host)");
        foreach (var name in HotkeyEvents)
            Assert.DoesNotContain($".{name} +=", arm, StringComparison.Ordinal);
        var publish = Regex.Match(arm,
            @"async Task ArmAsync\(Keymap keymap, IReadOnlyList<KeymapDiagnostic> diagnostics\)\s*\{.*?\n        \}",
            RegexOptions.Singleline);
        Assert.True(publish.Success, "the local ArmAsync not found");
        Assert.Contains("PublishHotkeyManifestAsync(await _pageTask,", publish.Value, StringComparison.Ordinal);
        Assert.DoesNotContain("var page = await _pageTask;", arm, StringComparison.Ordinal);
    }

    [Fact]
    public void A_refresh_reads_the_active_keymap_only_inside_the_manifest_gate()
    {
        var source = Window();
        var refresh = Method(source, "private async Task RefreshInterceptChordsAsync()");
        Assert.DoesNotContain("_hotkeyStates.Active", refresh, StringComparison.Ordinal);
        var publish = Regex.Match(source, @"private async Task PublishHotkeyManifestAsync\(.*?\n    \}",
            RegexOptions.Singleline).Value;
        var gate = publish.IndexOf("await _hotkeyManifestGate.WaitAsync();", StringComparison.Ordinal);
        var active = publish.IndexOf("_hotkeyStates.Active.Keymap", StringComparison.Ordinal);
        Assert.True(gate >= 0 && active > gate, "the active keymap must be read after the gate is taken");
    }

    private static string Method(string source, string signature)
    {
        var match = Regex.Match(source, Regex.Escape(signature) + @"\s*\{.*?\n    \}", RegexOptions.Singleline);
        Assert.True(match.Success, $"{signature} not found");
        return match.Value;
    }

    private static string Window() => File.ReadAllText(Path.Combine(
        FindRepoRoot(), "src", "AgTerm.App", "MainWindow.xaml.cs"));

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AgTerm.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("repo root not found");
    }
}
