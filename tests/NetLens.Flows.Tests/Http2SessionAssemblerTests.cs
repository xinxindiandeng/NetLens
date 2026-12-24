namespace NetLens.Flows.Tests;

using System.Net;
using System.Text;
using NetLens.Kernel.Models;
using NetLens.Modules.Flows;
using Xunit;

public sealed class Http2SessionAssemblerTests
{
    private static readonly DateTimeOffset Epoch = new(2026, 2, 1, 8, 0, 0, TimeSpan.Zero);
    private static readonly FlowKey Key = new(
        ProtocolId.Tcp,
        IPAddress.Parse("10.0.0.1"),
        12345,
        IPAddress.Parse("10.0.0.2"),
        443);

    private const byte TypeData = 0x0;
    private const byte TypeHeaders = 0x1;
    private const byte FlagEndStream = 0x1;
    private const byte FlagEndHeaders = 0x4;

    [Fact]
    public void Assemble_PrefaceThenSingleStream_PairsExchange()
    {
        var assembler = new HttpSessionAssembler();
        assembler.BeginFlow(9, Key);
        var preface = Encoding.ASCII.GetBytes("PRI * HTTP/2.0\r\n\r\nSM\r\n\r\n");
        // :method GET(index 2) + :scheme https(index 7) + :path /api + :authority example.com
        byte[] requestHeaders =
        [
            0x82, 0x87,
            0x04, 0x04, (byte)'/', (byte)'a', (byte)'p', (byte)'i',
            0x01, 0x0B, .. Encoding.ASCII.GetBytes("example.com"),
        ];
        var request = Join(
            preface,
            Frame(TypeHeaders, FlagEndHeaders | FlagEndStream, 1, requestHeaders));

        assembler.OnStreamData(9, FlowDirection.Forward, request, Epoch);

        // :status 200(index 8) + content-type: text/plain
        byte[] responseHeaders =
        [
            0x88, 0x00, 0x0C, .. Encoding.ASCII.GetBytes("content-type"), 0x0A, .. Encoding.ASCII.GetBytes("text/plain"),
        ];
        var response = Join(
            Frame(TypeHeaders, FlagEndHeaders, 1, responseHeaders),
            Frame(TypeData, FlagEndStream, 1, Encoding.ASCII.GetBytes("hello")));

        assembler.OnStreamData(9, FlowDirection.Reverse, response, Epoch.AddMilliseconds(20));

        var exchange = Assert.Single(assembler.FlushIncomplete(9));
        Assert.Equal("http/2", exchange.Protocol);
        Assert.Equal(1, exchange.StreamId);
        Assert.Equal("GET", exchange.Request.Method);
        Assert.Equal("https", exchange.Request.Scheme);
        Assert.Equal("example.com", exchange.Request.Host);
        Assert.Equal("/api", exchange.Request.Path);
        Assert.Equal("2.0", exchange.Request.HttpVersion);
        Assert.Equal(200, exchange.Response!.StatusCode);
        Assert.Equal("hello", exchange.Response.Body.AsText());
        Assert.Equal("text/plain", exchange.Response.Body.ContentType);
        Assert.Equal(20, exchange.Timing.TimeToFirstByte!.Value.TotalMilliseconds);
        Assert.Null(exchange.Error);
        Assert.Equal("10.0.0.1:12345", exchange.Connection!.Client.ToString());
        Assert.Equal("10.0.0.2:443", exchange.Connection.Server.ToString());
    }

    [Fact]
    public void Assemble_HuffmanHeaderValue_DecodesPerRfc7541()
    {
        var assembler = new Http2SessionAssembler();
        // 仅请求头：:authority 使用 Huffman 编码（RFC 7541 C.4.1：f1 e3 c2 e5 f2 3a 6b a0 ab 90 f4 ff = www.example.com）
        byte[] block =
        [
            0x82, 0x87,
            0x04, 0x01, (byte)'/',
            0x01, 0x8C, 0xf1, 0xe3, 0xc2, 0xe5, 0xf2, 0x3a, 0x6b, 0xa0, 0xab, 0x90, 0xf4, 0xff,
        ];
        var completed = assembler.Append(
            1,
            FlowDirection.Forward,
            null,
            FlowDirection.Forward,
            Frame(TypeHeaders, FlagEndHeaders | FlagEndStream, 3, block),
            Epoch);
        Assert.Empty(completed);

        var exchange = Assert.Single(assembler.Flush(1, Epoch.AddSeconds(1)));
        Assert.Equal("www.example.com", exchange.Request.Host);
        Assert.Equal("/", exchange.Request.Path);
        Assert.Equal("no-response", exchange.Error);
    }

    [Fact]
    public void Assemble_SplitHeaderBlockAcrossContinuation_StillDecodes()
    {
        var assembler = new Http2SessionAssembler();
        byte[] block =
        [
            0x83,
            0x87,
            0x04, 0x01, (byte)'/',
        ];
        var headers = Frame(TypeHeaders, 0, 5, block[..2]);
        var continuation = Frame(0x9, FlagEndHeaders | FlagEndStream, 5, block[2..]);

        var completed = assembler.Append(
            2,
            FlowDirection.Forward,
            null,
            FlowDirection.Forward,
            Join(headers, continuation),
            Epoch);
        Assert.Empty(completed);

        var exchange = Assert.Single(assembler.Flush(2, Epoch.AddSeconds(1)));
        Assert.Equal("POST", exchange.Request.Method);
        Assert.Equal("https", exchange.Request.Scheme);
        Assert.Equal("/", exchange.Request.Path);
    }

    [Fact]
    public void Assemble_PaddedAndPriorityHeaders_SkipsPrefixBytes()
    {
        var assembler = new Http2SessionAssembler();
        byte[] block = [0x82, 0x87, 0x04, 0x01, (byte)'/'];
        // PADDED | PRIORITY | END_HEADERS | END_STREAM：1 字节填充长度 + 5 字节优先级 + 头部块 + 1 字节填充
        byte[] payload = [0x01, .. new byte[5], .. block, 0x00];

        assembler.Append(
            3,
            FlowDirection.Reverse,
            null,
            FlowDirection.Reverse,
            Frame(TypeHeaders, (byte)(0x8 | 0x20 | FlagEndHeaders | FlagEndStream), 7, payload),
            Epoch);

        var exchange = Assert.Single(assembler.Flush(3, Epoch.AddSeconds(1)));
        Assert.Equal("GET", exchange.Request.Method);
        Assert.Equal("/", exchange.Request.Path);
    }

    private static byte[] Frame(byte type, byte flags, uint streamId, params byte[] payload)
    {
        var frame = new byte[9 + payload.Length];
        frame[0] = (byte)(payload.Length >> 16);
        frame[1] = (byte)(payload.Length >> 8);
        frame[2] = (byte)payload.Length;
        frame[3] = type;
        frame[4] = flags;
        frame[5] = (byte)((streamId >> 24) & 0x7F);
        frame[6] = (byte)(streamId >> 16);
        frame[7] = (byte)(streamId >> 8);
        frame[8] = (byte)streamId;
        payload.CopyTo(frame, 9);
        return frame;
    }

    private static byte[] Join(params byte[][] parts)
    {
        var length = parts.Sum(part => part.Length);
        var result = new byte[length];
        var offset = 0;
        foreach (var part in parts)
        {
            part.CopyTo(result, offset);
            offset += part.Length;
        }

        return result;
    }
}
