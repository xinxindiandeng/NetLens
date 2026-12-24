namespace NetLens.Modules.Flows;

using System.Globalization;
using NetLens.Kernel.Http2;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>
/// HTTP/2 会话拼装（MITM 解密后的 h2 或明文 h2c）：按方向切帧，HEADERS/CONTINUATION 走 HPACK 解码，
/// 按流 ID 聚合请求与响应为 <see cref="Exchange"/>（协议 <c>http/2</c>）。
/// </summary>
/// <remarks>
/// ponytail: 只做「读侧观测」——不重分帧、不改包、不做流控/优先级；SETTINGS/PING/WINDOW_UPDATE/GOAWAY 忽略。
/// 动态表按方向独立维护；HPACK 解码失败只丢弃该流并置 <see cref="Error"/>，不抛异常打断上层。
/// 单流消息体受 <see cref="HttpAssemblerOptions.MaxBodyBytes"/> 截断，单头部块受 <see cref="HttpAssemblerOptions.MaxHeaderBytes"/> 丢弃。
/// </remarks>
public sealed class Http2SessionAssembler
{
    private const int FrameHeaderLength = 9;
    private const int MaxStreamsPerFlow = 256;

    private const byte FrameData = 0x0;
    private const byte FrameHeaders = 0x1;
    private const byte FrameRstStream = 0x3;
    private const byte FrameContinuation = 0x9;

    private const byte FlagEndStream = 0x1;
    private const byte FlagEndHeaders = 0x4;
    private const byte FlagPadded = 0x8;
    private const byte FlagPriority = 0x20;

    private readonly HttpAssemblerOptions _options;
    private readonly Dictionary<long, FlowState> _flows = [];

    /// <summary>构造拼装器。</summary>
    /// <param name="options">上限参数（沿用 HTTP 拼装参数）。</param>
    public Http2SessionAssembler(HttpAssemblerOptions? options = null) =>
        _options = options ?? new HttpAssemblerOptions();

    /// <summary>最近一次协议/解码错误（置位后不再产生新会话，但已聚合的仍会输出）。</summary>
    public string? Error { get; private set; }

    /// <summary>喂入某方向连续字节，返回本次新完成的会话。</summary>
    /// <param name="flowId">流 ID。</param>
    /// <param name="clientDirection">客户端方向（发送连接前言的一侧）。</param>
    /// <param name="referenceKey">流首包键（用于连接信息，可空）。</param>
    /// <param name="direction">本次数据方向。</param>
    /// <param name="data">连续字节块。</param>
    /// <param name="timestamp">到达时间。</param>
    public IReadOnlyList<Exchange> Append(
        long flowId,
        FlowDirection clientDirection,
        FlowKey? referenceKey,
        FlowDirection direction,
        ReadOnlyMemory<byte> data,
        DateTimeOffset timestamp)
    {
        if (data.IsEmpty)
        {
            return [];
        }

        var flow = GetOrCreate(flowId, clientDirection, referenceKey);
        var isRequest = direction == clientDirection;
        var side = isRequest ? flow.Request : flow.Response;
        side.Buffer.Append(data, timestamp);
        return Pump(flow, side, isRequest, timestamp);
    }

    /// <summary>结束流：把未完成的流按「无响应 / 响应不完整」输出并移除状态。</summary>
    /// <param name="flowId">流 ID。</param>
    /// <param name="timestamp">结束时间。</param>
    public IReadOnlyList<Exchange> Flush(long flowId, DateTimeOffset timestamp)
    {
        if (!_flows.Remove(flowId, out var flow))
        {
            return [];
        }

        var result = new List<Exchange>(flow.Streams.Count);
        foreach (var stream in flow.Streams.Values.OrderBy(item => item.StreamId))
        {
            if (stream.RequestHeaders is null)
            {
                continue;
            }

            var error = stream.ResponseHeaders is null ? "no-response" : stream.ResponseComplete ? null : "response-incomplete";
            result.Add(BuildExchange(flow, stream, error));
        }

        _ = timestamp;
        return result;
    }

    private FlowState GetOrCreate(long flowId, FlowDirection clientDirection, FlowKey? referenceKey)
    {
        if (!_flows.TryGetValue(flowId, out var flow))
        {
            flow = new FlowState(flowId, clientDirection, referenceKey);
            _flows[flowId] = flow;
        }

        return flow;
    }

