namespace NetLens.Services.Tests;

using System.Net;
using System.Text;
using NetLens.Kernel.Http2;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Proxy;
using Xunit;

/// <summary>
/// MITM 内 HTTP/2 帧解析器（<see cref="Http2ClientCodec"/>）单测：任意分片切帧、HEADERS/CONTINUATION 与 HPACK
/// 动态表（按方向独立）、PADDED/trailers、RST_STREAM 与收尾不完整流、非法帧/前言/SETTINGS/HPACK 错误、
/// 控制帧与未知帧忽略；写侧重分帧（<c>WriteResponseAsync</c>/<c>WriteRstStreamAsync</c>）的头部过滤、
/// 帧上限拆分与观测回灌。
/// </summary>
public sealed class Http2CodecTests
{
    private const byte TypeData = 0x0;
    private const byte TypeHeaders = 0x1;
    private const byte TypePriority = 0x2;
    private const byte TypeRstStream = 0x3;
    private const byte TypeSettings = 0x4;
    private const byte TypePing = 0x6;
    private const byte TypeGoAway = 0x7;
    private const byte TypeWindowUpdate = 0x8;
    private const byte TypeContinuation = 0x9;

    private const byte FlagEndStream = 0x1;
    private const byte FlagAck = 0x1;
    private const byte FlagEndHeaders = 0x4;
    private const byte FlagPadded = 0x8;

    private static readonly byte[] Preface = Encoding.ASCII.GetBytes("PRI * HTTP/2.0\r\n\r\nSM\r\n\r\n");
    private static readonly DateTimeOffset Epoch = new(2026, 12, 24, 8, 0, 0, TimeSpan.Zero);
    private static readonly ConnectionInfo Connection = new(
        new Endpoint(IPAddress.Parse("127.0.0.1"), 50000),
        new Endpoint(IPAddress.Parse("127.0.0.1"), 443));

    [Fact]
    public void Append_ParsesRequestAndResponseAcrossArbitraryChunks()
    {
        var codec = new Http2ClientCodec(connection: Connection);
        var requestHeaders = Join(
            [0x83, 0x87], // :method POST / :scheme https
            LiteralIndexedName(4, "/api/items?x=1"), // :path
            LiteralIndexedName(1, "example.com"), // :authority
            LiteralHeader("content-type", "text/plain"));
        var request = Join(
            Preface,
            Frame(TypeSettings, 0, 0, []),
            Frame(TypeHeaders, FlagEndHeaders, 1, requestHeaders),
            Frame(TypeData, FlagEndStream, 1, Encoding.ASCII.GetBytes("hello")));

        var completed = new List<Exchange>();
        for (var i = 0; i < request.Length; i++)
        {
            completed.AddRange(codec.Append(Http2Direction.Request, request.AsMemory(i, 1), Epoch.AddMilliseconds(i)));
        }

        Assert.Empty(completed);
        Assert.Null(codec.Error);

        var responseHeaders = Join(
            [0x88], // :status 200
            LiteralHeader("content-type", "text/plain"));
        var response = Join(
            Frame(TypeHeaders, FlagEndHeaders, 1, responseHeaders),
            Frame(TypeData, FlagEndStream, 1, Encoding.ASCII.GetBytes("world")));
        for (var i = 0; i < response.Length; i += 3)
        {
            completed.AddRange(codec.Append(
                Http2Direction.Response,
                response.AsMemory(i, Math.Min(3, response.Length - i)),
                Epoch.AddMilliseconds(100 + i)));
        }

        var exchange = Assert.Single(completed);
        Assert.Equal("http/2", exchange.Protocol);
        Assert.Equal(ExchangeOrigin.Proxy, exchange.Origin);
        Assert.Equal(1, exchange.StreamId);
        Assert.Null(exchange.Error);
        Assert.Equal("POST", exchange.Request.Method);
        Assert.Equal("https", exchange.Request.Scheme);
        Assert.Equal("example.com", exchange.Request.Host);
        Assert.Equal("/api/items", exchange.Request.Path);
        Assert.Equal("x=1", exchange.Request.QueryString);
        Assert.Equal("2.0", exchange.Request.HttpVersion);
        Assert.Equal("text/plain", exchange.Request.Body.ContentType);
        Assert.Equal("hello", Encoding.UTF8.GetString(exchange.Request.Body.Raw.Span));
        Assert.Equal(200, exchange.Response!.StatusCode);
        Assert.Equal("2.0", exchange.Response.HttpVersion);
        Assert.True(exchange.Response.IsComplete);
        Assert.Equal("text/plain", exchange.Response.Body.ContentType);
        Assert.Equal("world", Encoding.UTF8.GetString(exchange.Response.Body.Raw.Span));
        Assert.Equal("127.0.0.1:50000", exchange.Connection!.Client.ToString());
        Assert.Equal("127.0.0.1:443", exchange.Connection.Server.ToString());
        Assert.NotNull(exchange.Timing.TimeToFirstByte);
        Assert.True(exchange.Timing.TimeToFirstByte!.Value > TimeSpan.Zero);
        Assert.Equal(5, codec.Frames);
        Assert.Equal(0, codec.OpenStreams);
    }

