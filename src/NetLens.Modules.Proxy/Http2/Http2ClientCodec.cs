namespace NetLens.Modules.Proxy;

using NetLens.Kernel.Models;

/// <summary>HTTP/2 解析方向：<see cref="Request"/> 为客户端→上游，<see cref="Response"/> 为上游→客户端。</summary>
public enum Http2Direction
{
    /// <summary>客户端→上游（请求侧，携带连接前言与请求头）。</summary>
    Request,

    /// <summary>上游→客户端（响应侧，携带响应头与推送承诺）。</summary>
    Response,
}

/// <summary>
/// MITM 内 HTTP/2 帧解析器（主文档 §4.4 <c>Http2ClientCodec</c> 的只读观测形态）：按方向切帧、校验帧头与
/// SETTINGS 参数、解码 HEADERS/CONTINUATION 的 HPACK 头部块，并按流 ID 聚合请求/响应为 <see cref="Exchange"/>。
/// </summary>
/// <remarks>
/// ponytail: 只读旁路——不重分帧、不改包、不做流控/优先级/协议翻译；未知帧类型按 RFC 7540 §4.1 忽略。
/// 帧级/HPACK 错误置 <see cref="Error"/> 后停止继续解析（已解析的流仍可由 <see cref="Flush"/> 输出），
/// 转发本身由代理中继继续。每个方向独立的 HPACK 动态表与字节缓冲，支持任意字节分片。
/// </remarks>
public sealed partial class Http2ClientCodec
{
    private readonly Http2CodecOptions _options;
    private readonly Http2StreamTable _streams;
    private readonly Http2DirectionState _request = new();
    private readonly Http2DirectionState _response = new();
    private bool _prefaceSeen;
    private bool _failed;
    private long _frames;

    /// <summary>构造 HTTP/2 解析器。</summary>
    /// <param name="options">上限参数（可空，取默认）。</param>
    /// <param name="connection">连接端点信息（可空，写入产出的事务）。</param>
    public Http2ClientCodec(Http2CodecOptions? options = null, ConnectionInfo? connection = null)
    {
        _options = options ?? new Http2CodecOptions();
        _streams = new Http2StreamTable(_options.MaxConcurrentStreams);
        Connection = connection;
    }

    /// <summary>连接端点信息（写入产出的事务；可空）。</summary>
    public ConnectionInfo? Connection { get; set; }

    /// <summary>首个协议/解码错误（未出错为 <c>null</c>）。</summary>
    public string? Error { get; private set; }

    /// <summary>已解析的完整帧数。</summary>
    public long Frames => _frames;

    /// <summary>解析是否已因致命协议/解码错误停止。</summary>
    public bool Failed => _failed;

    /// <summary>当前未完成的流数。</summary>
    public int OpenStreams => _streams.Count;

    /// <summary>喂入某方向的连续明文字节，返回本次新完成的 HTTP/2 事务。</summary>
    /// <param name="direction">数据方向（<see cref="Http2Direction.Request"/> 为客户端→上游）。</param>
    /// <param name="data">明文字节块（任意分片）。</param>
    /// <param name="timestamp">到达时间。</param>
    public IReadOnlyList<Exchange> Append(Http2Direction direction, ReadOnlyMemory<byte> data, DateTimeOffset timestamp)
    {
        if (data.IsEmpty || _failed)
        {
            return [];
        }

        var isRequest = direction == Http2Direction.Request;
        var side = isRequest ? _request : _response;
        side.Buffer.Append(data);
        return Pump(side, isRequest, timestamp);
    }

    /// <summary>连接结束：把未完成的流按「无响应 / 响应不完整」输出并清空流表（已重置的流已提前输出）。</summary>
    public IReadOnlyList<Exchange> Flush()
    {
        var streams = _streams.Drain();
        if (streams.Count == 0)
        {
            return [];
        }

        var result = new List<Exchange>(streams.Count);
        foreach (var stream in streams)
        {
            if (stream.RequestHeaders is null)
            {
                continue;
            }

            var error = stream.ResponseHeaders is null
                ? "no-response"
                : stream.ResponseComplete ? null : "response-incomplete";
            result.Add(Http2ExchangeBuilder.Build(stream, Connection, error));
        }

        return result;
    }

    private List<Exchange> Pump(Http2DirectionState side, bool isRequest, DateTimeOffset timestamp)
    {
        var completed = new List<Exchange>();
        if (isRequest && !_prefaceSeen)
        {
            var prefacePending = side.Buffer.Pending;
            if (prefacePending.Length < Http2Frame.PrefaceLength)
            {
                // 前缀未收齐时，已到字节必须与前言前缀一致，避免把非 h2 明文误当帧缓冲。
                if (prefacePending.Length > 0 && !Http2Frame.Preface.StartsWith(prefacePending))
                {
                    Fail("HTTP/2 连接前言不匹配。");
                }

                return completed;
            }

            if (!prefacePending.StartsWith(Http2Frame.Preface))
            {
                Fail("HTTP/2 连接前言不匹配。");
                return completed;
            }

            side.Buffer.Consume(Http2Frame.PrefaceLength);
            _prefaceSeen = true;
        }

        while (!_failed)
        {
            var pending = side.Buffer.Pending;
            if (!Http2Frame.TryReadHeader(pending, out var length, out var type, out var flags, out var streamId))
            {
                break;
            }

            if (length > _options.MaxFrameBytes)
            {
                Fail($"HTTP/2 帧长度超限：{length} > {_options.MaxFrameBytes}。");
                break;
            }

            if (pending.Length < Http2Frame.HeaderLength + length)
            {
                break;
            }

            HandleFrame(side, isRequest, type, flags, streamId, pending.Slice(Http2Frame.HeaderLength, length), timestamp, completed);
            side.Buffer.Consume(Http2Frame.HeaderLength + length);
            _frames++;
        }

        return completed;
    }

    private void Fail(string message)
    {
        Error ??= message;
        _failed = true;
    }

    private void Note(string message) => Error ??= message;
}
