namespace NetLens.Services.Tests;

using NetLens.Kernel.Boundary;
using NetLens.Kernel.Models;
using NetLens.Modules.Proxy;
using Xunit;

/// <summary>
/// Exchange 批提交适配器（<see cref="ExchangeBatchPump"/>）单测：满批立即提交、超大批按批大小拆分、
/// 定时器按 FlushInterval 刷出、FlushAsync/DisposeAsync 清空缓冲、缓冲上限丢弃最旧、提交异常隔离并计数、
/// WebSocket 消息批转交与失败隔离。
/// </summary>
public sealed class ExchangeBatchPumpTests
{
    private static readonly DateTimeOffset Epoch = new(2026, 12, 24, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task OnExchangesAsync_FlushesImmediately_WhenBatchSizeReached()
    {
        var ct = TestContext.Current.CancellationToken;
        var sink = new FakeExchangeSink(batchSize: 3, flushInterval: TimeSpan.FromMinutes(1));
        await using var pump = new ExchangeBatchPump(sink);

        await pump.OnExchangesAsync(1, [ExchangeWithId(1), ExchangeWithId(2)], ct);
        Assert.Empty(sink.Batches);
        Assert.Equal(2, pump.PendingCount);
        Assert.Equal(0, pump.Batches);

        await pump.OnExchangesAsync(1, [ExchangeWithId(3)], ct);
        var batch = Assert.Single(sink.Batches);
        long[] expected = [1, 2, 3];
        Assert.Equal(expected, batch.Select(item => item.Id).ToArray());
        Assert.Equal(0, pump.PendingCount);
        Assert.Equal(1, pump.Batches);
        Assert.Equal(3, pump.Submitted);
    }

    [Fact]
    public async Task OnExchangesAsync_SplitsLargeBatch_ByBatchSize()
    {
        var ct = TestContext.Current.CancellationToken;
        var sink = new FakeExchangeSink(batchSize: 2, flushInterval: TimeSpan.FromMinutes(1));
        await using var pump = new ExchangeBatchPump(sink);

        await pump.OnExchangesAsync(
            1,
            [ExchangeWithId(1), ExchangeWithId(2), ExchangeWithId(3), ExchangeWithId(4), ExchangeWithId(5)],
            ct);

        int[] expectedSizes = [2, 2, 1];
        Assert.Equal(expectedSizes, sink.Batches.Select(batch => batch.Count).ToArray());
        Assert.Equal(5, pump.Submitted);
        Assert.Equal(3, pump.Batches);
        Assert.Equal(0, pump.PendingCount);
    }

    [Fact]
    public async Task Timer_FlushesPending_AfterFlushInterval()
    {
        var ct = TestContext.Current.CancellationToken;
        var sink = new FakeExchangeSink(batchSize: 64, flushInterval: TimeSpan.FromMilliseconds(30));
        await using var pump = new ExchangeBatchPump(sink);

        await pump.OnExchangesAsync(1, [ExchangeWithId(7), ExchangeWithId(8)], ct);
        var batch = await sink.NextBatchAsync(TimeSpan.FromSeconds(5), ct);

        long[] expected = [7, 8];
        Assert.Equal(expected, batch.Select(item => item.Id).ToArray());
        Assert.Equal(0, pump.PendingCount);
        Assert.Equal(2, pump.Submitted);
        Assert.Equal(1, pump.Batches);
    }

    [Fact]
    public async Task FlushAsync_AndDispose_DrainPending_AndIgnoreAfterDispose()
    {
        var ct = TestContext.Current.CancellationToken;
        var sink = new FakeExchangeSink(batchSize: 64, flushInterval: TimeSpan.FromMinutes(1));
        var pump = new ExchangeBatchPump(sink);

        await pump.OnExchangesAsync(1, [ExchangeWithId(1), ExchangeWithId(2), ExchangeWithId(3)], ct);
        await pump.FlushAsync(ct);
        Assert.Equal(3, pump.Submitted);
        Assert.Equal(0, pump.PendingCount);
        Assert.Equal(1, pump.Batches);

        await pump.OnExchangesAsync(1, [ExchangeWithId(4)], ct);
        await pump.DisposeAsync();
        Assert.Equal(4, pump.Submitted);
        Assert.Equal(2, pump.Batches);

        await pump.OnExchangesAsync(1, [ExchangeWithId(5)], ct);
        Assert.Equal(0, pump.PendingCount);
        Assert.Equal(4, pump.Submitted);
    }

    [Fact]
    public async Task SubmitFailure_IsIsolated_AndCounted()
    {
        var ct = TestContext.Current.CancellationToken;
        var sink = new FakeExchangeSink(batchSize: 2, flushInterval: TimeSpan.FromMinutes(1)) { FailNext = true };
        var errors = new List<Exception>();
        await using var pump = new ExchangeBatchPump(sink, errors.Add);

        await pump.OnExchangesAsync(1, [ExchangeWithId(1), ExchangeWithId(2)], ct);
        Assert.Single(errors);
        Assert.Equal(2, pump.Failed);
        Assert.Equal(0, pump.Submitted);
        Assert.Equal(0, pump.Batches);
        Assert.Equal(0, pump.PendingCount);

        await pump.OnExchangesAsync(1, [ExchangeWithId(3), ExchangeWithId(4)], ct);
        Assert.Single(errors);
        Assert.Equal(2, pump.Failed);
        Assert.Equal(2, pump.Submitted);
        Assert.Equal(1, pump.Batches);
    }

    [Fact]
    public async Task Overflow_DropsOldest_AndCounts()
    {
        var ct = TestContext.Current.CancellationToken;
        var sink = new FakeExchangeSink(batchSize: 64, flushInterval: TimeSpan.FromMinutes(1));
        await using var pump = new ExchangeBatchPump(sink, maxPending: 2);

        await pump.OnExchangesAsync(1, [ExchangeWithId(1), ExchangeWithId(2), ExchangeWithId(3), ExchangeWithId(4)], ct);
        Assert.Equal(2, pump.Dropped);
        Assert.Equal(2, pump.PendingCount);
        Assert.Empty(sink.Batches);

        await pump.FlushAsync(ct);
        var batch = Assert.Single(sink.Batches);
        long[] expected = [3, 4];
        Assert.Equal(expected, batch.Select(item => item.Id).ToArray());
    }

    [Fact]
    public async Task SubmitWebSocketMessagesAsync_ForwardsBatch_AndIsolatesFailure()
    {
        var ct = TestContext.Current.CancellationToken;
        var sink = new FakeExchangeSink(batchSize: 64, flushInterval: TimeSpan.FromMinutes(1));
        var errors = new List<Exception>();
        await using var pump = new ExchangeBatchPump(sink, errors.Add);

        await pump.SubmitWebSocketMessagesAsync(42, [Message(0), Message(1)], ct);
        Assert.Equal(2, pump.WebSocketMessages);
        var received = Assert.Single(sink.WebSocketBatches);
        Assert.Equal(42, received.ExchangeId);
        Assert.Equal(2, received.Messages.Count);
        Assert.Empty(errors);

        await pump.SubmitWebSocketMessagesAsync(42, [], ct);
        Assert.Single(sink.WebSocketBatches);

        sink.FailNext = true;
        await pump.SubmitWebSocketMessagesAsync(43, [Message(2)], ct);
        Assert.Single(errors);
        Assert.Equal(2, pump.WebSocketMessages);
        Assert.Single(sink.WebSocketBatches);
    }

    private static Exchange ExchangeWithId(long id) => new()
    {
        Id = id,
        Protocol = "http/2",
        Origin = ExchangeOrigin.Proxy,
        Request = new HttpRequestData("GET", "https", "h2.test", "/", string.Empty, "2.0", new HttpHeaders(), BodyPayload.Empty, Epoch),
    };

    private static WebSocketMessage Message(int index) =>
        new(WebSocketOpCode.Text, "{}"u8.ToArray(), 1, Epoch.AddSeconds(index), Epoch.AddSeconds(index));

    private sealed class FakeExchangeSink(int batchSize, TimeSpan flushInterval) : IExchangeSink
    {
        private readonly object _gate = new();
        private readonly List<List<Exchange>> _batches = [];
        private readonly List<(long ExchangeId, IReadOnlyList<WebSocketMessage> Messages)> _webSocketBatches = [];
        private readonly TaskCompletionSource<List<Exchange>> _next = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int BatchSize { get; } = batchSize;

        public TimeSpan FlushInterval { get; } = flushInterval;

        public bool FailNext { get; set; }

        public IReadOnlyList<List<Exchange>> Batches
        {
            get
            {
                lock (_gate)
                {
                    return [.. _batches];
                }
            }
        }

        public IReadOnlyList<(long ExchangeId, IReadOnlyList<WebSocketMessage> Messages)> WebSocketBatches
        {
            get
            {
                lock (_gate)
                {
                    return [.. _webSocketBatches];
                }
            }
        }

        public ValueTask SubmitAsync(IReadOnlyList<Exchange> exchanges, CancellationToken ct)
        {
            lock (_gate)
            {
                if (FailNext)
                {
                    FailNext = false;
                    throw new InvalidOperationException("提交失败（测试）。");
                }

                var copy = new List<Exchange>(exchanges);
                _batches.Add(copy);
                _next.TrySetResult(copy);
            }

            return ValueTask.CompletedTask;
        }

        public ValueTask SubmitWebSocketMessagesAsync(long exchangeId, IReadOnlyList<WebSocketMessage> messages, CancellationToken ct)
        {
            lock (_gate)
            {
                if (FailNext)
                {
                    FailNext = false;
                    throw new InvalidOperationException("WS 提交失败（测试）。");
                }

                _webSocketBatches.Add((exchangeId, [.. messages]));
            }

            return ValueTask.CompletedTask;
        }

        public Task<List<Exchange>> NextBatchAsync(TimeSpan timeout, CancellationToken ct) => _next.Task.WaitAsync(timeout, ct);
    }
}
