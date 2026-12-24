namespace NetLens.Modules.Proxy;

using NetLens.Kernel.Http2;

/// <summary>HTTP/2 解析的单个方向状态：字节缓冲、HPACK 解码器（动态表按方向独立）与头部块续帧状态。</summary>
internal sealed class Http2DirectionState
{
    /// <summary>待解析字节缓冲。</summary>
    public Http2ByteBuffer Buffer { get; } = new();

    /// <summary>本方向头部块解码器（请求方向为客户端编码表，响应方向为服务端编码表）。</summary>
    public HpackDecoder Decoder { get; } = new();

    /// <summary>正在累积的头部块（HEADERS/PUSH_PROMISE 起始，CONTINUATION 续接；无则为 <c>null</c>）。</summary>
    public MemoryStream? HeaderBlock { get; set; }

    /// <summary>正在累积的头部块所属流 ID。</summary>
    public int HeaderStreamId { get; set; }

    /// <summary>起始帧带 END_STREAM 标志。</summary>
    public bool HeaderEndStream { get; set; }

    /// <summary>起始帧到达时间。</summary>
    public DateTimeOffset? HeaderAt { get; set; }

    /// <summary>头部块仅用于推进 HPACK 动态表（并发超限流或 PUSH_PROMISE），解码结果丢弃。</summary>
    public bool DiscardHeader { get; set; }

    /// <summary>对端声明的最大帧载荷（SETTINGS_MAX_FRAME_SIZE，默认 16384）。</summary>
    public int PeerMaxFrameSize { get; set; } = 16384;
}
