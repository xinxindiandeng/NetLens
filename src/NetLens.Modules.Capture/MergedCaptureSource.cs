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
/// <para>运行期可经 <see cref="AddSourceAsync"/> / <see cref="RemoveSourceAsync"/> 增删采集源（网卡增减热更新），
/// 已交付的包序不受影响：热加入的源若时间戳落后于已释放游标，会被归并器自动标为迟到包追加队尾。</para>
/// </summary>
public sealed class MergedCaptureSource : ICaptureSource
{
    // 迟到率告警阈值与冷却：主文档 §21.6.2 的迟到率统计，超过阈值记 ATR-2004（避免每包刷屏）。
    private const double LateRateThreshold = 0.01;
    private static readonly TimeSpan AlertCooldown = TimeSpan.FromMinutes(1);
    private const long ObserveEvery = 100;

    private readonly ICaptureSource[] _sources;
    private readonly CaptureOpenOptions[]? _perSourceOptions;
    private readonly TimestampMerger _merger;
    private readonly ModuleLogContext _log;
    private readonly IClock _clock;
    // F199 热更新：读取泵可运行期增删（句柄即源优先级）；所有泵退出后用 _idle 结束归并。
    private readonly object _pumpsGate = new();
    private readonly Dictionary<int, Pump> _pumps = [];
    private readonly TaskCompletionSource _idle = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _nextPriority;
    private int _activePumps;
    private bool _started;
    private Exception? _pumpError;
    private long _observed;
    private DateTimeOffset _lastAlertAt = DateTimeOffset.MinValue;

