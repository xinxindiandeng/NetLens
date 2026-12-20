namespace NetLens.Services.Tests;

using System.Text;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using Xunit;

public sealed class ExchangeTests : IDisposable
{
    private static readonly byte[] ClientIp = [10, 0, 0, 1];
    private static readonly byte[] ServerIp = [10, 0, 0, 2];
    private static readonly DateTimeOffset Start = new(2026, 6, 10, 9, 0, 0, TimeSpan.Zero);

    private readonly string _workspace = Path.Combine(Path.GetTempPath(), "netlens-tests", Guid.NewGuid().ToString("N"));

    public ExchangeTests() => Directory.CreateDirectory(_workspace);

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
    public async Task QueryExchanges_HttpRequestResponse_AssemblesExchangesInOrder()
    {
        using var host = new TestHost();
        var sessionId = await ImportAsync(host, WritePcap("http.pcap"), "exchanges");

        var listed = await host.ListExchangesUseCase().ExecuteAsync(new ExchangeQuery(sessionId), CancellationToken.None);

        Assert.True(listed.IsSuccess);
        var exchanges = listed.Value!;
        Assert.Equal(2, exchanges.Count);
        Assert.Equal(1, exchanges[0].Id);
        Assert.Equal("GET", exchanges[0].Method);
        Assert.Equal("http://api.example.com/a", exchanges[0].Url);
        Assert.Equal(200, exchanges[0].StatusCode);
        Assert.Equal(10, exchanges[0].DurationMs, precision: 3);
        Assert.Null(exchanges[0].Error);
        Assert.Equal(2, exchanges[1].Id);
        Assert.Equal("POST", exchanges[1].Method);
        Assert.Equal("http://api.example.com/b", exchanges[1].Url);
        Assert.Equal(404, exchanges[1].StatusCode);
        Assert.Equal(4, exchanges[1].RequestBytes);
        Assert.Equal(4, exchanges[1].ResponseBytes);
    }

    [Fact]
    public async Task QueryExchanges_AppliesMethodStatusHostPathAndLimitFilters()
    {
        using var host = new TestHost();
        var sessionId = await ImportAsync(host, WritePcap("http.pcap"), "filters");

        var byMethod = await host.ListExchangesUseCase().ExecuteAsync(new ExchangeQuery(sessionId, Method: "POST"), CancellationToken.None);
        Assert.Equal(2, Assert.Single(byMethod.Value!).Id);

        var byStatus = await host.ListExchangesUseCase().ExecuteAsync(new ExchangeQuery(sessionId, StatusCode: 200), CancellationToken.None);
        Assert.Equal(1, Assert.Single(byStatus.Value!).Id);

        var byPath = await host.ListExchangesUseCase().ExecuteAsync(new ExchangeQuery(sessionId, PathContains: "/a"), CancellationToken.None);
        Assert.Equal(1, Assert.Single(byPath.Value!).Id);

        var byHost = await host.ListExchangesUseCase().ExecuteAsync(new ExchangeQuery(sessionId, HostContains: "example"), CancellationToken.None);
        Assert.Equal(2, byHost.Value!.Count);

        var limited = await host.ListExchangesUseCase().ExecuteAsync(new ExchangeQuery(sessionId, MaxLimit: 1), CancellationToken.None);
        Assert.Equal(1, Assert.Single(limited.Value!).Id);
    }

    [Fact]
    public async Task ExchangeDetail_ContainsHeadersBodyTimingAndEndpoints()
    {
        using var host = new TestHost();
        var sessionId = await ImportAsync(host, WritePcap("http.pcap"), "detail");

        var result = await host.ExchangeDetailUseCase().ExecuteAsync(sessionId, 1, CancellationToken.None);

        Assert.True(result.IsSuccess);
        var detail = result.Value!;
        Assert.Equal("http/1.1", detail.Protocol);
        Assert.Equal("api.example.com", detail.Request.Headers.Single(item => item.Name == "Host").Value);
        Assert.Equal("text/plain", detail.Response!.ContentType);
        Assert.Equal("OK", detail.Response.BodyPreview);
        Assert.Equal(2, detail.Response.BodyLength);
        Assert.Equal(10, detail.TimeToFirstByteMs!.Value, precision: 3);
        Assert.Equal("10.0.0.1:12345", detail.Client);
        Assert.Equal("10.0.0.2:80", detail.Server);
        Assert.Null(detail.Error);
    }

    [Fact]
    public async Task Exchanges_PersistAcrossSqliteReopen()
    {
        var dbPath = Path.Combine(_workspace, "netlens.db");
        var pcapPath = WritePcap("http.pcap");
        long sessionId;
        using (var first = new TestHost(databasePath: dbPath))
        {
            sessionId = await ImportAsync(first, pcapPath, "sqlite-exchanges");
        }

        using var second = new TestHost(databasePath: dbPath);
        var listed = await second.ListExchangesUseCase().ExecuteAsync(new ExchangeQuery(sessionId), CancellationToken.None);

        Assert.True(listed.IsSuccess);
        Assert.Equal(2, listed.Value!.Count);
        var detail = await second.ExchangeDetailUseCase().ExecuteAsync(sessionId, 2, CancellationToken.None);
        Assert.True(detail.IsSuccess);
        Assert.Equal("POST", detail.Value!.Request.Method);
        Assert.Equal("name", detail.Value.Request.BodyPreview);
        Assert.Equal("nope", detail.Value.Response!.BodyPreview);
    }

    [Fact]
    public async Task Exchanges_InvalidOrMissingTargets_ReturnStructuredErrors()
    {
        using var host = new TestHost();
        var sessionId = await ImportAsync(host, WritePcap("http.pcap"), "errors");

        var invalidSession = await host.ListExchangesUseCase().ExecuteAsync(new ExchangeQuery(0), CancellationToken.None);
        Assert.False(invalidSession.IsSuccess);
        Assert.Equal(ErrorKind.Validation, invalidSession.Error!.Kind);
        Assert.Equal("exchange.invalid_session", invalidSession.Error.Code);

        var invalidId = await host.ExchangeDetailUseCase().ExecuteAsync(sessionId, 0, CancellationToken.None);
        Assert.False(invalidId.IsSuccess);
        Assert.Equal(ErrorKind.Validation, invalidId.Error!.Kind);
        Assert.Equal("exchange.invalid_id", invalidId.Error.Code);

        var missing = await host.ExchangeDetailUseCase().ExecuteAsync(sessionId, 999, CancellationToken.None);
        Assert.False(missing.IsSuccess);
        Assert.Equal(ErrorKind.NotFound, missing.Error!.Kind);
        Assert.Equal("exchange.not_found", missing.Error.Code);
    }

    private string WritePcap(string fileName)
    {
        const string request1 = "GET /a HTTP/1.1\r\nHost: api.example.com\r\n\r\n";
        const string response1 = "HTTP/1.1 200 OK\r\nContent-Type: text/plain\r\nContent-Length: 2\r\n\r\nOK";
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

    private static async Task<long> ImportAsync(TestHost host, string pcapPath, string name)
    {
        var imported = await host.ImportUseCase().ExecuteAsync(pcapPath, name, CancellationToken.None);
        Assert.True(imported.IsSuccess);
        return imported.Value!.SessionId;
    }
}