    private List<Exchange> Pump(FlowState flow, DirectionState side, bool isRequest, DateTimeOffset timestamp)
    {
        List<Exchange>? completed = null;
        while (TryReadFrame(side.Buffer, out var type, out var flags, out var streamId, out var body))
        {
            switch (type)
            {
                case FrameHeaders:
                    HandleHeaders(flow, side, isRequest, flags, streamId, body, timestamp, ref completed);
                    break;
                case FrameContinuation:
                    HandleContinuation(flow, side, isRequest, flags, body, timestamp, ref completed);
                    break;
                case FrameData:
                    HandleData(flow, side, isRequest, flags, streamId, body, timestamp, ref completed);
                    break;
                case FrameRstStream:
                    flow.Streams.Remove(streamId);
                    break;
                default:
                    break;
            }
        }

        return completed ?? [];
    }

    private void HandleHeaders(
        FlowState flow,
        DirectionState side,
        bool isRequest,
        byte flags,
        uint streamId,
        ReadOnlySpan<byte> body,
        DateTimeOffset timestamp,
        ref List<Exchange>? completed)
    {
        var start = 0;
        var end = body.Length;
        if ((flags & FlagPadded) != 0)
        {
            if (body.Length < 1)
            {
                return;
            }

            start = 1;
            end -= body[0];
        }

        if ((flags & FlagPriority) != 0)
        {
            start += 5;
        }

        if (end <= start || start < 0 || end > body.Length)
        {
            return;
        }

        side.HeaderStream = streamId;
        side.HeaderBlock = new MemoryStream();
        side.HeaderEndStream = (flags & FlagEndStream) != 0;
        side.HeaderAt = timestamp;
        side.HeaderBlock.Write(body[start..end]);
        if ((flags & FlagEndHeaders) != 0)
        {
            FinishHeaderBlock(flow, side, isRequest, timestamp, ref completed);
        }
    }

    private void HandleContinuation(
        FlowState flow,
        DirectionState side,
        bool isRequest,
        byte flags,
        ReadOnlySpan<byte> body,
        DateTimeOffset timestamp,
        ref List<Exchange>? completed)
    {
        if (side.HeaderBlock is null)
        {
            Error ??= "HTTP/2 CONTINUATION 缺少起始 HEADERS。";
            return;
        }

        side.HeaderBlock.Write(body);
        if (side.HeaderBlock.Length > _options.MaxHeaderBytes)
        {
            Error ??= "HTTP/2 头部块超过上限。";
            side.HeaderBlock = null;
            return;
        }

        if ((flags & FlagEndHeaders) != 0)
        {
            FinishHeaderBlock(flow, side, isRequest, timestamp, ref completed);
        }
    }

    private void FinishHeaderBlock(
        FlowState flow,
        DirectionState side,
        bool isRequest,
        DateTimeOffset timestamp,
        ref List<Exchange>? completed)
    {
        var block = side.HeaderBlock?.ToArray() ?? [];
        side.HeaderBlock = null;
        var stream = GetStream(flow, side.HeaderStream);
        if (stream is null)
        {
            return;
        }

        IReadOnlyList<(string Name, string Value)> headers;
        try
        {
            headers = (isRequest ? flow.RequestDecoder : flow.ResponseDecoder).Decode(block);
        }
        catch (FormatException ex)
        {
            Error ??= "HPACK 解码失败：" + ex.Message;
            flow.Streams.Remove(side.HeaderStream);
            return;
        }

        var list = headers as List<(string Name, string Value)> ?? [.. headers];
        if (isRequest)
        {
            stream.RequestHeaders = list;
            stream.RequestAt = side.HeaderAt ?? timestamp;
        }
        else
        {
            stream.ResponseHeaders = list;
            stream.ResponseAt = side.HeaderAt ?? timestamp;
        }

        if (side.HeaderEndStream)
        {
            CompleteSide(flow, stream, isRequest, timestamp, ref completed);
        }
    }

