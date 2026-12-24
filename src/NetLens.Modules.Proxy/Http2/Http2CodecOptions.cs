namespace NetLens.Modules.Proxy;

/// <summary>HTTP/2 编解码参数（主文档 §4.4 <c>Http2ClientCodec</c>）。</summary>
/// <param name="MaxConcurrentStreams">单连接最大并发流数（超出的新流被忽略并记录错误）。</param>
/// <param name="InitialWindowSize">对端初始流控窗口（观测用，仅校验取值合法性）。</param>
/// <param name="MaxHeaderListSize">单个头部列表解码后的最大字节数（RFC 7540 §10.5.1：name+value+32）。</param>
/// <param name="MaxFrameBytes">单帧载荷硬上限（防止非法长度字段撑爆缓冲）。</param>
/// <param name="MaxBodyBytes">单流消息体上限（超出截断并标记 <c>IsTruncated</c>）。</param>
public sealed record Http2CodecOptions(
    int MaxConcurrentStreams = 256,
    int InitialWindowSize = 1024 * 1024,
    int MaxHeaderListSize = 64 * 1024,
    int MaxFrameBytes = 16 * 1024 * 1024,
    int MaxBodyBytes = 64 * 1024 * 1024);
