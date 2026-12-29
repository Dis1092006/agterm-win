using System.Text;
using AgTerm.Core.Model;

namespace AgTerm.Core.Keymap;

/// <summary>
/// Parses the text of a keymap.conf into a Keymap plus diagnostics. Never throws: a bad line
/// becomes a diagnostic and is skipped, so a single malformed line never discards the rest of the
/// file.
///
/// Grammar (kitty-flavored): line-based; blank lines and #-comment lines are ignored; a trailing
/// inline comment is stripped when a # is preceded by whitespace AND lies outside any quoted span
/// (single or double). Verbs:
/// - map &lt;chord&gt; [--repeat] &lt;action&gt; — the whole binding set of a built-in; a later line replaces it.
///   The first single chord is the menu chord, every other alternative is matched like a custom shortcut.
/// - command "&lt;name&gt;" [chord] [options] &lt;shell...&gt; — a custom command; the token after the
///   closing quote is the chord iff it parses AND starts with a modifier or a function key; the options
///   (--repeat, --error-hud, --error-position POS, --error-pane left|right) are a prefix of the shell line;
///   the shell line keeps {AGT_X} tokens verbatim.
/// --repeat keeps the prefix of a fired leader sequence live, so its last chord fires again alone; it means
/// nothing beside single chords.
/// A chord token holds one or more `|` alternatives, each a `&gt;` sequence of `+` chords. After all lines, a
/// single cross-section pass drops the alternatives that collide with an active built-in chord, a reserved
/// chord, or each other. No result depends on the order of the lines, except that the last map line of an
/// action wins.
/// </summary>
public static class KeymapParser
{
    public static (Keymap Keymap, List<KeymapDiagnostic> Diagnostics) Parse(string text)
    {
        var mapLines = new List<ParsedMapLine>();
        var commandLines = new List<ParsedCommandLine>();
        var diagnostics = new List<KeymapDiagnostic>();
        Chord? globalHotkey = null;

        // normalize line endings so CRLF and lone-CR files split into lines correctly: without this
        // a CRLF line leaves a trailing \r ("toggle_split\r" reads as an unknown action) and a
        // lone-CR file collapses into one line.
        var normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
        var rawLines = normalized.Split('\n');
        for (var index = 0; index < rawLines.Length; index++)
        {
            var lineNumber = index + 1;
            var line = StripComment(rawLines[index]).Trim();
            if (line.Length == 0) continue;

            var verbEnd = 0;
            while (verbEnd < line.Length && !char.IsWhiteSpace(line[verbEnd])) verbEnd++;
            var verb = line[..verbEnd];
            var rest = line[verbEnd..].Trim();

            switch (verb)
            {
                case "map":
                    ParseMapLine(rest, lineNumber, mapLines, diagnostics);
                    break;
                case "command":
                    ParseCommandLine(rest, lineNumber, commandLines, diagnostics);
                    break;
                case "global-hotkey":
                    ParseGlobalHotkey(rest, lineNumber, ref globalHotkey, diagnostics);
                    break;
                default:
                    diagnostics.Add(new KeymapDiagnostic(lineNumber, $"unknown verb '{verb}'"));
                    break;
            }
        }

        // a `map` line declares an action's whole binding set, so the last line for an action wins whole.
        var latest = new Dictionary<BuiltinAction, ParsedMapLine>();
        foreach (var mapLine in mapLines) latest[mapLine.Action] = mapLine;

        var unbound = latest.Values.Where(line => line.Chord is null).Select(line => line.Action).ToHashSet();
        unbound.UnionWith(VacatedDefaults(latest, commandLines));
        var overrides = ResolveBuiltinOverrides(latest, unbound, diagnostics);

        // likewise final: a custom line parsed before a later map must still be validated against the
        // override that map installs.
        var survivors = ValidateBindings(MonitorAlternatives(commandLines, latest), latest, overrides, unbound, diagnostics);

        var sequences = survivors.Where(s => s.Target.Action is not null)
            .GroupBy(s => s.Target.Action!.Value)
            .ToDictionary(group => group.Key, group => (IReadOnlyList<Chord[]>)group.Select(s => s.Alternative.Keybind).ToList());
        foreach (var (command, _) in commandLines)
        {
            command.Shortcut = string.Join('|',
                survivors.Where(s => s.Target == KeybindTarget.Command(command.Id)).Select(s => s.Alternative.Raw));
            command.Repeats = command.Repeats && KeptSequence(survivors, KeybindTarget.Command(command.Id));
        }
        var repeating = latest.Values
            .Where(line => line.Repeats && KeptSequence(survivors, KeybindTarget.Builtin(line.Action)))
            .Select(line => line.Action).ToHashSet();
        RestoreStrandedDefaults(unbound, overrides, survivors);

        return (new Keymap(overrides, commandLines.ConvertAll(line => line.Command), globalHotkey, unbound, sequences,
            repeating), diagnostics);
    }