    [Fact]
    public void Append_HpackDynamicTable_IsPerDirectionAndReusedAcrossStreams()
    {
        var codec = new Http2ClientCodec();
        var firstRequest = Join(
            Preface,
            Frame(TypeHeaders, FlagEndHeaders | FlagEndStream, 1, Join(
                [0x82, 0x87, 0x84], // GET https /
                LiteralHeader("x-trace", "alpha", index: true))));
        Assert.Empty(codec.Append(Http2Direction.Request, firstRequest, Epoch));

        // 流 3 引用动态表第 1 项（索引 62 = 0xBE）：x-trace: alpha。
        var secondRequest = Frame(TypeHeaders, FlagEndHeaders | FlagEndStream, 3, Join([0x82, 0x87, 0x84], [0xBE]));
        Assert.Empty(codec.Append(Http2Direction.Request, secondRequest, Epoch.AddMilliseconds(10)));

        var firstResponse = Frame(TypeHeaders, FlagEndHeaders | FlagEndStream, 1, Join(
            [0x88],
            LiteralHeader("server", "edge", index: true)));
        Assert.Single(codec.Append(Http2Direction.Response, firstResponse, Epoch.AddMilliseconds(20)));

        // 响应方向的动态表独立于请求方向：索引 62 应解出 server: edge。
        var secondResponse = Frame(TypeHeaders, FlagEndHeaders | FlagEndStream, 3, Join([0x88], [0xBE]));
        var second = Assert.Single(codec.Append(Http2Direction.Response, secondResponse, Epoch.AddMilliseconds(30)));

        Assert.Equal(3, second.StreamId);
        Assert.Equal("alpha", second.Request.Headers.Get("x-trace"));
        Assert.Equal("edge", second.Response!.Headers.Get("server"));
        Assert.Null(codec.Error);
    }

    [Fact]
    public void Append_HandlesPaddingContinuationAndTrailers()
    {
        var codec = new Http2ClientCodec();
        var block = Join([0x82, 0x87, 0x84], LiteralHeader("accept", "*/*"));
        var paddedHeaders = Frame(TypeHeaders, FlagEndHeaders | FlagEndStream | FlagPadded, 1, Join([0x02], block, [0x00, 0x00]));
        Assert.Empty(codec.Append(Http2Direction.Request, Join(Preface, paddedHeaders), Epoch));

        // 响应头分两帧（HEADERS + CONTINUATION），随后 DATA 与 trailers（第二组 HEADERS 带 END_STREAM）。
        var responseBlock = Join([0x88], LiteralHeader("content-type", "application/json"));
        var headers = Frame(TypeHeaders, 0, 1, responseBlock.AsSpan(0, 3));
        var continuation = Frame(TypeContinuation, FlagEndHeaders, 1, responseBlock.AsSpan(3));
        var data = Frame(TypeData, 0, 1, Encoding.ASCII.GetBytes("{}"));
        var trailers = Frame(TypeHeaders, FlagEndHeaders | FlagEndStream, 1, LiteralHeader("x-checksum", "abc"));
        var completed = codec.Append(Http2Direction.Response, Join(headers, continuation, data, trailers), Epoch.AddMilliseconds(50));

        var exchange = Assert.Single(completed);
        Assert.Equal("application/json", exchange.Response!.Body.ContentType);
        Assert.Equal("{}", Encoding.UTF8.GetString(exchange.Response.Body.Raw.Span));
        Assert.Equal("abc", exchange.Response.Headers.Get("x-checksum"));
        Assert.True(exchange.Response.IsComplete);
        Assert.Null(exchange.Error);
    }

