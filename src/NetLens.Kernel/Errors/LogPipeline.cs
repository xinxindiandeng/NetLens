namespace NetLens.Kernel.Errors;

using System.Threading.Channels;
using NetLens.Kernel.Contracts;

/// <summary>日志管道选项（§11.2）。</summary>
/// <param name="MinLevel">最低记录级别（缺省 Info）。</param>
/// <param name="Async">是否经有界队列异步扇出（缺省 true；设 false 时在写入线程同步扇出）。</param>
/// <param name="ChannelCapacity">异步队列容量（满时丢弃并计数）。</param>
/// <param name="Redact">是否对消息与属性脱敏（缺省 true）。</param>
/// <param name="IncludePayload">是否允许载荷原文进入日志（缺省 false，当前实现不写载荷字段）。</param>
/// <param name="MaxEventsPerCategoryPerSecond">每 Category 每秒最多通过条数（首 N 条直通）。</param>
/// <param name="DroppedSelfLogIntervalSeconds">队列丢弃自记 Warn 的最小间隔秒数（0 表示不自记）。</param>
public sealed record LogPipelineOptions(
    LogLevel MinLevel = LogLevel.Info,
    bool Async = true,
    int ChannelCapacity = 8192,
    bool Redact = true,
    bool IncludePayload = false,
    int MaxEventsPerCategoryPerSecond = 200,
    int DroppedSelfLogIntervalSeconds = 10);

/// <summary>
/// 统一日志管道（§11.2，F90）：级别过滤 → 脱敏 → 采样 → 异常聚合 → 扇出到多个 sink；
/// 支持实时订阅（脱敏后的条目，UI 诊断面板用）与异步有界队列（队列满丢弃并计数、按间隔自记 Warn）。
/// </summary>
public sealed class LogPipeline : ILogSink, IDisposable
{
    private static readonly TimeSpan FlushTimeout = TimeSpan.FromSeconds(2);

    private readonly LogPipelineOptions _options;
    private readonly IReadOnlyList<ILogSink> _sinks;
    private readonly LogRedactor _redactor;
    private readonly LogSampler _sampler;
    private readonly ErrorAggregator _aggregator;
    private readonly Func<long> _clockMs;
    private readonly Channel<LogEntry>? _channel;
    private readonly Task? _pump;
    private readonly object _liveGate = new();
    private readonly List<Action<LogEntry>> _live = [];
    private long _dropped;
    private long _sampledOut;
    private long _aggregated;
    private long _sinkFaults;
    private long _inFlight;
    private long _lastDropWarnMs = long.MinValue;
    private int _disposed;

    /// <summary>构造日志管道。</summary>
    /// <param name="options">管道选项；<c>null</c> 用默认值。</param>
    /// <param name="sinks">扇出落点（可空；为 <c>null</c> 时仅计数与实时订阅）。</param>
    /// <param name="redactor">脱敏器（缺省使用默认敏感键）。</param>
    /// <param name="sampler">采样器（缺省按 <see cref="LogPipelineOptions.MaxEventsPerCategoryPerSecond"/> 创建）。</param>
    /// <param name="aggregator">异常聚合器（缺省 10 秒窗口 / 256 指纹）。</param>
    /// <param name="clockMs">毫秒时钟（缺省 <see cref="Environment.TickCount64"/>，测试可注入）。</param>
    public LogPipeline(
        LogPipelineOptions? options = null,
        IReadOnlyList<ILogSink>? sinks = null,
        LogRedactor? redactor = null,
        LogSampler? sampler = null,
        ErrorAggregator? aggregator = null,
        Func<long>? clockMs = null)
    {
        _options = options ?? new LogPipelineOptions();
        ArgumentOutOfRangeException.ThrowIfLessThan(_options.ChannelCapacity, 1);
        _sinks = sinks ?? [];
        _redactor = redactor ?? new LogRedactor();
        _sampler = sampler ?? new LogSampler(_options.MaxEventsPerCategoryPerSecond);
        _aggregator = aggregator ?? new ErrorAggregator();
        _clockMs = clockMs ?? (static () => Environment.TickCount64);
        if (_options.Async)
        {
            _channel = Channel.CreateBounded<LogEntry>(new BoundedChannelOptions(_options.ChannelCapacity)
            {
                SingleReader = true,
                SingleWriter = false,
                FullMode = BoundedChannelFullMode.Wait,
            });
            _pump = Task.Run(PumpAsync);
        }
    }

    /// <inheritdoc />
    public LogLevel MinLevel => _options.MinLevel;

    /// <summary>管道选项。</summary>
    public LogPipelineOptions Options => _options;

    /// <summary>扇出落点。</summary>
    public IReadOnlyList<ILogSink> Sinks => _sinks;

    /// <summary>异步队列满 / 已释放导致的丢弃条数。</summary>
    public long DroppedCount => Interlocked.Read(ref _dropped);

    /// <summary>被采样抑制的条数。</summary>
    public long SampledOutCount => Interlocked.Read(ref _sampledOut);

    /// <summary>被异常聚合抑制的条数。</summary>
    public long AggregatedCount => Interlocked.Read(ref _aggregated);

    /// <summary>落点写入 / 刷新异常次数（单点异常不影响其他落点）。</summary>
    public long SinkFaultCount => Interlocked.Read(ref _sinkFaults);

