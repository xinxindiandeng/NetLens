namespace NetLens.Kernel.Boundary;

using NetLens.Kernel.Models;

/// <summary>
/// Proxy Worker → 宿主 Exchange 落库/事件契约（主文档 §3.7 / §18.7.7）：Worker 侧攒批提交（默认 64 条或 200 ms 触发一批），
/// 宿主按 <see cref="Exchange.Id"/> 幂等落库、计数或发布事件；WebSocket 消息单独成批提交。Worker 不直写 SQLite。
/// </summary>
/// <remarks>
/// 进程内默认绑定：<c>NetLens.Modules.Proxy.ExchangeBatchPump</c> 实现 <see cref="Contracts.IProxyExchangeSink"/>，
/// 把代理旁路逐次上报的事务攒批转交本契约；宿主侧由 <c>ProxySessionRecorder</c> 实现。
/// </remarks>
public interface IExchangeSink
{
    /// <summary>触发立即提交的批大小（默认 64 条）。</summary>
    int BatchSize => 64;

    /// <summary>未满一批时的最长等待（默认 200 ms）。</summary>
    TimeSpan FlushInterval => TimeSpan.FromMilliseconds(200);

    /// <summary>提交一批已完成事务；宿主实现须幂等且快速返回。</summary>
    /// <param name="exchanges">事务批（不超过 <see cref="BatchSize"/>，最后一批可更少）。</param>
    /// <param name="ct">取消令牌。</param>
    ValueTask SubmitAsync(IReadOnlyList<Exchange> exchanges, CancellationToken ct);

    /// <summary>提交某事务的 WebSocket 消息批。</summary>
    /// <param name="exchangeId">所属事务 ID。</param>
    /// <param name="messages">消息批。</param>
    /// <param name="ct">取消令牌。</param>
    ValueTask SubmitWebSocketMessagesAsync(long exchangeId, IReadOnlyList<WebSocketMessage> messages, CancellationToken ct);
}
