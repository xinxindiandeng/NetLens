namespace NetLens.Modules.Flows;

using NetLens.Kernel.Models;

/// <summary>
/// HTTP 会话拼装器：按流收集双向连续字节，解析 HTTP/1.x 请求/响应并按到达顺序配对为 <see cref="Exchange"/>。
/// 客户端方向按首行特征自动判定（请求行 vs <c>HTTP/</c> 状态行）；非 HTTP 流自动忽略。
/// </summary>
public sealed class HttpSessionAssembler
{
    private const int MaxMessagesPerPump = 4096;
    private const int Http2PrefaceLength = 24;

    private readonly HttpAssemblerOptions _options;
    private readonly Http1MessageParser _parser;
    private readonly Http2SessionAssembler _http2;
    private readonly Dictionary<long, HttpFlowState> _flows = [];

    /// <summary>构造拼装器。</summary>
    public HttpSessionAssembler(HttpAssemblerOptions? options = null)
    {
        _options = options ?? new HttpAssemblerOptions();
        _parser = new Http1MessageParser(_options.MaxHeaderBytes, _options.MaxBodyBytes);
        _http2 = new Http2SessionAssembler(_options);
    }

    /// <summary>登记流键（用于确定客户端/服务端端点；应在首次喂数据前调用）。</summary>
    public void BeginFlow(long flowId, FlowKey referenceKey) => GetOrCreate(flowId).ReferenceKey = referenceKey;

    /// <summary>喂入某方向连续字节（由上层 TCP 重组保证连续与有序）。</summary>
    public void OnStreamData(long flowId, FlowDirection direction, ReadOnlyMemory<byte> data, DateTimeOffset timestamp)
    {
        if (data.IsEmpty)
        {
            return;
        }

        var flow = GetOrCreate(flowId);
        if (flow.Ignored)
        {
            return;
        }

        flow.Buffer(direction).Append(data, timestamp);
        var buffer = flow.Buffer(direction);
        if (!flow.Http2 && buffer.Pending.Span.StartsWith("PRI * HTTP/2.0\r\n\r\nSM\r\n\r\n"u8))
        {
            // 连接前言只属于客户端方向；消费前言后按帧解析（MITM 解密流量与 h2c 共用）。
            flow.EnableHttp2(direction);
            buffer.Consume(Http2PrefaceLength);
        }

        Pump(flow, direction, endOfStream: false);
    }

    /// <summary>结束流：按流结束语义收尾未完成报文，返回该流全部会话（已完成 + 无响应/不完整）并移除状态。</summary>
    public IReadOnlyList<Exchange> FlushIncomplete(long flowId)
    {
        if (!_flows.Remove(flowId, out var flow))
        {
            return Array.Empty<Exchange>();
        }

        if (flow.Ignored)
        {
            return Array.Empty<Exchange>();
        }

        Pump(flow, FlowDirection.Forward, endOfStream: true);
        Pump(flow, FlowDirection.Reverse, endOfStream: true);
        if (flow.Http2)
        {
            flow.Exchanges.AddRange(_http2.Flush(flowId, DateTimeOffset.UtcNow));
        }

        flow.FlushStreamModes(DateTimeOffset.UtcNow);
        flow.FlushPendingAsIncomplete();
        return flow.Exchanges;
    }

    private HttpFlowState GetOrCreate(long flowId)
    {
        if (!_flows.TryGetValue(flowId, out var flow))
        {
            flow = new HttpFlowState(flowId);
            _flows[flowId] = flow;
        }

        return flow;
    }

    private void Pump(HttpFlowState flow, FlowDirection direction, bool endOfStream)
    {
        var buffer = flow.Buffer(direction);
        for (var guard = 0; guard < MaxMessagesPerPump; guard++)
        {
            if (flow.Ignored || buffer.Pending.IsEmpty)
            {
                return;
            }

            if (!TryEnsureRole(flow, direction, endOfStream))
            {
                return;
            }

            // 101 升级后按 WS 帧解析；text/event-stream 响应后按 SSE 事件解析；连接前言之后按 HTTP/2 帧解析。
            if (flow.Http2)
            {
                PumpHttp2(flow, direction);
                return;
            }

            if (flow.WebSocket)
            {
                PumpWebSocket(flow, direction);
                return;
            }

            if (flow.Sse)
            {
                PumpSse(flow, direction);
                return;
            }

            if (!flow.IsClient(direction) && TrySwitchStreamMode(flow, buffer))
            {
                continue;
            }

            var suppressBody = !flow.IsClient(direction) && flow.PendingMethodIsHead();
            var result = _parser.Parse(buffer.Pending, endOfStream, suppressBody);
            if (result.Status == Http1ParseStatus.Incomplete)
            {
                return;
            }

            if (result.Status == Http1ParseStatus.Error)
            {
                flow.Error ??= result.Error;
                buffer.Clear();
                return;
            }

            var message = result.Message!;
            var startedAt = buffer.MessageStartedAt;
            var completedAt = buffer.LastAt;
            buffer.Consume(message.ConsumedBytes);
            HandleMessage(flow, message, startedAt, completedAt);
        }
    }

