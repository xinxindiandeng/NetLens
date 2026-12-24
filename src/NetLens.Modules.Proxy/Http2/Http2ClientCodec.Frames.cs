namespace NetLens.Modules.Proxy;

using System.Globalization;
using System.Text;
using NetLens.Kernel.Models;

/// <summary>HTTP/2 帧分发与各帧类型处理（只读观测：解析、校验、聚合流）。</summary>
public sealed partial class Http2ClientCodec
{
    private const int MinPeerMaxFrameSize = 16384;
    private const int MaxPeerMaxFrameSize = 16777215;
    private const uint MaxWindowSize = 0x7fffffff;

    private void HandleFrame(
        Http2DirectionState side,
        bool isRequest,
        byte type,
        byte flags,
        int streamId,
        ReadOnlySpan<byte> payload,
        DateTimeOffset timestamp,
        List<Exchange> completed)
    {
        switch (type)
        {
            case Http2Frame.TypeData:
                HandleData(isRequest, flags, streamId, payload, timestamp, completed);
                break;
            case Http2Frame.TypeHeaders:
                HandleHeaders(side, isRequest, flags, streamId, payload, timestamp, completed);
                break;
            case Http2Frame.TypeContinuation:
                HandleContinuation(side, isRequest, flags, streamId, payload, timestamp, completed);
                break;
            case Http2Frame.TypeRstStream:
                HandleRstStream(streamId, payload, completed);
                break;
            case Http2Frame.TypeSettings:
                HandleSettings(side, flags, streamId, payload);
                break;
            case Http2Frame.TypePushPromise:
                HandlePushPromise(side, flags, streamId, payload, timestamp);
                break;
            case Http2Frame.TypePing:
                if (streamId != 0 || payload.Length != 8)
                {
                    Fail("HTTP/2 PING 帧非法。");
                }

                break;
            case Http2Frame.TypeGoAway:
                if (streamId != 0 || payload.Length < 8)
                {
                    Fail("HTTP/2 GOAWAY 帧非法。");
                }

                break;
            case Http2Frame.TypeWindowUpdate:
                HandleWindowUpdate(streamId, payload);
                break;
            case Http2Frame.TypePriority:
                if (streamId == 0 || payload.Length != 5)
                {
                    Fail("HTTP/2 PRIORITY 帧非法。");
                }

                break;
            default:
                // 未知帧类型按 RFC 7540 §4.1 忽略。
                break;
        }
    }

    private void HandleData(
        bool isRequest,
        byte flags,
        int streamId,
        ReadOnlySpan<byte> payload,
        DateTimeOffset timestamp,
        List<Exchange> completed)
    {
        if (streamId == 0)
        {
            Fail("HTTP/2 DATA 帧流 ID 为 0。");
            return;
        }

        var start = 0;
        var end = payload.Length;
        if ((flags & Http2Frame.FlagPadded) != 0)
        {
            if (payload.Length < 1)
            {
                Fail("HTTP/2 DATA 填充长度缺失。");
                return;
            }

            start = 1;
            end -= payload[0];
        }

        if (start > end || end > payload.Length)
        {
            Fail("HTTP/2 DATA 填充越界。");
            return;
        }

        if (!_streams.TryGet(streamId, out var stream))
        {
            // 未知或已关闭的流：载荷忽略（观测侧不据此判错）。
            return;
        }

        var body = payload[start..end];
        var target = isRequest ? stream.RequestBody ??= new MemoryStream() : stream.ResponseBody ??= new MemoryStream();
        var remaining = _options.MaxBodyBytes - (long)target.Length;
        if (remaining < body.Length)
        {
            if (isRequest)
            {
                stream.RequestTruncated = true;
            }
            else
            {
                stream.ResponseTruncated = true;
            }
        }

        if (remaining > 0)
        {
            target.Write(body[..(int)Math.Min(remaining, body.Length)]);
        }

        if ((flags & Http2Frame.FlagEndStream) != 0)
        {
            var done = CompleteSide(stream, isRequest, timestamp);
            if (done is not null)
            {
                completed.Add(done);
            }
        }
    }

