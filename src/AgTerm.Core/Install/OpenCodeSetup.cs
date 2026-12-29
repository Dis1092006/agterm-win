namespace AgTerm.Core.Install;

public enum OpenCodeChoice { Skip, Version1, Version2 }

/// <summary>What the agent status installer needs to install the plugin of the OpenCode version in use.</summary>
/// <param name="Version">The output of <c>opencode --version</c>, null when it cannot be read.</param>
/// <param name="Choose">Asks the user for the version when it cannot be read.</param>
/// <param name="ConfigDir">The value of <c>OPENCODE_CONFIG_DIR</c>. Only OpenCode 2 loads plugins from there.</param>
/// <param name="XdgConfigHome">The value of <c>XDG_CONFIG_HOME</c>, for OpenCode 2 too.</param>
public sealed record OpenCodeSetup(string Version1Plugin, string Version2Plugin, Func<string?> Version,
    Func<OpenCodeChoice> Choose, string? ConfigDir, string? XdgConfigHome);
