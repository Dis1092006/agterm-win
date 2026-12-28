namespace AgTerm.Xterm.Tests;

/// <summary>The Settings window's source, all of its files as one text. The App project has no WinUI tests.</summary>
internal static class SettingsWindowSource
{
    public static string Read()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "AgTerm.slnx")))
                return string.Join("\n", Directory
                    .GetFiles(Path.Combine(directory.FullName, "src", "AgTerm.App"), "SettingsWindow*.cs")
                    .Order(StringComparer.Ordinal).Select(File.ReadAllText));
        throw new DirectoryNotFoundException("Repository root not found.");
    }

    /// <summary>The source from a method's declaration to the brace that ends it.</summary>
    public static string Method(string declaration)
    {
        var source = Read().Replace("\r\n", "\n");
        var start = source.IndexOf(declaration, StringComparison.Ordinal);
        Assert.True(start >= 0, $"The Settings window has no `{declaration}`.");
        return source[start..source.IndexOf("\n    }", start, StringComparison.Ordinal)];
    }
}