    private void HandleData(
        FlowState flow,
        DirectionState side,
        bool isRequest,
        byte flags,
        uint streamId,
        ReadOnlySpan<byte> body,
        DateTimeOffset timestamp,
        ref List<Exchange>? completed)
    {
        var stream = GetStream(flow, streamId);
        if (stream is null)
        {
            return;
        }

        var start = 0;
        var end = body.Length;
        if ((flags & FlagPadded) != 0)
        {
            if (body.Length < 1)
            {
                return;
            }

            start = 1;
            end -= body[0];
        }

        if (end < start || end > body.Length)
        {
            return;
        }

        var payload = body[start..end];
        var target = isRequest
            ? stream.RequestBody ??= new MemoryStream()
            : stream.ResponseBody ??= new MemoryStream();
        var truncated = isRequest ? stream.RequestTruncated : stream.ResponseTruncated;
        var remaining = _options.MaxBodyBytes - (int)target.Length;
        if (remaining < payload.Length)
        {
            truncated = true;
        }

        if (remaining > 0)
        {
            target.Write(payload[..Math.Min(remaining, payload.Length)]);
        }

        if (isRequest)
        {
            stream.RequestTruncated = truncated;
        }
        else
        {
            stream.ResponseTruncated = truncated;
        }

        if ((flags & FlagEndStream) != 0)
        {
            CompleteSide(flow, stream, isRequest, timestamp, ref completed);
        }
    }

    private static void CompleteSide(FlowState flow, StreamState stream, bool isRequest, DateTimeOffset timestamp, ref List<Exchange>? completed)
    {
        if (isRequest)
        {
            stream.RequestComplete = true;
            stream.RequestCompletedAt = timestamp;
        }
        else
        {
            stream.ResponseComplete = true;
            stream.ResponseCompletedAt = timestamp;
        }

        if (!stream.RequestComplete || !stream.ResponseComplete)
        {
            return;
        }

        flow.Streams.Remove(stream.StreamId);
        (completed ??= []).Add(BuildExchange(flow, stream, error: null));
    }

    private StreamState? GetStream(FlowState flow, uint streamId)
    {
        if (streamId == 0)
        {
            return null;
        }

        if (!flow.Streams.TryGetValue(streamId, out var stream))
        {
            if (flow.Streams.Count >= MaxStreamsPerFlow)
            {
                Error ??= "HTTP/2 并发流超过上限，后续流被忽略。";
                return null;
            }

            stream = new StreamState(streamId);
            flow.Streams[streamId] = stream;
        }

        return stream;
    }

    private static Exchange BuildExchange(FlowState flow, StreamState stream, string? error)
    {
        var requestHeaders = stream.RequestHeaders ?? [];
        var method = Header(requestHeaders, ":method") ?? "GET";
        var path = Header(requestHeaders, ":path") ?? "/";
        var scheme = Header(requestHeaders, ":scheme") ?? "https";
        var host = Header(requestHeaders, ":authority") ?? Header(requestHeaders, "host") ?? string.Empty;
        var question = path.IndexOf('?');
        var pathOnly = question >= 0 ? path[..question] : path;
        var query = question >= 0 ? path[(question + 1)..] : string.Empty;
        var request = new HttpRequestData(
            method,
            scheme,
            host,
            string.IsNullOrEmpty(pathOnly) ? "/" : pathOnly,
            query,
            "2.0",
            ToHeaders(requestHeaders),
            ToBody(stream.RequestBody, requestHeaders, stream.RequestTruncated),
            stream.RequestAt);

        HttpResponseData? response = null;
        if (stream.ResponseHeaders is { } responseHeaders)
        {
            var status = int.TryParse(Header(responseHeaders, ":status"), NumberStyles.None, CultureInfo.InvariantCulture, out var code)
                ? code
                : 0;
            response = new HttpResponseData(
                status,
                string.Empty,
                "2.0",
                ToHeaders(responseHeaders),
                ToBody(stream.ResponseBody, responseHeaders, stream.ResponseTruncated),
                stream.ResponseAt,
                stream.ResponseComplete);
        }

        var end = stream.ResponseCompletedAt > stream.RequestCompletedAt ? stream.ResponseCompletedAt : stream.RequestCompletedAt;
        var timing = new ExchangeTiming(
            stream.RequestAt,
            RequestSent: NonNegative(stream.RequestCompletedAt - stream.RequestAt),
            TimeToFirstByte: response is null ? null : NonNegative(stream.ResponseAt - stream.RequestAt),
            ContentDownload: response is null ? null : NonNegative(stream.ResponseCompletedAt - stream.ResponseAt),
            Total: NonNegative(end - stream.RequestAt));

        return new Exchange
        {
            FlowId = flow.FlowId,
            StreamId = (int)stream.StreamId,
            Protocol = "http/2",
            Origin = ExchangeOrigin.RawReassembled,
            Request = request,
            Response = response,
            Timing = timing,
            Connection = BuildConnection(flow),
            Error = error,
        };
    }

