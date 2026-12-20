namespace NetLens.Modules.Storage;

using System.Runtime.CompilerServices;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>
/// 会话内存存储：append-only、同一会话内序号严格递增、查询按序号升序游标分页。
/// </summary>
/// <remarks>
/// ponytail: MVP 先提供内存实现（无原生依赖，便于单测与离线链路）；升级路径：SqliteSessionStore
/// （Microsoft.Data.Sqlite + SQLitePCLRaw，表 packets 带 UNIQUE(session_id, sequence)，WAL 约束与版本断言）。
/// </remarks>
public sealed class InMemorySessionStore : ISessionStore, IDisposable
{
    private readonly object _gate = new();
    private readonly Dictionary<long, SessionBucket> _sessions = [];
    private readonly Dictionary<long, PacketRecord> _packetsById = [];
    private readonly IClock _clock;
    private long _nextSessionId;
    private long _nextPacketId;
    private bool _disposed;

    /// <summary>构造内存会话存储。</summary>
    public InMemorySessionStore(IClock? clock = null)
    {
        _clock = clock ?? SystemClock.Instance;
    }

    /// <inheritdoc />
    public ValueTask<long> CreateSessionAsync(string name, CaptureMode mode, CaptureSourceKind sourceKind, string? sourceFile, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var id = ++_nextSessionId;
            var info = new SessionInfo(id, name, mode, sourceKind, _clock.UtcNow, null, SessionState.Open, 0, 0, sourceFile);
            _sessions[id] = new SessionBucket(info);
            return ValueTask.FromResult(id);
        }
    }

    /// <inheritdoc />
    public ValueTask CompleteSessionAsync(long sessionId, long packetCount, long byteCount, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var bucket = RequireSession(sessionId);
            bucket.Info = bucket.Info with
            {
                EndedAt = _clock.UtcNow,
                State = SessionState.Closed,
                PacketCount = packetCount,
                ByteCount = byteCount,
            };
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask<SessionInfo?> GetSessionAsync(long sessionId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            return ValueTask.FromResult(_sessions.TryGetValue(sessionId, out var bucket) ? bucket.Info : null);
        }
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<SessionInfo>> ListSessionsAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var list = new List<SessionInfo>(_sessions.Count);
            foreach (var bucket in _sessions.Values)
            {
                list.Add(bucket.Info);
            }

            list.Sort(static (left, right) => left.Id.CompareTo(right.Id));
            return ValueTask.FromResult<IReadOnlyList<SessionInfo>>(list);
        }
    }

    /// <inheritdoc />
    public ValueTask AppendPacketsAsync(long sessionId, IReadOnlyList<PacketRecord> packets, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(packets);
        ct.ThrowIfCancellationRequested();
        if (packets.Count == 0)
        {
            return ValueTask.CompletedTask;
        }

        lock (_gate)
        {
            var bucket = RequireSession(sessionId);
            if (bucket.Info.State != SessionState.Open)
            {
                throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "storage.session.readonly", "会话已关闭，禁止追加包。"));
            }

            var lastSequence = bucket.LastSequence;
            long addedBytes = 0;
            foreach (var packet in packets)
            {
                if (packet.Sequence <= lastSequence)
                {
                    throw new NetLensException(new ErrorInfo(
                        ErrorKind.Validation,
                        "storage.sequence.invalid",
                        $"包序号必须严格递增：收到 {packet.Sequence}，上一条为 {lastSequence}。"));
                }

                lastSequence = packet.Sequence;
                var id = packet.Id > 0 ? packet.Id : ++_nextPacketId;
                if (id > _nextPacketId)
                {
                    _nextPacketId = id;
                }

                if (_packetsById.ContainsKey(id))
                {
                    throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "storage.packet.duplicate", $"包 ID 重复：{id}。"));
                }

                var stored = packet with { Id = id, SessionId = sessionId };
                _packetsById[id] = stored;
                bucket.Packets.Add(stored);
                addedBytes += stored.CapturedLength;
            }

            bucket.LastSequence = lastSequence;
            bucket.Info = bucket.Info with
            {
                PacketCount = bucket.Info.PacketCount + packets.Count,
                ByteCount = bucket.Info.ByteCount + addedBytes,
            };
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask<PacketRecord?> GetPacketAsync(long packetId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            return ValueTask.FromResult(_packetsById.TryGetValue(packetId, out var packet) ? packet : null);
        }
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<PacketRecord> QueryPacketsAsync(PacketQuery query, [EnumeratorCancellation] CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        List<PacketRecord> page;
        lock (_gate)
        {
            if (!_sessions.TryGetValue(query.SessionId, out var bucket))
            {
                throw new NetLensException(new ErrorInfo(ErrorKind.NotFound, "storage.session.not_found", $"会话不存在：{query.SessionId}。"));
            }

            page = new List<PacketRecord>(Math.Min(query.EffectiveLimit, bucket.Packets.Count));
            foreach (var packet in bucket.Packets)
            {
                if (page.Count >= query.EffectiveLimit)
                {
                    break;
                }

                if (query.AfterSequence is { } after && packet.Sequence <= after)
                {
                    continue;
                }

                if (query.AppProtocol is { } protocol && packet.AppProtocol != protocol)
                {
                    continue;
                }

                if (query.Direction is { } direction && packet.Direction != direction)
                {
                    continue;
                }

                if (query.FlowId is { } flowId && packet.FlowId != flowId)
                {
                    continue;
                }

                page.Add(packet);
            }
        }

        foreach (var packet in page)
        {
            ct.ThrowIfCancellationRequested();
            yield return packet;
        }

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <inheritdoc />
    public ValueTask<int> CountPacketsAsync(long sessionId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var bucket = RequireSession(sessionId);
            return ValueTask.FromResult(bucket.Packets.Count);
        }
    }

    /// <inheritdoc />
    public ValueTask FlushAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            foreach (var packet in _packetsById.Values)
            {
                packet.Buffer?.Release();
            }

            _packetsById.Clear();
            _sessions.Clear();
        }
    }

    private SessionBucket RequireSession(long sessionId)
    {
        if (!_sessions.TryGetValue(sessionId, out var bucket))
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.NotFound, "storage.session.not_found", $"会话不存在：{sessionId}。"));
        }

        return bucket;
    }

    private sealed class SessionBucket
    {
        public SessionBucket(SessionInfo info)
        {
            Info = info;
        }

        public SessionInfo Info { get; set; }

        public List<PacketRecord> Packets { get; } = [];

        public long LastSequence { get; set; }
    }
}
