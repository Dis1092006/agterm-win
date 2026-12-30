using AgTerm.App;

namespace AgTerm.Xterm.Tests;

public class TitleBarRevealTests
{
    private readonly List<string> _calls = [];
    private bool _minimized;

    private TitleBarReveal Reveal() => new(() => _minimized,
        visible => _calls.Add(visible ? "show" : "hide"), () => _calls.Add("layout"));

    [Fact]
    public void Shown_and_laid_out_once_when_it_is_loaded()
    {
        var reveal = Reveal();
        reveal.WindowChanged();
        Assert.Empty(_calls);

        reveal.Loaded();
        reveal.WindowChanged();
        reveal.Loaded();

        Assert.Equal(1, _calls.Count(call => call == "layout"));
        Assert.Equal(["show", "layout"], _calls.Take(2));
    }

    [Fact]
    public void A_window_minimized_before_the_first_layout_gets_the_title_bar_when_it_comes_back()
    {
        var reveal = Reveal();
        _minimized = true;
        reveal.Loaded();
        reveal.WindowChanged();
        Assert.Empty(_calls);

        _minimized = false;
        reveal.WindowChanged();

        Assert.Equal(["show", "layout"], _calls);
    }

    [Fact]
    public void A_window_minimized_later_keeps_the_title_bar()
    {
        var reveal = Reveal();
        reveal.Loaded();
        _calls.Clear();

        _minimized = true;
        reveal.WindowChanged();

        Assert.Empty(_calls);
    }

    [Fact]
    public void Full_screen_hides_it_and_leaving_full_screen_shows_it()
    {
        var reveal = Reveal();
        reveal.SetFullscreen(true);
        reveal.Loaded();
        Assert.DoesNotContain("show", _calls);
        _calls.Clear();

        reveal.SetFullscreen(false);
        Assert.Equal(["show", "layout"], _calls);
        _calls.Clear();

        reveal.SetFullscreen(true);
        reveal.SetFullscreen(false);
        Assert.Equal(["hide", "show"], _calls);
    }

    [Fact]
    public void Leaving_full_screen_before_the_first_layout_does_not_show_it_yet()
    {
        var reveal = Reveal();
        reveal.SetFullscreen(true);
        reveal.SetFullscreen(false);
        Assert.DoesNotContain("show", _calls);

        reveal.Loaded();
        Assert.Equal(["show", "layout"], _calls.TakeLast(2));
    }
}
