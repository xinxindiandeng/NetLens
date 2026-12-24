namespace NetLens.Services.Tests;

using NetLens.Kernel.WeChat;
using NetLens.Services.WeChat;
using Xunit;

/// <summary>包内文件读取缓存（F332）：命中统计、字节配额 LRU 淘汰、超大单项不缓存。</summary>
public sealed class MiniProgramContentCacheTests
{
    [Fact]
    public void Cache_HitsAndMissesAreCounted()
    {
        var cache = new MiniProgramContentCache(quotaBytes: 1024);
        var content = Content("a.js", 10);

        Assert.False(cache.TryGet("k", out _));
        cache.Set("k", content, 10);
        Assert.True(cache.TryGet("k", out var cached));
        Assert.Same(content, cached);
        Assert.Equal(1, cache.Hits);
        Assert.Equal(1, cache.Misses);
        Assert.Equal(1, cache.Count);
        Assert.Equal(10, cache.Bytes);
    }

    [Fact]
    public void Cache_EvictsLeastRecentlyUsedWhenOverQuota()
    {
        var cache = new MiniProgramContentCache(quotaBytes: 100);
        cache.Set("a", Content("a.js", 1), 60);
        cache.Set("b", Content("b.js", 2), 30);
        Assert.True(cache.TryGet("a", out _)); // 命中刷新 a 的最近使用顺序
        cache.Set("c", Content("c.js", 3), 30);

        Assert.True(cache.TryGet("a", out _));
        Assert.False(cache.TryGet("b", out _));
        Assert.True(cache.TryGet("c", out _));
        Assert.Equal(90, cache.Bytes);
    }

    [Fact]
    public void Cache_SkipsItemLargerThanQuotaAndClearResets()
    {
        var cache = new MiniProgramContentCache(quotaBytes: 100);
        cache.Set("big", Content("big.js", 1), 200);
        Assert.Equal(0, cache.Count);

        cache.Set("ok", Content("ok.js", 2), 10);
        cache.Clear();
        Assert.Equal(0, cache.Count);
        Assert.Equal(0, cache.Bytes);
    }

    private static MiniProgramFileContent Content(string path, long size) =>
        new(path, MiniProgramFileKind.JavaScript, IsText: true, Text: "var a = 1;", Truncated: false, SizeBytes: size, Sha256: "sha");
}
