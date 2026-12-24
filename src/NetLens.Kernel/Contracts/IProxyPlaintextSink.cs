namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Models;

/// <summary>
/// 代理明文观测契约（M04 → 宿主/服务）：HTTP 转发与 HTTPS 解密（MITM）后，代理把每个连接的
/// 明文方向字节按到达顺序上报；宿主据此落库（如合成 TCP 帧写入代理会话），不参与转发决策。
/// </summary>
/// <remarks>实现必须快速返回；代理隔离回调异常，回调失败不得阻断转发（与 <see cref="IProxyServer.Error"/> 一致）。</remarks>
public interface IProxyPlaintextSink
{
    /// <summary>连接开始：登记客户端/上游端点与是否经 MITM 解密。</summary>
    /// <param name="connection">连接描述。</param>
    /// <param name="ct">取消令牌。</param>
    ValueTask OnConnectionOpenedAsync(ProxyPlaintextConnection connection, CancellationToken ct);

    /// <summary>某方向的明文数据块（<see cref="PacketDirection.Outbound"/> 为客户端→上游）。</summary>
    /// <param name="connectionId">连接编号（与 <see cref="ProxyPlaintextConnection.ConnectionId"/> 一致）。</param>
    /// <param name="direction">数据方向。</param>
    /// <param name="data">明文字节块（回调返回前有效）。</param>
    /// <param name="ct">取消令牌。</param>
    ValueTask OnPlaintextAsync(long connectionId, PacketDirection direction, ReadOnlyMemory<byte> data, CancellationToken ct);

    /// <summary>连接结束：收尾该连接（刷出剩余字节并补连接关闭）。</summary>
    /// <param name="connectionId">连接编号。</param>
    /// <param name="ct">取消令牌。</param>
    ValueTask OnConnectionClosedAsync(long connectionId, CancellationToken ct);
}
