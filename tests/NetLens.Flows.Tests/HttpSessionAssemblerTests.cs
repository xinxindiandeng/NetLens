namespace NetLens.Flows.Tests;

using System.IO.Compression;
using System.Net;
using System.Text;
using NetLens.Kernel.Models;
using NetLens.Modules.Flows;
using Xunit;

public sealed class HttpSessionAssemblerTests
{
    private static readonly DateTimeOffset Epoch = new(2026, 2, 1, 8, 0, 0, TimeSpan.Zero);
    private static readonly FlowKey Key = new(
        ProtocolId.Tcp,
        IPAddress.Parse("10.0.0.1"),
        12345,
        IPAddress.Parse("10.0.0.2"),
        80);

    [Fact]
    public void Assemble_SingleRequestResponse_PairsExchangeWithTimingAndEndpoints()
    {
        var assembler = new HttpSessionAssembler();
        assembler.BeginFlow(7, Key);
        assembler.OnStreamData(7, FlowDirection.Forward, Ascii("GET /hello?x=1 HTTP/1.1\r\nHost: example.com\r\n\r\n"), Epoch);
        assembler.OnStreamData(7, FlowDirection.Reverse, Ascii("HTTP/1.1 200 OK\r\nContent-Type: text/plain; charset=utf-8\r\nContent-Length: 5\r\n\r\nhello"), Epoch.AddMilliseconds(20));

        var exchanges = assembler.FlushIncomplete(7);

        var exchange = Assert.Single(exchanges);
        Assert.Equal(7, exchange.FlowId);
        Assert.Equal("http/1.1", exchange.Protocol);
        Assert.Equal("GET", exchange.Request.Method);
        Assert.Equal("/hello", exchange.Request.Path);
        Assert.Equal("x=1", exchange.Request.QueryString);
        Assert.Equal("example.com", exchange.Request.Host);
        Assert.Equal("http://example.com/hello?x=1", exchange.Request.Url.ToString());
        var response = exchange.Response!;
        Assert.Equal(200, response.StatusCode);
        Assert.Equal("OK", response.ReasonPhrase);
        Assert.Equal("hello", response.Body.AsText());
        Assert.Equal("text/plain", response.Body.ContentType);
        Assert.Equal("utf-8", response.Body.Charset);
        Assert.Equal(20, exchange.Timing.TimeToFirstByte!.Value.TotalMilliseconds);
        Assert.Equal(20, exchange.Timing.Total!.Value.TotalMilliseconds);
        Assert.Equal("10.0.0.1:12345", exchange.Connection!.Client.ToString());
        Assert.Equal("10.0.0.2:80", exchange.Connection.Server.ToString());
        Assert.Null(exchange.Error);
        Assert.Empty(assembler.FlushIncomplete(7));
    }

    [Fact]
    public void Assemble_OriginFormOnPort443_DefaultsSchemeToHttps()
    {
        var tlsKey = new FlowKey(
            ProtocolId.Tcp,
            IPAddress.Parse("10.0.0.1"),
            50001,
            IPAddress.Parse("10.0.0.2"),
            443);
        var assembler = new HttpSessionAssembler();
        assembler.BeginFlow(5, tlsKey);
        assembler.OnStreamData(5, FlowDirection.Forward, Ascii("GET / HTTP/1.1\r\nHost: example.com\r\n\r\n"), Epoch);
        assembler.OnStreamData(5, FlowDirection.Reverse, Ascii("HTTP/1.1 200 OK\r\nContent-Length: 0\r\n\r\n"), Epoch.AddMilliseconds(5));

        var exchange = Assert.Single(assembler.FlushIncomplete(5));

        // MITM 解密的明文请求行是源站形式（GET / HTTP/1.1），按 443 端口推断为 https。
        Assert.Equal("https", exchange.Request.Scheme);
        Assert.Equal("https://example.com/", exchange.Request.Url.ToString());
    }

