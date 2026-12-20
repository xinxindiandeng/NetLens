namespace NetLens.Services.Tests;

using System.Text;
using System.Text.Json;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Storage;
using NetLens.Services.Session;
using Xunit;

public sealed class HarExportTests : IDisposable
{
    private static readonly byte[] ClientIp = [10, 0, 0, 1];
    private static readonly byte[] ServerIp = [10, 0, 0, 2];
    private static readonly DateTimeOffset Start = new(2026, 6, 10, 9, 0, 0, TimeSpan.Zero);

    private readonly string _workspace = Path.Combine(Path.GetTempPath(), "netlens-tests", Guid.NewGuid().ToString("N"));

    public HarExportTests() => Directory.CreateDirectory(_workspace);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_workspace, recursive: true);
        }
        catch (IOException)
        {
            // 忽略清理失败。
        }
    }

    [Fact]
    public async Task ExportHar_WritesStandardHarEntriesWithHeadersBodiesQueryAndTimings()
    {
        using var host = new TestHost();
        var sessionId = await ImportAsync(host, WriteHttpPcap("http.pcap"), "har");
        var harPath = Path.Combine(_workspace, "out.har");

        var result = await host.ExportUseCase().ExecuteAsync(sessionId, harPath, ExportFormat.Har, null, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(ExportFormat.Har, result.Value!.Format);
        Assert.Equal(new FileInfo(harPath).Length, result.Value.ByteCount);
        using var document = JsonDocument.Parse(await File.ReadAllBytesAsync(harPath, CancellationToken.None));
        var log = document.RootElement.GetProperty("log");
        Assert.Equal("1.2", log.GetProperty("version").GetString());
        Assert.Equal("NetLens", log.GetProperty("creator").GetProperty("name").GetString());
        var entries = log.GetProperty("entries");
        Assert.Equal(2, entries.GetArrayLength());

        var first = entries[0];
        Assert.Equal(Start.ToString("O"), first.GetProperty("startedDateTime").GetString());
        Assert.Equal(10, first.GetProperty("time").GetDouble(), precision: 3);
        var request = first.GetProperty("request");
        Assert.Equal("GET", request.GetProperty("method").GetString());
        Assert.Equal("http://api.example.com/a?x=1&y=hello%20world", request.GetProperty("url").GetString());
        Assert.Equal("HTTP/1.1", request.GetProperty("httpVersion").GetString());
        Assert.Equal("sid", request.GetProperty("cookies")[0].GetProperty("name").GetString());
        Assert.Equal("abc", request.GetProperty("cookies")[0].GetProperty("value").GetString());
        Assert.Contains(request.GetProperty("headers").EnumerateArray(), header =>
            header.GetProperty("name").GetString() == "Host" && header.GetProperty("value").GetString() == "api.example.com");
        Assert.Equal(2, request.GetProperty("queryString").GetArrayLength());
        Assert.Equal("x", request.GetProperty("queryString")[0].GetProperty("name").GetString());
        Assert.Equal("1", request.GetProperty("queryString")[0].GetProperty("value").GetString());
        Assert.Equal("hello world", request.GetProperty("queryString")[1].GetProperty("value").GetString());

        var response = first.GetProperty("response");
        Assert.Equal(200, response.GetProperty("status").GetInt32());
        Assert.Equal("OK", response.GetProperty("statusText").GetString());
        Assert.Equal("HTTP/1.1", response.GetProperty("httpVersion").GetString());
        Assert.Equal("b", response.GetProperty("cookies")[0].GetProperty("value").GetString());
        var content = response.GetProperty("content");
        Assert.Equal(2, content.GetProperty("size").GetInt32());
        Assert.Equal("text/plain", content.GetProperty("mimeType").GetString());
        Assert.Equal("OK", content.GetProperty("text").GetString());
        Assert.Equal(10, first.GetProperty("timings").GetProperty("wait").GetDouble(), precision: 3);
        Assert.Equal("10.0.0.2", first.GetProperty("serverIPAddress").GetString());
        Assert.Equal("80", first.GetProperty("connection").GetString());
        Assert.Equal(1, first.GetProperty("_flowId").GetInt64());

        var second = entries[1];
        Assert.Equal("POST", second.GetProperty("request").GetProperty("method").GetString());
        Assert.Equal("name", second.GetProperty("request").GetProperty("postData").GetProperty("text").GetString());
        Assert.Equal(404, second.GetProperty("response").GetProperty("status").GetInt32());
        Assert.Equal("nope", second.GetProperty("response").GetProperty("content").GetProperty("text").GetString());
    }

    [Fact]
    public async Task ExportHar_NoBodiesAndMaxBodyBytes_AreRespected()
    {
        using var host = new TestHost();
        var sessionId = await ImportAsync(host, WriteHttpPcap("http.pcap"), "har-options");
        var noBodiesPath = Path.Combine(_workspace, "no-bodies.har");
        var truncatedPath = Path.Combine(_workspace, "truncated.har");

        var noBodies = await host.ExportUseCase().ExecuteAsync(
            sessionId,
            noBodiesPath,
            ExportFormat.Har,
            new HarExportOptions(IncludeBodies: false),
            CancellationToken.None);
        Assert.True(noBodies.IsSuccess);
        using (var document = JsonDocument.Parse(await File.ReadAllBytesAsync(noBodiesPath, CancellationToken.None)))
        {
            var first = document.RootElement.GetProperty("log").GetProperty("entries")[0];
            Assert.False(first.GetProperty("request").TryGetProperty("postData", out _));
            Assert.False(first.GetProperty("response").GetProperty("content").TryGetProperty("text", out _));
            Assert.Equal(2, first.GetProperty("response").GetProperty("content").GetProperty("size").GetInt32());
        }

        var truncated = await host.ExportUseCase().ExecuteAsync(
            sessionId,
            truncatedPath,
            ExportFormat.Har,
            new HarExportOptions(MaxBodyBytes: 1),
            CancellationToken.None);
        Assert.True(truncated.IsSuccess);
        using (var document = JsonDocument.Parse(await File.ReadAllBytesAsync(truncatedPath, CancellationToken.None)))
        {
            var content = document.RootElement.GetProperty("log").GetProperty("entries")[0].GetProperty("response").GetProperty("content");
            Assert.Equal("O", content.GetProperty("text").GetString());
            Assert.True(content.GetProperty("_truncated").GetBoolean());
            Assert.Equal(2, content.GetProperty("size").GetInt32());
        }
    }

    [Fact]
    public async Task ExportHar_BinaryBody_IsBase64Encoded()
    {
        using var host = new TestHost();
        var sessionId = await ImportAsync(host, WriteBinaryPcap("binary.pcap"), "har-binary");
        var harPath = Path.Combine(_workspace, "binary.har");

        var result = await host.ExportUseCase().ExecuteAsync(sessionId, harPath, ExportFormat.Har, null, CancellationToken.None);

        Assert.True(result.IsSuccess);
        using var document = JsonDocument.Parse(await File.ReadAllBytesAsync(harPath, CancellationToken.None));
        var content = document.RootElement.GetProperty("log").GetProperty("entries")[0].GetProperty("response").GetProperty("content");
        Assert.Equal("base64", content.GetProperty("encoding").GetString());
        Assert.Equal(Convert.ToBase64String([0, 1, 2]), content.GetProperty("text").GetString());
        Assert.Equal(3, content.GetProperty("size").GetInt32());
    }

    [Fact]
    public async Task ExportHar_MissingSessionUnsupportedFormatAndMissingQuery_ReturnStructuredErrors()
    {
        using var host = new TestHost();
        var sessionId = await ImportAsync(host, WriteHttpPcap("http.pcap"), "har-errors");
        var outputPath = Path.Combine(_workspace, "errors.har");

        var missing = await host.ExportUseCase().ExecuteAsync(999, outputPath, ExportFormat.Har, null, CancellationToken.None);
        Assert.False(missing.IsSuccess);
        Assert.Equal(ErrorKind.NotFound, missing.Error!.Kind);
        Assert.Equal("session.not_found", missing.Error.Code);

        var unsupported = await host.ExportUseCase().ExecuteAsync(sessionId, outputPath, ExportFormat.Pcap, null, CancellationToken.None);
        Assert.False(unsupported.IsSuccess);
        Assert.Equal(ErrorKind.Unsupported, unsupported.Error!.Kind);
        Assert.Equal("app.export.unsupported_format", unsupported.Error.Code);

        var noQuery = new SessionService(host.Store, host.Capture, new PcapngWriter(host.Store));
        var exception = await Assert.ThrowsAsync<NetLensException>(() => noQuery.ExportHarAsync(sessionId, outputPath, null, CancellationToken.None));
        Assert.Equal("session.export.har_unavailable", exception.Error.Code);
    }

    private string WriteHttpPcap(string fileName)
    {
        const string request1 = "GET /a?x=1&y=hello%20world HTTP/1.1\r\nHost: api.example.com\r\nCookie: sid=abc; theme=dark\r\n\r\n";
        const string response1 = "HTTP/1.1 200 OK\r\nContent-Type: text/plain\r\nContent-Length: 2\r\nSet-Cookie: a=b; Path=/\r\n\r\nOK";
        const string request2 = "POST /b HTTP/1.1\r\nHost: api.example.com\r\nContent-Length: 4\r\n\r\nname";
        const string response2 = "HTTP/1.1 404 Not Found\r\nContent-Type: text/plain\r\nContent-Length: 4\r\n\r\nnope";
        var frames = new (DateTimeOffset Timestamp, byte[] Frame)[]
        {
            (Start, PcapFixture.TcpFrame(ClientIp, ServerIp, 12345, 80, 1000u, 0u, 0x18, Encoding.ASCII.GetBytes(request1))),
            (Start.AddMilliseconds(10), PcapFixture.TcpFrame(ServerIp, ClientIp, 80, 12345, 5000u, 1025u, 0x18, Encoding.ASCII.GetBytes(response1))),
            (Start.AddMilliseconds(20), PcapFixture.TcpFrame(ClientIp, ServerIp, 12345, 80, 1000u + (uint)request1.Length, 5000u + (uint)response1.Length, 0x18, Encoding.ASCII.GetBytes(request2))),
            (Start.AddMilliseconds(35), PcapFixture.TcpFrame(ServerIp, ClientIp, 80, 12345, 5000u + (uint)response1.Length, 1000u + (uint)request1.Length + (uint)request2.Length, 0x18, Encoding.ASCII.GetBytes(response2))),
        };
        var path = Path.Combine(_workspace, fileName);
        File.WriteAllBytes(path, PcapFixture.BuildPcap(frames));
        return path;
    }

    private string WriteBinaryPcap(string fileName)
    {
        const string request = "GET /bin HTTP/1.1\r\nHost: api.example.com\r\n\r\n";
        var head = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/octet-stream\r\nContent-Length: 3\r\n\r\n");
        var response = new byte[head.Length + 3];
        head.CopyTo(response, 0);
        response[^3] = 0;
        response[^2] = 1;
        response[^1] = 2;
        var frames = new (DateTimeOffset Timestamp, byte[] Frame)[]
        {
            (Start, PcapFixture.TcpFrame(ClientIp, ServerIp, 12345, 80, 1000u, 0u, 0x18, Encoding.ASCII.GetBytes(request))),
            (Start.AddMilliseconds(5), PcapFixture.TcpFrame(ServerIp, ClientIp, 80, 12345, 5000u, 1000u + (uint)request.Length, 0x18, response)),
        };
        var path = Path.Combine(_workspace, fileName);
        File.WriteAllBytes(path, PcapFixture.BuildPcap(frames));
        return path;
    }

    private static async Task<long> ImportAsync(TestHost host, string pcapPath, string name)
    {
        var imported = await host.ImportUseCase().ExecuteAsync(pcapPath, name, CancellationToken.None);
        Assert.True(imported.IsSuccess);
        return imported.Value!.SessionId;
    }
}
