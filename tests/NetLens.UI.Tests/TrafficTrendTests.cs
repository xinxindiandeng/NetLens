namespace NetLens.UI.Tests;

using NetLens.Application.Dto;
using NetLens.Kernel.Models;
using NetLens.UI;
using Xunit;

/// <summary>网卡流量趋势纯计算测试（参考 easytshark「监控网卡流量趋势」：按秒归桶、固定窗口、当前与峰值读数）。</summary>
public sealed class TrafficTrendTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 29, 5, 0, 30, TimeSpan.Zero);

    [Fact]
    public void Build_BucketizesBySecond_AndFillsFixedWindow()
    {
        // 窗口 5 秒 → 桶覆盖 [05:00:26, 05:00:30]，末桶是当前秒（Now 所在整秒）。
        var packets = new[]
        {
            Packet(1, Now.AddMilliseconds(-2500), 100), // 05:00:27.5 → 桶 1
            Packet(2, Now.AddMilliseconds(-2000), 60),  // 05:00:28.0 → 桶 2
            Packet(3, Now.AddMilliseconds(-1500), 40),  // 05:00:28.5 → 桶 2
            Packet(4, Now.AddMilliseconds(-10), 200),   // 05:00:29.99 → 桶 3
            Packet(5, Now, 300),                         // 05:00:30.0 → 桶 4（当前秒）
        };

        var summary = TrafficTrend.Build(packets, Now, windowSeconds: 5);

        Assert.Equal(5, summary.Buckets.Count);
        Assert.Equal("0,1,2,1,1", string.Join(",", summary.Buckets.Select(bucket => bucket.Packets)));
        Assert.Equal("0,100,100,200,300", string.Join(",", summary.Buckets.Select(bucket => bucket.Bytes)));
        Assert.Equal(new DateTimeOffset(2026, 12, 29, 5, 0, 26, TimeSpan.Zero), summary.Buckets[0].Start);
        Assert.Equal(new DateTimeOffset(2026, 12, 29, 5, 0, 30, TimeSpan.Zero), summary.Buckets[4].Start);
        Assert.Equal(5, summary.TotalPackets);
        Assert.Equal(700, summary.TotalBytes);
        Assert.Equal(2, summary.PeakPackets);
        Assert.Equal(300, summary.PeakBytes);
        Assert.Equal(1, summary.LatestPackets);
        Assert.Equal(300, summary.LatestBytes);
    }

    [Fact]
    public void Build_EmptyPackets_ReturnsZeroedWindowOfDefaultLength()
    {
        var summary = TrafficTrend.Build(null, Now);

        Assert.Equal(TrafficTrend.DefaultWindowSeconds, summary.WindowSeconds);
        Assert.Equal(TrafficTrend.DefaultWindowSeconds, summary.Buckets.Count);
        Assert.All(summary.Buckets, bucket =>
        {
            Assert.Equal(0, bucket.Packets);
            Assert.Equal(0, bucket.Bytes);
        });
        Assert.Equal(0, summary.TotalPackets);
        Assert.Equal(0, summary.TotalBytes);
        Assert.Equal(0, summary.PeakPackets);
        Assert.Equal(0, summary.PeakBytes);
        Assert.Equal(0, summary.LatestPackets);
        Assert.Equal(0, summary.LatestBytes);
    }

    [Fact]
    public void Build_IgnoresBeforeWindow_AndClampsFutureIntoLastBucket()
    {
        // 窗口 3 秒 → 覆盖 [05:00:28, 05:00:30]。
        var packets = new[]
        {
            Packet(1, Now.AddSeconds(-10), 999),       // 早于窗口起点 → 丢弃
            Packet(2, Now.AddSeconds(-4), 500),        // 05:00:26 → 早于窗口起点 → 丢弃
            Packet(3, Now.AddSeconds(2), 120),         // 05:00:32 → 晚于 now → 归入末桶（在途 / 时钟偏差）
            Packet(4, Now.AddMilliseconds(500), 80),   // 05:00:30.5 → 同样归入末桶
        };

        var summary = TrafficTrend.Build(packets, Now, windowSeconds: 3);

        Assert.Equal(2, summary.TotalPackets);
        Assert.Equal(200, summary.TotalBytes);
        Assert.Equal("0,0,200", string.Join(",", summary.Buckets.Select(bucket => bucket.Bytes)));
        Assert.Equal(200, summary.PeakBytes);
        Assert.Equal(200, summary.LatestBytes);
    }

    [Fact]
    public void Build_RejectsNonPositiveWindow()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => TrafficTrend.Build([], Now, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => TrafficTrend.Build([], Now, -3));
    }

    [Fact]
    public void Build_UsesUtcSeconds_RegardlessOfOffset()
    {
        // now 用 +08:00 偏移传入：窗口仍按 UTC 整秒对齐，包时间戳换算到 UTC 后归桶。
        var local = new DateTimeOffset(2026, 12, 29, 13, 0, 30, TimeSpan.FromHours(8));
        var packets = new[] { Packet(1, local.AddMilliseconds(-200), 64) };

        var summary = TrafficTrend.Build(packets, local, windowSeconds: 2);

        Assert.Equal(new DateTimeOffset(2026, 12, 29, 5, 0, 29, TimeSpan.Zero), summary.Buckets[0].Start);
        Assert.Equal(new DateTimeOffset(2026, 12, 29, 5, 0, 30, TimeSpan.Zero), summary.Buckets[1].Start);
        // 包落在 05:00:29.8 → 归入上一秒桶；「当前秒」桶（05:00:30）尚无包。
        Assert.Equal(1, summary.Buckets[0].Packets);
        Assert.Equal(64, summary.Buckets[0].Bytes);
        Assert.Equal(0, summary.LatestPackets);
        Assert.Equal(64, summary.PeakBytes);
    }

    [Fact]
    public void FormatByteRate_UsesReadableUnits()
    {
        Assert.Equal("0 B/s", TrafficTrend.FormatByteRate(0));
        Assert.Equal("0 B/s", TrafficTrend.FormatByteRate(-5));
        Assert.Equal("512 B/s", TrafficTrend.FormatByteRate(512));
        Assert.Equal("1.5 KB/s", TrafficTrend.FormatByteRate(1536));
        Assert.Equal("2 MB/s", TrafficTrend.FormatByteRate(2 * 1024 * 1024));
    }

    [Fact]
    public void Strip_Update_RemembersLatestSummary()
    {
        var strip = new TrafficTrendStrip();
        Assert.Null(strip.LastSummary);

        var summary = TrafficTrend.Build([Packet(1, Now, 128)], Now, windowSeconds: 4);
        strip.Update(summary);

        Assert.Same(summary, strip.LastSummary);
    }

    private static PacketRowDto Packet(long id, DateTimeOffset time, int length) =>
        new(
            id,
            id,
            time,
            ProtocolId.Ethernet,
            ProtocolId.Unknown,
            "tcp 10.0.0.1:1000 -> 10.0.0.2:80",
            length,
            length,
            PacketDirection.Outbound,
            PacketVerdict.Pass,
            ExpertCount: 0);
}
