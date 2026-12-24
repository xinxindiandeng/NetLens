namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Models;

/// <summary>
/// 代理 Exchange 观测契约（M04 → 宿主/服务）：代理在转发过程中解析出的应用层事务（如 MITM 解密的 HTTP/2 流）
/// 按完成顺序上报；宿主据此计数、落库或发布事件，不参与转发决策。
/// </summary>
/// <remarks>实现必须快速返回；代理隔离回调异常，回调失败不得阻断转发（与 <see cref="IProxyPlaintextSink"/> 一致）。</remarks>
public interface IProxyExchangeSink
{
    /// <summary>上报一批已完成（或连接关闭时收尾）的代理事务。</summary>
    /// <param name="connectionId">代理连接编号（与 <see cref="ProxyPlaintextConnection.ConnectionId"/> 一致）。</param>
    /// <param name="exchanges">事务列表（<see cref="ExchangeOrigin.Proxy"/>）。</param>
    /// <param name="ct">取消令牌。</param>
    ValueTask OnExchangesAsync(long connectionId, IReadOnlyList<Exchange> exchanges, CancellationToken ct);
}
