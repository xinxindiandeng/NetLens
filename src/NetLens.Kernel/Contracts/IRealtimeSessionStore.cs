namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Models;

/// <summary>WebRTC 会话/流统计持久化（与会话同库；不存密钥；主文档 §3.6.4）。</summary>
public interface IRealtimeSessionStore
{
    /// <summary>插入或更新一个 WebRTC 会话。</summary>
    /// <param name="session">WebRTC 会话。</param>
    /// <param name="ct">取消令牌。</param>
    ValueTask UpsertAsync(WebRtcSession session, CancellationToken ct);

    /// <summary>按 ID 获取 WebRTC 会话。</summary>
    /// <param name="id">WebRTC 会话 ID。</param>
    /// <param name="ct">取消令牌。</param>
    ValueTask<WebRtcSession?> GetAsync(long id, CancellationToken ct);

    /// <summary>按抓包会话查询 WebRTC 会话列表。</summary>
    /// <param name="captureSessionId">抓包会话 ID。</param>
    /// <param name="ct">取消令牌。</param>
    ValueTask<IReadOnlyList<WebRtcSession>> QueryAsync(long captureSessionId, CancellationToken ct);

    /// <summary>保存某 WebRTC 会话的 RTP 流统计。</summary>
    /// <param name="sessionId">WebRTC 会话 ID。</param>
    /// <param name="stats">流统计列表。</param>
    /// <param name="ct">取消令牌。</param>
    ValueTask SaveStreamStatsAsync(long sessionId, IReadOnlyList<RtpStreamStats> stats, CancellationToken ct);
}