    private static HttpHeaders ToHeaders(List<(string Name, string Value)> headers)
    {
        var result = new HttpHeaders();
        foreach (var (name, value) in headers)
        {
            if (!name.StartsWith(':'))
            {
                result.Set(name, value);
            }
        }

        return result;
    }

    private static BodyPayload ToBody(MemoryStream? body, List<(string Name, string Value)> headers, bool truncated)
    {
        if (body is null && headers.Count == 0)
        {
            return BodyPayload.Empty;
        }

        var contentType = Header(headers, "content-type");
        string? mediaType = null;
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

        return new BodyPayload(
            body?.ToArray() ?? [],
            mediaType,
            charset,
            Header(headers, "content-encoding"),
            BodySource.Captured,
            truncated);
    }

    private static string? Header(List<(string Name, string Value)> headers, string name)
    {
        foreach (var (key, value) in headers)
        {
            if (string.Equals(key, name, StringComparison.Ordinal))
            {
                return value;
            }
        }

        return null;
    }

    private static ConnectionInfo? BuildConnection(FlowState flow)
    {
        if (flow.ReferenceKey is not { } key)
        {
            return null;
        }

        var forwardIsClient = flow.ClientDirection == FlowDirection.Forward;
        var client = forwardIsClient ? new Endpoint(key.Src, key.SrcPort) : new Endpoint(key.Dst, key.DstPort);
        var server = forwardIsClient ? new Endpoint(key.Dst, key.DstPort) : new Endpoint(key.Src, key.SrcPort);
        return new ConnectionInfo(client, server);
    }

    private static TimeSpan NonNegative(TimeSpan value) => value < TimeSpan.Zero ? TimeSpan.Zero : value;

    private static bool TryReadFrame(HttpDirectionBuffer buffer, out byte type, out byte flags, out uint streamId, out byte[] body)
    {
        type = 0;
        flags = 0;
        streamId = 0;
        body = [];
        var pending = buffer.Pending.Span;
        if (pending.Length < FrameHeaderLength)
        {
            return false;
        }

        var length = (pending[0] << 16) | (pending[1] << 8) | pending[2];
        if (length < 0 || length > 16 * 1024 * 1024)
        {
            buffer.Clear();
            return false;
        }

        if (pending.Length < FrameHeaderLength + length)
        {
            return false;
        }

        type = pending[3];
        flags = pending[4];
        streamId = ((uint)(pending[5] & 0x7f) << 24) | ((uint)pending[6] << 16) | ((uint)pending[7] << 8) | pending[8];
        body = pending.Slice(FrameHeaderLength, length).ToArray();
        buffer.Consume(FrameHeaderLength + length);
        return true;
    }

    private sealed class FlowState
    {
        public FlowState(long flowId, FlowDirection clientDirection, FlowKey? referenceKey)
        {
            FlowId = flowId;
            ClientDirection = clientDirection;
            ReferenceKey = referenceKey;
        }

        public FlowDirection ClientDirection { get; }

        public FlowKey? ReferenceKey { get; }

        public long FlowId { get; }

        public HpackDecoder RequestDecoder { get; } = new();

        public HpackDecoder ResponseDecoder { get; } = new();

        public DirectionState Request { get; } = new();

        public DirectionState Response { get; } = new();

        public Dictionary<uint, StreamState> Streams { get; } = [];
    }

    private sealed class DirectionState
    {
        public HttpDirectionBuffer Buffer { get; } = new();

        public MemoryStream? HeaderBlock { get; set; }

        public uint HeaderStream { get; set; }

        public bool HeaderEndStream { get; set; }

        public DateTimeOffset? HeaderAt { get; set; }
    }

    private sealed class StreamState
    {
        public StreamState(uint streamId) => StreamId = streamId;

        public uint StreamId { get; }

        public List<(string Name, string Value)>? RequestHeaders { get; set; }

        public MemoryStream? RequestBody { get; set; }

        public bool RequestTruncated { get; set; }

        public bool RequestComplete { get; set; }

        public DateTimeOffset RequestAt { get; set; }

        public DateTimeOffset RequestCompletedAt { get; set; }

        public List<(string Name, string Value)>? ResponseHeaders { get; set; }

        public MemoryStream? ResponseBody { get; set; }

        public bool ResponseTruncated { get; set; }

        public bool ResponseComplete { get; set; }

        public DateTimeOffset ResponseAt { get; set; }

        public DateTimeOffset ResponseCompletedAt { get; set; }
    }
}
