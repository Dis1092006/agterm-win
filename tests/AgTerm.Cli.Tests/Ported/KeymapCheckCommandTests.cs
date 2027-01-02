using System.Text;
using AgTerm.ControlServer;

namespace AgTerm.Cli.Tests.Ported;

// Port of the keymapCheck tests in agtermctlKitTests/MiscCommandsTests.swift (upstream 03affdeb, #1163),
// with the comparison against what the app reports for the same file, the Windows chord checks included.
public sealed class KeymapCheckCommandTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("agterm-keymap-check-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string KeymapFile(string text) => KeymapFile(Encoding.UTF8.GetBytes(text));

    private string KeymapFile(byte[] bytes)
    {
        var path = Path.Combine(_dir, "keymap.conf");
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static (int Exit, string Out, string Error) Run(params string[] argv)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var exit = Agtermctl.Run(["keymap", "check", .. argv], new CliEnvironment
        {
            Out = output,
            Error = error,
            Send = (_, _) => throw new InvalidOperationException("keymap check must not open the pipe"),
        });
        return (exit, output.ToString(), error.ToString());
    }

    // the default keymap itself has two Windows chord conflicts, so the app reports them for every file
    // that leaves those actions alone
    private static readonly string[] Shipped =
    [
        "effective Windows chord 'ctrl+alt+up' resolves to built-in 'previous_session'; built-in 'previous_attention_session' is shadowed",
        "effective Windows chord 'ctrl+alt+down' resolves to built-in 'next_session'; built-in 'next_attention_session' is shadowed",
    ];

    private static string Lines(params string[] lines) => string.Concat(lines.Select(line => line + Environment.NewLine));

    [Fact]
    public void Check_is_not_a_control_command() =>
        Assert.Throws<CliParseException>(() => Agtermctl.ParseAsRoot(["keymap", "check", "keymap.conf"]));

    [Theory]
    [InlineData]
    [InlineData("a.conf", "--socket", "s")]
    [InlineData("a.conf", "--json")]
    [InlineData("--json")]
    [InlineData("--json", "--")]
    public void Check_takes_one_file_and_no_control_option(params string[] argv) =>
        Assert.Equal(64, Run(argv).Exit);

    [Fact]
    public void Check_takes_a_dash_leading_file_after_a_terminator()
    {
        var (exit, _, error) = Run("--", "--no-such.conf");

        Assert.Equal(1, exit);
        Assert.StartsWith("error: could not read --no-such.conf: ", error);
    }

    [Fact]
    public void Check_ends_with_ok_and_exits_0_when_only_the_shipped_conflicts_are_left()
    {
        var file = KeymapFile("map cmd+shift+e toggle_sidebar\ncommand \"lazy git\" ctrl+a>g lazygit\n");

        Assert.Equal((0, Lines([.. Shipped, "ok"]), ""), Run(file));
    }

    [Fact]
    public void Check_prints_only_ok_when_the_file_resolves_the_shipped_conflicts()
    {
        var file = KeymapFile("map f6 previous_attention_session\nmap f7 next_attention_session\n");

        Assert.Equal((0, Lines("ok"), ""), Run(file));
    }

    [Fact]
    public void Check_prints_each_diagnostic_and_exits_1()
    {
        var file = KeymapFile("map cmd+shift+e toggle_sidebar\nmapp cmd+k clear\n");

        Assert.Equal((1, Lines(["line 2: unknown verb 'mapp'", .. Shipped]), ""), Run(file));
    }

    [Fact]
    public void Check_prints_a_windows_chord_diagnostic_without_a_line_and_exits_1()
    {
        var file = KeymapFile("map cmd+shift+e toggle_scratch\nmap ctrl+shift+e toggle_split\n");

        var (exit, output, _) = Run(file);

        Assert.Equal(1, exit);
        Assert.Contains(Lines("effective Windows chord 'ctrl+shift+e' resolves to built-in 'toggle_scratch'; built-in 'toggle_split' is shadowed"), output);
        Assert.DoesNotContain(Lines("ok"), output);
    }

    // the conflict text is the shipped one, but here a line of the file asks for the chord that never fires
    [Theory]
    [InlineData("map ctrl+opt+up previous_attention_session\n")]
    [InlineData("map f6|ctrl+opt+up previous_attention_session\n")]
    public void Check_fails_when_the_file_itself_binds_the_shadowed_action(string text)
    {
        var (exit, output, _) = Run(KeymapFile(text));

        Assert.Equal(1, exit);
        Assert.Contains("built-in 'previous_attention_session'", output);
        Assert.DoesNotContain(Lines("ok"), output);
    }

    [Fact]
    public void Check_passes_when_the_file_restates_the_winning_default()
    {
        var file = KeymapFile("map cmd+opt+up previous_session\n");

        Assert.Equal((0, Lines([.. Shipped, "ok"]), ""), Run(file));
    }

    [Fact]
    public void Check_refuses_a_missing_file()
    {
        var missing = Path.Combine(_dir, "no-such.conf");

        var (exit, output, error) = Run(missing);

        Assert.Equal((1, ""), (exit, output));
        Assert.StartsWith($"error: could not read {missing}: ", error);
    }

    [Fact]
    public void Check_refuses_a_directory()
    {
        var (exit, output, error) = Run(_dir);

        Assert.Equal((1, ""), (exit, output));
        Assert.StartsWith($"error: could not read {_dir}: ", error);
    }

    [Fact]
    public void Check_refuses_an_empty_path()
    {
        var (exit, _, error) = Run("");

        Assert.Equal(1, exit);
        Assert.StartsWith("error: could not read : ", error);
    }

    [Fact]
    public void Check_refuses_a_file_that_is_not_utf8()
    {
        var file = KeymapFile([0x6d, 0x61, 0x70, 0xff, 0xfe]);

        var (exit, output, error) = Run(file);

        Assert.Equal((1, ""), (exit, output));
        Assert.StartsWith($"error: could not read {file}: ", error);
    }

    [Theory]
    [InlineData(0, "map cmd+shift+e toggle_sidebar\n")]
    [InlineData(0, "map f6 previous_attention_session\nmap f7 next_attention_session\n")]
    [InlineData(1, "mapp cmd+k clear\nmap nope+x toggle_split\ncommand \"A\" echo a\ncommand \"A\" echo b\n")]
    [InlineData(1, "map cmd+shift+e toggle_scratch\nmap ctrl+shift+e toggle_split\n")]
    [InlineData(1, "mapp cmd+k clear\nmap cmd+shift+e toggle_scratch\nmap ctrl+shift+e|ctrl+a>s toggle_split\n")]
    [InlineData(1, "\uFEFFmap cmd+shift+e toggle_sidebar\n")]
    public void Check_reports_what_the_app_reports_after_a_reload(int expectedExit, string text)
    {
        var file = KeymapFile("");
        using var app = new HeadlessHost(new HeadlessHostOptions { StateDir = _dir, ConfigDir = _dir });
        KeymapFile(text);
        Assert.True(app.Actions.ReloadKeymap().Ok);
        var reported = app.Actions.ListKeymap().Result!.Keymap!.Diagnostics
            .Select(d => d.Line > 0 ? $"line {d.Line}: {d.Message}" : d.Message)
            .ToArray();

        var (exit, output, _) = Run(file);

        Assert.Equal(expectedExit, exit);
        Assert.Equal(Lines(exit == 0 ? [.. reported, "ok"] : reported), output);
    }
}
