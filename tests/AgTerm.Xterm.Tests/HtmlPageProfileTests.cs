using AgTerm.Core.Model;
using AgTerm.Core.Protocol;
using AgTerm.Xterm;

namespace AgTerm.Xterm.Tests;

public sealed class HtmlPageProfileTests
{
    private static readonly Guid Store = Guid.Parse("6F9619FF-8B86-D011-B42D-00C04FC964FF");

    private static HtmlOverlay Url(bool persistent) =>
        new(new HtmlSource.Url(new Uri("https://example.com/"))) { Persistent = persistent };

    [Fact]
    public void A_page_gets_an_in_private_profile_of_its_own()
    {
        var page = Url(persistent: false);

        Assert.Equal(new HtmlPageProfile($"agterm-page-{page.Id:N}", InPrivate: true), HtmlPageProfile.For(page, Store));
    }

    [Fact]
    public void A_persistent_page_uses_the_saved_profile_the_store_names()
    {
        Assert.Equal(new HtmlPageProfile($"agterm-browser-{Store:N}", InPrivate: false),
                     HtmlPageProfile.For(Url(persistent: true), Store));
    }

    [Fact]
    public void A_persistent_page_without_a_store_fails_instead_of_falling_back_to_memory()
    {
        var failure = Assert.Throws<InvalidOperationException>(() => HtmlPageProfile.For(Url(persistent: true), null));

        Assert.Equal(OverlayHtmlError.PersistentUnavailable, failure.Message);
    }
}