    [Fact]
    public void Assemble_PipelinedRequests_PairsResponsesInOrder()
    {
        var assembler = new HttpSessionAssembler();
        assembler.BeginFlow(1, Key);
        assembler.OnStreamData(1, FlowDirection.Forward, Ascii("GET /a HTTP/1.1\r\nHost: h\r\n\r\nGET /b HTTP/1.1\r\nHost: h\r\n\r\n"), Epoch);
        assembler.OnStreamData(1, FlowDirection.Reverse, Ascii("HTTP/1.1 200 OK\r\nContent-Length: 1\r\n\r\nAHTTP/1.1 201 Created\r\nContent-Length: 0\r\n\r\n"), Epoch.AddMilliseconds(10));

        var exchanges = assembler.FlushIncomplete(1);

        Assert.Equal(2, exchanges.Count);
        Assert.Equal("/a", exchanges[0].Request.Path);
        Assert.Equal(200, exchanges[0].Response!.StatusCode);
        Assert.Equal("A", exchanges[0].Response!.Body.AsText());
        Assert.Equal("/b", exchanges[1].Request.Path);
        Assert.Equal(201, exchanges[1].Response!.StatusCode);
        Assert.Equal("Created", exchanges[1].Response!.ReasonPhrase);
    }

    [Fact]
    public void Assemble_ChunkedResponseAndSplitChunks_DecodesBody()
    {
        var assembler = new HttpSessionAssembler();
        assembler.BeginFlow(2, Key);
        var request = Ascii("GET /chunk HTTP/1.1\r\nHost: h\r\n\r\n");
        assembler.OnStreamData(2, FlowDirection.Forward, request.AsMemory()[..10], Epoch);
        assembler.OnStreamData(2, FlowDirection.Forward, request.AsMemory()[10..], Epoch.AddMilliseconds(1));
        var response = Ascii("HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\n\r\n4\r\nWiki\r\n5\r\npedia\r\n0\r\n\r\n");
        assembler.OnStreamData(2, FlowDirection.Reverse, response.AsMemory()[..30], Epoch.AddMilliseconds(5));
        assembler.OnStreamData(2, FlowDirection.Reverse, response.AsMemory()[30..], Epoch.AddMilliseconds(8));

        var exchanges = assembler.FlushIncomplete(2);

        var exchange = Assert.Single(exchanges);
        Assert.Equal("Wikipedia", exchange.Response!.Body.AsText());
        Assert.True(exchange.Response.IsComplete);
        Assert.Equal(5, exchange.Timing.TimeToFirstByte!.Value.TotalMilliseconds);
    }

    [Fact]
    public void Assemble_RequestWithoutResponse_FlushedAsIncomplete()
    {
        var assembler = new HttpSessionAssembler();
        assembler.BeginFlow(3, Key);
        assembler.OnStreamData(3, FlowDirection.Forward, Ascii("GET /only HTTP/1.1\r\nHost: h\r\n\r\n"), Epoch);

        var exchanges = assembler.FlushIncomplete(3);

        var exchange = Assert.Single(exchanges);
        Assert.Null(exchange.Response);
        Assert.Equal("no-response", exchange.Error);
        Assert.Equal("/only", exchange.Request.Path);
    }

    [Fact]
    public void Assemble_NonHttpFlow_IsIgnored()
    {
        var assembler = new HttpSessionAssembler();
        assembler.BeginFlow(4, Key);
        assembler.OnStreamData(4, FlowDirection.Forward, Ascii("SSH-2.0-OpenSSH_9.0\r\n"), Epoch);

        Assert.Empty(assembler.FlushIncomplete(4));
    }

    [Fact]
    public void Assemble_AbsoluteFormTargetAndHeadResponse()
    {
        var assembler = new HttpSessionAssembler();
        assembler.BeginFlow(5, Key);
        assembler.OnStreamData(5, FlowDirection.Forward, Ascii("HEAD http://proxy.example:8080/status?full=1 HTTP/1.1\r\nHost: proxy.example:8080\r\n\r\n"), Epoch);
        assembler.OnStreamData(5, FlowDirection.Reverse, Ascii("HTTP/1.1 200 OK\r\nContent-Length: 999\r\n\r\n"), Epoch.AddMilliseconds(2));

        var exchanges = assembler.FlushIncomplete(5);

        var exchange = Assert.Single(exchanges);
        Assert.Equal("HEAD", exchange.Request.Method);
        Assert.Equal("proxy.example:8080", exchange.Request.Host);
        Assert.Equal("/status", exchange.Request.Path);
        Assert.Equal("full=1", exchange.Request.QueryString);
        Assert.Equal("http://proxy.example:8080/status?full=1", exchange.Request.Url.ToString());
        Assert.Equal(200, exchange.Response!.StatusCode);
        Assert.Equal(0, exchange.Response.Body.RawLength);
    }

