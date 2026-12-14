using System.Text;
using AgTerm.Core.Model;

namespace AgTerm.Core.Tests.Model;

// upstream MarkdownProbeTests (#866). Upstream embeds each picture as a data: URI; the port keeps the
// bytes, and the live page serves them from its own host.
public class MarkdownProbeTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("agt-md-probe-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Write(string text, string name) => WriteBytes(Encoding.UTF8.GetBytes(text), name);

    private string WriteBytes(byte[] bytes, string name)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private string WritePng(string name, int width = 4, int height = 4) => WriteBytes(ImageProbeTests.Png(width, height), name);

    private string Pad(string path, long length)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Write);
        stream.SetLength(length);
        return path;
    }

    private static MarkdownProbe Load(string path)
    {
        var probe = MarkdownProbe.Load(path, out var failure);
        Assert.Null(failure);
        return Assert.IsType<MarkdownProbe>(probe);
    }

    private static string? Failure(string path)
    {
        Assert.Null(MarkdownProbe.Load(path, out var failure));
        return failure;
    }

    [Fact]
    public void APlainFileLoadsWithNoImages()
    {
        var path = Write("# Title\n\ntext\n", "notes.md");

        var probe = Load(path);

        Assert.Equal("# Title\n\ntext\n", probe.Markdown);
        Assert.Empty(probe.Images.Files);
        Assert.Empty(probe.Images.References);
        Assert.True(MarkdownProbe.Check(path, out var failure));
        Assert.Null(failure);
    }

    [Fact]
    public void AByteOrderMarkIsNotPartOfTheText()
    {
        var path = WriteBytes([0xEF, 0xBB, 0xBF, .. "# Title"u8], "bom.md");

        Assert.Equal("# Title", Load(path).Markdown);
    }

    [Fact]
    public void AFolderAMissingFileAndNonUtf8AreRefused()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_dir, "dir.md")).FullName;
        var missing = Path.Combine(_dir, "missing.md");
        var binary = WriteBytes([0xFF, 0xFE, 0x00, 0xC3], "bin.md");

        Assert.Equal("unreadable markdown file: " + folder, Failure(folder));
        Assert.Equal("unreadable markdown file: " + missing, Failure(missing));
        Assert.Equal("not a UTF-8 text file: " + binary, Failure(binary));
        Assert.False(MarkdownProbe.Check(folder, out var failure));
        Assert.Equal("unreadable markdown file: " + folder, failure);
    }

    [Fact]
    public void AnOversizedFileIsRefusedByTheCheckAndTheLoad()
    {
        var big = Pad(Write("", "big.md"), MarkdownPage.MaxBytes + 1);

        Assert.Equal("markdown file too large (over 4 MB): " + big, Failure(big));
        Assert.False(MarkdownProbe.Check(big, out var failure));
        Assert.Equal("markdown file too large (over 4 MB): " + big, failure);
    }

    [Fact]
    public void APictureInTheFolderIsEmbeddedOnceForEachReference()
    {
        var png = WritePng("shot.png");
        var path = Write("![a](shot.png) ![b](./shot.png) ![c](https://x.io/r.png)", "doc.md");

        var probe = Load(path);

        var file = Assert.Single(probe.Images.Files);
        Assert.Equal("image/png", file.MimeType);
        Assert.Equal(File.ReadAllBytes(png), file.Bytes);
        Assert.Equal(new Dictionary<string, int> { ["shot.png"] = 0, ["./shot.png"] = 0 }, probe.Images.References);
    }

    // regression: every alias of one picture carried its own copy of the data URI
    [Fact]
    public void ManyAliasesOfOnePictureCarryOneCopy()
    {
        WritePng("shot.png");
        var aliases = string.Join(" ", Enumerable.Range(0, 200).Select(n => $"![a]({string.Concat(Enumerable.Repeat("./", n))}shot.png)"));
        var path = Write(aliases, "doc.md");

        var probe = Load(path);

        Assert.Single(probe.Images.Files);
        Assert.Equal(200, probe.Images.References.Count);
        Assert.All(probe.Images.References.Values, index => Assert.Equal(0, index));
    }

    [Fact]
    public void ABadSignatureIsLeftOut()
    {
        Write("<svg/>", "logo.png");
        var path = Write("![l](logo.png)", "doc.md");

        var probe = Load(path);

        Assert.Empty(probe.Images.Files);
        Assert.Empty(probe.Images.References);
    }

    [Fact]
    public void ThePixelBudgetLeavesOutAPictureThatWouldExceedItButNotALaterSmallOne()
    {
        WritePng("a.png", 8000, 8000);
        WritePng("b.png", 8000, 8000);
        WritePng("c.png");
        var path = Write("![a](a.png) ![b](b.png) ![c](c.png)", "doc.md");

        var probe = Load(path);

        Assert.Equal(["a.png", "c.png"], probe.Images.References.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(2, probe.Images.Files.Count);
    }

    [Fact]
    public void TheByteBudgetLeavesOutAPictureThatWouldExceedIt()
    {
        foreach (var name in new[] { "a.png", "b.png" })
            Pad(WritePng(name), MarkdownPage.MaxImageBytes / 2 + 1);
        var path = Write("![a](a.png) ![b](b.png)", "doc.md");

        var probe = Load(path);

        Assert.Equal(["a.png"], probe.Images.References.Keys);
        Assert.Single(probe.Images.Files);
    }

    // regression: a budget used up exactly ended the loop, dropping later aliases of an embedded picture
    [Fact]
    public void AnAliasAfterTheSpentBudgetStillShowsItsPicture()
    {
        Pad(WritePng("a.png"), MarkdownPage.MaxImageBytes);
        WritePng("b.png");
        var path = Write("![a](a.png) ![b](b.png) ![c](./a.png)", "doc.md");

        var probe = Load(path);

        Assert.Equal(new Dictionary<string, int> { ["a.png"] = 0, ["./a.png"] = 0 }, probe.Images.References);
        Assert.Single(probe.Images.Files);
    }

    // regression: every distinct reference was read and probed, failures costing no budget
    [Fact]
    public void FailedProbesSpendTheProbeCapAndAnEmbeddedAliasStillResolves()
    {
        WritePng("a.png");
        var bad = Enumerable.Range(1, MarkdownPage.MaxImages - 1).Select(n => $"bad{n}.png").ToList();
        foreach (var name in bad) Write("x", name);
        WritePng("late.png");
        var references = new[] { "a.png" }.Concat(bad).Concat(["late.png", "./a.png"]).Select(r => $"![x]({r})");
        var path = Write(string.Join(" ", references), "doc.md");

        var probe = Load(path);

        Assert.Equal(new Dictionary<string, int> { ["a.png"] = 0, ["./a.png"] = 0 }, probe.Images.References);
        Assert.Single(probe.Images.Files);
    }
}
