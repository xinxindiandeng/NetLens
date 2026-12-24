namespace NetLens.Kernel.Models;

/// <summary>WebSocket 帧操作码（RFC 6455 §5.2）。</summary>
public enum WebSocketOpCode : byte
{
    /// <summary>续帧（分片后续）。</summary>
    Continuation = 0x0,

    /// <summary>文本帧。</summary>
    Text = 0x1,

    /// <summary>二进制帧。</summary>
    Binary = 0x2,

    /// <summary>关闭帧。</summary>
    Close = 0x8,

    /// <summary>心跳请求。</summary>
    Ping = 0x9,

    /// <summary>心跳应答。</summary>
    Pong = 0xA,
}

/// <summary>一个已聚合的 WebSocket 消息（分片已合并、客户端掩码已还原、压缩载荷已按协商解压）。</summary>
/// <param name="OpCode">消息类型（控制帧为 Close/Ping/Pong）。</param>
/// <param name="Payload">载荷（文本为 UTF-8 原始字节；解压失败时为原始压缩字节）。</param>
/// <param name="Frames">组成该消息的帧数（控制帧恒为 1）。</param>
/// <param name="StartedAt">首帧到达时间。</param>
/// <param name="CompletedAt">末帧（FIN）到达时间。</param>
/// <param name="Compressed">该消息曾在线上压缩（RSV1=1）。</param>
/// <param name="DecompressError">解压失败原因（此时 <paramref name="Payload"/> 保留原始压缩字节）。</param>
/// <param name="CloseStatusCode">关闭帧状态码（无载荷或不足 2 字节为 <c>null</c>）。</param>
/// <param name="CloseReason">关闭帧原因文本。</param>
/// <param name="InvalidUtf8">文本消息载荷不是合法 UTF-8。</param>
public sealed record WebSocketMessage(
    WebSocketOpCode OpCode,
    byte[] Payload,
    int Frames,
    DateTimeOffset StartedAt,
    DateTimeOffset CompletedAt,
    bool Compressed = false,
    string? DecompressError = null,
    int? CloseStatusCode = null,
    string? CloseReason = null,
    bool InvalidUtf8 = false)
{
    /// <summary>是否为控制帧消息。</summary>
    public bool IsControl => OpCode >= WebSocketOpCode.Close;
}
