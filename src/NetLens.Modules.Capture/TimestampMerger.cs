namespace NetLens.Modules.Capture;

using System.Runtime.CompilerServices;
using System.Threading.Channels;
using NetLens.Kernel.Models;

/// <summary>
/// 带源优先级的待归并包（F199 / 主文档 §4.1 · §21.6.2）。
/// 只包装源交付的 <see cref="RawPacket"/> 并附加由组合根固定的源优先级，
/// 时间戳与源内序号沿用 <see cref="RawPacket.Timestamp"/> / <see cref="RawPacket.SourceSequence"/>，不另造字段。
/// </summary>
/// <param name="Packet">源输出的原始包。</param>
/// <param name="SourcePriority">源优先级（组合根固定：WinDivert NETWORK &gt; Npcap &gt; eBPF &gt; 远程/文件；数值越小越优先）。</param>
public readonly record struct SourcePacket(RawPacket Packet, int SourcePriority = 0)
{
    /// <summary>归并时间戳（来自驱动/单调时钟，不覆盖已提交序号）。</summary>
    public DateTimeOffset Timestamp => Packet.Timestamp;

    /// <summary>源内序号（同一源内单调递增，用于同时间戳同优先级时的稳定次序）。</summary>
    public long SourceSequence => Packet.SourceSequence;
}

/// <summary>
/// 归并后的包（F199）：<see cref="IsLateArrival"/> 为真表示该包到达时已落后于已提交的输出游标，
/// 只能追加在队尾（不回插），其 <see cref="RawPacket.IsLateArrival"/> 同步置真以便下游存储/UI 标记。
/// </summary>
/// <param name="Packet">归并后的原始包（迟到包已把 <see cref="RawPacket.IsLateArrival"/> 置真）。</param>
/// <param name="SourcePriority">源优先级。</param>
/// <param name="IsLateArrival">是否属于超水位迟到包。</param>
public readonly record struct MergedPacket(RawPacket Packet, int SourcePriority, bool IsLateArrival)
{
    /// <summary>归并时间戳。</summary>
    public DateTimeOffset Timestamp => Packet.Timestamp;

    /// <summary>源内序号。</summary>
    public long SourceSequence => Packet.SourceSequence;
}

/// <summary>
/// 多源时间戳归并器（F199，主文档 §4.1 / §21.6.2 / A4 不变量）：
/// 仅用于**多源/多句柄**场景（单源默认不启用，直接按驱动交付顺序），
/// 把各路源交付的包按 <c>(Timestamp, SourcePriority, SourceSequence)</c> 做最小堆归并，
/// 并用「有界水位」（默认 20 ms，可配 5–100 ms）换取有界缓冲与正确顺序：
/// <list type="bullet">
/// <item>已见过最大时间戳记为 <c>M</c>，水位前沿 <c>F = M - Watermark</c>；缓冲中时间戳 ≤ <c>F</c> 的包按最小键依次释放（此时已可确信不会有更早的包尚未到达，或至少已不再等待）。</item>
/// <item>到达时间戳早于**已释放游标**的包称为「超水位迟到包」：它已不可能回到正确位置，按到达顺序追加到输出队尾并标 <c>IsLateArrival=true</c>，绝不回头插队——从而不破坏已提交的采集序号。</item>
/// <item>缓冲达到 <see cref="HeapCapacity"/> 时强制释放当前最小键（有界缓冲，不丢包、不产生序号缺口），只放弃继续等待更早的包。</item>
/// <item>归并只影响「交付顺序」，不写会话序号：会话内连续 <c>Sequence</c> 仍由 <see cref="CaptureSequencer"/> 在归并之后唯一分配。</item>
/// </list>
/// 本类型为纯内存算法组件，不依赖墙钟（判断只用包自带时间戳），因此完全确定性、可直接单测。
/// </summary>
public sealed class TimestampMerger
{
    /// <summary>水位下限（毫秒），对应主文档「可配 5–100ms」。</summary>
    public static readonly TimeSpan MinWatermark = TimeSpan.FromMilliseconds(5);

    /// <summary>水位上限（毫秒）。</summary>
    public static readonly TimeSpan MaxWatermark = TimeSpan.FromMilliseconds(100);

    /// <summary>默认水位 20 ms（主文档 §4.1 / §21.6.2）。</summary>
    public static readonly TimeSpan DefaultWatermark = TimeSpan.FromMilliseconds(20);

    /// <summary>默认归并缓冲容量（主文档 §4.1：<c>HeapCapacity=1024</c>）。</summary>
    public const int DefaultHeapCapacity = 1024;

    // 所有状态（堆、游标、计数、完成标志）统一由该锁保护；
    // 输出通道自身线程安全，且只在锁内写入，保证「先锁内定序、再写通道」的严格顺序。
    private readonly object _gate = new();
    private readonly TimeSpan _watermark;
    private readonly int _heapCapacity;

