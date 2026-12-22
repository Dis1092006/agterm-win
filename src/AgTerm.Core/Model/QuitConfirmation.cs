namespace AgTerm.Core.Model;

/// <summary>The text of the quit question (upstream QuitPrompt.swift, its non-Live wording: the port has no
/// Live restore mode).</summary>
public static class QuitPrompt
{
    public const string Title = "Quit agterm-win?";
    public const string DontAskAgain = "Don't ask again";

    public static string Message(int windows, int sessions)
    {
        var windowClause = windows == 1 ? "1 window" : $"{windows} windows";
        var sessionClause = sessions == 1 ? "1 session" : $"{sessions} sessions";
        return $"This closes {windowClause} and {sessionClause}, ending all running shells."
            + "\n\nYou can turn this confirmation back on in Settings ▸ General.";
    }
}

public sealed record QuitAnswer(bool Quit, bool DontAskAgain);

/// <summary>Whether a quit goes ahead. One instance serves the app, so a second quit does not ask again
/// while the first question is up. UI-thread-owned.</summary>
public sealed class QuitConfirmation
{
    private bool _asking;

    public async Task<bool> ConfirmAsync(
        bool? confirmQuit, int openWindows, Func<Task<QuitAnswer>> ask, Func<Task> turnOff)
    {
        if (_asking) return false;
        if (openWindows == 0 || confirmQuit == false) return true;

        QuitAnswer answer;
        _asking = true;
        try { answer = await ask(); }
        finally { _asking = false; }

        // Cancel ignores the box: nothing was confirmed to stop asking about
        if (!answer.Quit) return false;
        if (answer.DontAskAgain)
        {
            // upstream saves with try?: a settings file that cannot be written does not keep the app open
            try { await turnOff(); }
            catch (Exception exception)
            {
                System.Diagnostics.Trace.TraceError($"confirmQuit could not be saved: {exception}");
            }
        }
        return true;
    }
}