    private static bool KeptSequence(List<MonitorAlternative> survivors, KeybindTarget target) =>
        survivors.Exists(s => s.Target == target && s.Alternative.Keybind.Length > 1);

    /// <summary>One valid map line: its menu chord if it has one, and the alternatives matched outside the
    /// menu path.</summary>
    private sealed record ParsedMapLine(BuiltinAction Action, Chord? Chord,
        IReadOnlyList<KeybindAlternative> Alternatives, bool Repeats, int Line)
    {
        public bool HasSiblings => Chord is not null || Alternatives.Count > 1;
    }

    /// <summary>A custom command beside the alternatives that key it. Its Shortcut is written once, from
    /// the ones that survive.</summary>
    private readonly record struct ParsedCommandLine(CustomCommand Command, IReadOnlyList<KeybindAlternative> Alternatives);

    /// <summary>One alternative entering the cross-section passes. Line is 0 for a custom command, whose
    /// source line is not tracked.</summary>
    private readonly record struct MonitorAlternative(KeybindTarget Target, string OwnerName,
        KeybindAlternative Alternative, bool HasSiblings, int Line)
    {
        public string Owner => Target.Action is null ? $"custom command '{OwnerName}'" : $"built-in '{OwnerName}'";

        private string Subject =>
            $"{Owner} {(Target.Action is null ? "shortcut" : "chord")} '{Alternative.Raw}'";

        public KeymapDiagnostic Dropped(string conflict) =>
            new(Line, $"{Subject} conflicts with {conflict}; {(HasSiblings ? "alternative" : "keybind")} dropped");
    }

    private static string MapSkipped(bool hasSiblings) => hasSiblings ? "alternative skipped" : "map skipped";

    /// <summary>
    /// Actions whose shipped default sits on a chord an older keymap.conf may already use (upstream
    /// eb29d556): cmd+shift+d belonged to dashboard before toggle_horizontal_split took it, and
    /// cmd+shift+g was free before dashboard took it; cmd+shift+j was free before toggle_overlay took it (upstream
    /// 7f450d17); pause and shift+pause were free before convert_layout and revert_layout took them. A file that explicitly binds that chord to
    /// something else, by a map line or a custom command, keeps it: the action ships keyless instead
    /// of invalidating the file, unless the file maps the action itself.
    /// </summary>
    private static IEnumerable<BuiltinAction> VacatedDefaults(Dictionary<BuiltinAction, ParsedMapLine> mapLines,
        List<ParsedCommandLine> commandLines)
    {
        BuiltinAction[] lateDefaults =
        [
            BuiltinAction.ToggleHorizontalSplit, BuiltinAction.Dashboard, BuiltinAction.ToggleOverlay,
            BuiltinAction.ConvertLayout, BuiltinAction.RevertLayout,
        ];
        var used = mapLines.Values.Where(line => line.Chord is not null).Select(line => line.Chord!.Value)
            .Concat(mapLines.Values.SelectMany(line => line.Alternatives).Select(a => a.Keybind[0]))
            .Concat(commandLines.SelectMany(line => line.Alternatives).Select(a => a.Keybind[0]))
            .ToHashSet();
        return lateDefaults.Where(action => !mapLines.ContainsKey(action)
            && WindowsDefaultChords.ShippedFor(action) is { } chord && used.Contains(chord));
    }