    /// <summary>构造多源归并装饰器。</summary>
    /// <param name="sources">子源列表（索引即源优先级，越小越优先）。</param>
    /// <param name="watermark">归并水位（缺省 20 ms，允许 5–100 ms）。</param>
    /// <param name="log">日志接收器（可空；迟到率超阈值记 ATR-2004 Warn）。</param>
    /// <param name="clock">时钟（可空）。</param>
    /// <param name="perSourceOptions">逐源打开参数（可空；为空时所有源共用调用方传入的同一份参数，多网卡场景每源指定自己的接口）。</param>
    public MergedCaptureSource(
        IEnumerable<ICaptureSource> sources,
        TimeSpan? watermark = null,
        ILogSink? log = null,
        IClock? clock = null,
        IReadOnlyList<CaptureOpenOptions>? perSourceOptions = null)
    {
        ArgumentNullException.ThrowIfNull(sources);
        _sources = [.. sources];
        if (_sources.Length == 0)
        {
            throw new ArgumentException("多源归并至少需要一个抓包源。", nameof(sources));
        }

        if (perSourceOptions is not null && perSourceOptions.Count != _sources.Length)
        {
            throw new ArgumentException("逐源打开参数数量必须与抓包源数量一致。", nameof(perSourceOptions));
        }

        _perSourceOptions = perSourceOptions is null ? null : [.. perSourceOptions];

        _merger = new TimestampMerger(watermark);
        _log = new ModuleLogContext(log ?? NullLogSink.Instance, "M01", "NetLens.Modules.Capture.MergedCaptureSource");
        _clock = clock ?? SystemClock.Instance;

        // 初始源先登记为「未启动」的泵，等 ReadAsync 开始时统一启动；这样热加入可以先于读取发生而不丢失。
        for (var i = 0; i < _sources.Length; i++)
        {
            _pumps[i] = new Pump(i, _sources[i]);
        }

        _activePumps = _sources.Length;
        _nextPriority = _sources.Length;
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
        for (var i = 0; i < _sources.Length; i++)
        {
            await _sources[i].OpenAsync(_perSourceOptions?[i] ?? options, ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<RawPacket> ReadAsync([EnumeratorCancellation] CancellationToken ct)
    {
        StartPumps();
        // 所有泵退出（自然结束或被热移除）后关闭归并器，消费端 read 循环才会自然结束。
        _ = CompleteWhenIdleAsync();
        var merged = _merger.ReadAsync(ct).GetAsyncEnumerator(ct);
        try
        {
            while (true)
            {
                bool hasNext;
                try
                {
                    hasNext = await merged.MoveNextAsync().ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    // 消费方取消（停止抓包）：按正常结束收尾，已读批次由上层照常落库，不向上抛取消异常。
                    break;
                }

                if (!hasNext)
                {
                    break;
                }

                ObserveLateRate();
                yield return merged.Current.Packet;
            }
        }
        finally
        {
            // 正常结束或消费方提前退出（取消）都收敛：取消并等所有泵退出，再关闭归并器，避免后台任务悬挂。
            await merged.DisposeAsync().ConfigureAwait(false);
            CancelPumps();
            await WhenAllPumpsAsync().ConfigureAwait(false);
            _merger.Complete();
            ObserveLateRate(force: true);
        }

        if (_pumpError is not null and not OperationCanceledException)
        {
            ExceptionDispatchInfo.Capture(_pumpError).Throw();
        }
    }

    /// <summary>
    /// 运行期热加入一个采集源（F199 网卡增减热更新）：调用方负责先创建源，本方法负责打开并启动读取泵。
    /// </summary>
    /// <param name="source">待加入的抓包源（失败时由本方法释放）。</param>
    /// <param name="options">该源的打开参数（多网卡场景为单接口参数）。</param>
    /// <param name="ct">取消令牌。</param>
    /// <returns>源句柄（即归并优先级，供 <see cref="RemoveSourceAsync"/> 移除）。</returns>
    public async Task<int> AddSourceAsync(ICaptureSource source, CaptureOpenOptions options, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(source);

        Pump pump;
        lock (_pumpsGate)
        {
            pump = new Pump(_nextPriority++, source);
            _pumps[pump.Priority] = pump;
            _activePumps++;
        }

        try
        {
            await source.OpenAsync(options, ct).ConfigureAwait(false);
        }
        catch
        {
            lock (_pumpsGate)
            {
                _pumps.Remove(pump.Priority);
                pump.Done = true;
                if (--_activePumps == 0)
                {
                    _idle.TrySetResult();
                }
            }

            await source.DisposeAsync().ConfigureAwait(false);
            pump.Cancellation.Dispose();
            throw;
        }

        // 读取已开始则立刻启动泵；尚未开始则由 StartPumps 在 ReadAsync 里一并启动。
        lock (_pumpsGate)
        {
            if (_started)
            {
                StartPumpCore(pump);
            }
        }

        return pump.Priority;
    }

    /// <summary>运行期热移除一个采集源（F199 网卡增减热更新）：取消读取泵并关闭该源，其余源继续采集。</summary>
    /// <param name="handle"><see cref="AddSourceAsync"/> 返回的句柄（初始源的句柄为其索引）。</param>
    /// <returns>是否找到并移除该源。</returns>
    public async Task<bool> RemoveSourceAsync(int handle)
    {
        Pump? pump;
        lock (_pumpsGate)
        {
            if (!_pumps.Remove(handle, out pump))
            {
                return false;
            }
        }

        if (pump.Task is null)
        {
            // 泵从未启动（读取尚未开始就被移除）：不会走 RunPumpAsync 的收尾，这里自行结账。
            lock (_pumpsGate)
            {
                if (--_activePumps == 0)
                {
                    _idle.TrySetResult();
                }
            }
        }
        else
        {
            CancelQuietly(pump);

            try
            {
                await pump.Task.ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // 泵内部已记录首个异常，这里只吞掉汇聚时的重复抛出，保证移除操作本身成功。
            }
        }

        await pump.Source.CloseAsync(CancellationToken.None).ConfigureAwait(false);
        await pump.Source.DisposeAsync().ConfigureAwait(false);
        pump.Cancellation.Dispose();
        return true;
    }

    /// <inheritdoc />
    public async ValueTask CloseAsync(CancellationToken ct)
    {
        foreach (var source in SnapshotSources())
        {
            await source.CloseAsync(ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        foreach (var source in SnapshotSources())
        {
            await source.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public CaptureStatisticsSnapshot GetStatistics()
    {
        long packets = 0, dropped = 0, bytes = 0, kernelDropped = 0;
        foreach (var source in SnapshotSources())
        {
            var stats = source.GetStatistics();
            packets += stats.PacketsCaptured;
            dropped += stats.PacketsDropped;
            bytes += stats.BytesCaptured;
            kernelDropped += stats.KernelDropped;
        }

        return new CaptureStatisticsSnapshot(packets, dropped, bytes, kernelDropped);
    }

    // 启动所有尚未启动的泵（ReadAsync 开始时调用一次）。
    private void StartPumps()
    {
        lock (_pumpsGate)
        {
            _started = true;
            foreach (var pump in _pumps.Values)
            {
                StartPumpCore(pump);
            }
        }
    }

    // 必须在 _pumpsGate 内调用：保证每个泵只启动一次。
    private void StartPumpCore(Pump pump) => pump.Task ??= RunPumpAsync(pump);

    // 单源读取泵：按到达顺序入队（不在泵内排序），归并由单消费端统一完成。泵退出不关闭源，源由会话收尾统一关闭。
    private async Task RunPumpAsync(Pump pump)
    {
        var token = pump.Cancellation.Token;
        try
        {
            await foreach (var packet in pump.Source.ReadAsync(token).WithCancellation(token).ConfigureAwait(false))
            {
                await _merger.EnqueueAsync(new SourcePacket(packet, pump.Priority), token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // 热移除或会话收尾：按取消退出，不算故障。
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            lock (_pumpsGate)
            {
                _pumpError ??= ex;
            }
        }
        finally
        {
            lock (_pumpsGate)
            {
                pump.Done = true;
                if (--_activePumps == 0)
                {
                    _idle.TrySetResult();
                }
            }
        }
    }

    // 等所有泵退出后关闭归并器（幂等；与 ReadAsync 的 finally 双保险）。
    private async Task CompleteWhenIdleAsync()
    {
        await _idle.Task.ConfigureAwait(false);
        _merger.Complete();
    }

    private void CancelPumps()
    {
        Pump[] snapshot;
        lock (_pumpsGate)
        {
            snapshot = [.. _pumps.Values];
        }

        foreach (var pump in snapshot)
        {
            CancelQuietly(pump);
        }
    }

    // 取消单个泵：源的取消回调抛异常不应掩盖真正的收尾流程。
    private static void CancelQuietly(Pump pump)
    {
        if (pump.Done)
        {
            return;
        }

        try
        {
            pump.Cancellation.Cancel();
        }
        catch (Exception ex) when (ex is ObjectDisposedException or AggregateException)
        {
            // 已释放或回调抛错：泵自身的读取循环仍会因 token 取消而退出。
        }
    }

    private Task WhenAllPumpsAsync()
    {
        Task[] tasks;
        lock (_pumpsGate)
        {
            tasks = [.. _pumps.Values.Select(pump => pump.Task).OfType<Task>()];
        }

        return Task.WhenAll(tasks);
    }

    // 当前仍挂着的全部源（按优先级顺序），供关闭/释放/统计使用；热增删后取到的是最新集合。
    private ICaptureSource[] SnapshotSources()
    {
        lock (_pumpsGate)
        {
            return [.. _pumps.Values.OrderBy(pump => pump.Priority).Select(pump => pump.Source)];
        }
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

    /// <summary>单个源的读取泵：句柄（<see cref="Priority"/>）即归并优先级，<see cref="Cancellation"/> 供热移除单独取消。</summary>
    private sealed class Pump(int priority, ICaptureSource source)
    {
        public int Priority { get; } = priority;

        public ICaptureSource Source { get; } = source;

        public CancellationTokenSource Cancellation { get; } = new();

        /// <summary>读取泵任务（未启动时为 <c>null</c>）。</summary>
        public Task? Task { get; set; }

        /// <summary>泵是否已退出（热移除据此判断是否还需要取消）。</summary>
        public bool Done { get; set; }
    }
}