    [Fact]
    public void Assemble_WebSocketUpgrade_AggregatesFragmentsAndUnmasksClientFrames()
    {
        var assembler = new HttpSessionAssembler();
        assembler.BeginFlow(8, Key);
        assembler.OnStreamData(8, FlowDirection.Forward, Ascii(
            "GET /ws HTTP/1.1\r\nHost: ws.example\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n" +
            "Sec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==\r\nSec-WebSocket-Version: 13\r\n\r\n"), Epoch);
        assembler.OnStreamData(8, FlowDirection.Reverse, Ascii(
            "HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n\r\n"), Epoch.AddMilliseconds(10));

        // 服务端：文本消息拆成两个帧（FIN=0 + continuation FIN=1），头与负载分两次到达。
        var text = Frame(0x1, final: false, Encoding.UTF8.GetBytes("hel"), masked: false)
            .Concat(Frame(0x0, final: true, Encoding.UTF8.GetBytes("lo"), masked: false))
            .ToArray();
        assembler.OnStreamData(8, FlowDirection.Reverse, text.AsMemory()[..3], Epoch.AddMilliseconds(20));
        assembler.OnStreamData(8, FlowDirection.Reverse, text.AsMemory()[3..], Epoch.AddMilliseconds(25));

        // 客户端：带掩码的文本帧，需还原出 "hi"。
        assembler.OnStreamData(8, FlowDirection.Forward, Frame(0x1, true, Encoding.UTF8.GetBytes("hi"), masked: true), Epoch.AddMilliseconds(30));

        var exchanges = assembler.FlushIncomplete(8);

        Assert.Equal(3, exchanges.Count);
        Assert.Equal("http/1.1", exchanges[0].Protocol);
        Assert.Equal(101, exchanges[0].Response!.StatusCode);
        Assert.Equal("websocket", exchanges[1].Protocol);
        Assert.Equal("WS-IN", exchanges[1].Request.Method);
        Assert.Equal("hello", exchanges[1].Request.Body.AsText());
        Assert.Equal("2", exchanges[1].Request.Headers.Get("Sec-WebSocket-Frames"));
        Assert.Equal("Text", exchanges[1].Request.Headers.Get("Sec-WebSocket-Opcode"));
        Assert.Equal("websocket", exchanges[2].Protocol);
        Assert.Equal("WS", exchanges[2].Request.Method);
        Assert.Equal("hi", exchanges[2].Request.Body.AsText());
    }

    [Fact]
    public void Assemble_EventStream_EmitsOneExchangePerEventAndFlushesTail()
    {
        var assembler = new HttpSessionAssembler();
        assembler.BeginFlow(9, Key);
        assembler.OnStreamData(9, FlowDirection.Forward, Ascii("GET /events HTTP/1.1\r\nHost: sse.example\r\nAccept: text/event-stream\r\n\r\n"), Epoch);
        assembler.OnStreamData(9, FlowDirection.Reverse, Ascii(
            "HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nCache-Control: no-cache\r\n\r\n"), Epoch.AddMilliseconds(10));
        assembler.OnStreamData(9, FlowDirection.Reverse, Ascii(
            ": ping\nevent: tick\ndata: line1\ndata: line2\nid: 42\n\n" +
            "data: big\r\n\r\n"), Epoch.AddMilliseconds(20));

        var exchanges = assembler.FlushIncomplete(9);

        Assert.Equal(3, exchanges.Count);
        Assert.Equal(200, exchanges[0].Response!.StatusCode);
        Assert.Equal("sse", exchanges[1].Protocol);
        Assert.Equal("tick", exchanges[1].Request.Headers.Get("Event-Name"));
        Assert.Equal("42", exchanges[1].Request.Headers.Get("Last-Event-ID"));
        Assert.Equal("line1\nline2", exchanges[1].Request.Body.AsText());
        Assert.Equal("sse", exchanges[2].Protocol);
        Assert.Equal("big", exchanges[2].Request.Body.AsText());
    }

