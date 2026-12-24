namespace NetLens.Modules.Flows;

using NetLens.Kernel.Models;

/// <summary>
/// 流表：5 元组（双向归一）→ 流条目，维护包数/字节/首末时间/状态，并保存 TCP 双向重组结果与 UDP 数据报。
/// 所有公开方法线程安全（内部单锁串行化）。
/// </summary>
public sealed class FlowTable
{
    private const int MaxUdpDatagramsPerFlow = 4096;
    private const int MaxUdpBytesPerFlow = 8 * 1024 * 1024;

    private readonly object _gate = new();
    private readonly Dictionary<FlowKey, FlowEntry> _flows = [];
    private readonly Dictionary<long, FlowEntry> _byId = [];
    private readonly int _maxBufferedBytes;
    private readonly int _keepTail;
    private readonly Action<FlowKey>? _onEvicted;
    private long _nextId;
    private long _evicted;

    /// <summary>构造流表；超过容量时淘汰最久未活跃的流。</summary>
    /// <param name="capacity">流容量上限。</param>
    /// <param name="maxBufferedBytes">每流重组缓冲上限（字节）。</param>
    /// <param name="keepTail">流关闭后保留的尾部字节数。</param>
    /// <param name="onEvicted">流淘汰回调（在释放流表锁后调用，参数为归一化流键；回调异常向上抛出，流表状态已更新）。</param>
    public FlowTable(
        int capacity = 65536,
        int maxBufferedBytes = 8 * 1024 * 1024,
        int keepTail = 64 * 1024,
        Action<FlowKey>? onEvicted = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxBufferedBytes, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(keepTail);
        Capacity = capacity;
        _maxBufferedBytes = maxBufferedBytes;
        _keepTail = keepTail;
        _onEvicted = onEvicted;
    }

    /// <summary>流表容量上限。</summary>
    public int Capacity { get; }

