using System.Runtime.InteropServices;
using AgTerm.App;

namespace AgTerm.Xterm.Tests;

public sealed class TitleBarThemingTests
{
    private readonly List<bool> _calls = [];
    private readonly Queue<Action> _later = new();
    private int _failures;
    private int _failureCode = TitleBarTheming.SurfaceBeingRendered;

    private TitleBarTheming Make() => new(
        dark =>
        {
            _calls.Add(dark);
            if (_failures > 0)
            {
                _failures--;
                throw new COMException("title bar", _failureCode);
            }
        },
        _later.Enqueue);

    [Fact]
    public void The_same_theme_is_not_set_again()
    {
        var theming = Make();

        theming.Set(true);
        theming.Set(true);
        theming.Set(false);

        Assert.Equal([true, false], _calls);
    }

    [Fact]
    public void A_title_bar_that_is_being_drawn_gets_the_theme_later()
    {
        _failures = 2;
        var theming = Make();

        theming.Set(true);
        while (_later.TryDequeue(out var retry))
            retry();
        theming.Set(true);

        Assert.Equal([true, true, true], _calls);
    }

    [Fact]
    public void A_retry_sets_the_last_theme_and_only_once()
    {
        _failures = 2;
        var theming = Make();

        theming.Set(true);
        theming.Set(false);
        while (_later.TryDequeue(out var retry))
            retry();

        Assert.Equal([true, false, false], _calls);
    }

    [Fact]
    public void Retries_end_and_the_next_change_tries_again()
    {
        _failures = int.MaxValue;
        var theming = Make();

        theming.Set(true);
        while (_later.TryDequeue(out var retry))
            retry();
        Assert.Equal(1 + TitleBarTheming.MaxRetries, _calls.Count);

        _failures = 0;
        theming.Set(true);
        Assert.Equal(2 + TitleBarTheming.MaxRetries, _calls.Count);
    }

    [Fact]
    public void Another_error_is_not_hidden()
    {
        _failures = 1;
        _failureCode = unchecked((int)0x80004005);

        Assert.Throws<COMException>(() => Make().Set(true));
        Assert.Empty(_later);
    }
}