    [Fact]
    public void Assemble_CloseFrame_DecodesStatusCodeAndReason()
    {
        var assembler = new HttpSessionAssembler();
        assembler.BeginFlow(11, Key);
        assembler.OnStreamData(11, FlowDirection.Forward, Ascii(
            "GET /ws HTTP/1.1\r\nHost: ws.example\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n\r\n"), Epoch);
        assembler.OnStreamData(11, FlowDirection.Reverse, Ascii(
            "HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n\r\n"), Epoch.AddMilliseconds(5));
        assembler.OnStreamData(
            11,
            FlowDirection.Reverse,
            Frame(0x8, true, [0x03, 0xe8, .. Encoding.UTF8.GetBytes("bye")], masked: false),
            Epoch.AddMilliseconds(10));

        var exchange = assembler.FlushIncomplete(11).Last(item => item.Protocol == "websocket");
        Assert.Equal("Close", exchange.Request.Headers.Get("Sec-WebSocket-Opcode"));
        Assert.Equal("1000", exchange.Request.Headers.Get("Sec-WebSocket-Close-Code"));
        Assert.Equal("bye", exchange.Request.Headers.Get("Sec-WebSocket-Close-Reason"));
    }

    [Fact]
    public void Assemble_PerMessageDeflate_DecompressesWithContextTakeover()
    {
        var assembler = NegotiatedDeflateFlow(12, "permessage-deflate");
        var (first, second) = CompressWithSharedContext("hello", "world");

        assembler.OnStreamData(12, FlowDirection.Reverse, Frame(0x1, true, first, masked: false, compressed: true), Epoch.AddMilliseconds(10));
        assembler.OnStreamData(12, FlowDirection.Reverse, Frame(0x1, true, second, masked: false, compressed: true), Epoch.AddMilliseconds(20));

        var messages = assembler.FlushIncomplete(12).Where(item => item.Protocol == "websocket").ToList();
        Assert.Equal(2, messages.Count);
        Assert.Equal("hello", messages[0].Request.Body.AsText());
        Assert.Equal("true", messages[0].Request.Headers.Get("Sec-WebSocket-Compressed"));
        Assert.Null(messages[0].Request.Headers.Get("Sec-WebSocket-Decompress-Error"));
        Assert.Equal("world", messages[1].Request.Body.AsText());
    }

    [Fact]
    public void Assemble_PerMessageDeflateWithoutTakeover_EachMessageIndependent()
    {
        var assembler = NegotiatedDeflateFlow(13, "permessage-deflate; server_no_context_takeover; client_no_context_takeover");

        assembler.OnStreamData(13, FlowDirection.Reverse, Frame(0x1, true, CompressSingle("hello"), masked: false, compressed: true), Epoch.AddMilliseconds(10));
        assembler.OnStreamData(13, FlowDirection.Reverse, Frame(0x1, true, CompressSingle("world"), masked: false, compressed: true), Epoch.AddMilliseconds(20));

        var messages = assembler.FlushIncomplete(13).Where(item => item.Protocol == "websocket").ToList();
        Assert.Equal("hello", messages[0].Request.Body.AsText());
        Assert.Equal("world", messages[1].Request.Body.AsText());
    }

    [Fact]
    public void Assemble_MalformedDeflate_KeepsRawBytesAndMarksError()
    {
        var assembler = NegotiatedDeflateFlow(14, "permessage-deflate; server_no_context_takeover");

        // 0x1f 的 BTYPE=11 是保留块类型，解压必然失败。
        assembler.OnStreamData(14, FlowDirection.Reverse, Frame(0x1, true, [0x1f], masked: false, compressed: true), Epoch.AddMilliseconds(10));

        var message = assembler.FlushIncomplete(14).Last(item => item.Protocol == "websocket");
        Assert.NotNull(message.Request.Headers.Get("Sec-WebSocket-Decompress-Error"));
        Assert.Equal("true", message.Request.Headers.Get("Sec-WebSocket-Compressed"));
        Assert.Equal(1, message.Request.Body.RawLength);
    }

    private static HttpSessionAssembler NegotiatedDeflateFlow(long flowId, string extensions)
    {
        var assembler = new HttpSessionAssembler();
        assembler.BeginFlow(flowId, Key);
        assembler.OnStreamData(flowId, FlowDirection.Forward, Ascii(
            "GET /ws HTTP/1.1\r\nHost: ws.example\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n" +
            $"Sec-WebSocket-Extensions: {extensions}\r\n\r\n"), Epoch);
        assembler.OnStreamData(flowId, FlowDirection.Reverse, Ascii(
            "HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n" +
            $"Sec-WebSocket-Extensions: {extensions}\r\n\r\n"), Epoch.AddMilliseconds(5));
        return assembler;
    }

