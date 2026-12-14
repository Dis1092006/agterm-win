namespace AgTerm.Xterm.Tests;

public sealed class HtmlUserActivationTests
{
    [Fact]
    public void TheAppsOwnLoadAndItsRedirectsAreNotTheUsers()
    {
        var activation = new HtmlUserActivation();
        activation.AppStarts();

        Assert.False(activation.MainFrame(userInitiated: true, redirected: false));
        Assert.False(activation.MainFrame(userInitiated: true, redirected: true));
    }

    [Fact]
    public void AClickAfterTheAppsLoadAndItsRedirectsAreTheUsers()
    {
        var activation = new HtmlUserActivation();
        activation.AppStarts();
        activation.MainFrame(userInitiated: true, redirected: false);

        Assert.True(activation.MainFrame(userInitiated: true, redirected: false));
        Assert.True(activation.MainFrame(userInitiated: true, redirected: true));
        Assert.False(activation.MainFrame(userInitiated: false, redirected: false));
    }

    // a load that moves only within the document starts no navigation, so the next one is not the app's
    [Fact]
    public void AnAppLoadThatStartedNoNavigationIsForgottenWhenThePageChanges()
    {
        var activation = new HtmlUserActivation();
        activation.AppStarts();
        activation.PageChanged();

        Assert.True(activation.MainFrame(userInitiated: true, redirected: false));
    }
}
