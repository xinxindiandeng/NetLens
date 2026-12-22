namespace NetLens.UI.Tests;

using NetLens.Application.Dto;
using NetLens.Kernel.Models;
using NetLens.UI;
using Xunit;

/// <summary>流量统计聚合测试（方向 / 结论 / 专家提示计数，按协议与按流排行及空输入兜底）。</summary>
public sealed class TrafficStatsSummaryTests
{
    [Fact]
    public void Compute_NullOrEmpty_ReturnsZeroSummary()
    {
        var fromNull = TrafficStatsSummary.Compute(null);
        Assert.Equal(0, fromNull.Packets);
        Assert.Equal(0, fromNull.Bytes);
        Assert.Empty(fromNull.ByProtocol);
        Assert.Empty(fromNull.ByFlow);

        var fromEmpty = TrafficStatsSummary.Compute([]);
        Assert.Equal(0, fromEmpty.Packets);
        Assert.Equal(0, fromEmpty.OriginalBytes);
        Assert.Equal(0, fromEmpty.ExpertTotal);
        Assert.Empty(fromEmpty.ByProtocol);
    }

    [Fact]
    public void Compute_AggregatesTotalsDirectionsVerdictsAndExperts()
    {
        var packets = new[]
        {
            Packet(1, ProtocolId.Http1, "tcp 10.0.0.1:50000 -> 10.0.0.2:80", 100, 140, PacketDirection.Outbound, PacketVerdict.Pass, 0),
            Packet(2, ProtocolId.Http1, "tcp 10.0.0.1:50000 -> 10.0.0.2:80", 300, 300, PacketDirection.Inbound, PacketVerdict.Modified, 2),
            Packet(3, ProtocolId.Dns, "udp 10.0.0.1:5353 -> 8.8.8.8:53", 80, 80, PacketDirection.Unknown, PacketVerdict.Blocked, 1),
            Packet(4, ProtocolId.Tcp, null, 60, 60, PacketDirection.Outbound, PacketVerdict.Dropped, 0),
        };

        var summary = TrafficStatsSummary.Compute(packets);

        Assert.Equal(4, summary.Packets);
        Assert.Equal(540, summary.Bytes);
        Assert.Equal(580, summary.OriginalBytes);
        Assert.Equal(2, summary.Outbound);
        Assert.Equal(1, summary.Inbound);
        Assert.Equal(1, summary.UnknownDirection);
        Assert.Equal(1, summary.Passed);
        Assert.Equal(1, summary.Blocked);
        Assert.Equal(1, summary.Modified);
        Assert.Equal(1, summary.Dropped);
        Assert.Equal(3, summary.ExpertTotal);
    }

    [Fact]
    public void Compute_GroupsByProtocolAndFlow_SortedByBytesDescending()
    {
        var packets = new[]
        {
            Packet(1, ProtocolId.Http1, "tcp a -> b", 100, 100, PacketDirection.Outbound, PacketVerdict.Pass, 0),
            Packet(2, ProtocolId.Http1, "tcp a -> b", 300, 300, PacketDirection.Inbound, PacketVerdict.Pass, 0),
            Packet(3, ProtocolId.Dns, "udp a -> c", 80, 80, PacketDirection.Outbound, PacketVerdict.Pass, 0),
            Packet(4, ProtocolId.Http1, null, 40, 40, PacketDirection.Outbound, PacketVerdict.Pass, 0),
            Packet(5, ProtocolId.Dns, "udp a -> c", 200, 200, PacketDirection.Inbound, PacketVerdict.Pass, 0),
        };

        var summary = TrafficStatsSummary.Compute(packets);

        Assert.Collection(
            summary.ByProtocol,
            stat =>
            {
                Assert.Equal("HTTP/1.1", stat.Name);
                Assert.Equal(3, stat.Packets);
                Assert.Equal(440, stat.Bytes);
            },
            stat =>
            {
                Assert.Equal("DNS", stat.Name);
                Assert.Equal(2, stat.Packets);
                Assert.Equal(280, stat.Bytes);
            });

        Assert.Collection(
            summary.ByFlow,
            stat =>
            {
                Assert.Equal("tcp a -> b", stat.Flow);
                Assert.Equal(2, stat.Packets);
                Assert.Equal(400, stat.Bytes);
            },
            stat =>
            {
                Assert.Equal("udp a -> c", stat.Flow);
                Assert.Equal(2, stat.Packets);
                Assert.Equal(280, stat.Bytes);
            },
            stat =>
            {
                Assert.Equal("—", stat.Flow);
                Assert.Equal(1, stat.Packets);
                Assert.Equal(40, stat.Bytes);
            });
    }

    private static PacketRowDto Packet(
        long id,
        ProtocolId app,
        string? flow,
        int captured,
        int original,
        PacketDirection direction,
        PacketVerdict verdict,
        int experts) =>
        new(
            id,
            id,
            DateTimeOffset.UnixEpoch.AddSeconds(id),
            ProtocolId.Ethernet,
            app,
            flow,
            captured,
            original,
            direction,
            verdict,
            experts);
}
