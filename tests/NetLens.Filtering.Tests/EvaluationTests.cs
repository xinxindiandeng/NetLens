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
}
