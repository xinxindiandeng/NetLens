namespace NetLens.Filtering.Tests;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;
using NetLens.Modules.Dissection;
using NetLens.Modules.Filtering;
using Xunit;

public sealed class EvaluationTests
{
    private static readonly FilterCompiler Compiler = new(FilteringModule.CreateDefaultFieldRegistry());

    private static FilterEvalContext BuildContext(byte[] frame, ProtocolId app, PacketDirection direction = PacketDirection.Inbound)
    {
        var pool = new PacketBufferPool();
        var meta = new RawPacket(ReadOnlyMemory<byte>.Empty, LinkType: 1, Timestamp: DateTimeOffset.UnixEpoch, SourceKind: CaptureSourceKind.File, Direction: direction);
        using var buffer = pool.Rent(frame, meta);
        var pipeline = new DissectorPipeline(DissectionModule.CreateDefaultRegistry());
        var dissected = pipeline.Run(buffer, 1);
        var record = new PacketRecord
        {
            Id = 1,
            Sequence = 1,
            Timestamp = DateTimeOffset.UnixEpoch,
            CapturedLength = buffer.CapturedLength,
            OriginalLength = buffer.OriginalLength,
            LinkType = 1,
            SourceKind = CaptureSourceKind.File,
            Direction = direction,
            TopProtocol = dissected.TopProtocol,
            AppProtocol = app,
            Verdict = PacketVerdict.Pass,
            FlowKey = dissected.FlowKey,
        };
        return new FilterEvalContext(record, dissected, null);
    }

    private static bool Matches(string expression, FilterEvalContext ctx)
    {
        var result = Compiler.Compile(expression);
        Assert.True(result.IsSuccess, result.Error?.Message);
        return result.Filter!.Matches(in ctx);
    }

    [Fact]
    public void HttpMethodAndUriFilters()
    {
        var http = BuildContext(FrameFixture.HttpGetFrame(), ProtocolId.Http1);
        var dns = BuildContext(FrameFixture.DnsQueryFrame(), ProtocolId.Dns);

        Assert.True(Matches("http.request.method == \"GET\"", http));
        Assert.False(Matches("http.request.method == \"POST\"", http));
        Assert.False(Matches("http.request.method == \"GET\"", dns));
        Assert.True(Matches("http.request.uri contains \"/index\"", http));
        Assert.True(Matches("http.request.uri matches \"^/index\\\\.html$\"", http));
    }

    [Fact]
    public void IpAndPortFilters_IncludeBidirectionalPorts()
    {
        var http = BuildContext(FrameFixture.HttpGetFrame(), ProtocolId.Http1);

        Assert.True(Matches("ip.src == 10.0.0.1 && ip.dst == 10.0.0.2", http));
        Assert.True(Matches("tcp.port == 80", http));
        Assert.True(Matches("tcp.port == 12345", http));
        Assert.False(Matches("tcp.port != 80", http));
        Assert.True(Matches("tcp.port != 443", http));
        Assert.True(Matches("tcp.port in {443, 80}", http));
        Assert.False(Matches("udp.port == 53", http));
    }

    [Fact]
    public void DnsAndProtocolPresenceFilters()
    {
        var http = BuildContext(FrameFixture.HttpGetFrame(), ProtocolId.Http1);
        var dns = BuildContext(FrameFixture.DnsQueryFrame(), ProtocolId.Dns);

        Assert.True(Matches("dns.qry.name == \"example.com\"", dns));
        Assert.True(Matches("udp.port == 53 && dns", dns));
        Assert.True(Matches("udp && !tcp", dns));
        Assert.False(Matches("tcp || udp", http) == false);
        Assert.True(Matches("http && tcp", http));
        Assert.False(Matches("dns", http));
        Assert.True(Matches("eth && ip", http));
    }

    [Fact]
    public void TlsAndHttp2Filters_ResolveApplicationFields()
    {
        var tls = BuildContext(FrameFixture.TlsClientHelloFrame(), ProtocolId.Tls);
        Assert.True(Matches("tls && tcp", tls));
        Assert.True(Matches("tcp.port == 443", tls));
        Assert.True(Matches("tls.handshake.extensions_server_name == \"example.com\"", tls));
        Assert.True(Matches("tls.handshake.extensions_server_name contains \"example\"", tls));
        Assert.True(Matches("tls.record.content_type == 22", tls));
        Assert.True(Matches("pkt.app == tls", tls));
        Assert.False(Matches("http", tls));
        Assert.False(Matches("tls.handshake.extensions_server_name == \"other.com\"", tls));

        var http2 = BuildContext(FrameFixture.Http2PrefaceFrame(), ProtocolId.Http2);
        Assert.True(Matches("http2 && tcp", http2));
        Assert.True(Matches("http2.type == 4", http2));
        Assert.True(Matches("http2.header.name == \":method\"", http2));
        Assert.True(Matches("http2.header.value == \"GET\"", http2));
        Assert.True(Matches("pkt.app == http2", http2));
        Assert.False(Matches("http", http2));
    }

    [Fact]
    public void PacketLevelFilters_NumericAndEnums()
    {
        var http = BuildContext(FrameFixture.HttpGetFrame(), ProtocolId.Http1);
        var dns = BuildContext(FrameFixture.DnsQueryFrame(), ProtocolId.Dns, PacketDirection.Outbound);

        Assert.True(Matches("pkt.len > 100", http));
        Assert.False(Matches("pkt.len > 100", dns));
        Assert.True(Matches("pkt.app == dns", dns));
        Assert.True(Matches("pkt.direction == outbound", dns));
        Assert.True(Matches("pkt.has_expert == false", http));
        Assert.True(Matches("pkt.verdict == pass", http));
    }

    [Fact]
    public void AppOwnershipFilters_RequireOwnershipAndMatchFields()
    {
        var http = BuildContext(FrameFixture.HttpGetFrame(), ProtocolId.Http1);
        var owned = http with
        {
            Packet = http.Packet with
            {
                Ownership = new PacketOwnership(
                    "win:path:0123456789abcdef",
                    "chrome.exe",
                    4242,
                    @"C://Program Files//Google//Chrome//chrome.exe",
                    AppAttributionSource.WindowsTcpTable,
                    AttributionConfidence.High),
            },
        };

        Assert.False(Matches("app.name == \"chrome.exe\"", http));
        Assert.True(Matches("app.name == \"chrome.exe\"", owned));
        Assert.True(Matches("app.id == \"win:path:0123456789abcdef\"", owned));
        Assert.True(Matches("app.pid == 4242", owned));
        Assert.True(Matches("app.path contains \"Google\"", owned));
        Assert.False(Matches("app.name == \"edge.exe\"", owned));
        Assert.True(Matches("app.name == \"chrome.exe\" && http && tcp", owned));
        Assert.True(Matches("websocket", BuildContext(FrameFixture.HttpGetFrame(), ProtocolId.WebSocket)));
    }

}
