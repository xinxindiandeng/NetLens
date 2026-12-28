namespace NetLens.Services.Tests;

using NetLens.Kernel.Models;
using NetLens.Services.Query;
using Xunit;

/// <summary>HTTP 单包摘要提取测试（请求方法/主机/路径、响应状态码、CONNECT 与缺字段边界）。</summary>
public sealed class HttpPacketSummaryTests : IDisposable
{
    private readonly string _workspace = Path.Combine(Path.GetTempPath(), "netlens-tests", Guid.NewGuid().ToString("N"));

    public HttpPacketSummaryTests() => Directory.CreateDirectory(_workspace);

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
    public async Task QueryPackets_FillsHttpSummaryOnRows_AndLeavesNonHttpNull()
    {
        using var host = new TestHost();
        var pcapPath = Path.Combine(_workspace, "http-summary.pcap");
        var start = new DateTimeOffset(2026, 5, 6, 7, 8, 9, TimeSpan.Zero);
        File.WriteAllBytes(pcapPath, PcapFixture.BuildPcap(
        [
            (start, PcapFixture.HttpGetFrame()),
            (start.AddMilliseconds(10), PcapFixture.DnsQueryFrame()),
        ]));
        var imported = await host.ImportUseCase().ExecuteAsync(pcapPath, "http-summary", CancellationToken.None);
        Assert.True(imported.IsSuccess);

        var page = await host.QueryUseCase().ExecuteAsync(imported.Value!.SessionId, null, 10, CancellationToken.None);
        Assert.True(page.IsSuccess);
        var rows = page.Value!.Items;
        Assert.Equal(2, rows.Count);

        var http = rows[0];
        Assert.Equal("GET", http.HttpMethod);
        Assert.Equal("example.com", http.HttpHost);
        Assert.Equal("/index.html", http.HttpPath);
        Assert.Null(http.HttpStatus);

        var dns = rows[1];
        Assert.Null(dns.HttpMethod);
        Assert.Null(dns.HttpHost);
        Assert.Null(dns.HttpPath);
        Assert.Null(dns.HttpStatus);
    }

    [Fact]
    public void Read_ExtractsRequestLineAndHost_ForOriginForm()
    {
        var dissection = Dissection(Node(
            "http",
            ("http.request.method", "GET"),
            ("http.request.uri", "/path?a=1"),
            ("http.host", "example.com")));
        var summary = HttpPacketSummaryReader.Read(dissection);

        Assert.NotNull(summary);
        Assert.Equal("GET", summary!.Method);
        Assert.Equal("example.com", summary.Host);
        Assert.Equal("/path?a=1", summary.Path);
        Assert.Null(summary.Status);
    }

    [Fact]
    public void Read_ExtractsPathAndHost_ForAbsoluteProxyForm()
    {
        var dissection = Dissection(Node(
            "http",
            ("http.request.method", "GET"),
            ("http.request.uri", "http://example.com/?a=1"),
            ("http.host", "example.com")));
        var summary = HttpPacketSummaryReader.Read(dissection);

        Assert.NotNull(summary);
        Assert.Equal("GET", summary!.Method);
        Assert.Equal("example.com", summary.Host);
        Assert.Equal("/?a=1", summary.Path);
    }

    [Fact]
    public void Read_DerivesHostFromAbsoluteUri_WhenHostHeaderMissing()
    {
        var dissection = Dissection(Node(
            "http",
            ("http.request.method", "POST"),
            ("http.request.uri", "https://api.example.com/v1/items")));
        var summary = HttpPacketSummaryReader.Read(dissection);

        Assert.NotNull(summary);
        Assert.Equal("POST", summary!.Method);
        Assert.Equal("api.example.com", summary.Host);
        Assert.Equal("/v1/items", summary.Path);
    }

    [Fact]
    public void Read_ExtractsResponseStatus_WithoutMethodOrPath()
    {
        var dissection = Dissection(Node(
            "http",
            ("http.response.version", "HTTP/1.1"),
            ("http.response.code", "200"),
            ("http.response.phrase", "OK")));
        var summary = HttpPacketSummaryReader.Read(dissection);

        Assert.NotNull(summary);
        Assert.Null(summary!.Method);
        Assert.Null(summary.Host);
        Assert.Null(summary.Path);
        Assert.Equal(200, summary.Status);
    }

    [Fact]
    public void Read_ConnectKeepsAuthorityAsHost_AndLeavesPathNull()
    {
        var dissection = Dissection(Node(
            "http",
            ("http.request.method", "CONNECT"),
            ("http.request.uri", "example.com:443"),
            ("http.host", "example.com:443")));
        var summary = HttpPacketSummaryReader.Read(dissection);

        Assert.NotNull(summary);
        Assert.Equal("CONNECT", summary!.Method);
        Assert.Equal("example.com:443", summary.Host);
        Assert.Null(summary.Path);
    }

    [Fact]
    public void Read_ReturnsNull_WhenNotHttpOrMissing()
    {
        Assert.Null(HttpPacketSummaryReader.Read(null));
        Assert.Null(HttpPacketSummaryReader.Read(Dissection(Node("tcp", ("tcp.srcport", "50000"), ("tcp.dstport", "80")))));

        // 状态码不是 100–999 的非法文本不提取，但方法存在时仍返回方法摘要。
        var odd = HttpPacketSummaryReader.Read(Dissection(Node(
            "http",
            ("http.request.method", "GET"),
            ("http.response.code", "abc"))));
        Assert.NotNull(odd);
        Assert.Equal("GET", odd!.Method);
        Assert.Null(odd.Status);
    }

    private static ProtocolNode Node(string filterName, params (string Filter, string Value)[] fields) =>
        new(
            ProtocolId.Http1,
            filterName,
            filterName,
            0,
            64,
            string.Empty,
            [.. fields.Select((item, index) => new FieldNode(item.Filter, item.Filter, index, item.Value.Length, FieldType.String, item.Value, item.Value))]);

    private static DissectedPacket Dissection(ProtocolNode node) =>
        new(1, ProtocolId.Ethernet, node, new Dictionary<string, ProtocolNode>(StringComparer.Ordinal) { [node.FilterName] = node }, 0, 64, DissectionOutcome.Complete);
}