    private void HandleMessage(HttpFlowState flow, Http1Message message, DateTimeOffset startedAt, DateTimeOffset completedAt)
    {
        if (message.Kind == Http1MessageKind.Response)
        {
            flow.AddResponse(BuildResponse(message, startedAt), startedAt, completedAt);
            return;
        }

        if (!_options.PairByPipelining && flow.PendingRequests.Count > 0)
        {
            flow.FlushPendingAsIncomplete();
        }

        flow.AddRequest(BuildRequest(message, startedAt, DefaultScheme(flow.ReferenceKey)), completedAt);
        flow.PendingUpgrade = message.Headers.Get("Upgrade")?.Contains("websocket", StringComparison.OrdinalIgnoreCase) == true;
    }

    /// <summary>
    /// 源站形式的请求行（<c>GET / HTTP/1.1</c>）本身不带协议：按流端点端口推断默认协议
    /// （任一端为 443 视为 HTTPS——MITM 解密的明文流量即走此形态），其余按 HTTP。
    /// </summary>
    private static string DefaultScheme(FlowKey? key) =>
        key is { } flow && (flow.SrcPort == 443 || flow.DstPort == 443) ? "https" : "http";

    /// <summary>把单个方向的待处理字节交给 HTTP/2 帧聚合器，完整流级会话直接登记。</summary>
    private void PumpHttp2(HttpFlowState flow, FlowDirection direction)
    {
        var buffer = flow.Buffer(direction);
        var pending = buffer.Pending;
        if (pending.IsEmpty || flow.Http2ClientDirection is not { } clientDirection)
        {
            return;
        }

        var timestamp = buffer.LastAt;
        buffer.Consume(pending.Length);
        foreach (var exchange in _http2.Append(flow.FlowId, clientDirection, flow.ReferenceKey, direction, pending, timestamp))
        {
            flow.Exchanges.Add(exchange);
        }

        flow.Error ??= _http2.Error;
    }

    /// <summary>把单个方向的待处理字节交给 WS 帧聚合器，完整消息直接登记为会话记录。</summary>
    private static void PumpWebSocket(HttpFlowState flow, FlowDirection direction)
    {
        var buffer = flow.Buffer(direction);
        var assembler = flow.WebSocketAssembler(direction);
        var pending = buffer.Pending;
        if (assembler is null || pending.IsEmpty)
        {
            return;
        }

        var timestamp = buffer.LastAt;
        buffer.Consume(pending.Length);
        foreach (var message in assembler.Append(pending, timestamp))
        {
            flow.AddWebSocketMessage(message, flow.IsClient(direction));
        }

        flow.Error ??= assembler.Error;
    }

    /// <summary>把响应方向的待处理字节交给 SSE 事件聚合器（请求方向字节在切到 SSE 后不再参与解析）。</summary>
    private static void PumpSse(HttpFlowState flow, FlowDirection direction)
    {
        var buffer = flow.Buffer(direction);
        var pending = buffer.Pending;
        if (pending.IsEmpty)
        {
            return;
        }

        var timestamp = buffer.LastAt;
        buffer.Consume(pending.Length);
        if (flow.IsClient(direction))
        {
            return;
        }

        if (flow.SseAssembler() is not { } assembler)
        {
            return;
        }

        foreach (var evt in assembler.Append(pending, timestamp))
        {
            flow.AddSseEvent(evt, timestamp);
        }

        flow.Error ??= assembler.Error;
    }

