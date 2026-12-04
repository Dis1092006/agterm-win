namespace AgTerm.Terminal.Keyboard;

internal static class ToUnicodeResult
{
    /// <summary>Only a printable single character is sent on to the pty: a dead key (negative), no result or several characters, and a control character are null.</summary>
    public static char? SingleChar(int count, char[] buffer) =>
        count == 1 && !char.IsControl(buffer[0]) ? buffer[0] : null;
}