    private void HandleHeaders(
        Http2DirectionState side,
        bool isRequest,
        byte flags,
        int streamId,
        ReadOnlySpan<byte> payload,
        DateTimeOffset timestamp,
        List<Exchange> completed)
    {
        if (streamId == 0)
        {
            Fail("HTTP/2 HEADERS 帧流 ID 为 0。");
            return;
        }

        if (side.HeaderBlock is not null)
        {
            Fail("HTTP/2 HEADERS 与未完成的 CONTINUATION 交错。");
            return;
        }

        var start = 0;
        var end = payload.Length;
        if ((flags & Http2Frame.FlagPadded) != 0)
        {
            if (payload.Length < 1)
            {
                Fail("HTTP/2 HEADERS 填充长度缺失。");
                return;
            }

            start = 1;
            end -= payload[0];
        }

        if ((flags & Http2Frame.FlagPriority) != 0)
        {
            start += 5;
        }

        if (start > end || end > payload.Length)
        {
            Fail("HTTP/2 HEADERS 填充/优先级越界。");
            return;
        }

        var fragment = payload[start..end];
        if (fragment.Length > _options.MaxHeaderListSize)
        {
            Fail("HTTP/2 头部块超过上限。");
            return;
        }

        var stream = _streams.GetOrAdd(streamId, out var overflow);
        if (stream is null && overflow)
        {
            Note("HTTP/2 并发流超过上限，后续流被忽略。");
        }

        side.HeaderBlock = new MemoryStream();
        side.HeaderBlock.Write(fragment);
        side.HeaderStreamId = streamId;
        side.HeaderEndStream = (flags & Http2Frame.FlagEndStream) != 0;
        side.HeaderAt = timestamp;
        side.DiscardHeader = stream is null;
        if ((flags & Http2Frame.FlagEndHeaders) != 0)
        {
            var done = FinishHeaderBlock(side, isRequest, streamId, timestamp);
            if (done is not null)
            {
                completed.Add(done);
            }
        }
    }

    private void HandleContinuation(
        Http2DirectionState side,
        bool isRequest,
        byte flags,
        int streamId,
        ReadOnlySpan<byte> payload,
        DateTimeOffset timestamp,
        List<Exchange> completed)
    {
        if (side.HeaderBlock is null)
        {
            Fail("HTTP/2 CONTINUATION 缺少起始 HEADERS。");
            return;
        }

        if (streamId != side.HeaderStreamId)
        {
            Fail("HTTP/2 CONTINUATION 流 ID 与起始帧不一致。");
            return;
        }

        if (side.HeaderBlock.Length + payload.Length > _options.MaxHeaderListSize)
        {
            Fail("HTTP/2 头部块超过上限。");
            side.HeaderBlock = null;
            return;
        }

        side.HeaderBlock.Write(payload);
        if ((flags & Http2Frame.FlagEndHeaders) != 0)
        {
            var done = FinishHeaderBlock(side, isRequest, streamId, timestamp);
            if (done is not null)
            {
                completed.Add(done);
            }
        }
    }

    private void HandlePushPromise(
        Http2DirectionState side,
        byte flags,
        int streamId,
        ReadOnlySpan<byte> payload,
        DateTimeOffset timestamp)
    {
        if (streamId == 0)
        {
            Fail("HTTP/2 PUSH_PROMISE 帧流 ID 为 0。");
            return;
        }

        if (side.HeaderBlock is not null)
        {
            Fail("HTTP/2 PUSH_PROMISE 与未完成的 CONTINUATION 交错。");
            return;
        }

        var start = 0;
        var end = payload.Length;
        if ((flags & Http2Frame.FlagPadded) != 0)
        {
            if (payload.Length < 1)
            {
                Fail("HTTP/2 PUSH_PROMISE 填充长度缺失。");
                return;
            }

            start = 1;
            end -= payload[0];
        }

        start += 4;
        if (start > end || end > payload.Length)
        {
            Fail("HTTP/2 PUSH_PROMISE 载荷越界。");
            return;
        }

        if (end - start > _options.MaxHeaderListSize)
        {
            Fail("HTTP/2 头部块超过上限。");
            return;
        }

        side.HeaderBlock = new MemoryStream();
        side.HeaderBlock.Write(payload[start..end]);
        side.HeaderStreamId = streamId;
        side.HeaderEndStream = false;
        side.HeaderAt = timestamp;
        // 推送承诺的头部块用响应方向 HPACK 上下文编码：仍要解码以推进动态表，但结果丢弃。
        side.DiscardHeader = true;
        if ((flags & Http2Frame.FlagEndHeaders) != 0)
        {
            _ = FinishHeaderBlock(side, isRequest: false, streamId, timestamp);
        }
    }

