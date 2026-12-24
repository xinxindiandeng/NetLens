namespace NetLens.Kernel.Models;

/// <summary>应用层一次请求/响应会话（HTTP/1.1 起，后续扩展 HTTP/2、WS、SSE）。</summary>
public sealed class Exchange
{
    /// <summary>会话内会话 ID（由查询服务按确定性顺序分配）。</summary>
    public long Id { get; set; }

    /// <summary>所属流 ID。</summary>
    public long FlowId { get; init; }

    /// <summary>HTTP/2 流 ID（HTTP/1.1 为 <c>null</c>）。</summary>
    public int? StreamId { get; init; }

    /// <summary>协议标识（如 <c>http/1.1</c>）。</summary>
    public string Protocol { get; init; } = "http/1.1";

    /// <summary>会话来源（原始包重组得到；代理会话由读取器标注为 <see cref="ExchangeOrigin.Proxy"/>）。</summary>
    public ExchangeOrigin Origin { get; set; } = ExchangeOrigin.RawReassembled;

    /// <summary>请求。</summary>
    public required HttpRequestData Request { get; init; }

    /// <summary>响应（未捕获到响应时为 <c>null</c>）。</summary>
    public HttpResponseData? Response { get; set; }

    /// <summary>时序。</summary>
    public ExchangeTiming Timing { get; init; } = new(DateTimeOffset.UnixEpoch);

    /// <summary>连接信息。</summary>
    public ConnectionInfo? Connection { get; init; }

    /// <summary>分类结果（可选）。</summary>
    public ClassificationResult? Classification { get; set; }

    /// <summary>是否已加书签。</summary>
    public bool IsBookmarked { get; set; }

    /// <summary>是否被断点暂停。</summary>
    public bool IsPaused { get; set; }

    /// <summary>是否为 CONNECT 隧道。</summary>
    public bool IsTunnel { get; init; }

    /// <summary>标签。</summary>
    public IReadOnlyList<string> Tags { get; init; } = Array.Empty<string>();

    /// <summary>备注。</summary>
    public string? Note { get; init; }

    /// <summary>错误/不完整说明（如无响应、解析失败）。</summary>
    public string? Error { get; set; }

    /// <summary>设备标识（远程抓包时填写）。</summary>
    public string? DeviceId { get; init; }
}
