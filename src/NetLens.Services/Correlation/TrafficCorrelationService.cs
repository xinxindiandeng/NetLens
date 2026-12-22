namespace NetLens.Services.Correlation;

using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>去重决策（Hybrid 模式：原始平面与代理平面同一会话的取舍）。</summary>
public enum DedupDecision
{
    /// <summary>未匹配到应用层会话：保留原始包。</summary>
    KeepRaw,

    /// <summary>匹配到代理平面会话且时间窗内：优先代理事务，原始包视为重复丢弃。</summary>
    KeepProxy,

    /// <summary>匹配到原始重组会话：两平面都保留（仅关联，不去重）。</summary>
    KeepBoth,
}

/// <summary>关联统计快照。</summary>
/// <param name="RawPackets">已登记原始包数。</param>
/// <param name="Exchanges">当前登记的会话数。</param>
/// <param name="Matched">去重判定命中会话次数。</param>
/// <param name="Duplicates">判为代理重复（<see cref="DedupDecision.KeepProxy"/>）的次数。</param>
/// <param name="RawHistory">原始包快照环形缓存条数。</param>
public sealed record CorrelationStats(int RawPackets, int Exchanges, int Matched, int Duplicates, int RawHistory);

/// <summary>
/// 流量关联服务（主文档 §5）：原始包平面与代理事务平面的会话关联与 Hybrid 去重；
/// 按「连接端点对 + 时间窗」匹配，代理来源事务优先（原始镜像包判重复），原始重组事务两平面共存。
/// 会话级有状态服务；不写存储、不做统计聚合（统计归 <c>StatisticsService</c>）。
/// </summary>
public sealed class TrafficCorrelationService
{
    private static readonly TimeSpan DefaultWindow = TimeSpan.FromSeconds(30);
    private const int DefaultExchangeCapacity = 4096;
    private const int DefaultRawHistory = 2048;

    private readonly object _gate = new();
    private readonly List<Exchange> _exchanges = [];
    private readonly Queue<RawSnapshot> _rawHistory = new();
    private readonly TimeSpan _window;
    private readonly int _exchangeCapacity;
    private readonly int _rawHistoryCapacity;
    private int _rawPackets;
    private int _matched;
    private int _duplicates;

    /// <summary>构造关联服务。</summary>
    /// <param name="window">原始包与会话时间的匹配窗口（默认 30 秒；必须为正）。</param>
    /// <param name="exchangeCapacity">保留会话上限（超出淘汰最早登记）。</param>
    /// <param name="rawHistoryCapacity">原始包快照缓存上限。</param>
    public TrafficCorrelationService(TimeSpan? window = null, int exchangeCapacity = DefaultExchangeCapacity, int rawHistoryCapacity = DefaultRawHistory)
    {
        _window = window ?? DefaultWindow;
        if (_window <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(window), "匹配窗口必须为正。");
        }

        if (exchangeCapacity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(exchangeCapacity), "会话上限必须为正整数。");
        }

        if (rawHistoryCapacity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(rawHistoryCapacity), "原始包缓存上限必须为正整数。");
        }

        _exchangeCapacity = exchangeCapacity;
        _rawHistoryCapacity = rawHistoryCapacity;
    }

    /// <summary>当前关联统计。</summary>
    public CorrelationStats Stats
    {
        get
        {
            lock (_gate)
            {
                return new CorrelationStats(_rawPackets, _exchanges.Count, _matched, _duplicates, _rawHistory.Count);
            }
        }
    }

    /// <summary>登记代理/应用层会话（同 ID 覆盖旧项；超出容量淘汰最早登记）。</summary>
    /// <param name="exchange">应用层会话。</param>
    public void RegisterExchange(Exchange exchange)
    {
        ArgumentNullException.ThrowIfNull(exchange);
        lock (_gate)
        {
            if (exchange.Id > 0)
            {
                _exchanges.RemoveAll(item => item.Id == exchange.Id);
            }

            _exchanges.Add(exchange);
            while (_exchanges.Count > _exchangeCapacity)
            {
                _exchanges.RemoveAt(0);
            }
        }
    }

    /// <summary>登记原始包（仅保留轻量快照，不持有缓冲；超出容量淘汰最旧）。</summary>
    /// <param name="record">原始包记录。</param>
    public void RegisterRawPacket(PacketRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        lock (_gate)
        {
            _rawPackets++;
            _rawHistory.Enqueue(new RawSnapshot(record.Id, record.Timestamp, record.CapturedLength, record.FlowKey));
            while (_rawHistory.Count > _rawHistoryCapacity)
            {
                _rawHistory.Dequeue();
            }
        }
    }

    /// <summary>尝试把原始包关联到已登记的会话（连接端点对一致且在时间窗内，取时间最近者）。</summary>
    /// <param name="packet">原始包。</param>
    /// <param name="exchange">命中的会话；未命中为 <c>null</c>。</param>
    public bool TryResolveExchange(PacketRecord packet, out Exchange? exchange)
    {
        ArgumentNullException.ThrowIfNull(packet);
        lock (_gate)
        {
            exchange = FindMatch(packet);
            return exchange is not null;
        }
    }

    /// <summary>计算去重决策并累计匹配/重复统计；无匹配返回 <see cref="DedupDecision.KeepRaw"/>。</summary>
    /// <param name="packet">原始包。</param>
    /// <param name="exchange">应用层会话（通常来自 <see cref="TryResolveExchange"/>；可空）。</param>
    public DedupDecision Decide(PacketRecord packet, Exchange? exchange)
    {
        ArgumentNullException.ThrowIfNull(packet);
        if (exchange is null)
        {
            return DedupDecision.KeepRaw;
        }

        lock (_gate)
        {
            _matched++;
            if (exchange.Origin == ExchangeOrigin.Proxy)
            {
                _duplicates++;
                return DedupDecision.KeepProxy;
            }

            return DedupDecision.KeepBoth;
        }
    }

    private Exchange? FindMatch(PacketRecord packet)
    {
        if (packet.FlowKey is not { } key)
        {
            return null;
        }

        var rawPair = PairKey(new Endpoint(key.Src, key.SrcPort), new Endpoint(key.Dst, key.DstPort));
        Exchange? best = null;
        var bestDelta = double.MaxValue;
        foreach (var exchange in _exchanges)
        {
            if (exchange.Connection is not { } connection)
            {
                continue;
            }

            if (!TransportMatches(key.Transport, connection.Transport))
            {
                continue;
            }

            var exchangePair = PairKey(connection.Client, connection.Server);
            if (!string.Equals(rawPair, exchangePair, StringComparison.Ordinal))
            {
                continue;
            }

            var delta = Math.Abs((packet.Timestamp - exchange.Timing.StartedAt).TotalMilliseconds);
            if (delta > _window.TotalMilliseconds || delta >= bestDelta)
            {
                continue;
            }

            best = exchange;
            bestDelta = delta;
        }

        return best;
    }

    private static bool TransportMatches(ProtocolId protocol, TransportKind transport) => transport switch
    {
        TransportKind.Tcp => protocol == ProtocolId.Tcp,
        TransportKind.Quic => protocol == ProtocolId.Quic,
        _ => false,
    };

    private static string PairKey(Endpoint left, Endpoint right)
    {
        var a = left.ToString();
        var b = right.ToString();
        return string.CompareOrdinal(a, b) <= 0 ? a + "|" + b : b + "|" + a;
    }

    private sealed record RawSnapshot(long Id, DateTimeOffset Timestamp, int Length, FlowKey? FlowKey);
}
