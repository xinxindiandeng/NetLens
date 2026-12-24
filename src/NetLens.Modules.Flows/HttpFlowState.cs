namespace NetLens.Modules.Flows;

using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>单条 HTTP 流的拼装状态（仅由 <see cref="HttpSessionAssembler"/> 访问）。</summary>
internal sealed class HttpFlowState
{
    private readonly HttpDirectionBuffer _forward = new();
    private readonly HttpDirectionBuffer _reverse = new();
    private WebSocketMessageAssembler? _wsForward;
    private WebSocketMessageAssembler? _wsReverse;
    private SseEventAssembler? _sseReverse;

    /// <summary>构造流状态。</summary>
    public HttpFlowState(long flowId) => FlowId = flowId;

    /// <summary>流 ID。</summary>
    public long FlowId { get; }

    /// <summary>流首包键（用于确定客户端/服务端端点）。</summary>
    public FlowKey? ReferenceKey { get; set; }

    /// <summary>正向（流首包方向）是否为客户端方向；未知为 <c>null</c>。</summary>
    public bool? ForwardIsClient { get; set; }

    /// <summary>已判定为非 HTTP 流。</summary>
    public bool Ignored { get; set; }

    /// <summary>已切换到 WebSocket 帧解析（101 升级后不再按 HTTP 报文解析）。</summary>
    public bool WebSocket { get; private set; }

    /// <summary>已切换到 SSE 事件解析（<c>text/event-stream</c> 响应头之后）。</summary>
    public bool Sse { get; private set; }

    /// <summary>已切换到 HTTP/2 帧解析（检测到连接前言之后）。</summary>
    public bool Http2 { get; private set; }

    /// <summary>HTTP/2 客户端方向（发送连接前言的一侧）。</summary>
    public FlowDirection? Http2ClientDirection { get; private set; }

    /// <summary>最近一次请求是否为 WebSocket 升级请求（等待 101 响应）。</summary>
    public bool PendingUpgrade { get; set; }

    /// <summary>最近一次解析错误。</summary>
    public string? Error { get; set; }

    /// <summary>已解析但尚未配对的请求。</summary>
    public List<PendingRequest> PendingRequests { get; } = [];

    /// <summary>已完成/收尾的会话。</summary>
    public List<Exchange> Exchanges { get; } = [];

    /// <summary>切换到 WebSocket 模式（101 升级后调用），为两个方向各建一个帧聚合器。</summary>
    /// <param name="deflate">permessage-deflate 协商结果（未协商压缩为 <c>null</c>）。</param>
    public void EnableWebSocket(WebSocketDeflateOptions? deflate = null)
    {
        WebSocket = true;
        _wsForward ??= new WebSocketMessageAssembler();
        _wsReverse ??= new WebSocketMessageAssembler();
        if (deflate is null)
        {
            return;
        }

        // 上下文接管按方向区分：客户端方向看 client_no_context_takeover，服务端方向看 server_no_context_takeover。
        var forwardIsClient = ForwardIsClient ?? true;
        _wsForward.EnablePerMessageDeflate(forwardIsClient ? deflate.ClientContextTakeover : deflate.ServerContextTakeover);
        _wsReverse.EnablePerMessageDeflate(forwardIsClient ? deflate.ServerContextTakeover : deflate.ClientContextTakeover);
    }

    /// <summary>切换到 SSE 模式（<c>text/event-stream</c> 响应头之后调用）。</summary>
    public void EnableSse()
    {
        Sse = true;
        _sseReverse ??= new SseEventAssembler();
    }

    /// <summary>切换到 HTTP/2 模式（检测到连接前言后调用）。</summary>
    /// <param name="clientDirection">发送连接前言的方向（即客户端方向）。</param>
    public void EnableHttp2(FlowDirection clientDirection)
    {
        Http2 = true;
        Http2ClientDirection = clientDirection;
        ForwardIsClient = clientDirection == FlowDirection.Forward;
    }

