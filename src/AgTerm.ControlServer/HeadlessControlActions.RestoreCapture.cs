using AgTerm.Core.Model;
using AgTerm.Core.Protocol;

namespace AgTerm.ControlServer;

public sealed partial class HeadlessControlActions
{
    /// <summary>Whether "Restore running commands on restart" is on now. The application host reads the
    /// user's setting; any other host keeps the value it was made with.</summary>
    public Func<bool> RestoresRunningCommands { get; set; }

    /// <summary>The programs that session.restart and a duplicate must not run again.</summary>
    public RestoreDenylist RestoreDenylist { get; set; } = RestoreDenylist.Empty;

    /// <summary>restore.capture for this store. The application host adds the windows together.</summary>
    public ControlResponse CaptureRestoreCommands()
    {
        if (!RestoresRunningCommands())
            return Err("restore.capture requires rerun mode; configured restore mode is none");
        var captured = _store.CaptureForegroundCommands(keepPending: false);
        return CaptureAnswer(captured, _store.SaveChecked());
    }

    /// <summary>restore.clear for this store: the next launch starts plain shells.</summary>
    public ControlResponse ClearRestoreCommands()
    {
        _store.ClearForegroundCommands();
        return ClearAnswer(_store.SaveChecked());
    }

    /// <summary>The count goes with a failed save too, so the windows can be added together.</summary>
    public static ControlResponse CaptureAnswer(int captured, bool saved)
    {
        var text = $"captured {captured} {(captured == 1 ? "pane" : "panes")}";
        return saved
            ? new ControlResponse { Ok = true, Result = new ControlResult { Text = text, Count = captured } }
            : new ControlResponse
            {
                Ok = false,
                Error = text + " but at least one window's save failed; failed windows keep their argv in memory until they save successfully",
                Result = new ControlResult { Count = captured },
            };
    }

    public static ControlResponse ClearAnswer(bool saved) => saved
        ? Ok()
        : Err("cleared every open pane but at least one window's save failed; those windows keep their captured commands on disk until they save successfully");
}
