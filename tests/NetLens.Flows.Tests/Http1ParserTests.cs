namespace NetLens.Flows.Tests;

using System.Text;
using NetLens.Modules.Flows;
using Xunit;

public sealed class Http1ParserTests
{
    [Fact]
    public void ParseRequest_WithContentLengthBody_ReturnsCompleteMessage()
    {
        var parser = new Http1MessageParser();
        const string text = "POST /submit HTTP/1.1\r\nHost: example.com\r\nContent-Length: 5\r\n\r\nhello";
        var result = parser.Parse(Encoding.ASCII.GetBytes(text));

        Assert.Equal(Http1ParseStatus.Complete, result.Status);
        var message = result.Message!;
        Assert.Equal(Http1MessageKind.Request, message.Kind);
        Assert.Equal("POST", message.Method);
        Assert.Equal("/submit", message.Target);
        Assert.Equal("HTTP/1.1", message.Version);
        Assert.Equal("example.com", message.Headers.Get("Host"));
        Assert.Equal("hello", Encoding.ASCII.GetString(message.Body));
        Assert.Equal(text.Length, message.ConsumedBytes);
        Assert.True(message.IsBodyComplete);
        Assert.False(message.IsBodyTruncated);
    }

    [Fact]
    public void ParseResponse_ChunkedBody_DecodesChunksAndTrailers()
    {
        var parser = new Http1MessageParser();
        const string text = "HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\nContent-Type: text/plain; charset=utf-8\r\n\r\n5\r\nhello\r\n6\r\n world\r\n0\r\nX-Trailer: 1\r\n\r\n";
        var result = parser.Parse(Encoding.ASCII.GetBytes(text));

        Assert.Equal(Http1ParseStatus.Complete, result.Status);
        var message = result.Message!;
        Assert.Equal(Http1MessageKind.Response, message.Kind);
        Assert.Equal(200, message.StatusCode);
        Assert.Equal("OK", message.ReasonPhrase);
        Assert.Equal("hello world", Encoding.ASCII.GetString(message.Body));
        Assert.Equal(text.Length, message.ConsumedBytes);
        Assert.True(message.IsBodyComplete);
    }

    [Fact]
    public void ParseResponse_CloseDelimitedBody_WaitsUntilEndOfStream()
    {
        var parser = new Http1MessageParser();
        var data = Encoding.ASCII.GetBytes("HTTP/1.0 200 OK\r\n\r\nabc");

        Assert.Equal(Http1ParseStatus.Incomplete, parser.Parse(data).Status);

        var complete = parser.Parse(data, endOfStream: true);
        Assert.Equal(Http1ParseStatus.Complete, complete.Status);
        Assert.Equal("abc", Encoding.ASCII.GetString(complete.Message!.Body));
    }

    [Fact]
    public void ParseResponse_NoContentStatus_HasNoBody()
    {
        var parser = new Http1MessageParser();
        const string text = "HTTP/1.1 204 No Content\r\nContent-Length: 10\r\n\r\n";
        var result = parser.Parse(Encoding.ASCII.GetBytes(text));

        Assert.Equal(Http1ParseStatus.Complete, result.Status);
        Assert.Empty(result.Message!.Body);
        Assert.Equal(text.Length, result.Message.ConsumedBytes);
    }

    [Fact]
    public void Parse_IncompleteHeaders_ReturnsIncomplete()
    {
        var parser = new Http1MessageParser();
        var result = parser.Parse(Encoding.ASCII.GetBytes("GET / HTTP/1.1\r\nHost: example"));

        Assert.Equal(Http1ParseStatus.Incomplete, result.Status);
        Assert.Null(result.Message);
    }

    [Fact]
    public void Parse_HeaderOverLimit_ReturnsError()
    {
        var parser = new Http1MessageParser(maxHeaderBytes: 64);
        var text = "GET / HTTP/1.1\r\nHost: " + new string('a', 100) + "\r\n\r\n";
        var result = parser.Parse(Encoding.ASCII.GetBytes(text));

        Assert.Equal(Http1ParseStatus.Error, result.Status);
        Assert.Contains("上限", result.Error);
    }

    [Fact]
    public void Parse_BodyOverLimit_TruncatesAndSkipsRemainingBytes()
    {
        var parser = new Http1MessageParser(maxBodyBytes: 4);
        const string text = "HTTP/1.1 200 OK\r\nContent-Length: 10\r\n\r\n0123456789";
        var result = parser.Parse(Encoding.ASCII.GetBytes(text));

        Assert.Equal(Http1ParseStatus.Complete, result.Status);
        Assert.True(result.Message!.IsBodyTruncated);
        Assert.Equal("0123", Encoding.ASCII.GetString(result.Message.Body));
        Assert.Equal(text.Length, result.Message.ConsumedBytes);
    }
}
