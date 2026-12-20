namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Models;

/// <summary>会话存储契约（append-only；查询按 Sequence 升序，游标分页）。</summary>
public interface ISessionStore
{
    /// <summary>创建会话并返回会话 ID。</summary>
    ValueTask<long> CreateSessionAsync(string name, CaptureMode mode, CaptureSourceKind sourceKind, string? sourceFile, CancellationToken ct);

    /// <summary>会话结束：写入统计并置为只读。</summary>
    ValueTask CompleteSessionAsync(long sessionId, long packetCount, long byteCount, CancellationToken ct);

    /// <summary>获取会话元数据。</summary>
    ValueTask<SessionInfo?> GetSessionAsync(long sessionId, CancellationToken ct);

    /// <summary>列出全部会话（按创建顺序）。</summary>
    ValueTask<IReadOnlyList<SessionInfo>> ListSessionsAsync(CancellationToken ct);

    /// <summary>
    /// 批量追加包（同一批内序号必须严格递增；重复序号拒绝）。
    /// 成功返回后存储接管 <see cref="PacketRecord.Buffer"/> 的所有权（内存实现保留至 Dispose，落盘实现写入后立即释放）；失败时缓冲仍归调用方。
    /// </summary>
    ValueTask AppendPacketsAsync(long sessionId, IReadOnlyList<PacketRecord> packets, CancellationToken ct);

    /// <summary>按包 ID 取包。</summary>
    ValueTask<PacketRecord?> GetPacketAsync(long packetId, CancellationToken ct);

    /// <summary>按序号游标分页查询（Sequence 升序）。</summary>
    IAsyncEnumerable<PacketRecord> QueryPacketsAsync(PacketQuery query, CancellationToken ct);

    /// <summary>统计会话包数。</summary>
    ValueTask<int> CountPacketsAsync(long sessionId, CancellationToken ct);

    /// <summary>落盘/刷新。</summary>
    ValueTask FlushAsync(CancellationToken ct);
}