    [Fact]
    public void RstStreamAndFlush_EmitIncompleteExchanges()
    {
        var codec = new Http2ClientCodec();
        var reset = Join(
            Preface,
            Frame(TypeHeaders, FlagEndHeaders | FlagEndStream, 1, [0x82, 0x87, 0x84]),
            Frame(TypeRstStream, 0, 1, [0, 0, 0, 8])); // CANCEL
        var resetExchange = Assert.Single(codec.Append(Http2Direction.Request, reset, Epoch));
        Assert.Equal("rst-stream(8)", resetExchange.Error);
        Assert.Null(resetExchange.Response);

        var pending = Join(
            Frame(TypeHeaders, FlagEndHeaders | FlagEndStream, 3, [0x82, 0x87, 0x84]),
            Frame(TypeHeaders, FlagEndHeaders, 5, [0x82, 0x87, 0x84]));
        Assert.Empty(codec.Append(Http2Direction.Request, pending, Epoch.AddMilliseconds(10)));
        var incomplete = codec.Append(Http2Direction.Response, Frame(TypeHeaders, FlagEndHeaders, 5, [0x88]), Epoch.AddMilliseconds(20));
        Assert.Empty(incomplete);

        var flushed = codec.Flush();
        Assert.Equal(2, flushed.Count);
        Assert.All(flushed, item => Assert.Equal(ExchangeOrigin.Proxy, item.Origin));
        var noResponse = Assert.Single(flushed, item => item.StreamId == 3);
        Assert.Equal("no-response", noResponse.Error);
        Assert.Null(noResponse.Response);
        var partial = Assert.Single(flushed, item => item.StreamId == 5);
        Assert.Equal("response-incomplete", partial.Error);
        Assert.Equal(200, partial.Response!.StatusCode);
        Assert.False(partial.Response.IsComplete);
        Assert.Empty(codec.Flush());
    }

    [Fact]
    public void Append_MissingOrMismatchedPreface_SetsErrorAndStopsParsing()
    {
        var codec = new Http2ClientCodec();
        var plaintext = Encoding.ASCII.GetBytes("GET / HTTP/1.1\r\nHost: example.com\r\n\r\n");
        Assert.Empty(codec.Append(Http2Direction.Request, plaintext, Epoch));
        Assert.True(codec.Failed);
        Assert.Contains("前言", codec.Error, StringComparison.Ordinal);
        Assert.Empty(codec.Append(Http2Direction.Request, Frame(TypeHeaders, FlagEndHeaders, 1, [0x82]), Epoch));
        Assert.Equal(0, codec.Frames);

        var truncated = new Http2ClientCodec();
        Assert.Empty(truncated.Append(Http2Direction.Request, Preface.AsMemory(0, 10), Epoch));
        Assert.False(truncated.Failed);
        Assert.Null(truncated.Error);
    }

