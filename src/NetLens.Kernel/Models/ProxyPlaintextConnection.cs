namespace NetLens.Kernel.Models;

/// <summary>代理明文观测的连接描述（只含端点与解密标记，不含载荷）。</summary>
/// <param name="ConnectionId">代理服务器内连接编号（进程内单调递增）。</param>
/// <param name="Host">上游主机（CONNECT 目标或 HTTP 转发目标）。</param>
/// <param name="Port">上游端口。</param>
/// <param name="Decrypted">是否经 HTTPS 解密（MITM）得到明文；<c>false</c> 表示明文 HTTP 转发。</param>
/// <param name="OpenedAt">连接开始时间（UTC）。</param>
/// <param name="Http2">是否经 ALPN 协商为 HTTP/2（MITM 解密连接，明文为 HTTP/2 帧流）。</param>
public sealed record ProxyPlaintextConnection(
    long ConnectionId,
    string Host,
    int Port,
    bool Decrypted,
    DateTimeOffset OpenedAt,
    bool Http2 = false);
