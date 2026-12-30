using System.Diagnostics;

namespace AgTerm.App;

/// <summary>Sets the theme of a window's title bar. Windows draws the title bar again on every set, also with the same
/// theme, and the set throws <see cref="SurfaceBeingRendered"/> while an earlier drawing is not finished. This happens
/// when the Transparency effects are switched, and nothing catches it in a dispatcher callback, so the app ends.
/// The theme is set only when it changes, and a refused set is done again through <paramref name="later"/>.</summary>
internal sealed class TitleBarTheming(Action<bool> apply, Action<Action> later)
{
    /// <summary>DCOMPOSITION_ERROR_SURFACE_BEING_RENDERED.</summary>
    internal const int SurfaceBeingRendered = unchecked((int)0x88980801);
    internal const int MaxRetries = 10;

    private bool _wanted;
    private bool? _applied;
    private bool _retryWaits;
    private int _retries;

    public void Set(bool dark)
    {
        _wanted = dark;
        Apply();
    }

    private void Apply()
    {
        if (_applied == _wanted)
            return;
        _applied = null;
        try
        {
            apply(_wanted);
            _applied = _wanted;
            _retries = 0;
        }
        catch (Exception exception) when (exception.HResult == SurfaceBeingRendered)
        {
            Retry();
        }
    }

    private void Retry()
    {
        if (_retryWaits)
            return;
        if (_retries == MaxRetries)
        {
            _retries = 0;
            Trace.TraceError("The title bar theme was not set: the title bar was being drawn at every try.");
            return;
        }
        _retries++;
        _retryWaits = true;
        later(() =>
        {
            _retryWaits = false;
            Apply();
        });
    }
}
