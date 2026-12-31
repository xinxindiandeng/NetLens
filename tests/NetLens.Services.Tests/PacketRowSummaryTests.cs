namespace NetLens.Services.Tests;

using NetLens.Kernel.Models;
using NetLens.Services.Query;
using Xunit;

/// <summary>单包列表摘要提取测试（端点 / TLS SNI / DNS 查询名 / HTTP/2 可解头部 / 最具体节点摘要）。</summary>
public sealed class PacketRowSummaryTests
{
    [Fact]
    public void Read_ReturnsEmpty_WhenDissectionMissing()
    {
        var summary = PacketRowSummaryReader.Read(null);

        Assert.Null(summary.Http);
        Assert.Null(summary.ServerName);
        Assert.Null(summary.DnsQuery);
        Assert.Null(summary.SrcIp);
        Assert.Null(summary.DstIp);
        Assert.Null(summary.SrcPort);
        Assert.Null(summary.DstPort);
        Assert.Null(summary.Info);
    }

    [Fact]
    public void Read_ExtractsEndpointsSniAndDeepestSummary()
    {
        var ip = Node(ProtocolId.Ipv4, "ip", "10.0.0.1 → 10.0.0.2 (TCP)", ("ip.src", "10.0.0.1"), ("ip.dst", "10.0.0.2"));
        var tcp = Node(ProtocolId.Tcp, "tcp", "52114 → 443 [PSH, ACK] Seq=1 Ack=1 Win=1 Len=10", ("tcp.srcport", 52114), ("tcp.dstport", 443));
        var tls = Node(ProtocolId.Tls, "tls", "Client Hello (SNI=api.example.com)", ("tls.handshake.extensions_server_name", "api.example.com"));
        var dissection = Dissection(ip, tcp, tls);

        var summary = PacketRowSummaryReader.Read(dissection);

        Assert.Equal("10.0.0.1", summary.SrcIp);
        Assert.Equal("10.0.0.2", summary.DstIp);
        Assert.Equal(52114, summary.SrcPort);
        Assert.Equal(443, summary.DstPort);
        Assert.Equal("api.example.com", summary.ServerName);
        Assert.Equal("Client Hello (SNI=api.example.com)", summary.Info);
        Assert.Null(summary.Http);
    }

    [Fact]
    public void Read_ExtractsDnsQueryName_AndKeepsDnsSummary()
    {
        var udp = Node(ProtocolId.Udp, "udp", "53000 → 53 Len=31", ("udp.srcport", 53000), ("udp.dstport", 53));
        var dns = Node(ProtocolId.Dns, "dns", "Standard query 0x1234 example.com", ("dns.qry.name", "example.com"));
        var dissection = Dissection(udp, dns);

        var summary = PacketRowSummaryReader.Read(dissection);

        Assert.Equal("example.com", summary.DnsQuery);
        Assert.Equal("Standard query 0x1234 example.com", summary.Info);
        Assert.Equal(53000, summary.SrcPort);
        Assert.Equal(53, summary.DstPort);
        Assert.Null(summary.Http);
    }

    [Fact]
    public void Read_ExtractsHttp2Headers_IntoHttpSummary()
    {
        var tcp = Node(ProtocolId.Tcp, "tcp", "50000 → 443 [PSH, ACK] Seq=1 Ack=1 Win=1 Len=64", ("tcp.srcport", 50000), ("tcp.dstport", 443));
        var http2 = Node(
            ProtocolId.Http2,
            "http2",
            "HEADERS stream=1 GET /v1/items",
            ("http2.header.name", ":method"),
            ("http2.header.value", "GET"),
            ("http2.header.name", ":path"),
            ("http2.header.value", "/v1/items"),
            ("http2.header.name", ":authority"),
            ("http2.header.value", "api.example.com"));
        var dissection = Dissection(tcp, http2);

        var summary = PacketRowSummaryReader.Read(dissection);

        Assert.NotNull(summary.Http);
        Assert.Equal("GET", summary.Http!.Method);
        Assert.Equal("/v1/items", summary.Http.Path);
        Assert.Equal("api.example.com", summary.Http.Host);
        Assert.Null(summary.Http.Status);
        Assert.Equal("HEADERS stream=1 GET /v1/items", summary.Info);
    }

    [Fact]
    public void Read_ExtractsHttp2ResponseStatus()
    {
        var http2 = Node(
            ProtocolId.Http2,
            "http2",
            "HEADERS stream=1 :status 200",
            ("http2.header.name", ":status"),
            ("http2.header.value", "200"));
        var dissection = Dissection(http2);

        var summary = PacketRowSummaryReader.Read(dissection);

        Assert.NotNull(summary.Http);
        Assert.Equal(200, summary.Http!.Status);
        Assert.Null(summary.Http.Method);
    }

