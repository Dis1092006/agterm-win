namespace AgTerm.Core.Keymap;

/// <summary>App-owned shortcuts, not BuiltinActions. A user binding reserves its first chord.</summary>
public static class SettingsShortcuts
{
    private static readonly PhysicalChord[] Chords = [new(false, true, false, ","), new(true, false, false, ",")];

    public static bool Opens(Keymap keymap, PhysicalChord chord) =>
        Chords.Contains(chord) &&
        !keymap.BuiltinOverrides.Values
            .Concat(keymap.BuiltinSequences.Values.SelectMany(sequences => sequences).Select(sequence => sequence[0]))
            .Concat(keymap.Commands.SelectMany(command => Keybinds.ParseAlternatives(command.Shortcut) ?? [])
                .Select(alternative => alternative.Keybind[0]))
            .SelectMany(WindowsChordDecoder.Presses).Contains(chord);

    public static HotkeyManifest AddToManifest(Keymap keymap, HotkeyManifest manifest) =>
        manifest with { BuiltinSingles = manifest.BuiltinSingles.Concat(Chords.Where(chord => Opens(keymap, chord))).Distinct().ToArray() };
}
