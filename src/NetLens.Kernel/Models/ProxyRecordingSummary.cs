namespace NetLens.Kernel.Models;

/// <summary>代理明文记录摘要（代理会话落库结果，只读投影）。</summary>
/// <param name="SessionId">代理会话 ID（未开启记录为 0）。</param>
/// <param name="Connections">观测到的连接数（HTTP 转发 + HTTPS 解密）。</param>
/// <param name="DecryptedConnections">经 MITM 解密的连接数。</param>
/// <param name="Packets">落库的合成帧数（握手 + 明文分段 + 关闭）。</param>
/// <param name="Bytes">落库字节数。</param>
/// <param name="Exchanges">从代理会话重组出的 HTTP 事务数（含 HTTP/1.1 与 HTTP/2）。</param>
/// <param name="Http2Connections">经 ALPN 协商为 HTTP/2 的 MITM 连接数。</param>
/// <param name="Http2Exchanges">MITM 内实时解析出的 HTTP/2 事务数（含连接收尾时未完成流）。</param>
/// <param name="WebSocketMessages">经 <c>IExchangeSink.SubmitWebSocketMessagesAsync</c> 提交的 WebSocket 消息数。</param>
public sealed record ProxyRecordingSummary(
    long SessionId,
    int Connections,
    int DecryptedConnections,
    long Packets,
    long Bytes,
    long Exchanges,
    int Http2Connections = 0,
    long Http2Exchanges = 0,
    long WebSocketMessages = 0);
