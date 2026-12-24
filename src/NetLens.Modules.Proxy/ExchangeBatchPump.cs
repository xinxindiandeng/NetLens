namespace NetLens.Modules.Proxy;

using NetLens.Kernel.Boundary;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>
/// 进程内 Exchange 批提交适配器（主文档 §4 / §18.7.7 <c>IExchangeSink</c> 的 Worker 侧）：
/// 把代理旁路逐次上报的 <see cref="IProxyExchangeSink.OnExchangesAsync"/> 攒批后交给宿主 <see cref="IExchangeSink"/>——
/// 缓冲达到 <see cref="IExchangeSink.BatchSize"/> 立即提交，未满时在 <see cref="IExchangeSink.FlushInterval"/> 后由定时器提交；
/// 缓冲超过上限丢弃最旧事务并计入 <see cref="Dropped"/>（不阻塞连接）；提交异常隔离并回调 <c>onError</c>。
/// </summary>
public sealed class ExchangeBatchPump : IProxyExchangeSink, IAsyncDisposable
{
    /// <summary>默认缓冲上限（事务条数；超过时丢弃最旧）。</summary>
    public const int DefaultMaxPending = 1024;

    private readonly IExchangeSink _target;
    private readonly Action<Exception>? _onError;
    private readonly int _maxPending;
    private readonly object _gate = new();
    private readonly List<Exchange> _pending = [];
    private readonly SemaphoreSlim _flushGate = new(1, 1);
    private readonly Timer _timer;
    private long _submitted;
    private long _batches;
    private long _dropped;
    private long _failed;
    private long _webSocketMessages;
    private int _disposed;

    /// <summary>构造批提交适配器。</summary>
    /// <param name="target">宿主 Exchange 接收器（批大小与刷新间隔取自其 <see cref="IExchangeSink"/> 默认成员）。</param>
    /// <param name="onError">提交失败回调（可选；异常已隔离，不会中断代理转发）。</param>
    /// <param name="maxPending">缓冲上限（事务条数，默认 <see cref="DefaultMaxPending"/>）。</param>
    public ExchangeBatchPump(IExchangeSink target, Action<Exception>? onError = null, int maxPending = DefaultMaxPending)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxPending, 1);
        _target = target;
        _onError = onError;
        _maxPending = maxPending;
        _timer = new Timer(static state => ((ExchangeBatchPump)state!).OnTimer(), this, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    /// <summary>触发立即提交的批大小（取宿主 <see cref="IExchangeSink.BatchSize"/>，下限 1）。</summary>
    public int BatchSize => Math.Max(1, _target.BatchSize);

    /// <summary>未满一批时的最长等待（取宿主 <see cref="IExchangeSink.FlushInterval"/>，夹到 1 ms..1 天）。</summary>
    public TimeSpan FlushInterval
    {
        get
        {
            var interval = _target.FlushInterval;
            if (interval <= TimeSpan.Zero)
            {
                return TimeSpan.FromMilliseconds(200);
            }

            return interval > TimeSpan.FromDays(1) ? TimeSpan.FromDays(1) : interval;
        }
    }

    /// <summary>已成功提交给宿主的事务数。</summary>
    public long Submitted => Interlocked.Read(ref _submitted);

    /// <summary>已成功调用宿主 <see cref="IExchangeSink.SubmitAsync"/> 的批次数。</summary>
    public long Batches => Interlocked.Read(ref _batches);

    /// <summary>因缓冲超过上限被丢弃的最旧事务数。</summary>
    public long Dropped => Interlocked.Read(ref _dropped);

    /// <summary>提交失败的事务数（异常已隔离）。</summary>
    public long Failed => Interlocked.Read(ref _failed);

    /// <summary>已成功提交的 WebSocket 消息数。</summary>
    public long WebSocketMessages => Interlocked.Read(ref _webSocketMessages);

    /// <summary>当前缓冲中尚未提交的事务数。</summary>
    public int PendingCount
    {
        get
        {
            lock (_gate)
            {
                return _pending.Count;
            }
        }
    }

    /// <inheritdoc />
    public ValueTask OnExchangesAsync(long connectionId, IReadOnlyList<Exchange> exchanges, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(exchanges);
        _ = connectionId;
        if (exchanges.Count == 0 || Volatile.Read(ref _disposed) != 0)
        {
            return ValueTask.CompletedTask;
        }

        var flushNow = false;
        lock (_gate)
        {
            foreach (var exchange in exchanges)
            {
                if (_pending.Count >= _maxPending)
                {
                    _pending.RemoveAt(0);
                    Interlocked.Increment(ref _dropped);
                }

                _pending.Add(exchange);
            }

            if (_pending.Count >= BatchSize)
            {
                flushNow = true;
            }
            else
            {
                ScheduleLocked(FlushInterval);
            }
        }

        return flushNow ? FlushAsync(ct) : ValueTask.CompletedTask;
    }

    /// <summary>提交某事务的 WebSocket 消息批（直接转交宿主，异常隔离并回调 <c>onError</c>）。</summary>
    /// <param name="exchangeId">所属事务 ID。</param>
    /// <param name="messages">消息批。</param>
    /// <param name="ct">取消令牌。</param>
    public async ValueTask SubmitWebSocketMessagesAsync(long exchangeId, IReadOnlyList<WebSocketMessage> messages, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(messages);
        if (messages.Count == 0)
        {
            return;
        }

        try
        {
            await _target.SubmitWebSocketMessagesAsync(exchangeId, messages, ct).ConfigureAwait(false);
            Interlocked.Add(ref _webSocketMessages, messages.Count);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _onError?.Invoke(ex);
        }
    }

    /// <summary>立即把缓冲中的事务按批提交给宿主（未满 <see cref="BatchSize"/> 也提交）。</summary>
    /// <param name="ct">取消令牌。</param>
    public async ValueTask FlushAsync(CancellationToken ct = default)
    {
        await _flushGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            while (true)
            {
                Exchange[] batch;
                lock (_gate)
                {
                    if (_pending.Count == 0)
                    {
                        ScheduleLocked(null);
                        return;
                    }

                    var count = Math.Min(BatchSize, _pending.Count);
                    batch = new Exchange[count];
                    _pending.CopyTo(0, batch, 0, count);
                    _pending.RemoveRange(0, count);
                    ScheduleLocked(_pending.Count == 0 ? null : FlushInterval);
                }

                try
                {
                    await _target.SubmitAsync(batch, ct).ConfigureAwait(false);
                    Interlocked.Add(ref _batches, 1);
                    Interlocked.Add(ref _submitted, batch.Length);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    Interlocked.Add(ref _failed, batch.Length);
                    _onError?.Invoke(ex);
                }
            }
        }
        finally
        {
            _flushGate.Release();
        }
    }

    /// <summary>停止定时器并提交剩余缓冲；之后的 <see cref="OnExchangesAsync"/> 调用被忽略。</summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        await _timer.DisposeAsync().ConfigureAwait(false);
        try
        {
            await FlushAsync(CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            _flushGate.Dispose();
        }
    }

    private void OnTimer() => _ = FlushFromTimerAsync();

    private async Task FlushFromTimerAsync()
    {
        try
        {
            await FlushAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _onError?.Invoke(ex);
        }
    }

    private void ScheduleLocked(TimeSpan? due)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        _timer.Change(due ?? Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }
}