    /// <summary>当前流数量。</summary>
    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _flows.Count;
            }
        }
    }

    /// <summary>累计淘汰流数量。</summary>
    public long EvictedCount
    {
        get
        {
            lock (_gate)
            {
                return _evicted;
            }
        }
    }

    /// <summary>记录一个包并返回所属流快照；TCP 段进入双向重组器，UDP 负载进入数据报列表。</summary>
    public FlowSnapshot Ingest(FlowPacket packet)
    {
        ArgumentNullException.ThrowIfNull(packet);
        var canonical = packet.Key.Canonicalize();
        FlowKey? evicted = null;
        FlowSnapshot snapshot;
        lock (_gate)
        {
            if (!_flows.TryGetValue(canonical, out var entry))
            {
                if (_flows.Count >= Capacity)
                {
                    evicted = EvictOldest();
                }

                entry = new FlowEntry(++_nextId, canonical, packet.Key, packet.Application, packet.Timestamp, _maxBufferedBytes, _keepTail);
                _flows[canonical] = entry;
                _byId[entry.Id] = entry;
            }

            var direction = packet.Key == entry.ReferenceKey ? FlowDirection.Forward : FlowDirection.Reverse;
            entry.Touch(packet, direction);
            snapshot = entry.ToSnapshot();
        }

        if (evicted is { } key)
        {
            _onEvicted?.Invoke(key);
        }

        return snapshot;
    }

    /// <summary>按流 ID 查询快照。</summary>
    public FlowSnapshot? Get(long flowId)
    {
        lock (_gate)
        {
            return _byId.TryGetValue(flowId, out var entry) ? entry.ToSnapshot() : null;
        }
    }

    /// <summary>按流 ID 取流内容（TCP 重组字节与缺口 / UDP 数据报）；不存在返回 <c>false</c>。</summary>
    public bool TryGetStream(long flowId, out FlowStreamSnapshot stream)
    {
        lock (_gate)
        {
            if (_byId.TryGetValue(flowId, out var entry))
            {
                stream = entry.ToStreamSnapshot();
                return true;
            }

            stream = null!;
            return false;
        }
    }

    /// <summary>列出全部流快照（按 ID 升序）。</summary>
    public IReadOnlyList<FlowSnapshot> Snapshot()
    {
        lock (_gate)
        {
            var list = new List<FlowSnapshot>(_flows.Count);
            foreach (var entry in _flows.Values)
            {
                list.Add(entry.ToSnapshot());
            }

            list.Sort(static (left, right) => left.Id.CompareTo(right.Id));
            return list;
        }
    }

    private FlowKey? EvictOldest()
    {
        FlowKey? oldestKey = null;
        var oldestAt = DateTimeOffset.MaxValue;
        foreach (var pair in _flows)
        {
            if (pair.Value.LastAt < oldestAt)
            {
                oldestAt = pair.Value.LastAt;
                oldestKey = pair.Key;
            }
        }

        if (oldestKey is not null && _flows.Remove(oldestKey.Value, out var removed))
        {
            _byId.Remove(removed.Id);
            _evicted++;
            return oldestKey.Value;
        }

        return null;
    }

    private sealed class FlowEntry
    {
        private readonly int _maxBufferedBytes;
        private readonly int _keepTail;
        private readonly List<UdpDatagram> _datagrams = [];
        private long _udpBytes;
        private TcpStreamTracker? _tcp;

        public FlowEntry(long id, FlowKey key, FlowKey referenceKey, ProtocolId application, DateTimeOffset startAt, int maxBufferedBytes, int keepTail)
        {
            Id = id;
            Key = key;
            ReferenceKey = referenceKey;
            Application = application;
            StartAt = startAt;
            LastAt = startAt;
            _maxBufferedBytes = maxBufferedBytes;
            _keepTail = keepTail;
        }

        public long Id { get; }

        public FlowKey Key { get; }

        public FlowKey ReferenceKey { get; }

        public ProtocolId Application { get; private set; }

        public DateTimeOffset StartAt { get; }

        public DateTimeOffset LastAt { get; private set; }

        public long Packets { get; private set; }

        public long BytesForward { get; private set; }

        public long BytesReverse { get; private set; }

        public FlowState State { get; private set; } = FlowState.New;

        public void Touch(FlowPacket packet, FlowDirection direction)
        {
            if (packet.Application != ProtocolId.Unknown)
            {
                Application = packet.Application;
            }

            LastAt = packet.Timestamp;
            Packets++;
            if (direction == FlowDirection.Reverse)
            {
                BytesReverse += packet.Bytes;
            }
            else
            {
                BytesForward += packet.Bytes;
            }

            if (packet.Tcp is { } segment)
            {
                _tcp ??= new TcpStreamTracker(_maxBufferedBytes, _keepTail);
                _ = _tcp.OnSegment(direction, segment);
                State = NextTcpState(State, segment);
            }
            else
            {
                if (!packet.UdpPayload.IsEmpty)
                {
                    AddDatagram(direction, packet.Timestamp, packet.UdpPayload);
                }

                if (State == FlowState.New && Packets > 1)
                {
                    State = FlowState.Established;
                }
            }
        }

        public FlowSnapshot ToSnapshot() =>
            new(Id, Key, State, Application, StartAt, LastAt, Packets, BytesForward, BytesReverse, new FlowMetrics(DurationMs: Math.Max(0, (LastAt - StartAt).TotalMilliseconds)));

        public FlowStreamSnapshot ToStreamSnapshot()
        {
            if (_tcp is null)
            {
                return new FlowStreamSnapshot(
                    ToSnapshot(),
                    ReferenceKey,
                    ReadOnlyMemory<byte>.Empty,
                    ReadOnlyMemory<byte>.Empty,
                    Array.Empty<StreamGap>(),
                    Array.Empty<StreamGap>(),
                    [.. _datagrams]);
            }

            return new FlowStreamSnapshot(
                ToSnapshot(),
                ReferenceKey,
                _tcp.Forward.Contiguous.ToArray(),
                _tcp.Reverse.Contiguous.ToArray(),
                [.. _tcp.Forward.Gaps],
                [.. _tcp.Reverse.Gaps],
                Array.Empty<UdpDatagram>());
        }

        private void AddDatagram(FlowDirection direction, DateTimeOffset timestamp, ReadOnlyMemory<byte> payload)
        {
            if (_datagrams.Count >= MaxUdpDatagramsPerFlow || _udpBytes + payload.Length > MaxUdpBytesPerFlow)
            {
                return;
            }

            _udpBytes += payload.Length;
            _datagrams.Add(new UdpDatagram(_datagrams.Count, direction, timestamp, payload.ToArray()));
        }

        private static FlowState NextTcpState(FlowState current, TcpSegment segment)
        {
            if (segment.IsRst)
            {
                return FlowState.Reset;
            }

            if (segment.IsSyn && !segment.IsAck)
            {
                return current is FlowState.New or FlowState.SynSent ? FlowState.SynSent : current;
            }

            if (segment.IsFin)
            {
                return current is FlowState.FinWait or FlowState.Closing ? FlowState.Closing : FlowState.FinWait;
            }

            if (current == FlowState.SynSent && segment.IsAck)
            {
                return FlowState.Established;
            }

            return current == FlowState.New ? FlowState.Established : current;
        }
    }
}