    // 最小堆：优先级由 MergeKey 的比较器给出（PriorityQueue 默认 Comparer<TPriority>.Default，即最小键先出）。
    private readonly PriorityQueue<SourcePacket, MergeKey> _heap = new();

    // 输出交接通道：由归并器单线程逻辑写入（全部在 _gate 内），消费者用 ReadAsync 读取。
    private readonly Channel<MergedPacket> _output = Channel.CreateUnbounded<MergedPacket>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });

    private DateTimeOffset? _maxTimestamp;      // 已见过的最大时间戳 M（含已释放与迟到包）
    private bool _hasEmitted;                   // 是否已经释放过至少一个正常包（迟到包不推进游标）
    private DateTimeOffset _lastEmittedTimestamp; // 已释放游标（最后一个正常释放包的时间戳）
    private bool _completed;                    // Complete 之后不再接收入队
    private long _enqueued;                     // 入队总数
    private long _emitted;                      // 释放总数（正常 + 迟到）
    private long _late;                         // 迟到包数
    private long _forced;                       // 因缓冲满而强制释放的次数
    private int _backlog;                       // 已写入输出通道但尚未被读走的包数（自行计数：ChannelReader.Count 在部分通道实现上不受支持）

    /// <summary>构造多源时间戳归并器。</summary>
    /// <param name="watermark">水位（缺省 20 ms，必须在 5–100 ms 之间）。</param>
    /// <param name="heapCapacity">归并缓冲上限（至少 2，缺省 1024）。</param>
    /// <exception cref="ArgumentOutOfRangeException">水位或缓冲上限超出允许范围。</exception>
    public TimestampMerger(TimeSpan? watermark = null, int heapCapacity = DefaultHeapCapacity)
    {
        var effective = watermark ?? DefaultWatermark;
        if (effective < MinWatermark || effective > MaxWatermark)
        {
            throw new ArgumentOutOfRangeException(
                nameof(watermark),
                effective,
                $"水位必须在 {MinWatermark.TotalMilliseconds:0}–{MaxWatermark.TotalMilliseconds:0} ms 之间。");
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(heapCapacity, 2);
        _watermark = effective;
        _heapCapacity = heapCapacity;
    }

    /// <summary>当前水位。</summary>
    public TimeSpan Watermark => _watermark;

    /// <summary>归并缓冲上限。</summary>
    public int HeapCapacity => _heapCapacity;

    /// <summary>当前滞留在归并缓冲（尚未达到水位、未释放）的包数。</summary>
    public int BufferedCount
    {
        get
        {
            lock (_gate)
            {
                return _heap.Count;
            }
        }
    }

    /// <summary>已写入输出通道但尚未被消费的包数（观测背压用）。</summary>
    public int OutputBacklog => Volatile.Read(ref _backlog);

    /// <summary>累计入队包数。</summary>
    public long EnqueuedCount
    {
        get
        {
            lock (_gate)
            {
                return _enqueued;
            }
        }
    }

    /// <summary>累计释放包数（正常释放 + 迟到追加）。</summary>
    public long EmittedCount
    {
        get
        {
            lock (_gate)
            {
                return _emitted;
            }
        }
    }

    /// <summary>累计超水位迟到包数（对应主文档 §21.6.2 的迟到率统计）。</summary>
    public long LateArrivalCount
    {
        get
        {
            lock (_gate)
            {
                return _late;
            }
        }
    }

    /// <summary>因缓冲达到 <see cref="HeapCapacity"/> 而强制释放的次数。</summary>
    public long ForcedEmitCount
    {
        get
        {
            lock (_gate)
            {
                return _forced;
            }
        }
    }

    /// <summary>是否已调用 <see cref="Complete"/>。</summary>
    public bool IsCompleted
    {
        get
        {
            lock (_gate)
            {
                return _completed;
            }
        }
    }

    /// <summary>
    /// 入队一个源包：按水位前沿释放可确定的包；超水位迟到包直接追加并标记；
    /// 缓冲满时先强制释放最小键为本次入队腾位（不丢包）。
    /// </summary>
    /// <param name="packet">带源优先级的源包。</param>
    /// <param name="ct">取消令牌（仅入队前检查）。</param>
    /// <exception cref="InvalidOperationException">已经 <see cref="Complete"/> 后继续入队。</exception>
    public ValueTask EnqueueAsync(SourcePacket packet, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (_completed)
            {
                throw new InvalidOperationException("归并器已完成（Complete 之后不能再入队）。");
            }

            _enqueued++;

            // ① 迟到判定：包的到达时间戳早于已释放的正常包 → 已不可能回到正确位置，追加队尾并标记。
            //    边界取严格小于：与游标同时间戳的包仍可归并（保证输出时间戳非递减）。
            if (_hasEmitted && packet.Timestamp < _lastEmittedTimestamp)
            {
                _late++;
                EmitCore(packet, late: true);
                return ValueTask.CompletedTask;
            }

            // ② 有界缓冲：满了先强制释放当前最小键，为本次入队腾出一个位置。
            if (_heap.Count >= _heapCapacity)
            {
                _forced++;
                EmitCore(_heap.Dequeue(), late: false);
            }

            // ③ 入堆并推进水位前沿。
            _heap.Enqueue(packet, new MergeKey(packet.Timestamp, packet.SourcePriority, packet.SourceSequence));
            if (_maxTimestamp is null || packet.Timestamp > _maxTimestamp.Value)
            {
                _maxTimestamp = packet.Timestamp;
            }

            AdvanceWatermarkCore();
        }

        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// 读取归并后的包序列；调用 <see cref="Complete"/> 后序列自然结束。
    /// </summary>
    /// <param name="ct">取消令牌。</param>
    public async IAsyncEnumerable<MergedPacket> ReadAsync([EnumeratorCancellation] CancellationToken ct = default)
    {
        await foreach (var merged in _output.Reader.ReadAllAsync(ct).ConfigureAwait(false))
        {
            // 出队即扣减在途计数（与 EmitCore 的成功写入配对），供 OutputBacklog 观测背压。
            Interlocked.Decrement(ref _backlog);
            yield return merged;
        }
    }

    /// <summary>
    /// 强制推进水位到指定时间点：把缓冲中时间戳 ≤ <paramref name="upTo"/> 的包按最小键顺序释放。
    /// 用于源空闲 / 本轮批次结束 / 源停止时冲刷（例如 <c>Drain(DateTimeOffset.UtcNow)</c>）。
    /// </summary>
    /// <param name="upTo">释放上界（含）。</param>
    /// <returns>本次释放的包数。</returns>
    public int Drain(DateTimeOffset upTo)
    {
        lock (_gate)
        {
            var count = 0;
            while (_heap.TryPeek(out _, out var key) && key.Timestamp <= upTo)
            {
                EmitCore(_heap.Dequeue(), late: false);
                count++;
            }

            return count;
        }
    }

    /// <summary>
    /// 结束归并：把缓冲中剩余包按最小键顺序全部释放，然后关闭输出流（幂等）。
    /// </summary>
    public void Complete()
    {
        lock (_gate)
        {
            if (_completed)
            {
                return;
            }

            while (_heap.TryDequeue(out var packet, out _))
            {
                EmitCore(packet, late: false);
            }

            _completed = true;
            _output.Writer.TryComplete();
        }
    }

    // 推进水位前沿：M - Watermark，把堆中所有 ≤ 前沿的包按序释放。
    private void AdvanceWatermarkCore()
    {
        if (_maxTimestamp is null)
        {
            return;
        }

        var frontier = _maxTimestamp.Value - _watermark;
        while (_heap.TryPeek(out _, out var key) && key.Timestamp <= frontier)
        {
            EmitCore(_heap.Dequeue(), late: false);
        }
    }

    // 唯一的释放出口：统一维护游标、计数与 IsLateArrival 标记，再写入输出通道。
    private void EmitCore(SourcePacket source, bool late)
    {
        var isLate = late || source.Packet.IsLateArrival;
        var raw = isLate ? source.Packet with { IsLateArrival = true } : source.Packet;

        // 迟到包不推进游标（其时间戳本来就早于游标，回写会把游标拉回过去）。
        if (!late)
        {
            _hasEmitted = true;
            _lastEmittedTimestamp = raw.Timestamp;
        }

        _emitted++;
        if (_output.Writer.TryWrite(new MergedPacket(raw, source.SourcePriority, isLate)))
        {
            Interlocked.Increment(ref _backlog);
        }
    }

    /// <summary>归并比较键：先时间戳，再源优先级，最后源内序号（主文档 §21.6.2 的 <c>(Timestamp, SourcePriority, SourceSequence)</c>）。</summary>
    private readonly record struct MergeKey(DateTimeOffset Timestamp, int SourcePriority, long SourceSequence) : IComparable<MergeKey>
    {
        /// <inheritdoc />
        public int CompareTo(MergeKey other)
        {
            var byTimestamp = Timestamp.CompareTo(other.Timestamp);
            if (byTimestamp != 0)
            {
                return byTimestamp;
            }

            var byPriority = SourcePriority.CompareTo(other.SourcePriority);
            return byPriority != 0 ? byPriority : SourceSequence.CompareTo(other.SourceSequence);
        }
    }
}
