namespace NetLens.Services.Lineage;

using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Events;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>
/// 轨迹服务（主文档 §5 <c>LineageService</c>）：轨迹查询、按包/会话定位、增量订阅与回抓验证。
/// 验证结论基于轨迹中的回抓边与置信度阈值产出；AI 洞察联动（<c>PacketAnalysisService</c>）暂未接入。
/// </summary>
public sealed partial class LineageService : IDisposable
{
    private readonly ILineageStore _store;
    private readonly IEventBus? _events;
    private readonly IClock _clock;
    private readonly ILogSink _log;
    private readonly IFaultReporter? _faults;
    private readonly IDisposable? _subscription;
    private readonly ConcurrentDictionary<Guid, ConcurrentDictionary<Guid, Channel<LineageUpdate>>> _watchers = new();

    /// <summary>Construct lineage service.</summary>
    public LineageService(
        ILineageStore store,
        IEventBus? events = null,
        IClock? clock = null,
        ILogSink? log = null,
        IFaultReporter? faults = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        _events = events;
        _clock = clock ?? SystemClock.Instance;
        _log = log ?? NullLogSink.Instance;
        _faults = faults;
        if (_events is not null)
        {
            _subscription = _events.Subscribe<LineageUpdatedEvent>(OnLineageUpdatedAsync);
        }
    }

    /// <summary>按轨迹 ID 获取轨迹（不存在返回 null）。</summary>
    public ValueTask<TrafficLineage?> GetAsync(Guid lineageId, CancellationToken ct = default) =>
        _store.GetAsync(lineageId, ct);

    /// <summary>按包 ID 定位轨迹。</summary>
    public ValueTask<TrafficLineage?> FindByPacketAsync(long packetId, CancellationToken ct = default)
    {
        if (packetId <= 0)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "lineage.invalid_packet", "Packet id must be positive."));
        }

        return _store.FindByPacketAsync(packetId, ct);
    }

    /// <summary>按应用会话 ID 定位轨迹。</summary>
    public ValueTask<TrafficLineage?> FindByExchangeAsync(long exchangeId, CancellationToken ct = default)
    {
        if (exchangeId <= 0)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "lineage.invalid_exchange", "Exchange id must be positive."));
        }

        return _store.FindByExchangeAsync(exchangeId, ct);
    }

    /// <summary>按条件查询轨迹。</summary>
    public ValueTask<IReadOnlyList<TrafficLineage>> QueryAsync(LineageQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        return _store.QueryAsync(query, ct);
    }

    /// <summary>订阅指定轨迹的增量更新。</summary>
    public async IAsyncEnumerable<LineageUpdate> WatchAsync(Guid lineageId, [EnumeratorCancellation] CancellationToken ct = default)
    {
        var channel = Channel.CreateBounded<LineageUpdate>(new BoundedChannelOptions(64)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false,
        });
        var bucket = _watchers.GetOrAdd(
            lineageId,
            _ => new ConcurrentDictionary<Guid, Channel<LineageUpdate>>());
        var key = Guid.NewGuid();
        bucket[key] = channel;
        try
        {
            await foreach (var update in channel.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                yield return update;
            }
        }
        finally
        {
            bucket.TryRemove(key, out _);
            channel.Writer.TryComplete();
        }
    }

    /// <summary>释放服务：退订事件并关闭订阅通道。</summary>
    public void Dispose()
    {
        _subscription?.Dispose();
        foreach (var bucket in _watchers.Values)
        {
            foreach (var channel in bucket.Values)
            {
                channel.Writer.TryComplete();
            }
        }

        _watchers.Clear();
    }

    private ValueTask OnLineageUpdatedAsync(LineageUpdatedEvent evt, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (_watchers.TryGetValue(evt.LineageId, out var bucket))
        {
            foreach (var channel in bucket.Values)
            {
                channel.Writer.TryWrite(evt.Update);
            }
        }

        return ValueTask.CompletedTask;
    }
}