    /// <summary>用同一个压缩器连续压缩两条消息（上下文接管），返回值已去掉 4 字节同步刷新标记。</summary>
    private static (byte[] First, byte[] Second) CompressWithSharedContext(string first, string second)
    {
        using var output = new MemoryStream();
        using (var deflate = new DeflateStream(output, CompressionLevel.Optimal, leaveOpen: true))
        {
            deflate.Write(Encoding.UTF8.GetBytes(first));
            deflate.Flush();
            var firstBytes = TrimSyncFlush(output.ToArray(), 0);
            deflate.Write(Encoding.UTF8.GetBytes(second));
            deflate.Flush();
            var all = output.ToArray();
            return (firstBytes, TrimSyncFlush(all, firstBytes.Length + 4));
        }
    }

    private static byte[] CompressSingle(string text)
    {
        using var output = new MemoryStream();
        using var deflate = new DeflateStream(output, CompressionLevel.Optimal, leaveOpen: true);
        deflate.Write(Encoding.UTF8.GetBytes(text));
        deflate.Flush();
        // 必须在 Dispose（写入结束块）之前取快照。
        return TrimSyncFlush(output.ToArray(), 0);
    }

    private static byte[] TrimSyncFlush(byte[] data, int offset)
    {
        Assert.Equal([0x00, 0x00, 0xff, 0xff], data[^4..]);
        return data[offset..^4];
    }

    [Fact]
    public void Sse_CarriageReturnLineEndingsAndBom_AreHandledPerSpec()
    {
        var assembler = new SseEventAssembler();
        byte[] payload = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("data: a\r\rdata: b\r\n\r\n")];
        var events = assembler.Append(payload, Epoch);

        Assert.Equal(2, events.Count);
        Assert.Equal("a", events[0].Data);
        Assert.Equal("b", events[1].Data);
    }

    [Fact]
    public void Sse_RetryAndIdPersistAcrossEvents()
    {
        var assembler = new SseEventAssembler();
        var events = assembler.Append(Ascii("retry: 3000\nid: 7\ndata: first\n\nretry: 3x\ndata: second\n\n"), Epoch);

        Assert.Equal(2, events.Count);
        Assert.Equal(3000, events[0].RetryMilliseconds);
        Assert.Equal("7", events[0].Id);
        // retry/id 是连接级状态：后续事件未给出时沿用最近一次值（非纯数字的 retry 被忽略）。
        Assert.Equal(3000, events[1].RetryMilliseconds);
        Assert.Equal("7", events[1].Id);
        Assert.Null(events[1].EventName);
    }

    [Fact]
    public void Sse_BlockWithoutData_IsNotDispatchedButKeepsId()
    {
        var assembler = new SseEventAssembler();
        var events = assembler.Append(Ascii("id: 9\n\ndata: x\n\n"), Epoch);

        var single = Assert.Single(events);
        Assert.Equal("x", single.Data);
        Assert.Equal("9", single.Id);
    }

    private static byte[] Frame(byte opcode, bool final, byte[] payload, bool masked, bool compressed = false)
    {
        var frame = new List<byte> { (byte)((final ? 0x80 : 0x00) | (compressed ? 0x40 : 0x00) | opcode) };
        var maskBit = masked ? 0x80 : 0x00;
        if (payload.Length < 126)
        {
            frame.Add((byte)(maskBit | payload.Length));
        }
        else
        {
            frame.Add((byte)(maskBit | 126));
            frame.Add((byte)(payload.Length >> 8));
            frame.Add((byte)payload.Length);
        }

        if (!masked)
        {
            frame.AddRange(payload);
            return [.. frame];
        }

        byte[] mask = [0x37, 0xfa, 0x21, 0x3d];
        frame.AddRange(mask);
        for (var i = 0; i < payload.Length; i++)
        {
            frame.Add((byte)(payload[i] ^ mask[i % 4]));
        }

        return [.. frame];
    }

    private static byte[] Ascii(string text) => Encoding.ASCII.GetBytes(text);
}