    /// <summary>
    /// Hands the shipped default back to every action the file left with nothing: its line lost the last
    /// bind, or the binding that vacated the default did not survive. The action stays unbound when
    /// something else holds that chord.
    /// </summary>
    private static void RestoreStrandedDefaults(HashSet<BuiltinAction> unbound,
        Dictionary<BuiltinAction, Chord> overrides, List<MonitorAlternative> survivors)
    {
        var stranded = unbound.Except(survivors.Select(s => s.Target.Action).OfType<BuiltinAction>()).ToHashSet();
        if (stranded.Count == 0) return;

        var occupied = survivors.Select(s => s.Alternative.Keybind[0]).ToHashSet();
        foreach (var action in BuiltinActions.All.Where(a => !stranded.Contains(a)))
        {
            if (MenuChord(action, overrides, unbound) is { } chord) occupied.Add(chord);
        }
        unbound.ExceptWith(stranded.Where(action =>
            WindowsDefaultChords.ShippedFor(action) is { } chord && !occupied.Contains(chord)));
    }

    /// <summary>The menu chord an action resolves to against a given override set: the parse-time form of
    /// <see cref="Keymap.EquivalentFor"/>.</summary>
    private static Chord? MenuChord(BuiltinAction action, Dictionary<BuiltinAction, Chord> overrides,
        HashSet<BuiltinAction> unbound) =>
        overrides.TryGetValue(action, out var chord) ? chord
            : unbound.Contains(action) ? null : WindowsDefaultChords.ShippedFor(action);

    private static void ParseGlobalHotkey(string rest, int line, ref Chord? hotkey,
                                         List<KeymapDiagnostic> diagnostics)
    {
        var token = new string(rest.TakeWhile(c => !char.IsWhiteSpace(c)).ToArray());
        string? error = null;
        if (token.Length == 0)
            error = "global-hotkey needs a chord";
        else if (rest[token.Length..].Trim().Length != 0)
            error = $"global-hotkey takes one chord, found '{rest}'";
        else if (Keybinds.Parse(token) is not { Length: 1 } binding)
            error = $"invalid global-hotkey chord '{token}'";
        else if (!binding[0].CanStartShortcut)
            error = $"global-hotkey '{token}' must include a modifier";
        else if (WindowsVirtualKeyNames.KeyCode(binding[0].Key) is null)
            error = $"global-hotkey '{token}' names no key position; write a shifted symbol as shift+<base>";
        else
            hotkey = binding[0];
        if (error is not null) diagnostics.Add(new(line, error));
    }

    /// <summary>
    /// The menu chords of the file, minus every one that ends on a chord another action also resolves to.
    /// A dropped override goes back to its own default and may collide afresh, so the pass repeats until
    /// nothing collides. All overridden owners of a chord drop together: an override loses to an unmoved
    /// default, and of several overrides none is kept, so the order of the lines decides nothing.
    /// </summary>
    private static Dictionary<BuiltinAction, Chord> ResolveBuiltinOverrides(
        Dictionary<BuiltinAction, ParsedMapLine> mapLines, HashSet<BuiltinAction> unbound,
        List<KeymapDiagnostic> diagnostics)
    {
        var candidates = mapLines.Values.Where(line => line.Chord is not null)
            .ToDictionary(line => line.Action, line => line.Chord!.Value);

        var dropped = new List<(ParsedMapLine Loser, BuiltinAction Peer)>();
        while (true)
        {
            var drops = BuiltinCollisionDrops(candidates, unbound);
            if (drops.Count == 0) break;
            foreach (var (loser, peer) in drops)
            {
                candidates.Remove(loser);
                dropped.Add((mapLines[loser], peer));
            }
        }

        foreach (var (loser, peer) in dropped.OrderBy(d => d.Loser.Line))
        {
            diagnostics.Add(new KeymapDiagnostic(loser.Line,
                $"chord conflicts with built-in '{peer.WireName()}'; {MapSkipped(loser.Alternatives.Count > 0)}"));
        }
        return candidates;
    }

