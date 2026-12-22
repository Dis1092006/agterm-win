namespace AgTerm.Xterm.Tests;

public sealed class MenuItemRunsTests
{
    [Fact]
    public async Task An_item_counts_as_running_in_its_menu_until_it_is_done()
    {
        var runs = new MenuItemRuns<string>();
        var release = new TaskCompletionSource();

        var item = runs.RunAsync("recent", () => release.Task);

        try
        {
            Assert.True(runs.AnyRunning("recent"));
        }
        finally
        {
            release.SetResult();
            await item;
        }
        Assert.False(runs.AnyRunning("recent"));
    }

    [Fact]
    public async Task An_item_of_one_menu_does_not_count_for_another()
    {
        var runs = new MenuItemRuns<string>();
        var release = new TaskCompletionSource();

        var item = runs.RunAsync("app", () => release.Task);

        try
        {
            Assert.False(runs.AnyRunning("recent"));
        }
        finally
        {
            release.SetResult();
            await item;
        }
    }

    [Fact]
    public async Task A_failed_item_stops_counting()
    {
        var runs = new MenuItemRuns<string>();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            runs.RunAsync("app", () => Task.FromException(new InvalidOperationException())));

        Assert.False(runs.AnyRunning("app"));
    }

    [Fact]
    public async Task Two_items_of_one_menu_count_until_both_are_done()
    {
        var runs = new MenuItemRuns<string>();
        var first = new TaskCompletionSource();
        var second = new TaskCompletionSource();

        var one = runs.RunAsync("app", () => first.Task);
        var two = runs.RunAsync("app", () => second.Task);

        try
        {
            first.SetResult();
            await one;
            Assert.True(runs.AnyRunning("app"));
        }
        finally
        {
            second.SetResult();
            await two;
        }
        Assert.False(runs.AnyRunning("app"));
    }
}
