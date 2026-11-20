using AgTerm.Core.Model;
using Xunit;

namespace AgTerm.Core.Tests.Model;

// upstream MarkdownPageTests (#866)
public class MarkdownPageTests : IDisposable
{
    private readonly string _folder;

    public MarkdownPageTests()
    {
        _folder = Directory.CreateTempSubdirectory("agt-md-").FullName;
        Directory.CreateDirectory(Path.Combine(_folder, "img"));
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static MarkdownPage.Image Image(string reference, string path) => new(reference, path);

    private string Touch(string relative)
    {
        var path = Path.Combine(_folder, relative);
        File.WriteAllText(path, "x");
        return path;
    }

    [Fact]
    public void TheSourceAndTheImageMapStayInertText()
    {
        const string source = "</pre><script>alert(1)</script> <img src=x onerror=y> & \"q\" 'a'";
        var html = MarkdownPage.Html(source, new Dictionary<string, int> { ["a\"><script>"] = 0 },
                                     ["https://agterm-md.example/image/0"], "p{}");

        Assert.DoesNotContain("<script>", html);
        Assert.DoesNotContain("<img", html);
        Assert.Contains("&lt;/pre&gt;&lt;script&gt;alert(1)&lt;/script&gt; &lt;img src=x onerror=y&gt; &amp; &quot;q&quot; &#39;a&#39;", html);
        Assert.Contains(
            "data-images=\"{&quot;references&quot;:{&quot;a\\&quot;&gt;&lt;script&gt;&quot;:0},&quot;uris&quot;:[&quot;https://agterm-md.example/image/0&quot;]}\"",
            html);
        Assert.Contains("default-src 'none'; img-src 'self'; style-src 'unsafe-inline'", html);
        Assert.Contains("<style>p{}</style>", html);
    }

    [Fact]
    public void TheReferencesTravelInOrdinalKeyOrder()
    {
        var html = MarkdownPage.Html("", new Dictionary<string, int> { ["b"] = 1, ["B"] = 0, ["a"] = 1 }, ["u0", "u1"], "");

        Assert.Contains("{&quot;references&quot;:{&quot;B&quot;:0,&quot;a&quot;:1,&quot;b&quot;:1},", html);
    }

    // regression: a quote or bracket fused with a combining mark is one Character and skipped escaping
    [Fact]
    public void AMetacharacterFollowedByACombiningMarkIsStillEscaped()
    {
        var html = MarkdownPage.Html("<\u0301b>", new Dictionary<string, int> { ["x\"\u0301 data-test=1.png"] = 0 }, ["u"], "");

        Assert.Contains("x\\&quot;\u0301 data-test=1.png", html);
        Assert.Contains("&lt;\u0301b&gt;", html);
    }

    [Fact]
    public void InlineAndReferenceImagesInsideTheFolderResolve()
    {
        var shot = Touch(@"img\shot.png");
        var reference = Touch("ref.jpg");

        var found = MarkdownPage.ImageReferences("![a](img/shot.png) ![b](./img/shot.png) ![c][r]\n\n[r]: ref.jpg\n", _folder);

        Assert.Equal([Image("img/shot.png", shot), Image("./img/shot.png", shot), Image("ref.jpg", reference)], found);
    }

    [Fact]
    public void SpacedAndNonAsciiNamesAreKeyedDecoded()
    {
        var spaced = Touch("my shot.png");
        var accented = Touch("café.png");

        var found = MarkdownPage.ImageReferences("![a](<my shot.png>) ![b](my%20shot.png) ![c](café.png)", _folder);

        Assert.Equal([Image("my shot.png", spaced), Image("café.png", accented)], found);
    }

    [Fact]
    public void AnImageInsideALinkOrAHeadingStillResolves()
    {
        var shot = Touch("shot.png");

        var found = MarkdownPage.ImageReferences("# ![t](shot.png)\n\n[![a](./shot.png)](https://x.io/)", _folder);

        Assert.Equal([Image("shot.png", shot), Image("./shot.png", shot)], found);
    }

    [Theory]
    [InlineData("https://x.io/a.png")]
    [InlineData("data:image/png;base64,AA==")]
    [InlineData("../outside.png")]
    [InlineData(@"..\outside.png")]
    [InlineData("~/a.png")]
    [InlineData(@"C:\Windows\win.ini")]
    [InlineData("/Windows/win.ini")]
    [InlineData("img/missing/../../..")]
    [InlineData(@"\\server\share\a.png")]
    [InlineData("//server/share/a.png")]
    [InlineData("img/CON")]
    [InlineData("C:a.png")]
    public void RemoteDataAndEscapingReferencesAreLeftOut(string reference)
    {
        Touch(@"img\a.png");
        Assert.Null(MarkdownPage.LocalPath(reference, _folder));
    }

    [Fact]
    public void AnEscapingReferenceInTheMarkdownIsLeftOut() =>
        Assert.Empty(MarkdownPage.ImageReferences("![x](../outside.png) ![y](https://x.io/a.png)", _folder));

    [Fact]
    public void AnAbsoluteReferenceInsideTheFolderResolvesAndAFileUrlDoesNot()
    {
        var shot = Touch(@"img\shot.png");

        Assert.Equal(shot, MarkdownPage.LocalPath(shot, _folder));
        Assert.Equal(shot, MarkdownPage.LocalPath(shot.Replace('\\', '/'), _folder));
        Assert.Null(MarkdownPage.LocalPath("file:///" + shot.Replace('\\', '/'), _folder));
    }

    [Fact]
    public void ARootedReferenceWithoutADriveResolvesOnTheFolderDrive()
    {
        var shot = Touch(@"img\shot.png");

        Assert.Equal(shot, MarkdownPage.LocalPath(shot[2..].Replace('\\', '/'), _folder));
    }

    [Fact]
    public void AnOutwardSymlinkIsRefusedAndAnInwardOneResolvesToItsTarget()
    {
        var outside = Path.Combine(Path.GetTempPath(), $"agt-md-out-{Guid.NewGuid():N}.png");
        File.WriteAllText(outside, "x");
        try
        {
            File.CreateSymbolicLink(Path.Combine(_folder, "out.png"), outside);
            var shot = Touch(@"img\shot.png");
            File.CreateSymbolicLink(Path.Combine(_folder, "in.png"), shot);

            var found = MarkdownPage.ImageReferences("![o](out.png) ![i](in.png) ![s](img/shot.png)", _folder);

            Assert.Equal([Image("in.png", shot), Image("img/shot.png", shot)], found);
        }
        finally
        {
            File.Delete(outside);
        }
    }

    [Fact]
    public void AFolderLinkInsidePointingOutIsRefused()
    {
        var outside = Directory.CreateTempSubdirectory("agt-md-outdir-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(outside, "a.png"), "x");
            Directory.CreateSymbolicLink(Path.Combine(_folder, "linked"), outside);

            Assert.Empty(MarkdownPage.ImageReferences("![a](linked/a.png)", _folder));
        }
        finally
        {
            Directory.Delete(outside, recursive: true);
        }
    }

    [Fact]
    public void ASymlinkedFolderStillContainsItsOwnPictures()
    {
        var link = Path.Combine(Path.GetTempPath(), $"agt-md-link-{Guid.NewGuid():N}");
        Directory.CreateSymbolicLink(link, _folder);
        try
        {
            var shot = Touch(@"img\shot.png");

            Assert.Equal([Image("img/shot.png", shot)], MarkdownPage.ImageReferences("![s](img/shot.png)", link));
        }
        finally
        {
            Directory.Delete(link);
        }
    }
}