    private static List<(BuiltinAction Loser, BuiltinAction Peer)> BuiltinCollisionDrops(
        Dictionary<BuiltinAction, Chord> candidates, HashSet<BuiltinAction> unbound)
    {
        var drops = new List<(BuiltinAction, BuiltinAction)>();
        var collisions = BuiltinActions.All
            .Select(action => (Action: action, Chord: MenuChord(action, candidates, unbound)))
            .Where(owner => owner.Chord is not null)
            .GroupBy(owner => owner.Chord!.Value, owner => owner.Action)
            .Where(owners => owners.Count() > 1);
        foreach (var owners in collisions)
        {
            var defaults = owners.Where(owner => !candidates.ContainsKey(owner)).ToList();
            foreach (var loser in owners.Where(candidates.ContainsKey))
            {
                drops.Add((loser, defaults.Count > 0
                    ? defaults[0]
                    : owners.Where(owner => owner != loser).OrderBy(owner => owner.WireName(), StringComparer.Ordinal).First()));
            }
        }
        return drops;
    }

    /// <summary>Every alternative matched outside the menu path: the custom commands first, then the map
    /// lines in file order.</summary>
    private static List<MonitorAlternative> MonitorAlternatives(List<ParsedCommandLine> commandLines,
        Dictionary<BuiltinAction, ParsedMapLine> mapLines) =>
        commandLines.SelectMany(line => line.Alternatives.Select(alternative => new MonitorAlternative(
                KeybindTarget.Command(line.Command.Id), line.Command.Name, alternative, line.Alternatives.Count > 1, 0)))
            .Concat(mapLines.Values.OrderBy(line => line.Line).SelectMany(line => line.Alternatives.Select(alternative =>
                new MonitorAlternative(KeybindTarget.Builtin(line.Action), line.Action.WireName(), alternative,
                    line.HasSiblings, line.Line))))
            .ToList();

    /// <summary>
    /// Cross-section validation. First drop every alternative whose FIRST chord is an active menu chord (it
    /// shadows anything that starts with it) or that has a reserved chord at ANY position. Then settle the
    /// duplicate and prefix conflicts of the rest over one fixed set of pairs: two targets both lose, and
    /// inside one target the longer alternative loses, because the shorter one fires first. Nothing is
    /// recomputed after a drop, which is what makes the result independent of the order of the file.
    /// </summary>
    private static List<MonitorAlternative> ValidateBindings(List<MonitorAlternative> alternatives,
        Dictionary<BuiltinAction, ParsedMapLine> mapLines, Dictionary<BuiltinAction, Chord> overrides,
        HashSet<BuiltinAction> unbound, List<KeymapDiagnostic> diagnostics)
    {
        var menuOwners = new Dictionary<Chord, BuiltinAction>();
        foreach (var action in BuiltinActions.All)
        {
            if (MenuChord(action, overrides, unbound) is { } chord) menuOwners[chord] = action;
        }

        var unshadowed = new List<MonitorAlternative>();
        foreach (var alternative in alternatives)
        {
            var keybind = alternative.Alternative.Keybind;
            if (menuOwners.TryGetValue(keybind[0], out var owner))
            {
                // the default of a rejected override is not on the line the user wrote, so name its owner.
                var reverted = mapLines.TryGetValue(owner, out var line) && line.Chord is not null
                    && !overrides.ContainsKey(owner) && alternative.Target != KeybindTarget.Builtin(owner);
                diagnostics.Add(alternative.Dropped(reverted ? $"built-in '{owner.WireName()}'" : "a built-in"));
            }
            else if (keybind.Any(Keybinds.IsReservedMonitorChord))
                diagnostics.Add(alternative.Dropped("a reserved shortcut"));
            else
                unshadowed.Add(alternative);
        }

        var offenders = new Dictionary<int, string>();
        foreach (var (first, second) in Keybinds.Conflicts(unshadowed.ConvertAll(a => a.Alternative.Keybind)))
        {
            var (a, b) = (unshadowed[first], unshadowed[second]);
            if (a.Target == b.Target)
            {
                var longer = a.Alternative.Keybind.Length < b.Alternative.Keybind.Length ? second : first;
                offenders.TryAdd(longer, a.Owner);
                continue;
            }
            offenders.TryAdd(first, b.Owner);
            offenders.TryAdd(second, a.Owner);
        }

        var survivors = new List<MonitorAlternative>();
        for (var index = 0; index < unshadowed.Count; index++)
        {
            if (offenders.TryGetValue(index, out var other)) diagnostics.Add(unshadowed[index].Dropped(other));
            else survivors.Add(unshadowed[index]);
        }
        return survivors;
    }

