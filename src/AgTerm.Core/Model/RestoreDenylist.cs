using System.Diagnostics;

namespace AgTerm.Core.Model;

/// <summary>The programs that a restore, a restart or a duplicate must not run again, from
/// restore-denylist.conf (port of CommandRestore.parseDenylist and shouldRestore, umputun/agterm
/// c63e5158). A name is matched as Windows names a program: without ".exe" and without regard to
/// case.</summary>
public sealed class RestoreDenylist
{
    public const string FileName = "restore-denylist.conf";

    private const string Starter = """
        # restore-denylist.conf: programs NOT to re-run in rerun restore mode. One command name per line,
        # matched on the command's file name without ".exe". Blank lines and lines
        # starting with # are ignored. Read at launch; edits take effect on the next launch.
        #
        # Terminal multiplexers just start a fresh, empty session when re-run (your old session is gone),
        # so they are listed by default — delete a line to let it restore:
        tmux
        screen
        zellij
        #
        # Add anything else you would rather start fresh, e.g. an editor or pager:
        # vim
        # less

        """;

    private readonly Dictionary<string, string> _entries = new(StringComparer.OrdinalIgnoreCase);

    private RestoreDenylist() { }

    public static RestoreDenylist Empty { get; } = new();

    public static RestoreDenylist Parse(string text)
    {
        var list = new RestoreDenylist();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            var name = WithoutExe(line);
            list._entries.TryAdd(name, name);
        }
        return list;
    }

    /// <summary>Reads the file of <paramref name="configDirectory"/>, and writes a starter file first when
    /// there is none. A file that cannot be read is an empty list.</summary>
    public static RestoreDenylist Load(string configDirectory)
    {
        var path = Path.Combine(configDirectory, FileName);
        try
        {
            if (!File.Exists(path))
            {
                Directory.CreateDirectory(configDirectory);
                File.WriteAllText(path, Starter);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning("Writing the starter {0} failed: {1}", path, error.Message);
        }

        try
        {
            return Parse(File.ReadAllText(path));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning("Reading {0} failed: {1}", path, error.Message);
            return Empty;
        }
    }

    /// <summary>The entry that names <paramref name="program"/>, a name or a path; null when it is not
    /// listed.</summary>
    public string? EntryFor(string? program) =>
        program is null ? null : _entries.GetValueOrDefault(WithoutExe(Path.GetFileName(program)));

    private static string WithoutExe(string name) =>
        name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
}
