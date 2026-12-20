namespace NetLens.Flows.Tests;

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

    private static byte[] Ascii(string text) => Encoding.ASCII.GetBytes(text);
}