    /// <summary>Strip a trailing inline comment: a # is a comment when preceded by unescaped whitespace AND
    /// outside a quoted span (single OR double — a shell line like git commit -m 'fix #42' keeps
    /// its #). Start-of-line counts as preceded-by-whitespace. Outside single quotes a backslash escapes the
    /// next character, so "Fix \"#42\"" and ticket\ #42 keep their # (upstream #1163). A command line's
    /// quoted name stays literal, as ParseCommandLine reads it.</summary>
    private static string StripComment(string line)
    {
        var inSingleQuotes = false;
        var inDoubleQuotes = false;
        var previousWasSpace = true;
        var escaped = false;
        var literalEnd = RawCommandNameEnd(line);
        var result = new StringBuilder(line.Length);
        for (var index = 0; index < line.Length; index++)
        {
            var ch = line[index];
            var escapes = literalEnd < 0 || index >= literalEnd;
            if (escaped || (ch == '\\' && escapes && !inSingleQuotes))
            {
                escaped = !escaped;
                result.Append(ch);
                previousWasSpace = false;
                continue;
            }
            if (ch == '"' && !inSingleQuotes)
            {
                inDoubleQuotes = !inDoubleQuotes;
                result.Append(ch);
                previousWasSpace = false;
                continue;
            }
            if (ch == '\'' && !inDoubleQuotes)
            {
                inSingleQuotes = !inSingleQuotes;
                result.Append(ch);
                previousWasSpace = false;
                continue;
            }
            if (ch == '#' && !inSingleQuotes && !inDoubleQuotes && previousWasSpace)
                break;
            result.Append(ch);
            previousWasSpace = char.IsWhiteSpace(ch);
        }
        return result.ToString();
    }

    /// <summary>The index in <paramref name="text"/> past a command name that starts at
    /// <paramref name="start"/>: its opening quote through the first next one, no escapes. -1 when there is
    /// none.</summary>
    private static int CommandNameEnd(string text, int start)
    {
        if (start >= text.Length || text[start] != '"') return -1;
        var close = text.IndexOf('"', start + 1);
        return close < 0 ? -1 : close + 1;
    }

    /// <summary><see cref="CommandNameEnd"/> for an unparsed line, -1 unless the line's verb is command.</summary>
    private static int RawCommandNameEnd(string line)
    {
        const string verb = "command";
        var start = 0;
        while (start < line.Length && char.IsWhiteSpace(line[start])) start++;
        var verbEnd = start;
        while (verbEnd < line.Length && !char.IsWhiteSpace(line[verbEnd])) verbEnd++;
        if (!line.AsSpan(start, verbEnd - start).SequenceEqual(verb)) return -1;
        var nameStart = verbEnd;
        while (nameStart < line.Length && char.IsWhiteSpace(line[nameStart])) nameStart++;
        return CommandNameEnd(line, nameStart);
    }