    /// <inheritdoc />
    public void Write(in LogEntry entry)
    {
        if (Volatile.Read(ref _disposed) != 0 || entry.Level < _options.MinLevel)
        {
            return;
        }

        var current = entry;
        if (_options.Redact)
        {
            current = entry with
            {
                Message = _redactor.Redact(entry.Message),
                Props = entry.Props is null ? null : _redactor.RedactProps(entry.Props),
            };
        }

        if (!_sampler.ShouldWrite(in current))
        {
            Interlocked.Increment(ref _sampledOut);
            return;
        }

        var tracked = _aggregator.Track(in current, out var suppressed);
        if (suppressed > 0)
        {
            Interlocked.Increment(ref _aggregated);
        }

        if (tracked is null)
        {
            return;
        }

        NotifyLive(tracked);
        if (_channel is not null)
        {
            if (!_channel.Writer.TryWrite(tracked))
            {
                var dropped = Interlocked.Increment(ref _dropped);
                MaybeWarnDropped(dropped);
            }

            return;
        }

        Fanout(tracked);
    }

    /// <inheritdoc />
    public void Flush()
    {
        if (_channel is not null)
        {
            var deadline = _clockMs() + (long)FlushTimeout.TotalMilliseconds;
            while ((_channel.Reader.Count > 0 || Volatile.Read(ref _inFlight) != 0) && _clockMs() < deadline)
            {
                Thread.Sleep(1);
            }
        }

        foreach (var sink in _sinks)
        {
            try
            {
                sink.Flush();
            }
            catch (Exception)
            {
                Interlocked.Increment(ref _sinkFaults);
            }
        }
    }

    /// <summary>订阅实时日志流（通过脱敏 / 采样 / 聚合后的条目）；释放返回值即退订，订阅者异常被隔离。</summary>
    /// <param name="handler">处理器（在写入线程同步调用）。</param>
    public IDisposable SubscribeLive(Action<LogEntry> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        lock (_liveGate)
        {
            _live.Add(handler);
        }

        return new LiveSubscription(this, handler);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        if (_channel is not null)
        {
            _channel.Writer.TryComplete();
            try
            {
                _pump?.Wait(FlushTimeout);
            }
            catch (AggregateException)
            {
                // 后台泵在释放阶段的异常不影响释放；计数已在泵内记录。
            }
        }

        foreach (var sink in _sinks)
        {
            if (sink is not IDisposable disposable)
            {
                continue;
            }

            try
            {
                disposable.Dispose();
            }
            catch (Exception)
            {
                Interlocked.Increment(ref _sinkFaults);
            }
        }
    }

    private async Task PumpAsync()
    {
        try
        {
            await foreach (var entry in _channel!.Reader.ReadAllAsync().ConfigureAwait(false))
            {
                Interlocked.Increment(ref _inFlight);
                try
                {
                    Fanout(entry);
                }
                finally
                {
                    Interlocked.Decrement(ref _inFlight);
                }
            }
        }
        catch (Exception)
        {
            Interlocked.Increment(ref _sinkFaults);
        }
    }

    private void Fanout(in LogEntry entry)
    {
        foreach (var sink in _sinks)
        {
            if (entry.Level < sink.MinLevel)
            {
                continue;
            }

            try
            {
                sink.Write(in entry);
            }
            catch (Exception)
            {
                Interlocked.Increment(ref _sinkFaults);
            }
        }
    }

    private void MaybeWarnDropped(long dropped)
    {
        if (_options.DroppedSelfLogIntervalSeconds <= 0)
        {
            return;
        }

        var now = _clockMs();
        var intervalMs = _options.DroppedSelfLogIntervalSeconds * 1000L;
        if (_lastDropWarnMs != long.MinValue && now - _lastDropWarnMs < intervalMs)
        {
            return;
        }

        _lastDropWarnMs = now;
        var warn = new LogEntry(
            DateTimeOffset.UtcNow,
            LogLevel.Warn,
            "NetLens.Kernel.Errors.LogPipeline",
            LogEvents.LogFanoutDropped,
            $"日志队列已满，累计丢弃 {dropped} 条",
            Props: new Dictionary<string, object?> { ["dropped"] = dropped });
        Fanout(warn);
    }

    private void NotifyLive(LogEntry entry)
    {
        Action<LogEntry>[] handlers;
        lock (_liveGate)
        {
            if (_live.Count == 0)
            {
                return;
            }

            handlers = [.. _live];
        }

        foreach (var handler in handlers)
        {
            try
            {
                handler(entry);
            }
            catch (Exception)
            {
                // 实时订阅者异常不得影响日志写入。
            }
        }
    }

    private void RemoveLive(Action<LogEntry> handler)
    {
        lock (_liveGate)
        {
            _live.Remove(handler);
        }
    }

    private sealed class LiveSubscription : IDisposable
    {
        private readonly LogPipeline _owner;
        private Action<LogEntry>? _handler;

        public LiveSubscription(LogPipeline owner, Action<LogEntry> handler)
        {
            _owner = owner;
            _handler = handler;
        }

        public void Dispose()
        {
            var handler = Interlocked.Exchange(ref _handler, null);
            if (handler is not null)
            {
                _owner.RemoveLive(handler);
            }
        }
    }
}
