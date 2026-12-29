namespace AgTerm.Core.Install;

/// <summary>One installer the welcome offers: a checkbox and the line under it.</summary>
public sealed record WelcomeOption(string InstallerId, string Label, string Description, string AutomationId);

/// <summary>The welcome of the first launch: whether it is due, and what it says. Upstream's
/// FirstRunWelcome.swift; the copy and the command line tool option are the port's own,
/// see docs/PLATFORM-NOTES.md.</summary>
public static class FirstRunWelcome
{
    public const string Title = "Welcome to agterm-win";

    public const string Message =
        "These optional extras can be installed now, or later from Menu (\u2304) \u25b8 Help in the title bar. "
        + "Set up your agents first: an agent that is not set up yet can be skipped.";

    public static IReadOnlyList<WelcomeOption> Options { get; } =
    [
        new(InstallerCommands.InstallCommandLineToolId, "Install the command line tool",
            "Adds agtermctl to your user PATH. The agent skill needs it.", "welcome-cli-checkbox"),
        new(InstallerCommands.InstallAgentSkillId, "Install the agent skill",
            "Teaches Claude Code, Codex and Copilot CLI to control agterm-win.", "welcome-skill-checkbox"),
        new(InstallerCommands.InstallAgentStatusHooksId, "Install the agent status hooks",
            "The sidebar shows when Claude Code, Copilot CLI, Pi or OpenCode is working, waiting or done.",
            "welcome-hooks-checkbox"),
    ];

    // windows.json is the port's window index. Files a user can write by hand before the first launch
    // (keymap.conf, hooks.conf) are not here.
    private static readonly string[] PriorStateNames = ["settings.json", "workspaces.json", "windows.json", "windows"];

    /// <summary>Whether an earlier launch left state in <paramref name="stateDirectory"/>. Read it before
    /// this launch writes there.</summary>
    public static bool HasPriorState(string stateDirectory) =>
        PriorStateNames.Any(name => Path.Exists(Path.Join(stateDirectory, name)));

    /// <summary>The flag covers a directory that had the welcome; prior state covers a user who upgrades
    /// from a version without it.</summary>
    public static bool IsDue(bool? welcomeShown, bool hasPriorState) => welcomeShown != true && !hasPriorState;
}
