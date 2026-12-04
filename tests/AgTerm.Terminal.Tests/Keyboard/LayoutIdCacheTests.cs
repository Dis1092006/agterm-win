using AgTerm.Terminal.Keyboard;

namespace AgTerm.Terminal.Tests.Keyboard;

public class LayoutIdCacheTests
{
    private int count = 3;
    private int reads;
    private int readDelayMs;
    private Dictionary<string, string> map = new() { ["0002"] = "00010409" };

    private LayoutIdCache Cache() => new(() => count, () =>
    {
        Interlocked.Increment(ref reads);
        Thread.Sleep(readDelayMs);
        return map;
    });

    [Fact]
    public void AHitReadsTheRegistryOnce()
    {
        var cache = Cache();

        Assert.Equal("00010409", cache.Find("0002"));
        Assert.Equal("00010409", cache.Find("0002"));
        Assert.Equal(1, reads);
    }

    [Fact]
    public void AMissWithTheSameSubKeyCountDoesNotReadAgain()
    {
        var cache = Cache();

        Assert.Null(cache.Find("0009"));
        Assert.Null(cache.Find("0009"));
        Assert.Equal(1, reads);
    }

    [Fact]
    public void AMissAfterTheSubKeyCountChangedRebuildsOnceAndFindsTheNewId()
    {
        var cache = Cache();
        Assert.Null(cache.Find("0003"));

        count = 4;
        map = new() { ["0002"] = "00010409", ["0003"] = "00020409" };

        Assert.Equal("00020409", cache.Find("0003"));
        Assert.Null(cache.Find("0009"));
        Assert.Equal(2, reads);
    }

    [Fact]
    public void AFailedRebuildLeavesTheOldCountSoTheNextMissRebuildsAgain()
    {
        var cache = new LayoutIdCache(() => count, () =>
        {
            if (Interlocked.Increment(ref reads) == 2)
            {
                throw new IOException("registry busy");
            }
            return map;
        });
        Assert.Null(cache.Find("0003"));
        count = 4;
        map = new() { ["0003"] = "00020409" };

        Assert.Throws<IOException>(() => cache.Find("0003"));

        Assert.Equal("00020409", cache.Find("0003"));
    }

    [Fact]
    public void ManyThreadsAskingForTheSameIdReadOnce()
    {
        readDelayMs = 50;
        var cache = Cache();

        Parallel.For(0, 8, new ParallelOptions { MaxDegreeOfParallelism = 8 }, _ => Assert.Equal("00010409", cache.Find("0002")));

        Assert.Equal(1, reads);
    }
}