    private Exchange? FinishHeaderBlock(Http2DirectionState side, bool isRequest, int streamId, DateTimeOffset timestamp)
    {
        var block = side.HeaderBlock?.ToArray() ?? [];
        var discard = side.DiscardHeader;
        var endStream = side.HeaderEndStream;
        var headerAt = side.HeaderAt ?? timestamp;
        side.HeaderBlock = null;
        side.DiscardHeader = false;

        IReadOnlyList<(string Name, string Value)> headers;
        try
        {
            headers = side.Decoder.Decode(block);
        }
        catch (FormatException ex)
        {
            Fail("HPACK 解码失败：" + ex.Message);
            _streams.Remove(streamId);
            return null;
        }

        var listSize = 0;
        foreach (var (name, value) in headers)
        {
            listSize += Encoding.UTF8.GetByteCount(name) + Encoding.UTF8.GetByteCount(value) + 32;
        }

        if (listSize > _options.MaxHeaderListSize)
        {
            Fail($"HTTP/2 头部列表超过上限：{listSize} > {_options.MaxHeaderListSize}。");
            _streams.Remove(streamId);
            return null;
        }

        if (discard || !_streams.TryGet(streamId, out var stream))
        {
            return null;
        }

        var list = new List<(string Name, string Value)>(headers);
        if (isRequest)
        {
            AssignHeaders(stream, isRequest: true, list, headerAt);
        }
        else
        {
            AssignHeaders(stream, isRequest: false, list, headerAt);
        }

        return endStream ? CompleteSide(stream, isRequest, timestamp) : null;
    }

    private static void AssignHeaders(Http2Stream stream, bool isRequest, List<(string Name, string Value)> headers, DateTimeOffset at)
    {
        if (isRequest)
        {
            if (stream.RequestHeaders is null)
            {
                stream.RequestHeaders = headers;
                stream.RequestAt = at;
                return;
            }

            AppendTrailers(stream.RequestHeaders, headers);
            return;
        }

        if (stream.ResponseHeaders is null)
        {
            stream.ResponseHeaders = headers;
            stream.ResponseAt = at;
            return;
        }

        AppendTrailers(stream.ResponseHeaders, headers);
    }

    private static void AppendTrailers(List<(string Name, string Value)> target, List<(string Name, string Value)> trailers)
    {
        foreach (var (name, value) in trailers)
        {
            if (!name.StartsWith(':'))
            {
                target.Add((name, value));
            }
        }
    }

    private Exchange? CompleteSide(Http2Stream stream, bool isRequest, DateTimeOffset timestamp)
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

        if (!stream.RequestComplete || !stream.ResponseComplete || stream.RequestHeaders is null)
        {
            return null;
        }

        _streams.Remove(stream.StreamId);
        return Http2ExchangeBuilder.Build(stream, Connection, error: null);
    }

    private void HandleRstStream(int streamId, ReadOnlySpan<byte> payload, List<Exchange> completed)
    {
        if (streamId == 0 || payload.Length != 4)
        {
            Fail("HTTP/2 RST_STREAM 帧非法。");
            return;
        }

        if (!_streams.TryGet(streamId, out var stream))
        {
            return;
        }

        _streams.Remove(streamId);
        if (stream.RequestHeaders is null)
        {
            return;
        }

        var code = Http2Frame.ReadUInt32(payload);
        var error = string.Create(CultureInfo.InvariantCulture, $"rst-stream({code})");
        completed.Add(Http2ExchangeBuilder.Build(stream, Connection, error));
    }

    private void HandleSettings(Http2DirectionState side, byte flags, int streamId, ReadOnlySpan<byte> payload)
    {
        if (streamId != 0)
        {
            Fail("HTTP/2 SETTINGS 帧流 ID 非 0。");
            return;
        }

        if ((flags & Http2Frame.FlagAck) != 0)
        {
            if (payload.Length != 0)
            {
                Fail("HTTP/2 SETTINGS ACK 帧带载荷。");
            }

            return;
        }

        if (payload.Length % 6 != 0)
        {
            Fail("HTTP/2 SETTINGS 帧长度不是 6 的倍数。");
            return;
        }

        for (var offset = 0; offset + 6 <= payload.Length; offset += 6)
        {
            var id = (ushort)((payload[offset] << 8) | payload[offset + 1]);
            var value = Http2Frame.ReadUInt32(payload[(offset + 2)..]);
            switch (id)
            {
                case Http2Frame.SettingMaxFrameSize:
                    if (value < MinPeerMaxFrameSize || value > MaxPeerMaxFrameSize)
                    {
                        Fail($"HTTP/2 SETTINGS_MAX_FRAME_SIZE 非法：{value}。");
                        return;
                    }

                    side.PeerMaxFrameSize = (int)value;
                    break;
                case Http2Frame.SettingInitialWindowSize:
                    if (value > MaxWindowSize)
                    {
                        Fail($"HTTP/2 SETTINGS_INITIAL_WINDOW_SIZE 非法：{value}。");
                        return;
                    }

                    break;
                default:
                    break;
            }
        }
    }

    private void HandleWindowUpdate(int streamId, ReadOnlySpan<byte> payload)
    {
        if (payload.Length != 4)
        {
            Fail("HTTP/2 WINDOW_UPDATE 帧长度非 4。");
            return;
        }

        if ((Http2Frame.ReadUInt32(payload) & MaxWindowSize) == 0)
        {
            Fail("HTTP/2 WINDOW_UPDATE 增量为 0。");
        }
    }
}
