namespace NetLens.Modules.Flows;

using NetLens.Kernel.Models;

/// <summary>
/// HTTP 会话拼装器：按流收集双向连续字节，解析 HTTP/1.x 请求/响应并按到达顺序配对为 <see cref="Exchange"/>。
/// 客户端方向按首行特征自动判定（请求行 vs <c>HTTP/</c> 状态行）；非 HTTP 流自动忽略。
/// </summary>
public sealed class HttpSessionAssembler
{
    private const int MaxMessagesPerPump = 4096;

    private readonly HttpAssemblerOptions _options;
    private readonly Http1MessageParser _parser;
    private readonly Dictionary<long, HttpFlowState> _flows = [];

    /// <summary>构造拼装器。</summary>
    public HttpSessionAssembler(HttpAssemblerOptions? options = null)
    {
        _options = options ?? new HttpAssemblerOptions();
        _parser = new Http1MessageParser(_options.MaxHeaderBytes, _options.MaxBodyBytes);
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

        flow.AddRequest(BuildRequest(message, startedAt), completedAt);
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

    private static HttpRequestData BuildRequest(Http1Message message, DateTimeOffset timestamp)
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
            scheme = "http";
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