    /// <summary>取指定方向的 WebSocket 帧聚合器（未启用为 <c>null</c>）。</summary>
    public WebSocketMessageAssembler? WebSocketAssembler(FlowDirection direction) =>
        direction == FlowDirection.Reverse ? _wsReverse : _wsForward;

    /// <summary>取响应方向的 SSE 事件聚合器（未启用为 <c>null</c>）。</summary>
    public SseEventAssembler? SseAssembler() => _sseReverse;

    /// <summary>登记一条 WebSocket 消息：每个完整消息一条会话记录（协议 <c>websocket</c>）。</summary>
    public void AddWebSocketMessage(WebSocketMessage message, bool fromClient)
    {
        var headers = new HttpHeaders();
        headers.Set("Sec-WebSocket-Opcode", message.OpCode.ToString());
        headers.Set("Sec-WebSocket-Frames", message.Frames.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (message.Compressed)
        {
            headers.Set("Sec-WebSocket-Compressed", "true");
        }

        if (message.CloseStatusCode is { } closeCode)
        {
            headers.Set("Sec-WebSocket-Close-Code", closeCode.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        if (message.CloseReason is { Length: > 0 } closeReason)
        {
            headers.Set("Sec-WebSocket-Close-Reason", closeReason);
        }

        if (message.DecompressError is { } decompressError)
        {
            headers.Set("Sec-WebSocket-Decompress-Error", decompressError);
        }

        if (message.InvalidUtf8)
        {
            headers.Set("Sec-WebSocket-Invalid-Utf8", "true");
        }

        var isText = message.OpCode == WebSocketOpCode.Text && message.DecompressError is null;
        var body = new BodyPayload(
            message.Payload,
            isText ? "text/plain" : "application/octet-stream",
            isText ? "utf-8" : null);
        Exchanges.Add(new Exchange
        {
            FlowId = FlowId,
            Protocol = "websocket",
            Request = new HttpRequestData(
                fromClient ? "WS" : "WS-IN",
                "ws",
                ServerHost(),
                "/",
                string.Empty,
                "1.1",
                headers,
                body,
                message.StartedAt),
            Timing = new ExchangeTiming(message.StartedAt, Total: NonNegative(message.CompletedAt - message.StartedAt)),
            Connection = BuildConnection(),
            Tags = fromClient ? ["outbound"] : ["inbound"],
        });
    }

    /// <summary>登记一条 SSE 事件：每个完整事件一条会话记录（协议 <c>sse</c>）。</summary>
    public void AddSseEvent(SseEvent evt, DateTimeOffset firstByteAt)
    {
        var headers = new HttpHeaders();
        headers.Set("Content-Type", "text/event-stream");
        if (evt.EventName is { Length: > 0 })
        {
            headers.Set("Event-Name", evt.EventName);
        }

        if (evt.Id is { Length: > 0 })
        {
            headers.Set("Last-Event-ID", evt.Id);
        }

        if (evt.RetryMilliseconds is { } retry)
        {
            headers.Set("Retry", retry.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        Exchanges.Add(new Exchange
        {
            FlowId = FlowId,
            Protocol = "sse",
            Request = new HttpRequestData(
                "EVENT",
                "http",
                ServerHost(),
                "/event",
                string.Empty,
                "1.1",
                headers,
                new BodyPayload(System.Text.Encoding.UTF8.GetBytes(evt.Data), "text/event-stream", "utf-8"),
                evt.Timestamp),
            Timing = new ExchangeTiming(firstByteAt, Total: NonNegative(evt.Timestamp - firstByteAt)),
            Connection = BuildConnection(),
            Tags = ["inbound"],
        });
    }

    /// <summary>流结束时收尾 WS/SSE 的残留状态（未以空行结束的 SSE 事件等）。</summary>
    public void FlushStreamModes(DateTimeOffset timestamp)
    {
        if (_sseReverse is { } sse)
        {
            foreach (var evt in sse.Flush(timestamp))
            {
                AddSseEvent(evt, timestamp);
            }

            Error ??= sse.Error;
        }

        Error ??= _wsForward?.Error;
        Error ??= _wsReverse?.Error;
    }

    private string ServerHost() => BuildConnection() is { } connection ? connection.Server.ToString() : string.Empty;

    /// <summary>取指定方向的字节缓冲。</summary>
    public HttpDirectionBuffer Buffer(FlowDirection direction) =>
        direction == FlowDirection.Reverse ? _reverse : _forward;

    /// <summary>指定方向是否为客户端方向。</summary>
    public bool IsClient(FlowDirection direction) =>
        ForwardIsClient == (direction != FlowDirection.Reverse);

    /// <summary>队首待配对请求是否为 HEAD（用于抑制响应体解析）。</summary>
    public bool PendingMethodIsHead() =>
        PendingRequests.Count > 0 && string.Equals(PendingRequests[0].Request.Method, "HEAD", StringComparison.OrdinalIgnoreCase);

    /// <summary>构造连接信息；未知流键返回 <c>null</c>。</summary>
    public ConnectionInfo? BuildConnection()
    {
        if (ReferenceKey is not { } key)
        {
            return null;
        }

        var forwardIsClient = ForwardIsClient ?? true;
        var client = forwardIsClient ? new Endpoint(key.Src, key.SrcPort) : new Endpoint(key.Dst, key.DstPort);
        var server = forwardIsClient ? new Endpoint(key.Dst, key.DstPort) : new Endpoint(key.Src, key.SrcPort);
        return new ConnectionInfo(client, server);
    }

    /// <summary>登记一个已解析请求。</summary>
    public void AddRequest(HttpRequestData request, DateTimeOffset completedAt) =>
        PendingRequests.Add(new PendingRequest(request, completedAt));

    /// <summary>登记一个已解析响应并与队首请求配对；无待配对请求时忽略。</summary>
    public void AddResponse(HttpResponseData response, DateTimeOffset firstByteAt, DateTimeOffset completedAt)
    {
        if (PendingRequests.Count == 0)
        {
            return;
        }

        var pending = PendingRequests[0];
        PendingRequests.RemoveAt(0);
        var request = pending.Request;
        var timing = new ExchangeTiming(
            request.Timestamp,
            RequestSent: NonNegative(pending.CompletedAt - request.Timestamp),
            TimeToFirstByte: NonNegative(firstByteAt - request.Timestamp),
            ContentDownload: NonNegative(completedAt - firstByteAt),
            Total: NonNegative(completedAt - request.Timestamp));
        Exchanges.Add(new Exchange
        {
            FlowId = FlowId,
            Protocol = "http/1.1",
            Origin = ExchangeOrigin.RawReassembled,
            Request = request,
            Response = response,
            Timing = timing,
            Connection = BuildConnection(),
            Error = response.IsComplete ? null : "response-incomplete",
        });
    }

    /// <summary>把全部待配对请求收尾为“无响应”会话。</summary>
    public void FlushPendingAsIncomplete()
    {
        foreach (var pending in PendingRequests)
        {
            var request = pending.Request;
            var end = pending.CompletedAt > request.Timestamp ? pending.CompletedAt : request.Timestamp;
            Exchanges.Add(new Exchange
            {
                FlowId = FlowId,
                Protocol = "http/1.1",
                Origin = ExchangeOrigin.RawReassembled,
                Request = request,
                Timing = new ExchangeTiming(request.Timestamp, RequestSent: end - request.Timestamp, Total: end - request.Timestamp),
                Connection = BuildConnection(),
                Error = "no-response",
            });
        }

        PendingRequests.Clear();
    }

    private static TimeSpan NonNegative(TimeSpan value) => value < TimeSpan.Zero ? TimeSpan.Zero : value;

    /// <summary>待配对请求及其完成时间。</summary>
    public sealed record PendingRequest(HttpRequestData Request, DateTimeOffset CompletedAt);
}
