namespace NetLens.UI.Tests;

using NetLens.Application.Dto;
using NetLens.Kernel.Models;
using NetLens.UI;
using Xunit;

/// <summary>列头排序纯函数测试（F201「UI 列头排序仅视图」：数值 / IP / 端口按语义比较，稳定排序，未知键不重排）。</summary>
public sealed class TrafficSortTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 29, 5, 0, 0, TimeSpan.Zero);

    [Fact]
    public void SortPacketRows_BySize_OrdersNumerically_AndReverses()
    {
        var rows = TrafficAnalysis.PacketRows(
        [
            Packet(1, "tcp 10.0.0.1:1000 -> 10.0.0.2:80", 100),
            Packet(2, "tcp 10.0.0.1:1000 -> 10.0.0.2:80", 40),
            Packet(3, "tcp 10.0.0.1:1000 -> 10.0.0.2:80", 300),
        ]);

        var asc = TrafficAnalysis.SortPacketRows(rows, "size", desc: false);
        var desc = TrafficAnalysis.SortPacketRows(rows, "size", desc: true);

        Assert.Equal("2,1,3", PacketIds(asc));
        Assert.Equal("3,1,2", PacketIds(desc));
    }

    [Fact]
    public void SortPacketRows_ByIp_AndPort_UsesNumericOrder_NotTextOrder()
    {
        var rows = TrafficAnalysis.PacketRows(
        [
            Packet(1, "tcp 10.0.0.9:443 -> 10.0.0.1:80", 100),
            Packet(2, "tcp 10.0.0.10:80 -> 10.0.0.2:8080", 100),
            Packet(3, "tcp 10.0.0.2:9 -> 10.0.0.3:443", 100),
        ]);

        // 按 IP 数值：10.0.0.2 < 10.0.0.9 < 10.0.0.10（字典序会得到 "10.0.0.10" < "10.0.0.2"）。
        var bySrcIp = TrafficAnalysis.SortPacketRows(rows, "srcIp", desc: false);
        Assert.Equal("3,1,2", PacketIds(bySrcIp));

        // 按端口数值：9 < 80 < 443；目的端口 80 < 443 < 8080；降序反转。
        var bySrcPort = TrafficAnalysis.SortPacketRows(rows, "srcPort", desc: false);
        Assert.Equal("3,2,1", PacketIds(bySrcPort));
        var byDstPort = TrafficAnalysis.SortPacketRows(rows, "dstPort", desc: false);
        Assert.Equal("1,3,2", PacketIds(byDstPort));
        var byDstPortDesc = TrafficAnalysis.SortPacketRows(rows, "dstPort", desc: true);
        Assert.Equal("2,3,1", PacketIds(byDstPortDesc));
    }

    [Fact]
    public void SortPacketRows_ByTime_UsesRawTimestamp_NotDisplayText()
    {
        // 同一本地时分秒、相隔一天的包显示文本相同（仅 HH:mm:ss.fff，不含日期）：
        // 输入顺序「后发生的在前」，按显示文本排序会保持原序，只有按原始时间戳才会把早一天的排前面。
        var later = Packet(1, "tcp 10.0.0.1:1000 -> 10.0.0.2:80", 100, time: BaseTime);
        var earlier = Packet(2, "tcp 10.0.0.1:1000 -> 10.0.0.2:80", 100, time: BaseTime.AddDays(-1));
        var rows = TrafficAnalysis.PacketRows([later, earlier]);
        Assert.Equal(rows[0].Time, rows[1].Time);

        var asc = TrafficAnalysis.SortPacketRows(rows, "time", desc: false);

        Assert.Equal("2,1", PacketIds(asc));
    }

    [Fact]
    public void SortPacketRows_UnknownOrEmptyKey_ReturnsInputInstance_Unchanged()
    {
        var rows = TrafficAnalysis.PacketRows(
        [
            Packet(1, "tcp 10.0.0.1:1000 -> 10.0.0.2:80", 100),
            Packet(2, "tcp 10.0.0.1:1000 -> 10.0.0.2:80", 40),
        ]);

        Assert.Same(rows, TrafficAnalysis.SortPacketRows(rows, string.Empty, desc: false));
        Assert.Same(rows, TrafficAnalysis.SortPacketRows(rows, "no-such-key", desc: true));
    }

    [Fact]
    public void SortPacketRows_Ties_KeepInputOrder_InBothDirections()
    {
        var rows = TrafficAnalysis.PacketRows(
        [
            Packet(1, "tcp 10.0.0.1:1000 -> 10.0.0.2:80", 100),
            Packet(2, "tcp 10.0.0.1:1000 -> 10.0.0.2:80", 100),
            Packet(3, "tcp 10.0.0.1:1000 -> 10.0.0.2:80", 100),
        ]);

        // 稳定排序：相等键保持输入顺序，实时刷新时同大小包不会来回换位。
        Assert.Equal("1,2,3", PacketIds(TrafficAnalysis.SortPacketRows(rows, "size", desc: false)));
        Assert.Equal("1,2,3", PacketIds(TrafficAnalysis.SortPacketRows(rows, "size", desc: true)));
    }

    [Fact]
    public void SortPacketRows_ByProtocol_AndInfo_UseOrdinalText()
    {
        var http = Packet(1, "tcp 10.0.0.1:1000 -> 10.0.0.2:80", 100, app: ProtocolId.Http1, info: "beta");
        var tls = Packet(2, "tcp 10.0.0.1:1000 -> 10.0.0.2:443", 100, app: ProtocolId.Tls, info: "gamma");
        var dns = Packet(3, "udp 10.0.0.1:5353 -> 10.0.0.2:53", 100, app: ProtocolId.Dns, info: "alpha");
        var rows = TrafficAnalysis.PacketRows([http, tls, dns]);

        var byProto = TrafficAnalysis.SortPacketRows(rows, "protocol", desc: false);
        Assert.Equal("DNS|HTTP/1.1|TLS", string.Join("|", byProto.Select(row => row.ProtoLabel)));

        var byInfoAsc = TrafficAnalysis.SortPacketRows(rows, "info", desc: false);
        Assert.Equal("alpha|beta|gamma", string.Join("|", byInfoAsc.Select(row => row.Info)));
        var byInfoDesc = TrafficAnalysis.SortPacketRows(rows, "info", desc: true);
        Assert.Equal("gamma|beta|alpha", string.Join("|", byInfoDesc.Select(row => row.Info)));
    }

    [Fact]
    public void SortFlowRows_ByBytesProcessStartProtoAndEndpoint()
    {
        // 三条会话：A（HTTP/1.1，2 包 400 B，curl，05:00:00）、B（TLS，1 包 500 B，chrome，05:00:01）、C（DNS，1 包 60 B，未知，04:59:59）。
        var flows = TrafficAnalysis.Flows(
        [
            Packet(1, "tcp 10.0.0.10:80 -> 10.0.0.1:5000", 100, time: BaseTime, process: "curl"),
            Packet(2, "tcp 10.0.0.10:80 -> 10.0.0.1:5000", 300, time: BaseTime.AddSeconds(2), process: "curl"),
            Packet(3, "tcp 10.0.0.9:443 -> 10.0.0.2:6000", 500, time: BaseTime.AddSeconds(1), app: ProtocolId.Tls, process: "chrome"),
            Packet(4, "udp 10.0.0.3:53 -> 10.0.0.4:5353", 60, time: BaseTime.AddSeconds(-1), app: ProtocolId.Dns),
        ]);
        Assert.Equal(3, flows.Count);

        // 字节降序：B(500) > A(400) > C(60)。
        var byBytesDesc = TrafficAnalysis.SortFlowRows(flows, "bytes", desc: true);
        Assert.Equal("TLS|HTTP/1.1|DNS", FlowProtos(byBytesDesc));

        // 进程升序（序数）：chrome < curl < 未知。
        var byProcess = TrafficAnalysis.SortFlowRows(flows, "process", desc: false);
        Assert.Equal("chrome|curl|未知", string.Join("|", byProcess.Select(row => row.ProcessName)));

        // 开始时间：按首包时间戳（C 04:59:59 < A 05:00:00 < B 05:00:01）。
        var byStart = TrafficAnalysis.SortFlowRows(flows, "start", desc: false);
        Assert.Equal("DNS|HTTP/1.1|TLS", FlowProtos(byStart));

        // 应用协议升序（序数）：DNS < HTTP/1.1 < TLS。
        var byProto = TrafficAnalysis.SortFlowRows(flows, "proto", desc: false);
        Assert.Equal("DNS|HTTP/1.1|TLS", FlowProtos(byProto));

        // 端点 1 按 IP 数值再按端口：10.0.0.3(C) < 10.0.0.9(B) < 10.0.0.10(A)。
        var byEp1 = TrafficAnalysis.SortFlowRows(flows, "ep1", desc: false);
        Assert.Equal("DNS|TLS|HTTP/1.1", FlowProtos(byEp1));
    }

    [Fact]
    public void SortFlowRows_UnknownKey_ReturnsInputInstance_Unchanged()
    {
        var flows = TrafficAnalysis.Flows([Packet(1, "tcp 10.0.0.1:1000 -> 10.0.0.2:80", 100)]);

        Assert.Same(flows, TrafficAnalysis.SortFlowRows(flows, "no-such-key", desc: false));
        Assert.Same(flows, TrafficAnalysis.SortFlowRows(flows, string.Empty, desc: true));
    }

    [Fact]
    public void SortKeyCatalogs_AreDeclaredForBothTables()
    {
        Assert.Contains("size", TrafficAnalysis.PacketSortKeys);
        Assert.Contains("srcIp", TrafficAnalysis.PacketSortKeys);
        Assert.Contains("bytes", TrafficAnalysis.FlowSortKeys);
        Assert.Contains("process", TrafficAnalysis.FlowSortKeys);
    }

    private static string PacketIds(IReadOnlyList<NicPacketRow> rows) => string.Join(",", rows.Select(row => row.Packet.Id));

    private static string FlowProtos(IReadOnlyList<NicFlowRow> rows) => string.Join("|", rows.Select(row => row.ProtoLabel));

    private static PacketRowDto Packet(
        long id,
        string flow,
        int length = 100,
        DateTimeOffset? time = null,
        ProtocolId app = ProtocolId.Http1,
        string? process = null,
        string? info = null) =>
        new(
            id,
            id,
            time ?? BaseTime,
            ProtocolId.Ethernet,
            app,
            flow,
            length,
            length,
            PacketDirection.Outbound,
            PacketVerdict.Pass,
            ExpertCount: 0,
            ProcessName: process,
            InfoText: info);
}