    [Fact]
    public void Read_ExtractsArpEndpoints_WithoutFlowOrPorts()
    {
        var arp = Node(
            ProtocolId.Arp,
            "arp",
            "Who has 192.168.0.1? Tell 192.168.0.10",
            ("arp.src.proto_ipv4", "192.168.0.10"),
            ("arp.dst.proto_ipv4", "192.168.0.1"));
        var dissection = Dissection(arp);

        var summary = PacketRowSummaryReader.Read(dissection);

        Assert.Equal("192.168.0.10", summary.SrcIp);
        Assert.Equal("192.168.0.1", summary.DstIp);
        Assert.Null(summary.SrcPort);
        Assert.Null(summary.DstPort);
        Assert.Equal("Who has 192.168.0.1? Tell 192.168.0.10", summary.Info);
    }

    [Fact]
    public void Read_IgnoresEmptySummaries_AndFallsBackToShallowestNonEmpty()
    {
        var ip = Node(ProtocolId.Ipv4, "ip", "10.0.0.1 → 10.0.0.2 (ICMP)", ("ip.src", "10.0.0.1"), ("ip.dst", "10.0.0.2"));
        var icmp = Node(ProtocolId.Icmp, "icmp", string.Empty, ("icmp.type", 8));
        var dissection = Dissection(ip, icmp);

        var summary = PacketRowSummaryReader.Read(dissection);

        Assert.Equal("10.0.0.1 → 10.0.0.2 (ICMP)", summary.Info);
        Assert.Equal("10.0.0.1", summary.SrcIp);
    }

    [Fact]
    public async Task QueryPackets_FillsRowSummaryFields_ForHttpAndDns()
    {
        using var host = new TestHost();
        var workspace = Path.Combine(Path.GetTempPath(), "netlens-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workspace);
        try
        {
            var pcapPath = Path.Combine(workspace, "row-summary.pcap");
            var start = new DateTimeOffset(2026, 5, 6, 7, 8, 9, TimeSpan.Zero);
            File.WriteAllBytes(pcapPath, PcapFixture.BuildPcap(
            [
                (start, PcapFixture.HttpGetFrame()),
                (start.AddMilliseconds(10), PcapFixture.DnsQueryFrame()),
            ]));
            var imported = await host.ImportUseCase().ExecuteAsync(pcapPath, "row-summary", CancellationToken.None);
            Assert.True(imported.IsSuccess);

            var page = await host.QueryUseCase().ExecuteAsync(imported.Value!.SessionId, null, 10, CancellationToken.None);
            Assert.True(page.IsSuccess);
            var rows = page.Value!.Items;
            Assert.Equal(2, rows.Count);

            var http = rows[0];
            Assert.Equal("GET", http.HttpMethod);
            Assert.Equal("example.com", http.HttpHost);
            Assert.Equal("/index.html", http.HttpPath);
            Assert.Equal("10.0.0.1", http.SrcIp);
            Assert.Equal("10.0.0.2", http.DstIp);
            Assert.Equal(12345, http.SrcPort);
            Assert.Equal(80, http.DstPort);
            Assert.Null(http.DnsQuery);
            Assert.Null(http.ServerName);
            Assert.False(string.IsNullOrWhiteSpace(http.InfoText));
            Assert.Contains("GET /index.html", http.InfoText!, StringComparison.Ordinal);

            var dns = rows[1];
            Assert.Null(dns.HttpMethod);
            Assert.Equal("example.com", dns.DnsQuery);
            Assert.Equal("10.0.0.1", dns.SrcIp);
            Assert.Equal("8.8.8.8", dns.DstIp);
            Assert.Equal(53000, dns.SrcPort);
            Assert.Equal(53, dns.DstPort);
            Assert.False(string.IsNullOrWhiteSpace(dns.InfoText));
            Assert.Contains("example.com", dns.InfoText!, StringComparison.Ordinal);
        }
        finally
        {
            try
            {
                Directory.Delete(workspace, recursive: true);
            }
            catch (IOException)
            {
                // 忽略清理失败。
            }
        }
    }

    private static ProtocolNode Node(ProtocolId id, string filterName, string summary, params (string Filter, object Value)[] fields) =>
        new(
            id,
            filterName,
            filterName,
            0,
            64,
            summary,
            [.. fields.Select((item, index) => new FieldNode(
                item.Filter,
                item.Filter,
                index,
                item.Value.ToString()!.Length,
                item.Value is int ? FieldType.UInt16 : FieldType.String,
                item.Value,
                item.Value.ToString()!))]);

    private static DissectedPacket Dissection(params ProtocolNode[] chain)
    {
        // 逐层挂接：chain[0] 为根，依次作为上一个节点的唯一子节点。
        var node = chain[^1];
        for (var i = chain.Length - 2; i >= 0; i--)
        {
            node = chain[i].WithChildren([node]);
        }

        var layers = new Dictionary<string, ProtocolNode>(StringComparer.Ordinal);
        foreach (var item in chain)
        {
            layers[item.FilterName] = item;
        }

        return new DissectedPacket(1, ProtocolId.Ethernet, node, layers, 0, 64, DissectionOutcome.Complete);
    }
}