    /// <summary>看响应头决定是否切换到 WS（101）或 SSE（text/event-stream），命中时消费头部并登记握手会话。</summary>
    private static bool TrySwitchStreamMode(HttpFlowState flow, HttpDirectionBuffer buffer)
    {
        var pending = buffer.Pending.Span;
        if (pending.Length < 5 || !pending.StartsWith("HTTP/"u8))
        {
            return false;
        }

        var end = pending.IndexOf("\r\n\r\n"u8);
        if (end < 0)
        {
            return false;
        }

        var lines = System.Text.Encoding.Latin1.GetString(pending[..end]).Split("\r\n");
        var parts = lines[0].Split(' ', 3);
        if (parts.Length < 2 || !int.TryParse(parts[1], out var status))
        {
            return false;
        }

        var headers = new HttpHeaders();
        for (var i = 1; i < lines.Length; i++)
        {
            var colon = lines[i].IndexOf(':');
            if (colon > 0)
            {
                headers.Set(lines[i][..colon].Trim(), lines[i][(colon + 1)..].Trim());
            }
        }

        var upgrade = headers.Get("Upgrade")?.Contains("websocket", StringComparison.OrdinalIgnoreCase) == true;
        var isWebSocket = status == 101 && (flow.PendingUpgrade || upgrade);
        var isSse = headers.Get("Content-Type")?.Contains("text/event-stream", StringComparison.OrdinalIgnoreCase) == true;
        if (!isWebSocket && !isSse)
        {
            return false;
        }

        var at = buffer.LastAt;
        var reason = parts.Length > 2 ? parts[2] : string.Empty;
        flow.AddResponse(new HttpResponseData(status, reason, "1.1", headers, BodyPayload.Empty, at, IsComplete: true), at, at);
        buffer.Consume(end + 4);
        flow.PendingUpgrade = false;
        if (isWebSocket)
        {
            flow.EnableWebSocket(WebSocketDeflateOptions.FromResponse(headers));
        }
        else
        {
            flow.EnableSse();
        }

        return true;
    }

    private static bool TryEnsureRole(HttpFlowState flow, FlowDirection direction, bool endOfStream)
    {
        if (flow.ForwardIsClient is not null)
        {
            return true;
        }

        var bytes = flow.Buffer(direction).Pending.Span;
        if (bytes.Length >= 5 && bytes.StartsWith("HTTP/"u8))
        {
            flow.ForwardIsClient = direction == FlowDirection.Reverse;
            return true;
        }

        if (bytes.Length >= 5 && LooksLikeRequestLine(bytes))
        {
            flow.ForwardIsClient = direction == FlowDirection.Forward;
            return true;
        }

        if (bytes.Length >= 8 || endOfStream)
        {
            flow.Ignored = true;
        }

        return false;
    }

    private static bool LooksLikeRequestLine(ReadOnlySpan<byte> bytes)
    {
        var limit = Math.Min(bytes.Length, 16);
        var space = -1;
        for (var i = 0; i < limit; i++)
        {
            if (bytes[i] == (byte)' ')
            {
                space = i;
                break;
            }

            if (bytes[i] < (byte)'A' || bytes[i] > (byte)'Z')
            {
                return false;
            }
        }

        return space > 0 && bytes.Length > space + 1;
    }

    private static HttpRequestData BuildRequest(Http1Message message, DateTimeOffset timestamp, string defaultScheme)
    {
        var target = message.Target;
        string scheme;
        string host;
        string path;
        string query;
        if (Uri.TryCreate(target, UriKind.Absolute, out var absolute)
            && (absolute.Scheme == Uri.UriSchemeHttp || absolute.Scheme == Uri.UriSchemeHttps))
        {
            scheme = absolute.Scheme;
            host = absolute.Authority;
            path = string.IsNullOrEmpty(absolute.AbsolutePath) ? "/" : absolute.AbsolutePath;
            query = absolute.Query.TrimStart('?');
        }
        else
        {
            scheme = defaultScheme;
            host = message.Headers.Get("Host") ?? string.Empty;
            var question = target.IndexOf('?');
            path = question >= 0 ? target[..question] : target;
            query = question >= 0 ? target[(question + 1)..] : string.Empty;
            if (string.IsNullOrEmpty(path))
            {
                path = "/";
            }
        }

        return new HttpRequestData(message.Method, scheme, host, path, query, message.Version, message.Headers, BuildBody(message), timestamp);
    }

    private static HttpResponseData BuildResponse(Http1Message message, DateTimeOffset timestamp) =>
        new(message.StatusCode, message.ReasonPhrase, message.Version, message.Headers, BuildBody(message), timestamp, message.IsBodyComplete && !message.IsBodyTruncated);

    private static BodyPayload BuildBody(Http1Message message)
    {
        if (message.Body.Length == 0 && message.Headers.Count == 0)
        {
            return BodyPayload.Empty;
        }

        var contentType = message.Headers.Get("Content-Type");
        var mediaType = contentType;
        string? charset = null;
        if (!string.IsNullOrEmpty(contentType))
        {
            var parts = contentType.Split(';');
            mediaType = parts[0].Trim();
            for (var i = 1; i < parts.Length; i++)
            {
                var parameter = parts[i].Trim();
                if (parameter.StartsWith("charset=", StringComparison.OrdinalIgnoreCase))
                {
                    charset = parameter["charset=".Length..].Trim().Trim('"');
                }
            }
        }

        return new BodyPayload(message.Body, mediaType, charset, message.Headers.Get("Content-Encoding"), BodySource.Captured, message.IsBodyTruncated);
    }
}