    [Fact]
    public void Append_InvalidFrames_SetError()
    {
        var oversized = new Http2ClientCodec(new Http2CodecOptions(MaxFrameBytes: 16));
        var bigHeader = new byte[] { 0x00, 0x00, 0x11, TypeData, 0x00, 0x00, 0x00, 0x00, 0x01 };
        Assert.Empty(oversized.Append(Http2Direction.Request, Join(Preface, bigHeader), Epoch));
        Assert.True(oversized.Failed);
        Assert.Contains("帧长度超限", oversized.Error, StringComparison.Ordinal);

        var badSettings = new Http2ClientCodec();
        var settings = Frame(TypeSettings, 0, 0, [0x00, 0x05, 0x00, 0x00, 0x00, 0x64]); // MAX_FRAME_SIZE=100
        Assert.Empty(badSettings.Append(Http2Direction.Request, Join(Preface, settings), Epoch));
        Assert.True(badSettings.Failed);
        Assert.Contains("SETTINGS_MAX_FRAME_SIZE", badSettings.Error, StringComparison.Ordinal);

        var badHpack = new Http2ClientCodec();
        var headers = Frame(TypeHeaders, FlagEndHeaders | FlagEndStream, 1, [0xFF]);
        Assert.Empty(badHpack.Append(Http2Direction.Request, Join(Preface, headers), Epoch));
        Assert.True(badHpack.Failed);
        Assert.Contains("HPACK", badHpack.Error, StringComparison.Ordinal);
        Assert.Equal(0, badHpack.OpenStreams);
    }

    [Fact]
    public void Append_IgnoresControlAndUnknownFrames()
    {
        var codec = new Http2ClientCodec();
        var control = Join(
            Preface,
            Frame(TypeSettings, 0, 0, []),
            Frame(TypeSettings, FlagAck, 0, []),
            Frame(TypePing, 0, 0, [1, 2, 3, 4, 5, 6, 7, 8]),
            Frame(TypeWindowUpdate, 0, 0, [0, 0, 0, 100]),
            Frame(TypePriority, 0, 1, [0, 0, 0, 0, 15]),
            Frame(0xFA, 0, 0, [9, 9, 9]),
            Frame(TypeGoAway, 0, 0, [0, 0, 0, 0, 0, 0, 0, 0]),
            Frame(TypeHeaders, FlagEndHeaders | FlagEndStream, 1, [0x82, 0x87, 0x84]));
        Assert.Empty(codec.Append(Http2Direction.Request, control, Epoch));
        var completed = codec.Append(
            Http2Direction.Response,
            Frame(TypeHeaders, FlagEndHeaders | FlagEndStream, 1, [0x88]),
            Epoch.AddMilliseconds(5));
        var exchange = Assert.Single(completed);
        Assert.Equal(200, exchange.Response!.StatusCode);
        Assert.Null(codec.Error);
        Assert.False(codec.Failed);
        Assert.Equal(9, codec.Frames);
    }

    [Fact]
    public async Task WriteResponseAsync_EmitsHeadersAndData_AndObserverCompletesExchange()
    {
        var ct = TestContext.Current.CancellationToken;
        var codec = new Http2ClientCodec(connection: Connection);
        var request = Join(Preface, Frame(TypeHeaders, FlagEndHeaders | FlagEndStream, 1, [0x82, 0x87, 0x84]));
        Assert.Empty(codec.Append(Http2Direction.Request, request, Epoch));

        var headers = new HttpHeaders();
        headers.Set("Content-Type", "text/plain");
        headers.Set("X-Trace", "abc");
        var body = new byte[40000];
        for (var i = 0; i < body.Length; i++)
        {
            body[i] = (byte)(i % 251);
        }

        var response = new HttpResponseData(200, "OK", "2.0", headers, new BodyPayload(body, "text/plain"), Epoch, true);
        using var target = new MemoryStream();
        await codec.WriteResponseAsync(target, 1, response, ct);
        var bytes = target.ToArray();

        var frames = ParseFrames(bytes);
        Assert.Equal(4, frames.Count);
        Assert.Equal(TypeHeaders, frames[0].Type);
        Assert.Equal(FlagEndHeaders, frames[0].Flags);
        Assert.Equal(1, frames[0].StreamId);
        var decoded = new HpackDecoder().Decode(frames[0].Payload);
        Assert.Equal((":status", "200"), decoded[0]);
        Assert.Contains(("content-type", "text/plain"), decoded);
        Assert.Contains(("x-trace", "abc"), decoded);
        int[] expectedSizes = [16384, 16384, 7232];
        Assert.Equal(expectedSizes, frames.Skip(1).Select(frame => frame.Payload.Length));
        Assert.All(frames.Skip(1), frame => Assert.Equal(TypeData, frame.Type));
        Assert.Equal(0, frames[1].Flags);
        Assert.Equal(0, frames[2].Flags);
        Assert.Equal(FlagEndStream, frames[3].Flags);

        var completed = codec.Append(Http2Direction.Response, bytes, Epoch.AddMilliseconds(10));
        var exchange = Assert.Single(completed);
        Assert.Equal("http/2", exchange.Protocol);
        Assert.Equal(ExchangeOrigin.Proxy, exchange.Origin);
        Assert.Equal(200, exchange.Response!.StatusCode);
        Assert.True(exchange.Response.IsComplete);
        Assert.Equal(body, exchange.Response.Body.Raw.ToArray());
        Assert.Equal("text/plain", exchange.Response.Body.ContentType);
        Assert.Equal("abc", exchange.Response.Headers.Get("x-trace"));
        Assert.Null(codec.Error);
        Assert.Equal(0, codec.OpenStreams);
    }

