namespace NetLens.Services.Tests;

using NetLens.Kernel.Models;
using NetLens.Modules.Capture;
using Xunit;

/// <summary>
/// 多源时间戳归并器测试（F199）：覆盖构造校验、<c>(Timestamp, SourcePriority, SourceSequence)</c> 三级排序、
/// 水位前沿释放、水位内迟到正常归并、超水位迟到追加并标记、有界缓冲强制释放、Drain/Complete 收尾与完成后拒绝入队。
/// 全部用显式时间戳驱动（判断不依赖墙钟），结果确定可复现。
/// </summary>
public sealed class TimestampMergerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 3, 4, 5, 6, 7, TimeSpan.Zero);

    // 断言用的期望数组提为静态字段（CA1861：避免在重复调用的断言里每次分配数组）。
    private static readonly int[] ExpectedPriorities = [0, 0, 2, 5, 1];
    private static readonly bool[] ExpectedLateFlags = [false, true, false];

    [Fact]
    public void Constructor_DefaultsAndValidation()
    {
        var defaults = new TimestampMerger();

        // 默认水位 20 ms、默认缓冲 1024（主文档 §4.1）。
        Assert.Equal(TimeSpan.FromMilliseconds(20), defaults.Watermark);
        Assert.Equal(1024, defaults.HeapCapacity);
        Assert.False(defaults.IsCompleted);

        // 水位必须在 5–100 ms 之间，缓冲至少 2。
        Assert.Throws<ArgumentOutOfRangeException>(() => new TimestampMerger(TimeSpan.FromMilliseconds(4)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new TimestampMerger(TimeSpan.FromMilliseconds(101)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new TimestampMerger(heapCapacity: 1));
        Assert.Equal(TimeSpan.FromMilliseconds(5), new TimestampMerger(TimeSpan.FromMilliseconds(5)).Watermark);
        Assert.Equal(TimeSpan.FromMilliseconds(100), new TimestampMerger(TimeSpan.FromMilliseconds(100)).Watermark);
    }

    [Fact]
    public async Task Merge_OrdersByTimestampThenPriorityThenSequence()
    {
        // 全部时间戳落在 T0..T0+3 ms（小于 5 ms 水位），因此入队期间不会提前释放，可完整观察排序结果。
        var merger = new TimestampMerger(TimeSpan.FromMilliseconds(5));
        var ct = TestContext.Current.CancellationToken;

        // 入队顺序故意打乱：时间戳、优先级、源内序号三级都要参与比较。
        await merger.EnqueueAsync(Source(T0 + Ms(3), priority: 1, seq: 2, mark: 0x31), ct);
        await merger.EnqueueAsync(Source(T0 + Ms(1), priority: 2, seq: 1, mark: 0x21), ct);
        await merger.EnqueueAsync(Source(T0 + Ms(1), priority: 0, seq: 9, mark: 0x09), ct);
        await merger.EnqueueAsync(Source(T0 + Ms(1), priority: 0, seq: 3, mark: 0x03), ct);
        await merger.EnqueueAsync(Source(T0 + Ms(2), priority: 5, seq: 0, mark: 0x50), ct);

        // 入队期间无人达到水位前沿。
        Assert.Equal(5, merger.BufferedCount);
        Assert.Equal(0, merger.OutputBacklog);

        Assert.Equal(5, merger.Drain(T0 + Ms(50)));
        merger.Complete();

        var items = await CollectAsync(merger.ReadAsync(ct));
        Assert.Equal(new byte[] { 0x03, 0x09, 0x21, 0x50, 0x31 }, items.Select(item => item.Packet.Data.Span[0]).ToArray());
        Assert.Equal(ExpectedPriorities, items.Select(item => item.SourcePriority).ToArray());
        Assert.Equal(new long[] { 3, 9, 1, 0, 2 }, items.Select(item => item.SourceSequence).ToArray());
        Assert.All(items, item => Assert.False(item.IsLateArrival));
        Assert.Equal(5, merger.EmittedCount);
    }

    [Fact]
    public async Task Watermark_ReleasesOnlyAfterFrontierPasses()
    {
        var merger = new TimestampMerger(TimeSpan.FromMilliseconds(20));
        var ct = TestContext.Current.CancellationToken;

        // T0+100 入队：M=T0+100，前沿=T0+80，堆顶=T0+100 > 前沿 → 不释放。
        await merger.EnqueueAsync(Source(T0 + Ms(100), priority: 0, seq: 1, mark: 1), ct);
        Assert.Equal(1, merger.BufferedCount);
        Assert.Equal(0, merger.OutputBacklog);

        // T0+120 入队：M=T0+120，前沿=T0+100 → 释放 T0+100；T0+120 仍滞留。
        await merger.EnqueueAsync(Source(T0 + Ms(120), priority: 0, seq: 2, mark: 2), ct);
        Assert.Equal(1, merger.BufferedCount);
        Assert.Equal(1, merger.OutputBacklog);

        // T0+150 入队：前沿=T0+130 → 释放 T0+120。
        await merger.EnqueueAsync(Source(T0 + Ms(150), priority: 0, seq: 3, mark: 3), ct);
        Assert.Equal(1, merger.BufferedCount);
        Assert.Equal(2, merger.OutputBacklog);

        merger.Complete();
        var items = await CollectAsync(merger.ReadAsync(ct));
        Assert.Equal(new[] { T0 + Ms(100), T0 + Ms(120), T0 + Ms(150) }, items.Select(item => item.Timestamp).ToArray());
        Assert.Equal(0, merger.LateArrivalCount);
        Assert.Equal(0, merger.ForcedEmitCount);
    }

    [Fact]
    public async Task ArrivalOutOfOrderWithinWatermark_IsStillMergedInTimestampOrder()
    {
        // 后到的 T0+105 比先到的 T0+110 更早，但两者都还没过水位前沿 → 仍能回到正确位置。
        var merger = new TimestampMerger(TimeSpan.FromMilliseconds(20));
        var ct = TestContext.Current.CancellationToken;

        await merger.EnqueueAsync(Source(T0 + Ms(100), priority: 0, seq: 1, mark: 1), ct);
        await merger.EnqueueAsync(Source(T0 + Ms(110), priority: 0, seq: 2, mark: 2), ct);
        await merger.EnqueueAsync(Source(T0 + Ms(105), priority: 0, seq: 3, mark: 3), ct);
        await merger.EnqueueAsync(Source(T0 + Ms(115), priority: 0, seq: 4, mark: 4), ct);

        Assert.Equal(0, merger.OutputBacklog);
        Assert.Equal(4, merger.BufferedCount);

        // T0+140 把前沿推到 T0+120，四个包按时间戳归并释放。
        await merger.EnqueueAsync(Source(T0 + Ms(140), priority: 0, seq: 5, mark: 5), ct);
        Assert.Equal(0, merger.LateArrivalCount);
        Assert.Equal(1, merger.BufferedCount);

        merger.Complete();
        var items = await CollectAsync(merger.ReadAsync(ct));
        Assert.Equal(new byte[] { 1, 3, 2, 4, 5 }, items.Select(item => item.Packet.Data.Span[0]).ToArray());
        Assert.All(items, item => Assert.False(item.IsLateArrival));
    }

    [Fact]
    public async Task LateArrival_BeyondWatermark_IsAppendedAndMarked()
    {
        var merger = new TimestampMerger(TimeSpan.FromMilliseconds(20));
        var ct = TestContext.Current.CancellationToken;

        // 先推进已释放游标到 T0+100。
        await merger.EnqueueAsync(Source(T0 + Ms(100), priority: 0, seq: 1, mark: 0x0A), ct);
        await merger.EnqueueAsync(Source(T0 + Ms(120), priority: 0, seq: 2, mark: 0x0B), ct);
        Assert.Equal(1, merger.BufferedCount);
        Assert.Equal(1, merger.OutputBacklog);

        // T0+50 早于已释放游标 → 超水位迟到：立即追加到输出队尾并标 IsLateArrival。
        await merger.EnqueueAsync(Source(T0 + Ms(50), priority: 0, seq: 3, mark: 0x0C), ct);
        Assert.Equal(1, merger.LateArrivalCount);
        Assert.Equal(1, merger.BufferedCount);
        Assert.Equal(2, merger.OutputBacklog);
        Assert.Equal(2, merger.EmittedCount); // 已释放 1 个正常包（T0+100）+ 1 个迟到包；T0+120 仍在缓冲里

        merger.Complete();
        var items = await CollectAsync(merger.ReadAsync(ct));

        // 输出顺序 = 采集顺序：先正常释放的 T0+100，再追加的迟到 T0+50，最后缓冲收尾的 T0+120；迟到包不回头插队。
        Assert.Equal(new byte[] { 0x0A, 0x0C, 0x0B }, items.Select(item => item.Packet.Data.Span[0]).ToArray());
        Assert.Equal(ExpectedLateFlags, items.Select(item => item.IsLateArrival).ToArray());

        // 迟到标记同时落在 RawPacket 上，供存储/UI 复用；其余字段原样保留。
        var late = items[1];
        Assert.True(late.Packet.IsLateArrival);
        Assert.Equal(3, late.Packet.SourceSequence);
        Assert.Equal(T0 + Ms(50), late.Packet.Timestamp);
    }

    [Fact]
    public async Task EqualTimestampToCursor_IsNotLate()
    {
        var merger = new TimestampMerger(TimeSpan.FromMilliseconds(20));
        var ct = TestContext.Current.CancellationToken;

        await merger.EnqueueAsync(Source(T0 + Ms(100), priority: 0, seq: 1, mark: 1), ct);
        await merger.EnqueueAsync(Source(T0 + Ms(120), priority: 0, seq: 2, mark: 2), ct);

        // 与已释放游标同时间戳（T0+100）但源优先级更低 → 不算迟到，仍归并到前沿内。
        await merger.EnqueueAsync(Source(T0 + Ms(100), priority: 3, seq: 5, mark: 3), ct);
        Assert.Equal(0, merger.LateArrivalCount);

        merger.Complete();
        var items = await CollectAsync(merger.ReadAsync(ct));
        Assert.Equal(new byte[] { 1, 3, 2 }, items.Select(item => item.Packet.Data.Span[0]).ToArray());
        Assert.All(items, item => Assert.False(item.IsLateArrival));
    }

    [Fact]
    public async Task HeapCapacityOverflow_ForcesOldestWithoutDropping()
    {
        var merger = new TimestampMerger(TimeSpan.FromMilliseconds(100), heapCapacity: 2);
        var ct = TestContext.Current.CancellationToken;

        await merger.EnqueueAsync(Source(T0 + Ms(100), priority: 0, seq: 1, mark: 1), ct);
        await merger.EnqueueAsync(Source(T0 + Ms(110), priority: 0, seq: 2, mark: 2), ct);
        Assert.Equal(2, merger.BufferedCount);
        Assert.Equal(0, merger.EmittedCount);

        // 第三个包到来时缓冲已满 → 强制释放最小键 T0+100，再入队 T0+120。
        await merger.EnqueueAsync(Source(T0 + Ms(120), priority: 0, seq: 3, mark: 3), ct);
        Assert.Equal(1, merger.ForcedEmitCount);
        Assert.Equal(1, merger.EmittedCount);
        Assert.Equal(2, merger.BufferedCount);
        Assert.Equal(1, merger.OutputBacklog);
        Assert.Equal(0, merger.LateArrivalCount);

        merger.Complete();
        var items = await CollectAsync(merger.ReadAsync(ct));

        // 不丢包、不产生缺口：三个包全在且仍按时间戳有序。
        Assert.Equal(new byte[] { 1, 2, 3 }, items.Select(item => item.Packet.Data.Span[0]).ToArray());
        Assert.Equal(3, merger.EmittedCount);
        Assert.Equal(3, merger.EnqueuedCount);
    }

    [Fact]
    public async Task Drain_ReleasesUpToCutoff_AndCompleteFlushesRest()
    {
        var merger = new TimestampMerger(TimeSpan.FromMilliseconds(100));
        var ct = TestContext.Current.CancellationToken;

        await merger.EnqueueAsync(Source(T0 + Ms(100), priority: 0, seq: 1, mark: 1), ct);
        await merger.EnqueueAsync(Source(T0 + Ms(110), priority: 0, seq: 2, mark: 2), ct);
        await merger.EnqueueAsync(Source(T0 + Ms(120), priority: 0, seq: 3, mark: 3), ct);

        // 含上界：≤ T0+110 的两个包释放，T0+120 留下。
        Assert.Equal(2, merger.Drain(T0 + Ms(110)));
        Assert.Equal(1, merger.BufferedCount);
        Assert.Equal(0, merger.Drain(T0 + Ms(50)));

        merger.Complete();
        Assert.True(merger.IsCompleted);
        Assert.Equal(0, merger.BufferedCount);

        var items = await CollectAsync(merger.ReadAsync(ct));
        Assert.Equal(new byte[] { 1, 2, 3 }, items.Select(item => item.Packet.Data.Span[0]).ToArray());
    }

    [Fact]
    public async Task Complete_IsIdempotent_AndEnqueueAfterCompleteThrows()
    {
        var merger = new TimestampMerger();
        var ct = TestContext.Current.CancellationToken;

        merger.Complete();
        merger.Complete();
        Assert.True(merger.IsCompleted);

        // 完成后输出流立即结束（空序列）。
        var items = await CollectAsync(merger.ReadAsync(ct));
        Assert.Empty(items);

        // 完成后入队显式报错，避免静默丢包。
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => merger.EnqueueAsync(Source(T0, priority: 0, seq: 1, mark: 1), ct).AsTask());

        // 已取消的令牌在入队前直接抛出。
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        var fresh = new TimestampMerger();
        await Assert.ThrowsAsync<OperationCanceledException>(
            () => fresh.EnqueueAsync(Source(T0, priority: 0, seq: 1, mark: 1), canceled.Token).AsTask());
    }

    // 构造带标记字节的源包：首字节用于识别是哪个包，其余字段按需传入。
    private static SourcePacket Source(DateTimeOffset timestamp, int priority, long seq, byte mark) =>
        new(
            new RawPacket(Data: new byte[] { mark, 0x00, 0x01 }, Timestamp: timestamp, SourceSequence: seq),
            priority);

    // 显式偏移毫秒：用 DateTimeOffset.AddMilliseconds 保证与构造时一致的时间基准。
    private static TimeSpan Ms(int milliseconds) => TimeSpan.FromMilliseconds(milliseconds);

    private static async Task<List<MergedPacket>> CollectAsync(IAsyncEnumerable<MergedPacket> source)
    {
        var items = new List<MergedPacket>();
        await foreach (var item in source)
        {
            items.Add(item);
        }

        return items;
    }
}
