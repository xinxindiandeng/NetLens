namespace NetLens.UI.Tests;

using NetLens.Application.Dto;
using NetLens.Kernel.Models;
using NetLens.UI;
using Xunit;

/// <summary>工作台纯函数分析层测试（对齐原型 nic-analysis / txn-analysis 的派生规则与 CH20–CH25 约束）。</summary>
public sealed class TrafficAnalysisTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);

    [Fact]
    public void ParseFlow_HandlesIpv4Ipv6AndUnparsableInputs()
    {
        var v4 = TrafficAnalysis.ParseFlow("tcp 10.0.2.15:12345 -> 10.0.2.2:80");
        Assert.True(v4.HasFlow);
        Assert.Equal("TCP", v4.Transport);
        Assert.Equal("10.0.2.15", v4.SrcIp);
        Assert.Equal("12345", v4.SrcPort);
        Assert.Equal("10.0.2.2", v4.DstIp);
        Assert.Equal("80", v4.DstPort);

        var v6 = TrafficAnalysis.ParseFlow("udp [fe80::1]:5353 -> [ff02::fb]:5353");
        Assert.True(v6.HasFlow);
        Assert.Equal("UDP", v6.Transport);
        Assert.Equal("fe80::1", v6.SrcIp);
        Assert.Equal("5353", v6.SrcPort);
        Assert.Equal("ff02::fb", v6.DstIp);
        Assert.Equal("5353", v6.DstPort);

        foreach (var bad in new string?[] { null, string.Empty, "   ", "no-arrow", " -> 10.0.0.1:80" })
        {
            var none = TrafficAnalysis.ParseFlow(bad);
            Assert.False(none.HasFlow);
            Assert.Equal("OTHER", none.Transport);
            Assert.Equal("—", none.SrcIp);
            Assert.Equal("—", none.DstIp);
            Assert.Equal("—", none.SrcPort);
        }

        Assert.Same(FlowEndpoints.None, TrafficAnalysis.ParseFlow(null));
    }

    [Fact]
    public void ProtoLabel_PrefersAppProtocol_ThenTransport_ThenLink()
    {
        var http = Packet(1, flow: "tcp 10.0.2.15:12345 -> 10.0.2.2:80", app: ProtocolId.Http1);
        Assert.Equal("HTTP/1.1", TrafficAnalysis.ProtoLabel(http));
        Assert.Equal("http", TrafficAnalysis.ProtoKeyOf("HTTP/1.1"));
        Assert.True(TrafficAnalysis.IsHttp(http));

        var tcp = Packet(2, flow: "tcp 10.0.2.15:12345 -> 10.0.2.2:22", app: ProtocolId.Unknown);
        Assert.Equal("TCP", TrafficAnalysis.ProtoLabel(tcp));
        Assert.Equal("tcp", TrafficAnalysis.ProtoKeyOf("TCP"));
        Assert.False(TrafficAnalysis.IsHttp(tcp));

        var arp = Packet(3, flow: null, top: ProtocolId.Arp, app: ProtocolId.Unknown);
        Assert.Equal("ARP", TrafficAnalysis.ProtoLabel(arp));
        Assert.Equal("arp", TrafficAnalysis.ProtoKeyOf("ARP"));

        var ethernet = Packet(4, flow: null, top: ProtocolId.Ethernet, app: ProtocolId.Unknown);
        Assert.Equal("其他", TrafficAnalysis.ProtoLabel(ethernet));
        Assert.Equal("unknown", TrafficAnalysis.ProtoKeyOf("其他"));
    }

    [Fact]
    public void NicCatsOf_AssignsMultipleCategories_AndMatchesAll()
    {
        var http = Packet(1, flow: "tcp 10.0.2.15:12345 -> 10.0.2.2:80", app: ProtocolId.Http1);
        var httpCats = TrafficAnalysis.NicCatsOf(http);
        Assert.Contains("tcp", httpCats);
        Assert.Contains("http", httpCats);
        Assert.DoesNotContain("udp", httpCats);
        Assert.True(TrafficAnalysis.MatchesNicCat(http, "http"));
        Assert.False(TrafficAnalysis.MatchesNicCat(http, "udp"));
        Assert.True(TrafficAnalysis.MatchesNicCat(http, "all"));
        Assert.True(TrafficAnalysis.MatchesNicCat(http, string.Empty));

        var dns = Packet(2, flow: "udp 10.0.2.15:5353 -> 10.0.2.2:53", app: ProtocolId.Dns);
        var dnsCats = TrafficAnalysis.NicCatsOf(dns);
        Assert.Contains("udp", dnsCats);
        Assert.Contains("dns", dnsCats);

        var arp = Packet(3, flow: null, top: ProtocolId.Arp, app: ProtocolId.Unknown);
        var arpCats = TrafficAnalysis.NicCatsOf(arp);
        Assert.Equal("arp", Assert.Single(arpCats));
        Assert.False(TrafficAnalysis.MatchesNicCat(arp, "tcp"));
    }

    [Fact]
    public void Flows_AggregatesBidirectionalPackets_ByEndpointPair()
    {
        var packets = new List<PacketRowDto>
        {
            Packet(1, 1, "tcp 10.0.2.15:12345 -> 10.0.2.2:80", app: ProtocolId.Http1, len: 100, time: BaseTime),
            Packet(2, 2, "tcp 10.0.2.2:80 -> 10.0.2.15:12345", app: ProtocolId.Unknown, len: 60, direction: PacketDirection.Inbound, time: BaseTime.AddMilliseconds(1500)),
            Packet(3, 3, "udp 10.0.2.15:5353 -> 10.0.2.2:53", app: ProtocolId.Dns, len: 80, time: BaseTime.AddSeconds(3)),
            Packet(4, 4, null, top: ProtocolId.Arp, app: ProtocolId.Unknown, len: 42, time: BaseTime.AddSeconds(4)),
        };

        var flows = TrafficAnalysis.Flows(packets, "chrome.exe");

        Assert.Equal(2, flows.Count);
        var tcpFlow = flows[0];
        Assert.Equal("TCP", tcpFlow.Transport);
        Assert.Equal("10.0.2.15:12345", tcpFlow.Ep1);
        Assert.Equal("10.0.2.2:80", tcpFlow.Ep2);
        Assert.Equal("HTTP/1.1", tcpFlow.ProtoLabel);
        Assert.Equal("http", tcpFlow.ProtoKey);
        Assert.Equal("chrome.exe", tcpFlow.ProcessName);
        Assert.Equal(2, tcpFlow.Packets);
        Assert.Equal(160, tcpFlow.Bytes);
        Assert.Equal("1.5 s", tcpFlow.Duration);
        Assert.Equal("—", tcpFlow.Domains);
        Assert.Equal(2, tcpFlow.Cats.Count);
        Assert.Equal("http", tcpFlow.Cats[0]);
        Assert.Equal("tcp", tcpFlow.Cats[1]);
        Assert.Equal(1, tcpFlow.FirstPacket.Sequence);

        var udpFlow = flows[1];
        Assert.Equal("DNS", udpFlow.ProtoLabel);
        Assert.Equal("dns", udpFlow.ProtoKey);
        Assert.Equal(1, udpFlow.Packets);
        Assert.Equal("0 ms", udpFlow.Duration);
        Assert.Equal(3, udpFlow.FirstPacket.Sequence);

        var unknownFlows = TrafficAnalysis.Flows(packets);
        Assert.All(unknownFlows, flow => Assert.Equal("未知", flow.ProcessName));
    }

    [Fact]
    public void Stats_RanksByBytes_WithPercentagesSummingToHundred()
    {
        var packets = new List<PacketRowDto>
        {
            Packet(1, flow: "tcp 10.0.2.15:12345 -> 10.0.2.2:80", app: ProtocolId.Http1, len: 100),
            Packet(2, flow: "tcp 10.0.2.15:12346 -> 10.0.2.2:80", app: ProtocolId.Http1, len: 100),
            Packet(3, flow: "tcp 10.0.2.15:12347 -> 10.0.2.2:80", app: ProtocolId.Http1, len: 200),
            Packet(4, flow: "udp 10.0.2.15:5353 -> 10.0.2.2:53", app: ProtocolId.Dns, len: 200),
        };

        var byProtocol = TrafficAnalysis.Stats("protocol", packets);
        Assert.Equal(2, byProtocol.Count);
        Assert.Equal(1, byProtocol[0].Rank);
        Assert.Equal("HTTP/1.1", byProtocol[0].Label);
        Assert.Equal(3, byProtocol[0].Count);
        Assert.Equal(400, byProtocol[0].Bytes);
        Assert.Equal(66.7, byProtocol[0].Pct);
        Assert.Equal("DNS", byProtocol[1].Label);
        Assert.Equal(33.3, byProtocol[1].Pct);
        Assert.InRange(byProtocol.Sum(row => row.Pct), 99.9, 100.1);

        var byIp = TrafficAnalysis.Stats("ip", packets);
        Assert.Single(byIp);
        Assert.Equal("10.0.2.15", byIp[0].Label);
        Assert.Equal(4, byIp[0].Count);
        Assert.Equal(100.0, byIp[0].Pct);

        var byCountry = TrafficAnalysis.Stats("country", packets);
        Assert.Single(byCountry);
        Assert.Equal(4, byCountry[0].Count);

        Assert.Empty(TrafficAnalysis.Stats("protocol", []));
    }

    [Fact]
    public void Processes_GroupsAllPackets_IntoUnknownWhenNoAttribution()
    {
        Assert.Empty(TrafficAnalysis.Processes([]));

        var packets = new List<PacketRowDto>
        {
            Packet(1, flow: "tcp 10.0.2.15:12345 -> 10.0.2.2:80", app: ProtocolId.Http1, len: 100),
            Packet(2, flow: "tcp 10.0.2.15:12345 -> 10.0.2.2:80", app: ProtocolId.Unknown, len: 50),
        };

        var unknown = TrafficAnalysis.Processes(packets);
        var row = Assert.Single(unknown);
        Assert.Equal("未知", row.Name);
        Assert.Equal("—", row.Path);
        Assert.Equal(2, row.Packets);
        Assert.Equal(150, row.Bytes);
        Assert.Equal(1, row.Flows);
        Assert.Equal("HTTP/1.1 · TCP", row.Protos);

        var attributed = Assert.Single(TrafficAnalysis.Processes(packets, "chrome.exe"));
        Assert.Equal("chrome.exe", attributed.Name);
    }

    [Fact]
    public void TxnRows_MarksMissingFields_AndDerivesCryptoAndStatus()
    {
        var source = new List<PacketRowDto>
        {
            Packet(1, flow: "tcp 10.0.2.15:12345 -> 10.0.2.2:80", app: ProtocolId.Http1),
            Packet(2, flow: "tcp 10.0.2.15:50000 -> 1.1.1.1:443", app: ProtocolId.Tls),
            Packet(3, flow: "udp 10.0.2.15:5353 -> 10.0.2.2:53", app: ProtocolId.Unknown),
        };
        var rows = TrafficAnalysis.TxnRows(source, processName: null, ownerKey: "unknown");

        Assert.Equal(3, rows.Count);
        var http = rows[0];
        Assert.Equal("未知", http.ProcessName);
        Assert.Equal("—", http.Method);
        Assert.Equal("HTTP/1.1", http.ProtoLabel);
        Assert.Equal("10.0.2.2", http.Host);
        Assert.Equal("—", http.Path);
        Assert.Equal("放行", http.StatusLabel);
        Assert.Equal("pass", http.StatusKey);
        Assert.Equal("未知", http.OwnerLabel);
        Assert.Equal("unknown", http.OwnerKey);
        Assert.Equal("明文", http.CryptoLabel);
        Assert.Equal("clear", http.CryptoKey);

        Assert.Equal("未解密", rows[1].CryptoLabel);
        Assert.Equal("tunnel", rows[1].CryptoKey);
        Assert.Equal("1.1.1.1", rows[1].Host);

        Assert.Equal("—", rows[2].CryptoLabel);
        Assert.Equal("other", rows[2].CryptoKey);

        var blockedSource = new List<PacketRowDto> { Packet(4, verdict: PacketVerdict.Blocked) };
        var blocked = TrafficAnalysis.TxnRows(blockedSource, "chrome.exe", "inferred")[0];
        Assert.Equal("已拦截", blocked.StatusLabel);
        Assert.Equal("blocked", blocked.StatusKey);
        Assert.Equal("推断", blocked.OwnerLabel);
        Assert.Equal("chrome.exe", blocked.ProcessName);
    }

    [Fact]
    public void TxnRows_UsesPacketHttpFields_AndFillsFlowHostForResponses()
    {
        var source = new List<PacketRowDto>
        {
            Packet(1, flow: "tcp 192.0.2.10:50000 -> 198.19.28.38:80", app: ProtocolId.Http1, len: 177, direction: PacketDirection.Outbound)
                with { HttpMethod = "GET", HttpHost = "example.com", HttpPath = "/?a=1" },
            Packet(2, flow: "tcp 198.19.28.38:80 -> 192.0.2.10:50000", app: ProtocolId.Http1, len: 982, direction: PacketDirection.Inbound)
                with { HttpStatus = 200 },
            Packet(3, flow: "tcp 198.19.28.38:80 -> 192.0.2.10:50000", app: ProtocolId.Http1, len: 59, direction: PacketDirection.Inbound),
        };
        var rows = TrafficAnalysis.TxnRows(source, processName: null, ownerKey: "unknown");

        Assert.Equal("GET", rows[0].Method);
        Assert.Equal("example.com", rows[0].Host);
        Assert.Equal("/?a=1", rows[0].Path);
        Assert.Null(rows[0].HttpStatus);

        // 响应包本身不带 Host 头：按同流请求包的 Host 回填；方法/路径仍为「—」。
        Assert.Equal("—", rows[1].Method);
        Assert.Equal("example.com", rows[1].Host);
        Assert.Equal("—", rows[1].Path);
        Assert.Equal(200, rows[1].HttpStatus);
        Assert.Null(rows[2].HttpStatus);
        Assert.Equal("example.com", rows[2].Host);

        var group = Assert.Single(TrafficAnalysis.TxnGroups("web", rows, null, "unknown"));
        Assert.Equal("example.com", group.Title);
        Assert.Equal(3, group.Reqs);

        var byMethod = TrafficAnalysis.TxnStats("method", rows);
        Assert.Equal("无方法", byMethod[0].Label);
        Assert.Equal(2, byMethod[0].Count);
        Assert.Equal("GET", byMethod[1].Label);
        Assert.Equal(1, byMethod[1].Count);
    }

    [Fact]
    public void TxnRows_PrefersPerPacketOwnership_AndGroupsByOwnedProcess()
    {
        var source = new List<PacketRowDto>
        {
            Packet(1, app: ProtocolId.Http1, process: "curl.exe", ownerKey: "high"),
            Packet(2, app: ProtocolId.Http1, process: "curl.exe", ownerKey: "inferred"),
            Packet(3, flow: "tcp 10.0.2.15:50000 -> 1.1.1.1:443", app: ProtocolId.Tls),
        };
        var rows = TrafficAnalysis.TxnRows(source, processName: null, ownerKey: "unknown");

        Assert.Equal("curl.exe", rows[0].ProcessName);
        Assert.Equal("高", rows[0].OwnerLabel);
        Assert.Equal("high", rows[0].OwnerKey);
        Assert.Equal("推断", rows[1].OwnerLabel);
        Assert.Equal("未知", rows[2].ProcessName);
        Assert.Equal("未知", rows[2].OwnerLabel);

        var app = TrafficAnalysis.TxnGroups("app", rows, null, "unknown");
        Assert.Equal(2, app.Count);
        var curl = Assert.Single(app, group => group.Title == "curl.exe");
        Assert.True(curl.Running);
        Assert.Equal("高", curl.OwnerLabel);
        Assert.Equal(2, curl.Reqs);
        var unknown = Assert.Single(app, group => group.Title == "未知");
        Assert.False(unknown.Running);
        Assert.Equal("未知", unknown.OwnerLabel);
    }

    [Fact]
    public void TxnGroups_SplitsByProcessOrHost_AndSummarizesStatuses()
    {
        var source = new List<PacketRowDto>
        {
            Packet(1, flow: "tcp 10.0.2.15:12345 -> 10.0.2.2:80", app: ProtocolId.Http1, verdict: PacketVerdict.Blocked),
            Packet(2, flow: "tcp 10.0.2.15:12346 -> 10.0.2.2:80", app: ProtocolId.Http1, verdict: PacketVerdict.Pass),
            Packet(3, flow: "tcp 10.0.2.15:50000 -> 1.1.1.1:443", app: ProtocolId.Tls, verdict: PacketVerdict.Modified),
        };
        var rows = TrafficAnalysis.TxnRows(source, "chrome.exe", "inferred");

        var web = TrafficAnalysis.TxnGroups("web", rows, "chrome.exe", "inferred");
        Assert.Equal(2, web.Count);
        Assert.Equal("10.0.2.2", web[0].Title);
        Assert.Equal(2, web[0].Reqs);
        Assert.Equal("已拦截 1", web[0].StatusSummary);
        Assert.Equal("明文", web[0].CryptoLabel);
        Assert.False(web[0].Running);
        Assert.Equal("1.1.1.1", web[1].Title);
        Assert.Equal("已修改 1", web[1].StatusSummary);
        Assert.Equal("未解密", web[1].CryptoLabel);
        Assert.Equal("tunnel", web[1].CryptoKey);

        var app = TrafficAnalysis.TxnGroups("app", rows, "chrome.exe", "inferred");
        var group = Assert.Single(app);
        Assert.Equal("chrome.exe", group.Title);
        Assert.Equal(3, group.Reqs);
        Assert.Equal(2, group.HostCount);
        Assert.True(group.Running);
        Assert.Equal("运行中", group.RunningLabel);
        Assert.Equal("推断", group.OwnerLabel);
        Assert.Contains("HTTP/1.1", group.Protos, StringComparison.Ordinal);
        Assert.Equal("未解密", group.CryptoLabel);
        Assert.Contains("~", group.Range, StringComparison.Ordinal);

        var noProcess = Assert.Single(TrafficAnalysis.TxnGroups("app", rows, null, "unknown"));
        Assert.False(noProcess.Running);
        Assert.Equal("未运行", noProcess.RunningLabel);
        Assert.Equal("未知", noProcess.OwnerLabel);
    }

    [Fact]
    public void TxnStats_SplitsByDimension_AndTxnBlockKeepsNonPassOnly()
    {
        var source = new List<PacketRowDto>
        {
            Packet(1, flow: "tcp 10.0.2.15:12345 -> 10.0.2.2:80", app: ProtocolId.Http1, verdict: PacketVerdict.Blocked),
            Packet(2, flow: "tcp 10.0.2.15:12346 -> 10.0.2.2:80", app: ProtocolId.Http1, verdict: PacketVerdict.Pass),
            Packet(3, flow: "tcp 10.0.2.15:50000 -> 1.1.1.1:443", app: ProtocolId.Tls, verdict: PacketVerdict.Modified),
        };
        var rows = TrafficAnalysis.TxnRows(source, "chrome.exe", "inferred");

        var byHost = TrafficAnalysis.TxnStats("host", rows);
        Assert.Equal(2, byHost.Count);
        Assert.Equal("10.0.2.2", byHost[0].Label);
        Assert.Equal(2, byHost[0].Count);
        Assert.Equal(66.7, byHost[0].Pct);
        Assert.InRange(byHost.Sum(row => row.Pct), 99.9, 100.1);

        var byStatus = TrafficAnalysis.TxnStats("status", rows);
        Assert.Equal(3, byStatus.Count);
        Assert.All(byStatus, row => Assert.Equal(1, row.Count));
        Assert.Contains(byStatus, row => row.Label == "已拦截");

        var byMethod = TrafficAnalysis.TxnStats("method", rows);
        Assert.Equal("无方法", Assert.Single(byMethod).Label);

        var byProto = TrafficAnalysis.TxnStats("proto", rows);
        Assert.Equal("HTTP/1.1", byProto[0].Label);

        var byApp = TrafficAnalysis.TxnStats("app", rows);
        Assert.Equal("chrome.exe", Assert.Single(byApp).Label);

        var block = TrafficAnalysis.TxnBlock(rows);
        Assert.Equal(2, block.Count);
        Assert.All(block, row => Assert.NotEqual("pass", row.StatusKey));
        Assert.Empty(TrafficAnalysis.TxnBlock(new List<TxnRow>()));
    }

    [Fact]
    public void PacketFilter_MatchesDirectionProtocolStatus_AndResets()
    {
        var packets = new List<PacketRowDto>
        {
            Packet(1, flow: "tcp 10.0.2.15:12345 -> 10.0.2.2:80", app: ProtocolId.Http1, direction: PacketDirection.Outbound, verdict: PacketVerdict.Pass),
            Packet(2, flow: "tcp 10.0.2.2:80 -> 10.0.2.15:12345", app: ProtocolId.Unknown, direction: PacketDirection.Inbound, verdict: PacketVerdict.Blocked),
            Packet(3, flow: "udp 10.0.2.15:5353 -> 10.0.2.2:53", app: ProtocolId.Unknown, direction: PacketDirection.Outbound, verdict: PacketVerdict.Modified),
        };
        var filter = new PacketFilter();
        Assert.True(filter.IsEmpty);
        Assert.Same(packets, TrafficAnalysis.ApplyFilter(packets, filter));

        filter.Direction = "in";
        Assert.Equal("2", IdsText(TrafficAnalysis.ApplyFilter(packets, filter)));

        filter.Reset();
        filter.Protocol = "tcp";
        Assert.Equal("1,2", IdsText(TrafficAnalysis.ApplyFilter(packets, filter)));

        filter.Reset();
        filter.Protocol = "http";
        Assert.Equal("1", IdsText(TrafficAnalysis.ApplyFilter(packets, filter)));

        filter.Reset();
        filter.Protocol = "udp";
        Assert.Equal("3", IdsText(TrafficAnalysis.ApplyFilter(packets, filter)));

        filter.Reset();
        filter.Status = "blocked";
        Assert.Equal("2", IdsText(TrafficAnalysis.ApplyFilter(packets, filter)));

        filter.Reset();
        filter.Status = "modified";
        Assert.Equal("3", IdsText(TrafficAnalysis.ApplyFilter(packets, filter)));

        filter.Reset();
        filter.Direction = "out";
        filter.Protocol = "tcp";
        Assert.Equal("1", IdsText(TrafficAnalysis.ApplyFilter(packets, filter)));

        filter.Reset();
        Assert.True(filter.IsEmpty);
        Assert.Equal("1,2,3", IdsText(TrafficAnalysis.ApplyFilter(packets, filter)));
    }

    [Fact]
    public void GeoOf_ClassifiesPrivateLoopbackMulticastAndUnknown()
    {
        Assert.Equal("LAN", TrafficAnalysis.GeoOf("127.0.0.1").Code);
        Assert.Equal("lan", TrafficAnalysis.GeoOf("10.0.2.15").Tone);
        Assert.Equal("LAN", TrafficAnalysis.GeoOf("172.16.0.1").Code);
        Assert.Equal("US", TrafficAnalysis.GeoOf("172.32.0.1").Code);
        Assert.Equal("LAN", TrafficAnalysis.GeoOf("192.168.1.1").Code);
        Assert.Equal("LAN", TrafficAnalysis.GeoOf("169.254.1.1").Code);
        Assert.Equal("MC", TrafficAnalysis.GeoOf("224.0.0.251").Code);
        Assert.Equal("mc", TrafficAnalysis.GeoOf("239.255.255.250").Tone);
        Assert.Equal("US", TrafficAnalysis.GeoOf("8.8.8.8").Code);
        Assert.Contains("Mountain View", TrafficAnalysis.GeoOf("8.8.8.8").Region, StringComparison.Ordinal);
        Assert.Equal("geo", TrafficAnalysis.GeoOf("8.8.8.8").Tone);
        Assert.Equal("??", TrafficAnalysis.GeoOf("240.0.0.1").Code);
        Assert.Equal("LAN", TrafficAnalysis.GeoOf("::1").Code);
        Assert.Equal("LAN", TrafficAnalysis.GeoOf("fe80::1").Code);
        Assert.Equal("LAN", TrafficAnalysis.GeoOf("fd00::1").Code);
        Assert.Equal("MC", TrafficAnalysis.GeoOf("ff02::fb").Code);
        Assert.Equal("??", TrafficAnalysis.GeoOf("2001:db8::1").Code);
        Assert.Equal("??", TrafficAnalysis.GeoOf("—").Code);
        Assert.Equal("??", TrafficAnalysis.GeoOf(string.Empty).Code);
        Assert.Equal("??", TrafficAnalysis.GeoOf("not-an-ip").Code);
    }

    [Fact]
    public void VerdictAndInfoText_MapToExpectedLabels()
    {
        Assert.Equal("放行", TrafficAnalysis.VerdictLabel(PacketVerdict.Pass));
        Assert.Equal("放行", TrafficAnalysis.VerdictLabel(PacketVerdict.None));
        Assert.Equal("已修改", TrafficAnalysis.VerdictLabel(PacketVerdict.Modified));
        Assert.Equal("已拦截", TrafficAnalysis.VerdictLabel(PacketVerdict.Blocked));
        Assert.Equal("已丢弃", TrafficAnalysis.VerdictLabel(PacketVerdict.Dropped));
        Assert.Equal("pass", TrafficAnalysis.VerdictKey(PacketVerdict.Pass));
        Assert.Equal("modified", TrafficAnalysis.VerdictKey(PacketVerdict.Modified));
        Assert.Equal("blocked", TrafficAnalysis.VerdictKey(PacketVerdict.Blocked));
        Assert.Equal("dropped", TrafficAnalysis.VerdictKey(PacketVerdict.Dropped));
        Assert.Equal("dec", TrafficAnalysis.VerdictTagKey("pass"));
        Assert.Equal("modified", TrafficAnalysis.VerdictTagKey("modified"));
        Assert.Equal("blocked", TrafficAnalysis.VerdictTagKey("blocked"));
        Assert.Equal("blocked", TrafficAnalysis.VerdictTagKey("dropped"));

        Assert.Equal("HTTP 请求", TrafficAnalysis.InfoText(Packet(1, app: ProtocolId.Http1, direction: PacketDirection.Outbound)));
        Assert.Equal("HTTP 响应", TrafficAnalysis.InfoText(Packet(2, app: ProtocolId.Http1, direction: PacketDirection.Inbound)));
        Assert.Equal("DNS 查询", TrafficAnalysis.InfoText(Packet(3, flow: "udp 10.0.2.15:5353 -> 10.0.2.2:53", app: ProtocolId.Dns, direction: PacketDirection.Outbound)));
        Assert.Equal("DNS 响应", TrafficAnalysis.InfoText(Packet(4, flow: "udp 10.0.2.2:53 -> 10.0.2.15:5353", app: ProtocolId.Dns, direction: PacketDirection.Inbound)));
        Assert.Equal("TCP 数据 · 发送", TrafficAnalysis.InfoText(Packet(5, flow: "tcp 10.0.2.15:12345 -> 10.0.2.2:22", app: ProtocolId.Unknown, direction: PacketDirection.Outbound)));
    }

    [Fact]
    public void PacketRows_ProjectPacketsWithDerivedColumns()
    {
        var source = new List<PacketRowDto>
        {
            Packet(7, 7, "tcp 10.0.2.15:12345 -> 10.0.2.2:80", app: ProtocolId.Http1, len: 120, verdict: PacketVerdict.Blocked),
        };
        var rows = TrafficAnalysis.PacketRows(source);

        var row = Assert.Single(rows);
        Assert.Equal(7, row.Packet.Id);
        Assert.Equal("HTTP/1.1", row.ProtoLabel);
        Assert.Equal("http", row.ProtoKey);
        Assert.Equal("HTTP 请求", row.Info);
        Assert.Equal("已拦截", row.VerdictLabel);
        Assert.Equal("blocked", row.VerdictKey);
        Assert.Equal("10.0.2.15", row.Endpoints.SrcIp);
        Assert.Equal("LAN", row.SrcGeo.Code);
        Assert.Equal("LAN", row.DstGeo.Code);
        Assert.Equal(12, row.Time.Length);
    }

    [Fact]
    public void InfoTextAndPacketRows_PreferParsedSummary_AndUsePacketEndpointsWhenNoFlow()
    {
        var http = Packet(1, app: ProtocolId.Http1) with { InfoText = "GET /index.html HTTP/1.1" };
        Assert.Equal("GET /index.html HTTP/1.1", TrafficAnalysis.InfoText(http));
        Assert.Equal("GET /index.html HTTP/1.1", Assert.Single(TrafficAnalysis.PacketRows([http])).Info);

        var arp = Packet(2, flow: null, top: ProtocolId.Arp, app: ProtocolId.Unknown) with
        {
            SrcIp = "192.168.0.10",
            DstIp = "192.168.0.1",
            InfoText = "Who has 192.168.0.1? Tell 192.168.0.10",
        };
        var row = Assert.Single(TrafficAnalysis.PacketRows([arp]));
        Assert.Equal("192.168.0.10", row.Endpoints.SrcIp);
        Assert.Equal("192.168.0.1", row.Endpoints.DstIp);
        Assert.Equal("—", row.Endpoints.SrcPort);
        Assert.Equal("—", row.Endpoints.DstPort);
        Assert.False(row.Endpoints.HasFlow);
        Assert.Equal("Who has 192.168.0.1? Tell 192.168.0.10", row.Info);
        Assert.Equal("LAN", row.SrcGeo.Code);
        Assert.Equal("LAN", row.DstGeo.Code);

        var byIp = Assert.Single(TrafficAnalysis.Stats("ip", [arp]));
        Assert.Equal("192.168.0.10", byIp.Label);
    }

    [Fact]
    public void Flows_UsePacketOwnershipAndCollectDomains()
    {
        var packets = new List<PacketRowDto>
        {
            Packet(1, 1, "tcp 10.0.2.15:50000 -> 1.1.1.1:443", app: ProtocolId.Tls, time: BaseTime, process: "chrome.exe", ownerKey: "inferred") with { DnsQuery = "cdn.example.com" },
            Packet(2, 2, "tcp 1.1.1.1:443 -> 10.0.2.15:50000", app: ProtocolId.Tls, direction: PacketDirection.Inbound, time: BaseTime.AddMilliseconds(20), process: "chrome.exe", ownerKey: "high") with { ServerName = "cdn.example.com" },
            Packet(3, 3, "tcp 10.0.2.15:50001 -> 93.184.216.34:80", app: ProtocolId.Http1, time: BaseTime.AddSeconds(1), process: "curl.exe", ownerKey: "high") with { HttpHost = "example.org" },
        };

        var flows = TrafficAnalysis.Flows(packets);

        Assert.Equal(2, flows.Count);
        Assert.Equal("chrome.exe", flows[0].ProcessName);
        Assert.Equal("cdn.example.com", flows[0].Domains);
        Assert.Equal("curl.exe", flows[1].ProcessName);
        Assert.Equal("example.org", flows[1].Domains);
    }

    [Fact]
    public void Processes_GroupsByPacketProcess_AndCountsFlowsPerProcess()
    {
        var packets = new List<PacketRowDto>
        {
            Packet(1, 1, "tcp 10.0.2.15:50000 -> 1.1.1.1:443", app: ProtocolId.Tls, process: "chrome.exe", ownerKey: "high") with { ProcessPath = @"C:\Program Files\Chrome\chrome.exe" },
            Packet(2, 2, "tcp 10.0.2.15:50001 -> 1.1.1.1:443", app: ProtocolId.Tls, process: "chrome.exe", ownerKey: "high"),
            Packet(3, 3, "tcp 10.0.2.15:50002 -> 93.184.216.34:80", app: ProtocolId.Http1, process: "curl.exe", ownerKey: "high"),
            Packet(4, 4, null, top: ProtocolId.Arp, app: ProtocolId.Unknown),
        };

        var rows = TrafficAnalysis.Processes(packets);

        Assert.Equal(3, rows.Count);
        Assert.Equal("chrome.exe", rows[0].Name);
        Assert.Equal(@"C:\Program Files\Chrome\chrome.exe", rows[0].Path);
        Assert.Equal(2, rows[0].Packets);
        Assert.Equal(2, rows[0].Flows);
        Assert.Equal("TLS", rows[0].Protos);
        Assert.Equal("curl.exe", rows[1].Name);
        Assert.Equal("—", rows[1].Path);
        Assert.Equal(1, rows[1].Packets);
        Assert.Equal(1, rows[1].Flows);
        Assert.Equal("未知", rows[2].Name);
        Assert.Equal(1, rows[2].Packets);
        Assert.Equal(0, rows[2].Flows);
    }

    [Fact]
    public void TxnRows_UsesSniAndDnsQueryAsHost_AndBackfillsFlowSni()
    {
        var source = new List<PacketRowDto>
        {
            Packet(1, flow: "tcp 10.0.2.15:50000 -> 1.1.1.1:443", app: ProtocolId.Tls) with { ServerName = "api.example.com" },
            Packet(2, flow: "tcp 1.1.1.1:443 -> 10.0.2.15:50000", app: ProtocolId.Tls, direction: PacketDirection.Inbound),
            Packet(3, flow: "udp 10.0.2.15:5353 -> 10.0.2.2:53", app: ProtocolId.Dns) with { DnsQuery = "example.org" },
        };

        var rows = TrafficAnalysis.TxnRows(source, null, "unknown");

        Assert.Equal("api.example.com", rows[0].Host);
        Assert.Equal("api.example.com", rows[1].Host);
        Assert.Equal("example.org", rows[2].Host);

        var web = TrafficAnalysis.TxnGroups("web", rows, null, "unknown");
        Assert.Equal(2, web.Count);
        Assert.Contains(web, group => group.Title == "api.example.com" && group.Reqs == 2);
        Assert.Contains(web, group => group.Title == "example.org" && group.Reqs == 1);
    }

    [Fact]
    public void GeoOf_ResolvesPublicIpv4Countries_AndKeepsLocalClassification()
    {
        var us = TrafficAnalysis.GeoOf("8.8.8.8");
        Assert.Equal("US", us.Code);
        Assert.Equal("美国", us.Country);
        Assert.Contains("Mountain View", us.Region, StringComparison.Ordinal);
        Assert.Equal("geo", us.Tone);
        Assert.Same(us, TrafficAnalysis.GeoOf("8.8.8.8"));

        var cn = TrafficAnalysis.GeoOf("180.101.49.44");
        Assert.Equal("CN", cn.Code);
        Assert.Equal("中国", cn.Country);
        Assert.Contains("南京市", cn.Region, StringComparison.Ordinal);
        Assert.Contains("电信", cn.Region, StringComparison.Ordinal);

        Assert.Contains("香港", TrafficAnalysis.GeoOf("1.32.192.1").Region, StringComparison.Ordinal);
        Assert.Contains("台湾", TrafficAnalysis.GeoOf("1.34.0.1").Region, StringComparison.Ordinal);
        Assert.Contains("Amsterdam", TrafficAnalysis.GeoOf("5.206.224.1").Region, StringComparison.Ordinal);

        Assert.Equal("LAN", TrafficAnalysis.GeoOf("192.168.1.20").Code);
        Assert.Equal("LAN", TrafficAnalysis.GeoOf("172.16.0.1").Code);
        Assert.Equal("MC", TrafficAnalysis.GeoOf("224.0.0.251").Code);
        Assert.Equal("??", TrafficAnalysis.GeoOf("240.0.0.1").Code);
        Assert.Equal("??", TrafficAnalysis.GeoOf("999.1.1.1").Code);
        Assert.Equal("??", TrafficAnalysis.GeoOf("2001:db8::1").Code);
    }

    [Fact]
    public void Stats_Country_UsesOfflineGeoForPublicPeers()
    {
        var packets = new[]
        {
            Packet(1, flow: "tcp 10.0.2.15:50000 -> 8.8.8.8:443"),
            Packet(2, flow: "tcp 10.0.2.15:50001 -> 180.101.49.44:80"),
            Packet(3, flow: "tcp 10.0.2.15:50002 -> 192.168.1.20:8080"),
        };

        var rows = TrafficAnalysis.Stats("country", packets);
        Assert.Contains(rows, row => row.Label == "美国（US）" && row.Count == 1);
        Assert.Contains(rows, row => row.Label == "中国（CN）" && row.Count == 1);
        Assert.Contains(rows, row => row.Label == "局域网（LAN）" && row.Count == 1);
    }

    [Fact]
    public void PacketMetadata_IsCachedPerInstance_AndCategoryMaskMatchesSet()
    {
        var packet = Packet(1, flow: "tcp 10.0.2.15:50000 -> 180.101.49.44:80");

        // 首次访问构建每包元数据（弱键缓存）
        var flowKey = TrafficAnalysis.FlowKeyOf(packet);
        Assert.Equal(flowKey, TrafficAnalysis.FlowKeyOf(packet));
        Assert.Equal("TCP|10.0.2.15:50000|180.101.49.44:80", flowKey);
        Assert.True(TrafficAnalysis.MatchesNicCat(packet, "tcp"));
        Assert.True(TrafficAnalysis.MatchesNicCat(packet, "http"));
        Assert.False(TrafficAnalysis.MatchesNicCat(packet, "dns"));
        Assert.False(TrafficAnalysis.MatchesNicCat(packet, "ssh"));
        Assert.True(TrafficAnalysis.MatchesNicCat(packet, "all"));
        Assert.Contains("tcp", TrafficAnalysis.NicCatsOf(packet));
        Assert.Contains("http", TrafficAnalysis.NicCatsOf(packet));

        // 重复投影同一批包不应再分配字符串/集合（GC 治理回归）
        var before = GC.GetAllocatedBytesForCurrentThread();
        var consistent = true;
        for (var i = 0; i < 1000; i++)
        {
            consistent &= ReferenceEquals(flowKey, TrafficAnalysis.FlowKeyOf(packet))
                && ReferenceEquals(TrafficAnalysis.ProtoLabel(packet), TrafficAnalysis.ProtoLabel(packet))
                && TrafficAnalysis.MatchesNicCat(packet, "http")
                && TrafficAnalysis.NicCatMaskOf(packet) == (TrafficAnalysis.CatTcp | TrafficAnalysis.CatHttp);
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(consistent);
        Assert.True(allocated < 1024, $"重复读取包元数据不应再分配（实际 {allocated} B）");
    }

    private static string IdsText(IReadOnlyList<PacketRowDto> packets) => string.Join(",", packets.Select(packet => packet.Id));

    private static PacketRowDto Packet(
        long id,
        long sequence = 0,
        string? flow = "tcp 10.0.2.15:12345 -> 10.0.2.2:80",
        ProtocolId top = ProtocolId.Ethernet,
        ProtocolId app = ProtocolId.Http1,
        int len = 100,
        PacketDirection direction = PacketDirection.Outbound,
        PacketVerdict verdict = PacketVerdict.Pass,
        DateTimeOffset? time = null,
        string? process = null,
        string? ownerKey = null) =>
        new(
            id,
            sequence == 0 ? id : sequence,
            time ?? BaseTime,
            top,
            app,
            flow,
            len,
            len,
            direction,
            verdict,
            ExpertCount: 0,
            ProcessName: process,
            Pid: null,
            OwnerKey: ownerKey);
}