    [Fact]
    public async Task WriteResponseAsync_EmptyBody_EndsStreamOnHeaders()
    {
        var ct = TestContext.Current.CancellationToken;
        var codec = new Http2ClientCodec();
        var request = Join(Preface, Frame(TypeHeaders, FlagEndHeaders | FlagEndStream, 1, [0x82, 0x87, 0x84]));
        Assert.Empty(codec.Append(Http2Direction.Request, request, Epoch));

        var response = new HttpResponseData(204, string.Empty, "2.0", new HttpHeaders(), BodyPayload.Empty, Epoch, true);
        using var target = new MemoryStream();
        await codec.WriteResponseAsync(target, 1, response, ct);
        var bytes = target.ToArray();

        var frame = Assert.Single(ParseFrames(bytes));
        Assert.Equal(TypeHeaders, frame.Type);
        Assert.Equal(FlagEndHeaders | FlagEndStream, frame.Flags);

        var exchange = Assert.Single(codec.Append(Http2Direction.Response, bytes, Epoch.AddMilliseconds(1)));
        Assert.Equal(204, exchange.Response!.StatusCode);
        Assert.True(exchange.Response.IsComplete);
        Assert.Equal(0, exchange.Response.Body.RawLength);
        Assert.Null(exchange.Error);
    }

    [Fact]
    public async Task WriteResponseAsync_RespectsPeerMaxFrameSize_AndSplitsHeaderBlock()
    {
        var ct = TestContext.Current.CancellationToken;
        var codec = new Http2ClientCodec();
        var settings = Frame(TypeSettings, 0, 0, [0x00, 0x05, 0x00, 0x00, 0x4E, 0x20]); // MAX_FRAME_SIZE = 20000
        var request = Join(Preface, settings, Frame(TypeHeaders, FlagEndHeaders | FlagEndStream, 1, [0x82, 0x87, 0x84]));
        Assert.Empty(codec.Append(Http2Direction.Request, request, Epoch));

        var headers = new HttpHeaders();
        headers.Set("X-Big", new string('a', 30000));
        var response = new HttpResponseData(200, "OK", "2.0", headers, new BodyPayload(new byte[50000]), Epoch, true);
        using var target = new MemoryStream();
        await codec.WriteResponseAsync(target, 1, response, ct);
        var bytes = target.ToArray();

        var frames = ParseFrames(bytes);
        Assert.Equal(5, frames.Count);
        Assert.Equal(TypeHeaders, frames[0].Type);
        Assert.Equal(20000, frames[0].Payload.Length);
        Assert.Equal(0, frames[0].Flags);
        Assert.Equal(TypeContinuation, frames[1].Type);
        Assert.Equal(FlagEndHeaders, frames[1].Flags);
        Assert.True(frames[1].Payload.Length is > 0 and <= 20000);
        Assert.Equal(TypeData, frames[2].Type);
        Assert.Equal(20000, frames[2].Payload.Length);
        Assert.Equal(0, frames[2].Flags);
        Assert.Equal(TypeData, frames[3].Type);
        Assert.Equal(20000, frames[3].Payload.Length);
        Assert.Equal(0, frames[3].Flags);
        Assert.Equal(TypeData, frames[4].Type);
        Assert.Equal(10000, frames[4].Payload.Length);
        Assert.Equal(FlagEndStream, frames[4].Flags);

        var exchange = Assert.Single(codec.Append(Http2Direction.Response, bytes, Epoch.AddMilliseconds(10)));
        Assert.Equal(30000, exchange.Response!.Headers.Get("x-big")!.Length);
        Assert.Equal(50000, exchange.Response.Body.RawLength);
        Assert.Null(codec.Error);
    }

