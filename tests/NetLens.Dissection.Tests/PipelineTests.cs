namespace NetLens.Dissection.Tests;

using NetLens.Kernel.Models;
using NetLens.Modules.Dissection;
using Xunit;

public sealed class PipelineTests
{
    private static DissectedPacket Run(byte[] frame, int linkType = 1)
    {
        var pool = new PacketBufferPool();
        var meta = new RawPacket(ReadOnlyMemory<byte>.Empty, LinkType: linkType, Timestamp: DateTimeOffset.UnixEpoch, SourceKind: CaptureSourceKind.File);
        using var buffer = pool.Rent(frame, meta);
        var pipeline = new DissectorPipeline(DissectionModule.CreateDefaultRegistry());
        return pipeline.Run(buffer, 1);
    }

    [Fact]
    public void HttpFrame_DissectsThroughTcpToHttp()
    {
        var result = Run(FrameFixture.HttpGetFrame());

        Assert.Equal(DissectionOutcome.Complete, result.Outcome);
        Assert.Equal("eth", result.Root.FilterName);
        Assert.NotNull(result.Root.Find("ip"));
        Assert.NotNull(result.Root.Find("tcp"));
        var http = result.Root.Find("http");
        Assert.NotNull(http);
        Assert.Equal("GET /index.html HTTP/1.1", http!.Summary);
        Assert.Equal("GET", http.Field("http.request.method")!.DisplayValue);
        Assert.NotNull(result.FlowKey);
        Assert.Equal(ProtocolId.Tcp, result.FlowKey!.Value.Transport);
        Assert.Equal(12345, result.FlowKey.Value.SrcPort);
        Assert.Equal(80, result.FlowKey.Value.DstPort);
    }

    [Fact]
    public void DnsFrame_DissectsThroughUdpToDns()
    {
        var result = Run(FrameFixture.DnsQueryFrame());

        Assert.Equal(DissectionOutcome.Complete, result.Outcome);
        var dns = result.Root.Find("dns");
        Assert.NotNull(dns);
        Assert.Equal("0x1234", dns!.Field("dns.id")!.DisplayValue);
        Assert.Contains("example.com", dns.Summary, StringComparison.Ordinal);
        Assert.NotNull(result.FlowKey);
        Assert.Equal(ProtocolId.Udp, result.FlowKey!.Value.Transport);
        Assert.Equal(53, result.FlowKey.Value.DstPort);
    }

    [Fact]
    public void UnknownEtherType_StopsAtEthernet()
    {
        var result = Run(FrameFixture.UnknownEtherTypeFrame());

        Assert.Equal(DissectionOutcome.Complete, result.Outcome);
        Assert.Equal("eth", result.Root.FilterName);
        Assert.Empty(result.Root.Children);
        Assert.Null(result.FlowKey);
    }

    [Fact]
    public void GarbageFrame_NeverThrows()
    {
        var garbage = new byte[] { 0xFF, 0x00, 0x13, 0x37, 0x42, 0x00, 0x08, 0x00, 0x45, 0x00, 0x00 };
        var result = Run(garbage);

        Assert.NotNull(result.Root);
        Assert.True(Enum.IsDefined(result.Outcome));
    }
}