    /// <summary>Parse the remainder of a map line: &lt;chord&gt; [--repeat] &lt;action&gt;. On failure appends a
    /// diagnostic and leaves the lines untouched; duplicate detection is deferred to the final pass.</summary>
    private static void ParseMapLine(string rest, int line, List<ParsedMapLine> mapLines,
        List<KeymapDiagnostic> diagnostics)
    {
        // split on the first run of general whitespace (space OR tab).
        var chordEnd = 0;
        while (chordEnd < rest.Length && !char.IsWhiteSpace(rest[chordEnd])) chordEnd++;
        var chordText = rest[..chordEnd];
        var actionName = rest[chordEnd..].Trim();
        var repeats = string.Concat(actionName.TakeWhile(ch => !char.IsWhiteSpace(ch))) == RepeatOption;
        if (repeats) actionName = actionName[RepeatOption.Length..].Trim();
        if (chordText.Length == 0 || actionName.Length == 0)
        {
            diagnostics.Add(new KeymapDiagnostic(line, "map requires a chord and an action"));
            return;
        }

        if (Keybinds.ParseAlternatives(chordText) is not { } parsed)
        {
            diagnostics.Add(new KeymapDiagnostic(line, $"invalid chord '{chordText}'"));
            return;
        }
        var (chord, alternatives) = SplitMapAlternatives(parsed, line, diagnostics);
        if (chord is null && alternatives.Count == 0) return;
        if (!BuiltinActions.TryParse(actionName, out var action))
        {
            diagnostics.Add(new KeymapDiagnostic(line, $"unknown action '{actionName}'"));
            return;
        }
        mapLines.Add(new ParsedMapLine(action, chord, alternatives, repeats, line));
    }

    /// <summary>
    /// Sort a map line's alternatives by how they are dispatched: the first single chord the menu may hold
    /// becomes the menu chord, every other one is matched like a custom shortcut and follows its rules. An
    /// alternative that breaks a rule is reported and dropped alone.
    /// </summary>
    private static (Chord? MenuChord, List<KeybindAlternative> Alternatives) SplitMapAlternatives(
        IReadOnlyList<KeybindAlternative> parsed, int line, List<KeymapDiagnostic> diagnostics)
    {
        var skipped = MapSkipped(parsed.Count > 1);
        Chord? menuChord = null;
        var alternatives = new List<KeybindAlternative>();
        foreach (var alternative in parsed)
        {
            var (raw, keybind) = alternative;
            // a chord owned by an always-on monitor is dead at any position of a sequence.
            if (keybind.Any(Keybinds.IsReservedMonitorChord))
            {
                diagnostics.Add(new KeymapDiagnostic(line, $"chord '{raw}' is a reserved shortcut; {skipped}"));
                continue;
            }
            if (menuChord is null && keybind.Length == 1)
            {
                // a modifier-less arrow would install an always-on key-equivalent that swallows the key
                // everywhere at once (terminal, palettes, dashboard grid, every text field).
                if (Keybinds.BindableArrowKeys.Contains(keybind[0].Key) && keybind[0].Mods == Modifiers.None)
                {
                    diagnostics.Add(new KeymapDiagnostic(line, $"bare arrow chord '{raw}' needs a modifier; {skipped}"));
                    continue;
                }
                menuChord = keybind[0];
                continue;
            }
            if (!keybind[0].CanStartShortcut)
            {
                diagnostics.Add(new KeymapDiagnostic(line, $"chord '{raw}' needs a modifier on its first key; {skipped}"));
                continue;
            }
            alternatives.Add(alternative);
        }
        return (menuChord, alternatives);
    }