    [Fact]
    public async Task WriteResponseAsync_FiltersConnectionHeadersAndLowercasesNames()
    {
        var ct = TestContext.Current.CancellationToken;
        var codec = new Http2ClientCodec();
        var headers = new HttpHeaders();
        headers.Set("Connection", "keep-alive");
        headers.Set("Keep-Alive", "timeout=5");
        headers.Set("Transfer-Encoding", "chunked");
        headers.Set("Upgrade", "h2c");
        headers.Set("Proxy-Connection", "keep-alive");
        headers.Add("TE", "gzip");
        headers.Add("TE", "trailers");
        headers.Set("X-Custom", "Value");
        headers.Set("Content-Length", "2");
        var response = new HttpResponseData(200, "OK", "2.0", headers, new BodyPayload(Encoding.ASCII.GetBytes("ok")), Epoch, true);

        using var target = new MemoryStream();
        await codec.WriteResponseAsync(target, 1, response, ct);
        var frames = ParseFrames(target.ToArray());
        var decoded = new HpackDecoder().Decode(frames[0].Payload);

        Assert.Equal((":status", "200"), decoded[0]);
        Assert.Contains(("x-custom", "Value"), decoded);
        Assert.Contains(("content-length", "2"), decoded);
        Assert.Contains(("te", "trailers"), decoded);
        Assert.DoesNotContain(decoded, header => header.Name is "connection" or "keep-alive" or "transfer-encoding" or "upgrade" or "proxy-connection");
        Assert.DoesNotContain(decoded, header => header.Name == "te" && header.Value == "gzip");
        Assert.All(decoded, header => Assert.Equal(header.Name.ToLowerInvariant(), header.Name));
        Assert.Equal(TypeData, frames[1].Type);
        Assert.Equal(FlagEndStream, frames[1].Flags);
    }

