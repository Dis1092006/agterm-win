using AgTerm.Core.Model;

namespace AgTerm.Core.Tests.Ported;

/// <summary>Ported from agtermCore DuplicateReplayTests.swift. The PATH search cases are left out: a
/// Windows process knows its own image path, so a bare name is copied by that (PLATFORM-NOTES).</summary>
public class DuplicateReplayTests
{
    private const string Htop = @"C:\tools\htop.exe";
    private const string Work = @"C:\work";

    private static DuplicateReplay.Outcome Plan(PaneForeground? foreground, string[]? files = null,
                                                string[]? directories = null) =>
        DuplicateReplay.Resolve(foreground, "left", @"C:\fallback", RestoreDenylist.Parse("tmux"),
            path => (files ?? [Htop]).Contains(path), path => (directories ?? [Work]).Contains(path));

    private static PaneForeground Program(string[]? argv, string? image = Htop, string? cwd = Work) =>
        new(argv, IsIdleShell: false, image, cwd);

    private static void AssertProgram(string[] argv, DuplicateReplay.Outcome outcome)
    {
        Assert.Null(outcome.Refusal);
        Assert.Equal(argv, outcome.Plan!.Argv);
        Assert.Equal(Work, outcome.Plan.WorkingDirectory);
    }

    [Fact]
    public void An_idle_shell_gives_a_plain_shell_where_it_sits()
    {
        var sitting = Plan(new PaneForeground(["cmd.exe"], IsIdleShell: true, null, Work));
        Assert.Equal((null, Work), (sitting.Plan!.Argv, sitting.Plan.WorkingDirectory));
        Assert.Null(sitting.Plan.Command);

        Assert.Equal(@"C:\fallback", Plan(new PaneForeground(["pwsh"], true, null, null)).Plan!.WorkingDirectory);
        Assert.Equal(@"C:\fallback", Plan(new PaneForeground(["cmd"], true, null, @"C:\gone")).Plan!.WorkingDirectory);
    }

    [Fact]
    public void A_program_started_by_its_full_path_is_copied_by_that_path() =>
        AssertProgram([@"C:\link\htop.exe", "-d", "5"],
            Plan(Program([@"C:\link\htop.exe", "-d", "5"]), files: [@"C:\link\htop.exe", Htop]));

    [Theory]
    [InlineData("htop")]
    [InlineData(@".\htop.exe")]
    [InlineData(@"C:\tools\htop")]
    public void A_name_that_is_no_full_path_to_a_file_is_copied_as_the_image(string program) =>
        AssertProgram([Htop, "-d", "5"], Plan(Program([program, "-d", "5"])));

    [Fact]
    public void A_relative_name_is_never_looked_up_in_the_apps_own_directory() =>
        AssertProgram([Htop], Plan(Program(["htop.exe"]), files: ["htop.exe", Htop]));

    [Fact]
    public void A_pane_that_cannot_be_read_is_refused_by_name()
    {
        const string unreadable = "left pane: the pane's foreground program cannot be read; nothing was created";
        Assert.Equal(unreadable, Plan(null).Refusal);
        Assert.Equal(unreadable, Plan(Program(null)).Refusal);
        Assert.Equal(unreadable, Plan(Program([])).Refusal);
        Assert.Null(Plan(null).Plan);
    }

    [Fact]
    public void A_program_whose_image_is_unknown_or_gone_is_refused()
    {
        Assert.Equal("left pane: the foreground program's executable path cannot be read; nothing was created",
            Plan(Program(["htop"], image: null)).Refusal);
        Assert.Equal("left pane: the path the foreground program was started from cannot be found; nothing was created",
            Plan(Program(["htop"]), files: []).Refusal);
    }

    [Theory]
    [InlineData("tmux", Htop)]
    [InlineData(@"C:\tools\tmux.exe", Htop)]
    [InlineData("tool", @"C:\tools\tmux.exe")]
    public void A_program_on_the_denylist_is_refused_by_its_name_and_by_its_image(string program, string image) =>
        Assert.Equal("left pane: tmux is on the restore denylist; nothing was created",
            Plan(Program([program], image), files: [@"C:\tools\tmux.exe", Htop]).Refusal);

    [Theory]
    [InlineData("a\nb")]
    [InlineData("a\uFFFDb")]
    public void Arguments_that_would_change_on_the_way_are_refused(string argument) =>
        Assert.Equal("left pane: the foreground program's arguments cannot be replayed; nothing was created",
            Plan(Program([Htop, argument])).Refusal);

    [Fact]
    public void A_command_line_over_the_limit_is_refused()
    {
        // the program and the space before the argument take the rest of the 4096 bytes
        var fits = new string('a', 4096 - Htop.Length - "'' ''".Length);
        AssertProgram([Htop, fits], Plan(Program([Htop, fits])));
        Assert.Equal("left pane: the foreground program's command line is too long to replay (max 4096 bytes); nothing was created",
            Plan(Program([Htop, fits + "a"])).Refusal);
    }

    [Fact]
    public void A_program_without_a_directory_is_refused()
    {
        const string message = "left pane: the foreground program's working directory is unavailable; nothing was created";
        Assert.Equal(message, Plan(Program(["htop"], cwd: null)).Refusal);
        Assert.Equal(message, Plan(Program(["htop"]), directories: []).Refusal);
    }

    [Fact]
    public void Rebinding_replaces_each_id_in_every_argument_and_keeps_lowercase_lowercase()
    {
        var ids = new Dictionary<string, string>
        {
            ["AAAAAAAA-0000-0000-0000-000000000001"] = "BBBBBBBB-0000-0000-0000-000000000002",
        };
        var source = new DuplicateReplay.Plan(
            ["tool", "--id=AAAAAAAA-0000-0000-0000-000000000001", "aaaaaaaa-0000-0000-0000-000000000001",
             "aaaaAAAA-0000-0000-0000-000000000001", "CCCCCCCC-0000-0000-0000-000000000003"], Work);

        var rebound = source.Rebinding(ids);

        Assert.Equal(["tool", "--id=BBBBBBBB-0000-0000-0000-000000000002", "bbbbbbbb-0000-0000-0000-000000000002",
            "BBBBBBBB-0000-0000-0000-000000000002", "CCCCCCCC-0000-0000-0000-000000000003"], rebound.Argv);
        Assert.Equal(Work, rebound.WorkingDirectory);
        Assert.Null(new DuplicateReplay.Plan(null, Work).Rebinding(ids).Argv);
    }
}
