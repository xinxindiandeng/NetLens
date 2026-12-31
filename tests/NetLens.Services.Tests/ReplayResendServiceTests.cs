namespace NetLens.Services.Tests;

using System.Net;
using System.Net.Sockets;
using System.Text;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Rules;
using NetLens.Services.Replay;
using Xunit;

/// <summary>
/// <see cref="ReplayService.ResendRequestAsync"/>（<see cref="IReplayEngine"/> 实现）：以给定请求重放到指定端点或按 Host 解析，
/// 仅支持明文 http；发送失败/无法解析返回结构化错误而不抛异常。
/// </summary>
public sealed class ReplayResendServiceTests
{
    private static readonly DateTimeOffset Start = new(2026, 6, 10, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ResendRequestAsync_SendsRequestToExplicitEndpoint()
    {
        var ct = TestContext.Current.CancellationToken;
        using var host = new TestHost();
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var received = Task.Run(async () => await ServeOnceAsync(listener, "HTTP/1.1 200 OK\r\nContent-Type: text/plain; charset=utf-8\r\nContent-Length: 5\r\nConnection: close\r\n\r\nhello", ct), ct);

        var request = new HttpRequestData(
            "POST",
            "http",
            "api.example.com",
            "/api/v2/items",
            "page=2",
            "HTTP/1.1",
            new HttpHeaders(),
            new BodyPayload(Encoding.ASCII.GetBytes("patched"), source: BodySource.Modified),
            Start);
        request.Headers.Set("X-Token", "abc");
        var service = new ReplayService(new PacketSender(), host.Store, host.Inspection, host.Query);

        var result = await service.ResendRequestAsync(
            new ReplayResendRequest(request, new Endpoint(IPAddress.Loopback, port), new ReplayOptions()),
            ct);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Null(result.Error);
        Assert.NotNull(result.Target);
        Assert.Equal(port, result.Target!.Value.Port);
        Assert.NotNull(result.Send);
        Assert.Equal(1, result.Send!.SentCount);
        Assert.NotNull(result.Summary);
        Assert.Equal(1, result.Summary!.Requested);
        Assert.Equal(1, result.Summary.Attempted);
        Assert.Equal(1, result.Summary.Succeeded);
        Assert.Equal(0, result.Summary.Failed);
        Assert.Equal(result.Send.BytesSent, result.Summary.BytesSent);
        var text = await received;
        Assert.Contains("POST /api/v2/items?page=2 HTTP/1.1", text, StringComparison.Ordinal);
        Assert.Contains("X-Token: abc", text, StringComparison.Ordinal);
        Assert.Contains("Content-Length: 7", text, StringComparison.Ordinal);
        Assert.True(text.EndsWith("patched", StringComparison.Ordinal), text);
    }

    [Fact]
    public async Task ResendRequestAsync_DerivesTargetFromRequestHost()
    {
        var ct = TestContext.Current.CancellationToken;
        using var host = new TestHost();
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var received = Task.Run(async () => await ServeOnceAsync(listener, "HTTP/1.1 201 Created\r\nContent-Type: application/json\r\nContent-Length: 11\r\nConnection: close\r\n\r\n{\"ok\":true}", ct), ct);

        var request = new HttpRequestData("GET", "http", $"127.0.0.1:{port}", "/ping", string.Empty, "HTTP/1.1", new HttpHeaders(), BodyPayload.Empty, Start);
        var service = new ReplayService(new PacketSender(), host.Store, host.Inspection, host.Query);

        var result = await service.ResendRequestAsync(new ReplayResendRequest(request), ct);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(port, result.Target!.Value.Port);
        Assert.Equal(1, result.Summary!.Succeeded);
        Assert.NotNull(result.Response);
        Assert.Equal(201, result.Response!.StatusCode);
        Assert.Equal("Created", result.Response.ReasonPhrase);
        Assert.Equal(11, result.Response.BodyBytes);
        Assert.Contains("{\"ok\":true}", result.Response.BodyPreview, StringComparison.Ordinal);
        Assert.False(result.Response.Truncated);
        var text = await received;
        Assert.Contains("GET /ping HTTP/1.1", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ResendRequestAsync_PeerClosesWithoutResponse_StillSucceedsWithNullResponse()
    {
        var ct = TestContext.Current.CancellationToken;
        using var host = new TestHost();
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var received = Task.Run(async () =>
        {
            using var accepted = await listener.AcceptTcpClientAsync(ct);
            var stream = accepted.GetStream();
            var text = await ReadRequestAsync(stream, ct);
            // 读完请求后直接关闭，不回任何字节。
            return text;
        }, ct);

        var request = new HttpRequestData("GET", "http", "api.example.com", "/close", string.Empty, "HTTP/1.1", new HttpHeaders(), BodyPayload.Empty, Start);
        var service = new ReplayService(new PacketSender(), host.Store, host.Inspection, host.Query);

        var result = await service.ResendRequestAsync(
            new ReplayResendRequest(request, new Endpoint(IPAddress.Loopback, port), new ReplayOptions()),
            ct);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Null(result.Response);
        Assert.Contains("未回包", result.Summary!.Warning, StringComparison.Ordinal);
        Assert.Contains("GET /close HTTP/1.1", await received, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ResendRequestAsync_RejectsHttpsAndMissingHost()
    {
        var ct = TestContext.Current.CancellationToken;
        using var host = new TestHost();
        var service = new ReplayService(new PacketSender(), host.Store, host.Inspection, host.Query);

        var https = new HttpRequestData("GET", "https", "api.example.com", "/api", string.Empty, "HTTP/1.1", new HttpHeaders(), BodyPayload.Empty, Start);
        var unsupported = await service.ResendRequestAsync(new ReplayResendRequest(https), ct);
        Assert.False(unsupported.IsSuccess);
        Assert.Null(unsupported.Summary);
        Assert.Null(unsupported.Send);
        Assert.Equal(ErrorKind.Validation, unsupported.Error!.Kind);
        Assert.Equal("replay.unsupported_scheme", unsupported.Error.Code);

        var noHost = new HttpRequestData("GET", "http", string.Empty, "/api", string.Empty, "HTTP/1.1", new HttpHeaders(), BodyPayload.Empty, Start);
        var invalid = await service.ResendRequestAsync(new ReplayResendRequest(noHost), ct);
        Assert.False(invalid.IsSuccess);
        Assert.Equal(ErrorKind.Validation, invalid.Error!.Kind);
        Assert.Equal("replay.invalid_target", invalid.Error.Code);
    }

    [Fact]
    public async Task ResendRequestAsync_SenderFailure_ReturnsStructuredError()
    {
        var ct = TestContext.Current.CancellationToken;
        using var host = new TestHost();
        var service = new ReplayService(new PacketSender(), host.Store, host.Inspection, host.Query);
        var request = new HttpRequestData("GET", "http", "api.example.com", "/api", string.Empty, "HTTP/1.1", new HttpHeaders(), BodyPayload.Empty, Start);

        // 先占一个端口再释放，后续连接会被拒绝。
        var closed = new TcpListener(IPAddress.Loopback, 0);
        closed.Start();
        var port = ((IPEndPoint)closed.LocalEndpoint).Port;
        closed.Stop();

        var result = await service.ResendRequestAsync(
            new ReplayResendRequest(request, new Endpoint(IPAddress.Loopback, port), new ReplayOptions(RepeatCount: 2)),
            ct);

        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);
        Assert.Equal(ErrorKind.Network, result.Error!.Kind);
        Assert.Equal("replay.exchange_failed", result.Error.Code);
        Assert.NotNull(result.Send);
        Assert.Equal(0, result.Send!.SentCount);
        Assert.Equal(2, result.Send.FailedCount);
        Assert.NotNull(result.Summary);
        Assert.Equal(1, result.Summary!.Requested);
        Assert.Equal(0, result.Summary.Succeeded);
        Assert.Equal(1, result.Summary.Failed);
        Assert.Equal(0, result.Summary.BytesSent);
        Assert.Null(result.Response);
        Assert.Contains("重放发送失败", result.Summary.Warning, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ResendRequestAsync_DecodesChunkedBodyInPreview()
    {
        var ct = TestContext.Current.CancellationToken;
        using var host = new TestHost();
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        const string chunked = "HTTP/1.1 200 OK\r\nContent-Type: text/plain\r\nTransfer-Encoding: chunked\r\nConnection: close\r\n\r\n5\r\nhello\r\n6\r\n world\r\n0\r\n\r\n";
        var received = Task.Run(async () => await ServeOnceAsync(listener, chunked, ct), ct);

        var request = new HttpRequestData("GET", "http", $"127.0.0.1:{port}", "/chunked", string.Empty, "HTTP/1.1", new HttpHeaders(), BodyPayload.Empty, Start);
        var service = new ReplayService(new PacketSender(), host.Store, host.Inspection, host.Query);

        var result = await service.ResendRequestAsync(new ReplayResendRequest(request), ct);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(11, result.Response!.BodyBytes);
        Assert.Equal("hello world", result.Response.BodyPreview);
        Assert.False(result.Response.Truncated);
        Assert.Contains("GET /chunked HTTP/1.1", await received, StringComparison.Ordinal);
    }

    /// <summary>读一次请求（头 + 按 Content-Length 补齐正文），随后回写响应并关闭。</summary>
    private static async Task<string> ServeOnceAsync(TcpListener listener, string responseText, CancellationToken ct)
    {
        using var accepted = await listener.AcceptTcpClientAsync(ct);
        var stream = accepted.GetStream();
        var requestText = await ReadRequestAsync(stream, ct);
        await stream.WriteAsync(Encoding.ASCII.GetBytes(responseText), ct);
        await stream.FlushAsync(ct);
        return requestText;
    }

    private static async Task<string> ReadRequestAsync(NetworkStream stream, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[1024];
        int headerEnd;
        while (true)
        {
            var read = await stream.ReadAsync(chunk, ct);
            if (read == 0)
            {
                return Encoding.ASCII.GetString(buffer.ToArray());
            }

            buffer.Write(chunk, 0, read);
            var text = Encoding.ASCII.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
            headerEnd = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            if (headerEnd >= 0)
            {
                var length = ParseContentLength(text[..headerEnd]);
                while (buffer.Length < headerEnd + 4 + length)
                {
                    var more = await stream.ReadAsync(chunk, ct);
                    if (more == 0)
                    {
                        break;
                    }

                    buffer.Write(chunk, 0, more);
                }

                return Encoding.ASCII.GetString(buffer.ToArray());
            }
        }
    }

    private static int ParseContentLength(string head)
    {
        foreach (var line in head.Split("\r\n"))
        {
            if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)
                && int.TryParse(line["Content-Length:".Length..].Trim(), out var length))
            {
                return length;
            }
        }

        return 0;
    }
}