    /// <summary>Parse the remainder of a command line: "&lt;name&gt;" [chord] [options] &lt;shell...&gt;. On failure
    /// appends a diagnostic and leaves the commands untouched.</summary>
    private static void ParseCommandLine(string rest, int line, List<ParsedCommandLine> commandLines,
        List<KeymapDiagnostic> diagnostics)
    {
        var nameEnd = CommandNameEnd(rest, 0);
        if (nameEnd < 0)
        {
            diagnostics.Add(new KeymapDiagnostic(line, "command requires a quoted name"));
            return;
        }
        var name = rest[1..(nameEnd - 1)];
        var afterName = rest[nameEnd..].Trim();

        // the token right after the closing quote is the chord iff it parses AND starts with a modifier or a
        // function key; otherwise the whole remainder is the shell line (palette-only). That way a custom
        // shortcut can't shadow a bare terminal key, and a palette-only shell line that starts with a
        // single-char token isn't swallowed as a binding. One alternative that fails this drops alone.
        var tokenEnd = 0;
        while (tokenEnd < afterName.Length && !char.IsWhiteSpace(afterName[tokenEnd])) tokenEnd++;
        var firstToken = afterName[..tokenEnd];
        var kept = new List<KeybindAlternative>();
        var shellLine = afterName;
        if (firstToken.Length > 0 && Keybinds.ParseAlternatives(firstToken) is { } parsed)
        {
            kept.AddRange(parsed.Where(alternative => alternative.Keybind[0].CanStartShortcut));
            if (kept.Count == 0)
            {
                diagnostics.Add(new KeymapDiagnostic(line,
                    $"command '{name}' shortcut '{firstToken}' must include a modifier; treating the line as palette-only"));
            }
            else
            {
                foreach (var dropped in parsed.Where(alternative => !alternative.Keybind[0].CanStartShortcut))
                {
                    diagnostics.Add(new KeymapDiagnostic(line,
                        $"command '{name}' shortcut '{dropped.Raw}' must include a modifier; alternative skipped"));
                }
                shellLine = afterName[firstToken.Length..].Trim();
            }
        }
        else if (Keybinds.HasMalformedAlternative(firstToken))
        {
            diagnostics.Add(new KeymapDiagnostic(line,
                $"command '{name}' shortcut '{firstToken}' has an invalid alternative; treating the line as palette-only"));
        }

        var command = ParseCommandOptions(shellLine, name, line, diagnostics);
        if (command is null) return;

        // a name addresses at most one command, because `keymap run` looks commands up by name
        if (commandLines.Exists(c => string.Equals(c.Command.Name, name, StringComparison.Ordinal)))
        {
            diagnostics.Add(new KeymapDiagnostic(line, $"command '{name}' is already defined; command skipped"));
            return;
        }

        commandLines.Add(new ParsedCommandLine(command, kept));
    }

    private const string RepeatOption = "--repeat";

    private static readonly string[] ErrorOptions = { "--error-hud", "--error-position", "--error-pane" };

    /// <summary>Consume the contiguous --repeat and --error-* prefix of the shell line. The first other token (or a
    /// "--" terminator, which is consumed) ends it, so later text, quoting and spacing stay the shell's.
    /// Returns null after adding a diagnostic when the line must be skipped.</summary>
    private static CustomCommand? ParseCommandOptions(string body, string name, int line,
        List<KeymapDiagnostic> diagnostics)
    {
        var command = new CustomCommand(name, "", "");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var rest = body;

        CustomCommand? Reject(string reason)
        {
            diagnostics.Add(new KeymapDiagnostic(line, $"command '{name}' {reason}"));
            return null;
        }

        string TakeToken()
        {
            var end = 0;
            while (end < rest.Length && !char.IsWhiteSpace(rest[end])) end++;
            var token = rest[..end];
            rest = rest[end..].TrimStart();
            return token;
        }

        while (rest.Length > 0)
        {
            var end = 0;
            while (end < rest.Length && !char.IsWhiteSpace(rest[end])) end++;
            var option = rest[..end];
            if (option == "--")
            {
                TakeToken();
                break;
            }
            if (option == RepeatOption)
            {
                if (command.Repeats) return Reject($"repeats option '{option}'");
                TakeToken();
                command.Repeats = true;
                continue;
            }
            if (!option.StartsWith("--error-", StringComparison.Ordinal)) break;
            if (Array.IndexOf(ErrorOptions, option) < 0) return Reject($"has unknown option '{option}'");
            if (!seen.Add(option)) return Reject($"repeats option '{option}'");
            TakeToken();
            switch (option)
            {
                case "--error-hud":
                    command.ErrorHud = true;
                    break;
                case "--error-position":
                    if (HudPositions.Parse(TakeToken()) is not { } position)
                        return Reject("requires a valid HUD position after --error-position");
                    command.ErrorPosition = position;
                    break;
                default:
                    command.ErrorPane = TakeToken() switch
                    {
                        "left" => OverlayPane.Left,
                        "right" => OverlayPane.Right,
                        _ => null,
                    };
                    if (command.ErrorPane is null) return Reject("requires left or right after --error-pane");
                    break;
            }
        }

        if (!command.ErrorHud && seen.Count > 0) return Reject("requires --error-hud for error placement options");
        if (rest.Length == 0) return Reject("has no shell line");
        command.Command = rest;
        return command;
    }
}