    [Fact]
    public async Task WriteResponseAsync_AndWriteRstStreamAsync_RejectInvalidArguments()
    {
        var ct = TestContext.Current.CancellationToken;
        var codec = new Http2ClientCodec();
        var response = new HttpResponseData(200, "OK", "2.0", new HttpHeaders(), BodyPayload.Empty, Epoch, true);
        using var target = new MemoryStream();

        await Assert.ThrowsAsync<ArgumentNullException>(() => codec.WriteResponseAsync(null!, 1, response, ct).AsTask());
        await Assert.ThrowsAsync<ArgumentNullException>(() => codec.WriteResponseAsync(target, 1, null!, ct).AsTask());
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => codec.WriteResponseAsync(target, 0, response, ct).AsTask());
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => codec.WriteResponseAsync(target, 1, response with { StatusCode = 99 }, ct).AsTask());
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => codec.WriteResponseAsync(target, 1, response with { StatusCode = 1000 }, ct).AsTask());
        await Assert.ThrowsAsync<ArgumentNullException>(() => Http2ClientCodec.WriteRstStreamAsync(null!, 1, 8, ct).AsTask());
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Http2ClientCodec.WriteRstStreamAsync(target, 0, 8, ct).AsTask());
        Assert.Empty(target.ToArray());
    }

    [Fact]
    public async Task WriteRstStreamAsync_EmitsResetFrame_ObserverReportsRstStream()
    {
        var ct = TestContext.Current.CancellationToken;
        var codec = new Http2ClientCodec();
        var request = Join(Preface, Frame(TypeHeaders, FlagEndHeaders | FlagEndStream, 1, [0x82, 0x87, 0x84]));
        Assert.Empty(codec.Append(Http2Direction.Request, request, Epoch));

        using var target = new MemoryStream();
        await Http2ClientCodec.WriteRstStreamAsync(target, 1, 8, ct);
        var bytes = target.ToArray();

        Assert.Equal(13, bytes.Length);
        Assert.Equal(TypeRstStream, bytes[3]);
        Assert.Equal(0, bytes[4]);
        Assert.Equal(1, bytes[8]);
        byte[] errorCode = [0, 0, 0, 8];
        Assert.Equal(errorCode, bytes.AsSpan(9).ToArray());

        var exchange = Assert.Single(codec.Append(Http2Direction.Response, bytes, Epoch.AddMilliseconds(5)));
        Assert.Equal("rst-stream(8)", exchange.Error);
        Assert.Null(exchange.Response);
        Assert.Equal(1, exchange.StreamId);
        Assert.Equal(0, codec.OpenStreams);
    }

    private static List<(byte Type, byte Flags, int StreamId, byte[] Payload)> ParseFrames(byte[] data)
    {
        var frames = new List<(byte Type, byte Flags, int StreamId, byte[] Payload)>();
        var offset = 0;
        while (offset + 9 <= data.Length)
        {
            var length = (data[offset] << 16) | (data[offset + 1] << 8) | data[offset + 2];
            var type = data[offset + 3];
            var flags = data[offset + 4];
            var streamId = ((data[offset + 5] & 0x7f) << 24) | (data[offset + 6] << 16) | (data[offset + 7] << 8) | data[offset + 8];
            Assert.True(offset + 9 + length <= data.Length);
            frames.Add((type, flags, streamId, data.AsSpan(offset + 9, length).ToArray()));
            offset += 9 + length;
        }

        Assert.Equal(data.Length, offset);
        return frames;
    }

    private static byte[] Frame(byte type, byte flags, int streamId, ReadOnlySpan<byte> payload)
    {
        var frame = new byte[9 + payload.Length];
        frame[0] = (byte)(payload.Length >> 16);
        frame[1] = (byte)(payload.Length >> 8);
        frame[2] = (byte)payload.Length;
        frame[3] = type;
        frame[4] = flags;
        frame[5] = (byte)((streamId >> 24) & 0x7f);
        frame[6] = (byte)(streamId >> 16);
        frame[7] = (byte)(streamId >> 8);
        frame[8] = (byte)streamId;
        payload.CopyTo(frame.AsSpan(9));
        return frame;
    }

    private static byte[] LiteralHeader(string name, string value, bool index = false)
    {
        var nameBytes = Encoding.ASCII.GetBytes(name);
        var valueBytes = Encoding.ASCII.GetBytes(value);
        var result = new List<byte> { index ? (byte)0x40 : (byte)0x00, (byte)nameBytes.Length };
        result.AddRange(nameBytes);
        result.Add((byte)valueBytes.Length);
        result.AddRange(valueBytes);
        return [.. result];
    }

    private static byte[] LiteralIndexedName(int nameIndex, string value)
    {
        var valueBytes = Encoding.ASCII.GetBytes(value);
        var result = new List<byte> { (byte)nameIndex, (byte)valueBytes.Length };
        result.AddRange(valueBytes);
        return [.. result];
    }

    private static byte[] Join(params byte[][] parts)
    {
        var length = 0;
        foreach (var part in parts)
        {
            length += part.Length;
        }

        var result = new byte[length];
        var offset = 0;
        foreach (var part in parts)
        {
            Buffer.BlockCopy(part, 0, result, offset, part.Length);
            offset += part.Length;
        }

        return result;
    }
}
