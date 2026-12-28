namespace NetLens.Modules.Capture;

using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;

/// <summary>
/// 多源归并装饰器（F199）：把多个抓包源按列表顺序作为源优先级（索引越小越优先）并行读取，
/// 经 <see cref="TimestampMerger"/> 按 <c>(Timestamp, SourcePriority, SourceSequence)</c> 归并后向下游交付单条有序流。
/// 单源场景不应使用本类型（默认直接按驱动交付顺序）；本类型负责统一打开/关闭全部子源。
/// </summary>
public sealed class MergedCaptureSource : ICaptureSource
{
    // 迟到率告警阈值与冷却：主文档 §21.6.2 的迟到率统计，超过阈值记 ATR-2004（避免每包刷屏）。
    private const double LateRateThreshold = 0.01;
    private static readonly TimeSpan AlertCooldown = TimeSpan.FromMinutes(1);
    private const long ObserveEvery = 100;

    private readonly ICaptureSource[] _sources;
    private readonly TimestampMerger _merger;
    private readonly ModuleLogContext _log;
    private readonly IClock _clock;
    private long _observed;
    private DateTimeOffset _lastAlertAt = DateTimeOffset.MinValue;

    /// <summary>构造多源归并装饰器。</summary>
    /// <param name="sources">子源列表（索引即源优先级，越小越优先）。</param>
    /// <param name="watermark">归并水位（缺省 20 ms，允许 5–100 ms）。</param>
    /// <param name="log">日志接收器（可空；迟到率超阈值记 ATR-2004 Warn）。</param>
    /// <param name="clock">时钟（可空）。</param>
    public MergedCaptureSource(
        IEnumerable<ICaptureSource> sources,
        TimeSpan? watermark = null,
        ILogSink? log = null,
        IClock? clock = null)
    {
        ArgumentNullException.ThrowIfNull(sources);
        _sources = [.. sources];
        if (_sources.Length == 0)
        {
            throw new ArgumentException("多源归并至少需要一个抓包源。", nameof(sources));
        }

        _merger = new TimestampMerger(watermark);
        _log = new ModuleLogContext(log ?? NullLogSink.Instance, "M01", "NetLens.Modules.Capture.MergedCaptureSource");
        _clock = clock ?? SystemClock.Instance;
    }

    /// <summary>当前归并器（观测迟到率/缓冲量用）。</summary>
    public TimestampMerger Merger => _merger;

    /// <inheritdoc />
    public CaptureSourceKind Kind => _sources[0].Kind;

    /// <inheritdoc />
    public CaptureCapabilities Capabilities => _sources[0].Capabilities;

    /// <inheritdoc />
    public async ValueTask OpenAsync(CaptureOpenOptions options, CancellationToken ct)
    {
        foreach (var source in _sources)
        {
            await source.OpenAsync(options, ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<RawPacket> ReadAsync([EnumeratorCancellation] CancellationToken ct)
    {
        // 每源一个读取泵：按到达顺序入队，归并由单线程消费端统一完成（不在泵内排序）。
        var pumps = new Task[_sources.Length];
        for (var i = 0; i < _sources.Length; i++)
        {
            pumps[i] = PumpAsync(_sources[i], i, ct);
        }

        var finish = FinishAsync(pumps);
        Exception? failure = null;
        try
        {
            await foreach (var merged in _merger.ReadAsync(ct).ConfigureAwait(false))
            {
                ObserveLateRate();
                yield return merged.Packet;
            }
        }
        finally
        {
            // 正常结束或消费方提前退出（取消）都收敛：关闭归并器并等所有泵退出，避免后台任务悬挂。
            _merger.Complete();
            failure = await finish.ConfigureAwait(false);
            ObserveLateRate(force: true);
        }

        if (failure is not null and not OperationCanceledException)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    /// <inheritdoc />
    public async ValueTask CloseAsync(CancellationToken ct)
    {
        foreach (var source in _sources)
        {
            await source.CloseAsync(ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        foreach (var source in _sources)
        {
            await source.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public CaptureStatisticsSnapshot GetStatistics()
    {
        long packets = 0, dropped = 0, bytes = 0, kernelDropped = 0;
        foreach (var source in _sources)
        {
            var stats = source.GetStatistics();
            packets += stats.PacketsCaptured;
            dropped += stats.PacketsDropped;
            bytes += stats.BytesCaptured;
            kernelDropped += stats.KernelDropped;
        }

        return new CaptureStatisticsSnapshot(packets, dropped, bytes, kernelDropped);
    }

    private async Task PumpAsync(ICaptureSource source, int priority, CancellationToken ct)
    {
        await foreach (var packet in source.ReadAsync(ct).WithCancellation(ct).ConfigureAwait(false))
        {
            await _merger.EnqueueAsync(new SourcePacket(packet, priority), ct).ConfigureAwait(false);
        }
    }

    // 等所有泵结束（异常先记录下来，等消费端自然结束再抛），最后关闭归并器让输出流结束。
    private async Task<Exception?> FinishAsync(Task[] pumps)
    {
        Exception? error = null;
        foreach (var pump in pumps)
        {
            try
            {
                await pump.ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                error ??= ex;
            }
        }

        _merger.Complete();
        return error;
    }

    // 抽样统计迟到率：每 100 个包检查一次，超阈值且冷却已过则记 ATR-2004；收尾时强制检查一次。
    private void ObserveLateRate(bool force = false)
    {
        if (!force && ++_observed % ObserveEvery != 0)
        {
            return;
        }

        var emitted = _merger.EmittedCount;
        if (emitted == 0)
        {
            return;
        }

        var late = _merger.LateArrivalCount;
        var rate = (double)late / emitted;
        if (rate <= LateRateThreshold)
        {
            return;
        }

        var now = _clock.UtcNow;
        if (now - _lastAlertAt < AlertCooldown)
        {
            return;
        }

        _lastAlertAt = now;
        _log.Warn(
            LogEvents.AttributionLateArrival,
            "多源归并迟到率超阈值：迟到 {0} / 释放 {1}（{2:P1}），水位 {3:0} ms。",
            late,
            emitted,
            rate,
            _merger.Watermark.TotalMilliseconds);
    }
}
