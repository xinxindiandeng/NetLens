namespace NetLens.UI;

using System.Collections.Concurrent;
using System.Globalization;
using NetLens.Application.Dto;
using NetLens.Kernel.Models;
using NetLens.Modules.Knowledge.Geo;

/// <summary>流端点（由 <see cref="PacketRowDto.Flow"/> 的 <c>"tcp 10.0.2.15:12345 -&gt; 10.0.2.2:80"</c> 解析）。</summary>
/// <param name="Transport">传输层（TCP/UDP/SCTP/OTHER）。</param>
/// <param name="SrcIp">源地址。</param>
/// <param name="SrcPort">源端口。</param>
/// <param name="DstIp">目的地址。</param>
/// <param name="DstPort">目的端口。</param>
/// <param name="HasFlow">是否解析出了有效端点。</param>
internal sealed record FlowEndpoints(string Transport, string SrcIp, string SrcPort, string DstIp, string DstPort, bool HasFlow = true)
{
    /// <summary>无流信息（ARP / ICMP / 非 IP 帧）时的占位值。</summary>
    public static FlowEndpoints None { get; } = new("OTHER", "—", "—", "—", "—", false);
}

/// <summary>IP 归属地（原型常量表 / GeoIP 离线库的离线兜底：缺库时显示「未知」并退回按 IP 归类，NIC-3001）。</summary>
/// <param name="Code">两位码或 LAN/MC/??。</param>
/// <param name="Country">国家/类别名。</param>
/// <param name="Region">归属地说明。</param>
/// <param name="Tone">色调（lan/mc/geo）。</param>
internal sealed record IpGeo(string Code, string Country, string Region, string Tone);

/// <summary>网卡「数据包」视图行。</summary>
/// <param name="Packet">底层包 DTO。</param>
/// <param name="Time">本地时间文本。</param>
/// <param name="Endpoints">解析后的端点。</param>
/// <param name="SrcGeo">源归属地。</param>
/// <param name="DstGeo">目的归属地。</param>
/// <param name="ProtoLabel">协议显示名。</param>
/// <param name="ProtoKey">协议语义色键。</param>
/// <param name="Info">信息列文本。</param>
/// <param name="VerdictLabel">处理结论文本。</param>
/// <param name="VerdictKey">处理结论语义色键。</param>
internal sealed record NicPacketRow(
    PacketRowDto Packet,
    string Time,
    FlowEndpoints Endpoints,
    IpGeo SrcGeo,
    IpGeo DstGeo,
    string ProtoLabel,
    string ProtoKey,
    string Info,
    string VerdictLabel,
    string VerdictKey);

/// <summary>网卡「通信会话」视图行。</summary>
/// <param name="Key">会话聚合键（传输层 + 排序后的端点对）。</param>
/// <param name="Transport">传输层。</param>
/// <param name="Ep1">端点 1（<c>ip:port</c>）。</param>
/// <param name="Ep2">端点 2（<c>ip:port</c>）。</param>
/// <param name="Geo1">端点 1 归属地。</param>
/// <param name="Geo2">端点 2 归属地。</param>
/// <param name="ProtoLabel">会话主协议。</param>
/// <param name="ProtoKey">协议语义色键。</param>
/// <param name="ProcessName">进程名（无归属证据时为「未知」）。</param>
/// <param name="Start">开始时间文本。</param>
/// <param name="Duration">持续时长文本。</param>
/// <param name="Packets">包数。</param>
/// <param name="Bytes">字节数。</param>
/// <param name="Domains">域名信息（无解析能力时为「—」）。</param>
/// <param name="Cats">命中的网卡分类集合。</param>
/// <param name="FirstPacket">会话首包（点击会话行时联动详情）。</param>
internal sealed record NicFlowRow(
    string Key,
    string Transport,
    string Ep1,
    string Ep2,
    IpGeo Geo1,
    IpGeo Geo2,
    string ProtoLabel,
    string ProtoKey,
    string ProcessName,
    string Start,
    string Duration,
    int Packets,
    long Bytes,
    string Domains,
    IReadOnlyList<string> Cats,
    PacketRowDto FirstPacket);

/// <summary>统计分析行（排名 / 对象 / 数量 / 字节 / 占比）。</summary>
/// <param name="Rank">排名（从 1 起）。</param>
/// <param name="Label">对象名。</param>
/// <param name="Count">包数或请求数。</param>
/// <param name="Bytes">字节数。</param>
/// <param name="Pct">占比（百分比，按字节或请求数）。</param>
internal sealed record StatRow(int Rank, string Label, long Count, long Bytes, double Pct);

/// <summary>网卡「进程分析」视图行。</summary>
/// <param name="Name">进程名。</param>
/// <param name="Path">可执行文件路径（无归属证据时为「—」）。</param>
/// <param name="Packets">包数。</param>
/// <param name="Bytes">字节数。</param>
/// <param name="Flows">会话数。</param>
/// <param name="Protos">应用协议集合（以 <c>·</c> 连接）。</param>
internal sealed record NicProcessRow(string Name, string Path, long Packets, long Bytes, int Flows, string Protos);

/// <summary>应用 / Web 请求列表行（对齐原型 §29.13 列；无解析能力的字段按 CH25 显示「—」）。</summary>
/// <param name="Packet">底层包 DTO。</param>
/// <param name="Time">本地时间文本。</param>
/// <param name="ProcessName">进程名（无归属证据时为「未知」）。</param>
/// <param name="Method">HTTP 方法（未解析时为「—」）。</param>
/// <param name="ProtoLabel">协议显示名。</param>
/// <param name="ProtoKey">协议语义色键。</param>
/// <param name="Host">主机（目的地址；无流信息时为「—」）。</param>
/// <param name="Path">路径（未解析时为「—」）。</param>
/// <param name="StatusLabel">处理结果文本。</param>
/// <param name="StatusKey">处理结果语义色键。</param>
/// <param name="OwnerLabel">归属质量文本。</param>
/// <param name="OwnerKey">归属质量键。</param>
/// <param name="CryptoLabel">加密状态文本。</param>
/// <param name="CryptoKey">加密状态语义色键。</param>
/// <param name="HttpStatus">HTTP 响应状态码（仅 HTTP/1.x 响应包可得；否则为 <c>null</c>）。</param>
internal sealed record TxnRow(
    PacketRowDto Packet,
    string Time,
    string ProcessName,
    string Method,
    string ProtoLabel,
    string ProtoKey,
    string Host,
    string Path,
    string StatusLabel,
    string StatusKey,
    string OwnerLabel,
    string OwnerKey,
    string CryptoLabel,
    string CryptoKey,
    int? HttpStatus = null);

/// <summary>应用 / Web 会话聚合行（应用按进程、Web 按域名）。</summary>
/// <param name="Key">分组键（进程名或主机）。</param>
/// <param name="Title">显示名。</param>
/// <param name="RunningLabel">运行态文本（仅应用会话）。</param>
/// <param name="Running">是否运行中。</param>
/// <param name="Reqs">请求数。</param>
/// <param name="HostCount">主机数。</param>
/// <param name="Bytes">字节数。</param>
/// <param name="Protos">协议集合（以 <c>·</c> 连接）。</param>
/// <param name="StatusSummary">非放行处理结果计数（仅域名会话）。</param>
/// <param name="OwnerLabel">归属质量文本。</param>
/// <param name="OwnerKey">归属质量键。</param>
/// <param name="CryptoLabel">加密状态文本。</param>
/// <param name="CryptoKey">加密状态语义色键。</param>
/// <param name="Range">首末时间文本。</param>
/// <param name="FirstPacket">首包（点击会话行时联动详情）。</param>
internal sealed record TxnGroupRow(
    string Key,
    string Title,
    string RunningLabel,
    bool Running,
    int Reqs,
    int HostCount,
    long Bytes,
    string Protos,
    string StatusSummary,
    string OwnerLabel,
    string OwnerKey,
    string CryptoLabel,
    string CryptoKey,
    string Range,
    PacketRowDto FirstPacket);

/// <summary>
/// 工作台纯函数分析层（对齐原型 <c>js/data/nic-analysis.js</c> 与 <c>txn-analysis.js</c>）：
/// 包分类 / 通信会话聚合 / 统计分析 / 进程聚合 / 事务分组。不读全局状态、不改入参；
/// 数据全部来自 <see cref="PacketRowDto"/>，解析不到的字段按 CH25 显示「—」，不伪造。
/// </summary>
internal static partial class TrafficAnalysis
{
    private static readonly IpGeo UnknownGeo = new("??", "未知", "未收录", "geo");
    private static readonly IpGeo LoopbackGeo = new("LAN", "局域网", "本机 · 回环地址", "lan");
    private static readonly IpGeo PrivateGeo = new("LAN", "局域网", "私有地址", "lan");
    private static readonly IpGeo MulticastGeo = new("MC", "组播", "组播段", "mc");

    /// <summary>公网 IP → 归属地缓存上限（包表反复投影同一批对端，命中后不再解析与查库）。</summary>
    private const int GeoCacheLimit = 4096;
    private static readonly ConcurrentDictionary<uint, IpGeo> GeoCache = new();

    private static readonly string[] ProtocolRank = ["HTTP/1.1", "HTTP/2", "HTTP/3", "WebSocket", "gRPC", "QUIC", "DNS", "TLS", "SSH"];
    private static readonly (string Key, string Label)[] StatusLabels = [("blocked", "已拦截"), ("modified", "已修改"), ("dropped", "已丢弃")];

    /// <summary>解析流字符串为端点；无法解析时返回 <see cref="FlowEndpoints.None"/>。</summary>
    /// <param name="flow">流字符串（如 <c>tcp 10.0.2.15:12345 -&gt; 10.0.2.2:80</c>）。</param>
    public static FlowEndpoints ParseFlow(string? flow)
    {
        if (string.IsNullOrWhiteSpace(flow))
        {
            return FlowEndpoints.None;
        }

        var arrow = flow.IndexOf(" -> ", StringComparison.Ordinal);
        if (arrow <= 0)
        {
            return FlowEndpoints.None;
        }

        var left = flow[..arrow];
        var right = flow[(arrow + 4)..];
        var space = left.IndexOf(' ');
        var transport = space > 0 ? left[..space].ToUpperInvariant() : "OTHER";
        var source = space > 0 ? left[(space + 1)..] : left;
        var (srcIp, srcPort) = SplitEndpoint(source);
        var (dstIp, dstPort) = SplitEndpoint(right);
        return new FlowEndpoints(transport, srcIp, srcPort, dstIp, dstPort);
    }

    /// <summary>协议枚举 → 显示名。</summary>
    /// <param name="id">协议枚举。</param>
    public static string ProtocolLabel(ProtocolId id) => id switch
    {
        ProtocolId.Arp => "ARP",
        ProtocolId.Icmp => "ICMP",
        ProtocolId.Icmpv6 => "ICMPv6",
        ProtocolId.Tcp => "TCP",
        ProtocolId.Udp => "UDP",
        ProtocolId.Sctp => "SCTP",
        ProtocolId.Tls => "TLS",
        ProtocolId.Dns => "DNS",
        ProtocolId.Dhcp => "DHCP",
        ProtocolId.Ntp => "NTP",
        ProtocolId.Quic => "QUIC",
        ProtocolId.Http1 => "HTTP/1.1",
        ProtocolId.Http2 => "HTTP/2",
        ProtocolId.Http3 => "HTTP/3",
        ProtocolId.WebSocket => "WebSocket",
        ProtocolId.Sse => "SSE",
        ProtocolId.Grpc => "gRPC",
        ProtocolId.Protobuf => "Protobuf",
        ProtocolId.MessagePack => "MessagePack",
        ProtocolId.Redis => "Redis",
        ProtocolId.Smtp => "SMTP",
        ProtocolId.Ftp => "FTP",
        ProtocolId.Stun => "STUN",
        ProtocolId.Turn => "TURN",
        ProtocolId.Dtls => "DTLS",
        ProtocolId.Rtp => "RTP",
        ProtocolId.Rtcp => "RTCP",
        ProtocolId.Srtp => "SRTP",
        ProtocolId.WebRtc => "WebRTC",
        ProtocolId.Custom => "Custom",
        ProtocolId.Ipv4 => "IPv4",
        ProtocolId.Ipv6 => "IPv6",
        ProtocolId.Ethernet => "Ethernet",
        ProtocolId.Vlan => "VLAN",
        ProtocolId.LinuxSll => "Linux SLL",
        ProtocolId.NullLoopback => "Loopback",
        _ => "未知",
    };

    /// <summary>包的最具体协议显示名（应用协议 &gt; 传输层 &gt; 链路层）。</summary>
    /// <param name="packet">包 DTO。</param>
    public static string ProtoLabel(PacketRowDto packet)
    {
        if (packet.AppProtocol != ProtocolId.Unknown)
        {
            return ProtocolLabel(packet.AppProtocol);
        }

        var transport = ParseFlow(packet.Flow).Transport;
        if (transport != "OTHER")
        {
            return transport;
        }

        return packet.TopProtocol switch
        {
            ProtocolId.Ethernet or ProtocolId.Vlan or ProtocolId.LinuxSll or ProtocolId.NullLoopback or ProtocolId.Ipv4 or ProtocolId.Ipv6 or ProtocolId.Unknown => "其他",
            _ => ProtocolLabel(packet.TopProtocol),
        };
    }

    /// <summary>协议显示名 → 语义色键（原型 <c>nt-*</c>）。</summary>
    /// <param name="label">协议显示名。</param>
    public static string ProtoKeyOf(string label) => label switch
    {
        "HTTP/1.1" or "HTTP/2" or "HTTP/3" or "WebSocket" or "SSE" or "gRPC" => "http",
        "TLS" or "DTLS" => "tls",
        "SSH" => "ssh",
        "QUIC" => "quic",
        "UDP" => "udp",
        "DNS" => "dns",
        "TCP" or "SCTP" => "tcp",
        "ARP" or "ICMP" or "ICMPv6" => "arp",
        _ => "unknown",
    };

    /// <summary>包所属的网卡分类（一个包可属多类；只影响显示，不丢包、不改序号）。</summary>
    /// <param name="packet">包 DTO。</param>
    public static IReadOnlyList<string> NicCatsOf(PacketRowDto packet)
    {
        var cats = new List<string>(4);
        var label = ProtoLabel(packet);
        if (label == "ARP")
        {
            cats.Add("arp");
        }

        if (label == "ICMPv6")
        {
            cats.Add("icmpv6");
        }
        else if (label == "ICMP")
        {
            cats.Add("icmp");
        }

        var transport = ParseFlow(packet.Flow).Transport;
        if (transport == "TCP")
        {
            cats.Add("tcp");
        }
        else if (transport == "UDP")
        {
            cats.Add("udp");
        }

        if (label == "DNS")
        {
            cats.Add("dns");
        }

        if (ProtoKeyOf(label) == "http")
        {
            cats.Add("http");
        }

        if (label is "TLS" or "DTLS")
        {
            cats.Add("tls");
        }

        if (label == "SSH")
        {
            cats.Add("ssh");
        }

        return cats;
    }

    /// <summary>判断包是否命中网卡分类。</summary>
    /// <param name="packet">包 DTO。</param>
    /// <param name="cat">分类键（all 表示全部）。</param>
    public static bool MatchesNicCat(PacketRowDto packet, string cat)
    {
        if (string.IsNullOrEmpty(cat) || cat == "all")
        {
            return true;
        }

        return NicCatsOf(packet).Contains(cat, StringComparer.Ordinal);
    }

    /// <summary>是否 HTTP 事务类包（HTTP/1.1、HTTP/2、WebSocket 等）。</summary>
    /// <param name="packet">包 DTO。</param>
    public static bool IsHttp(PacketRowDto packet) => ProtoKeyOf(ProtoLabel(packet)) == "http";

    /// <summary>处理结论显示文本。</summary>
    /// <param name="verdict">结论枚举。</param>
    public static string VerdictLabel(PacketVerdict verdict) => verdict switch
    {
        PacketVerdict.Modified => "已修改",
        PacketVerdict.Blocked => "已拦截",
        PacketVerdict.Dropped => "已丢弃",
        _ => "放行",
    };

    /// <summary>处理结论语义色键（pass/modified/blocked/dropped）。</summary>
    /// <param name="verdict">结论枚举。</param>
    public static string VerdictKey(PacketVerdict verdict) => verdict switch
    {
        PacketVerdict.Modified => "modified",
        PacketVerdict.Blocked => "blocked",
        PacketVerdict.Dropped => "dropped",
        _ => "pass",
    };

    /// <summary>处理结论 → 语义色键（标签配色用）。</summary>
    /// <param name="key">结论键。</param>
    public static string VerdictTagKey(string key) => key switch
    {
        "modified" => "modified",
        "blocked" or "dropped" => "blocked",
        _ => "dec",
    };

    /// <summary>
    /// IP → 归属地：回环 / 私有 / 组播 / 链路本地本地判定；IPv4 公网地址查离线国家库
    /// （<see cref="GeoIpDatabase"/>，两位国家码 + 中文国名，结果按地址缓存）；IPv6 公网与库未收录地址
    /// 按 NIC-3001 显示「未知 / ??」。
    /// </summary>
    /// <param name="ip">IP 文本。</param>
    public static IpGeo GeoOf(string ip)
    {
        if (string.IsNullOrEmpty(ip) || ip == "—")
        {
            return UnknownGeo;
        }

        if (ip.Contains(':', StringComparison.Ordinal))
        {
            if (ip == "::1")
            {
                return LoopbackGeo;
            }

            if (ip.StartsWith("fe80", StringComparison.OrdinalIgnoreCase))
            {
                return PrivateGeo;
            }

            if (ip.StartsWith("fc", StringComparison.OrdinalIgnoreCase) || ip.StartsWith("fd", StringComparison.OrdinalIgnoreCase))
            {
                return PrivateGeo;
            }

            return ip.StartsWith("ff", StringComparison.OrdinalIgnoreCase) ? MulticastGeo : UnknownGeo;
        }

        if (!GeoIpDatabase.TryParseIpv4(ip, out var address))
        {
            return UnknownGeo;
        }

        var a = (byte)(address >> 24);
        var b = (byte)(address >> 16);
        if (a == 127)
        {
            return LoopbackGeo;
        }

        if (a == 10 || (a == 172 && b is >= 16 and <= 31) || (a == 192 && b == 168) || (a == 169 && b == 254))
        {
            return PrivateGeo;
        }

        if (a is >= 224 and <= 239)
        {
            return MulticastGeo;
        }

        return PublicGeo(address);
    }

    private static IpGeo PublicGeo(uint address)
    {
        if (GeoCache.TryGetValue(address, out var cached))
        {
            return cached;
        }

        if (!GeoIpDatabase.Shared.TryResolve(address, out var code))
        {
            return UnknownGeo;
        }

        var name = GeoIpDatabase.CountryNameZh(code);
        var geo = new IpGeo(code, name, name, "geo");
        if (GeoCache.Count >= GeoCacheLimit)
        {
            GeoCache.Clear();
        }

        GeoCache.TryAdd(address, geo);
        return geo;
    }

    /// <summary>
    /// 信息列文本：优先使用解析树最具体协议节点的摘要（如 <c>GET / HTTP/1.1</c>、<c>443 → 52114 [PSH, ACK] Seq=…</c>、
    /// <c>Standard query … example.com</c>）；无解析摘要时退回协议语义 + 方向。
    /// </summary>
    /// <param name="packet">包 DTO。</param>
    public static string InfoText(PacketRowDto packet)
    {
        if (!string.IsNullOrWhiteSpace(packet.InfoText))
        {
            return packet.InfoText!;
        }

        var label = ProtoLabel(packet);
        if (packet.AppProtocol == ProtocolId.Http1)
        {
            return packet.Direction switch
            {
                PacketDirection.Outbound => "HTTP 请求",
                PacketDirection.Inbound => "HTTP 响应",
                _ => "HTTP 报文",
            };
        }

        if (packet.AppProtocol == ProtocolId.Dns)
        {
            return packet.Direction == PacketDirection.Inbound ? "DNS 响应" : "DNS 查询";
        }

        var direction = packet.Direction switch
        {
            PacketDirection.Outbound => "发送",
            PacketDirection.Inbound => "接收",
            _ => "未知方向",
        };
        return $"{label} 数据 · {direction}";
    }

    /// <summary>
    /// 包端点：优先取流字符串；无流信息（ARP / ICMP 等非传输层帧）时退回解析得到的 IP 头 / ARP 协议地址（端口为「—」）。
    /// 返回值 <see cref="FlowEndpoints.HasFlow"/> 仅在流字符串有效时为 <c>true</c>（无流帧不参与会话聚合）。
    /// </summary>
    /// <param name="packet">包 DTO。</param>
    public static FlowEndpoints EndpointsOf(PacketRowDto packet)
    {
        var ep = ParseFlow(packet.Flow);
        if (ep.HasFlow)
        {
            return ep;
        }

        if (string.IsNullOrEmpty(packet.SrcIp) && string.IsNullOrEmpty(packet.DstIp))
        {
            return ep;
        }

        return new FlowEndpoints(
            "OTHER",
            string.IsNullOrEmpty(packet.SrcIp) ? "—" : packet.SrcIp!,
            packet.SrcPort?.ToString(CultureInfo.InvariantCulture) ?? "—",
            string.IsNullOrEmpty(packet.DstIp) ? "—" : packet.DstIp!,
            packet.DstPort?.ToString(CultureInfo.InvariantCulture) ?? "—",
            false);
    }

    /// <summary>构造网卡「数据包」视图行。</summary>
    /// <param name="packets">过滤后的包列表。</param>
    public static IReadOnlyList<NicPacketRow> PacketRows(IReadOnlyList<PacketRowDto> packets)
    {
        var rows = new List<NicPacketRow>(packets.Count);
        foreach (var packet in packets)
        {
            var ep = EndpointsOf(packet);
            var label = ProtoLabel(packet);
            rows.Add(new NicPacketRow(
                packet,
                packet.Timestamp.ToLocalTime().ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture),
                ep,
                GeoOf(ep.SrcIp),
                GeoOf(ep.DstIp),
                label,
                ProtoKeyOf(label),
                InfoText(packet),
                VerdictLabel(packet.Verdict),
                VerdictKey(packet.Verdict)));
        }

        return rows;
    }

    /// <summary>聚合通信会话（同传输层 + 同一对端点，不分方向）。</summary>
    /// <param name="packets">过滤后的包列表。</param>
    /// <param name="processName">进程名（页面级缺省；包自带归属优先，均无归属证据时用 <c>null</c> 归入「未知」）。</param>
    public static IReadOnlyList<NicFlowRow> Flows(IReadOnlyList<PacketRowDto> packets, string? processName = null)
    {
        var map = new Dictionary<string, FlowAccumulator>(StringComparer.Ordinal);
        var order = new List<FlowAccumulator>();
        foreach (var packet in packets)
        {
            var ep = ParseFlow(packet.Flow);
            if (!ep.HasFlow)
            {
                continue;
            }

            var key = FlowKeyOf(ep);
            if (!map.TryGetValue(key, out var acc))
            {
                acc = new FlowAccumulator(key, ep, packet, processName);
                map.Add(key, acc);
                order.Add(acc);
            }

            acc.Add(packet);
        }

        var rows = new List<NicFlowRow>(order.Count);
        foreach (var acc in order.OrderBy(item => item.FirstTimestamp).ThenBy(item => item.Key, StringComparer.Ordinal))
        {
            rows.Add(acc.ToRow());
        }

        return rows;
    }

    /// <summary>统计分析：dim = ip（源 IP）| protocol（应用协议）| country（对端国家），占比按字节。</summary>
    /// <param name="dim">维度。</param>
    /// <param name="packets">包列表。</param>
    public static IReadOnlyList<StatRow> Stats(string dim, IReadOnlyList<PacketRowDto> packets)
    {
        var map = new Dictionary<string, (string Label, long Count, long Bytes)>(StringComparer.Ordinal);
        foreach (var packet in packets)
        {
            var (key, label) = StatKey(dim, packet);
            map.TryGetValue(key, out var current);
            map[key] = (label, current.Count + 1, current.Bytes + packet.CapturedLength);
        }

        return Rank(map.Select(pair => (pair.Key, pair.Value.Label, pair.Value.Count, pair.Value.Bytes)), byBytes: true);
    }

    /// <summary>进程聚合：按包自带的进程归属分组；无归属证据的流量归入「未知」（页面级缺省进程名优先于「未知」）。</summary>
    /// <param name="packets">包列表。</param>
    /// <param name="processName">页面级缺省进程名（包自带归属优先；<c>null</c> 表示未归属包归入「未知」）。</param>
    public static IReadOnlyList<NicProcessRow> Processes(IReadOnlyList<PacketRowDto> packets, string? processName = null)
    {
        if (packets.Count == 0)
        {
            return [];
        }

        var fallback = string.IsNullOrEmpty(processName) ? "未知" : processName!;
        var map = new Dictionary<string, ProcessAccumulator>(StringComparer.Ordinal);
        var order = new List<ProcessAccumulator>();
        foreach (var packet in packets)
        {
            var name = string.IsNullOrEmpty(packet.ProcessName) ? fallback : packet.ProcessName!;
            if (!map.TryGetValue(name, out var acc))
            {
                acc = new ProcessAccumulator(name);
                map.Add(name, acc);
                order.Add(acc);
            }

            acc.Add(packet);
        }

        return [.. order
            .OrderByDescending(acc => acc.Packets)
            .ThenBy(acc => acc.Name, StringComparer.Ordinal)
            .Select(acc => acc.ToRow())];
    }

    /// <summary>构造应用 / Web 请求列表行。</summary>
    /// <param name="packets">包列表。</param>
    /// <param name="processName">进程名（<c>null</c> 表示「未知」）。</param>
    /// <param name="ownerKey">归属质量键（exact/high/inferred/unknown）。</param>
    public static IReadOnlyList<TxnRow> TxnRows(IReadOnlyList<PacketRowDto> packets, string? processName, string ownerKey)
    {
        var fallbackName = processName ?? "未知";
        var fallbackKey = string.IsNullOrEmpty(ownerKey) ? "unknown" : ownerKey;
        // 同流的 HTTP 主机（来自请求包 Host / HTTP/2 :authority）与 TLS SNI：响应 / 后续包本身不带，按流回填，保证同流归组一致。
        var flowHosts = new Dictionary<string, string>(StringComparer.Ordinal);
        var flowNames = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var packet in packets)
        {
            var flowKey = FlowKeyOf(packet);
            if (flowKey.Length == 0)
            {
                continue;
            }

            if (!string.IsNullOrEmpty(packet.HttpHost))
            {
                flowHosts.TryAdd(flowKey, packet.HttpHost!);
            }

            if (!string.IsNullOrEmpty(packet.ServerName))
            {
                flowNames.TryAdd(flowKey, packet.ServerName!);
            }
        }

        var rows = new List<TxnRow>(packets.Count);
        foreach (var packet in packets)
        {
            var ep = ParseFlow(packet.Flow);
            var label = ProtoLabel(packet);
            var crypto = CryptoOf(packet, label);
            // F115：优先用包自带的进程归属（按应用抓包随包落库）；无归属证据时才退回页面级缺省。
            var name = string.IsNullOrEmpty(packet.ProcessName) ? fallbackName : packet.ProcessName;
            var key = string.IsNullOrEmpty(packet.OwnerKey) ? fallbackKey : packet.OwnerKey;
            var host = HostOf(packet, ep, flowHosts, flowNames);
            rows.Add(new TxnRow(
                packet,
                packet.Timestamp.ToLocalTime().ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture),
                name,
                string.IsNullOrEmpty(packet.HttpMethod) ? "—" : packet.HttpMethod!,
                label,
                ProtoKeyOf(label),
                host,
                string.IsNullOrEmpty(packet.HttpPath) ? "—" : packet.HttpPath!,
                VerdictLabel(packet.Verdict),
                VerdictKey(packet.Verdict),
                OwnerLabel(key),
                key,
                crypto.Label,
                crypto.Key,
                packet.HttpStatus));
        }

        return rows;
    }

    private static string HostOf(PacketRowDto packet, FlowEndpoints ep, Dictionary<string, string> flowHosts, Dictionary<string, string> flowNames)
    {
        if (!string.IsNullOrEmpty(packet.HttpHost))
        {
            return packet.HttpHost!;
        }

        var flowKey = ep.HasFlow ? FlowKeyOf(ep) : string.Empty;
        if (flowKey.Length > 0)
        {
            if (flowHosts.TryGetValue(flowKey, out var flowHost))
            {
                return flowHost;
            }
        }

        if (!string.IsNullOrEmpty(packet.ServerName))
        {
            return packet.ServerName!;
        }

        if (flowKey.Length > 0 && flowNames.TryGetValue(flowKey, out var flowName))
        {
            return flowName;
        }

        if (!string.IsNullOrEmpty(packet.DnsQuery))
        {
            return packet.DnsQuery!;
        }

        return ep.HasFlow ? ep.DstIp : "—";
    }

    /// <summary>归属质量键 → 显示文本。</summary>
    /// <param name="key">exact/high/inferred/unknown。</param>
    public static string OwnerLabel(string key) => key switch
    {
        "exact" => "精确",
        "high" => "高",
        "inferred" => "推断",
        _ => "未知",
    };

    /// <summary>按会话聚合请求：应用按进程、Web 按主机。</summary>
    /// <param name="mode">app 或 web。</param>
    /// <param name="rows">请求行。</param>
    /// <param name="processName">进程名（应用模式使用）。</param>
    /// <param name="ownerKey">归属质量键。</param>
    public static IReadOnlyList<TxnGroupRow> TxnGroups(string mode, IReadOnlyList<TxnRow> rows, string? processName, string ownerKey)
    {
        var map = new Dictionary<string, GroupAccumulator>(StringComparer.Ordinal);
        var order = new List<GroupAccumulator>();
        foreach (var row in rows)
        {
            var key = mode == "app" ? row.ProcessName : row.Host;
            if (!map.TryGetValue(key, out var acc))
            {
                acc = new GroupAccumulator(key, row);
                map.Add(key, acc);
                order.Add(acc);
            }

            acc.Add(row);
        }

        var result = new List<TxnGroupRow>(order.Count);
        foreach (var acc in order.OrderByDescending(item => item.Reqs).ThenBy(item => item.Key, StringComparer.Ordinal))
        {
            result.Add(acc.ToRow(mode, processName, ownerKey));
        }

        return result;
    }

    /// <summary>事务统计：dim = app | host | status | proto | method，占比按请求数。</summary>
    /// <param name="dim">维度。</param>
    /// <param name="rows">请求行。</param>
    public static IReadOnlyList<StatRow> TxnStats(string dim, IReadOnlyList<TxnRow> rows)
    {
        var map = new Dictionary<string, (string Label, long Count, long Bytes)>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            var (key, label) = dim switch
            {
                "app" => (row.ProcessName, row.ProcessName),
                "host" => (row.Host, row.Host),
                "status" => (row.StatusKey, row.StatusLabel),
                "method" => (row.Method, row.Method == "—" ? "无方法" : row.Method),
                _ => (row.ProtoLabel, row.ProtoLabel),
            };
            map.TryGetValue(key, out var current);
            map[key] = (label, current.Count + 1, current.Bytes + row.Packet.CapturedLength);
        }

        return Rank(map.Select(pair => (pair.Key, pair.Value.Label, pair.Value.Count, pair.Value.Bytes)), byBytes: false);
    }

    /// <summary>改写队列：只留非「放行」事务（已拦截 / 已修改 / 已丢弃）。</summary>
    /// <param name="rows">请求行。</param>
    public static IReadOnlyList<TxnRow> TxnBlock(IReadOnlyList<TxnRow> rows) =>
        [.. rows.Where(row => row.StatusKey != "pass")];

    /// <summary>过滤包列表（方向 / 协议 / 状态）。</summary>
    /// <param name="packets">包列表。</param>
    /// <param name="filter">过滤条件。</param>
    public static IReadOnlyList<PacketRowDto> ApplyFilter(IReadOnlyList<PacketRowDto> packets, PacketFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        if (filter.IsEmpty)
        {
            return packets;
        }

        var result = new List<PacketRowDto>(packets.Count);
        foreach (var packet in packets)
        {
            if (filter.Matches(packet))
            {
                result.Add(packet);
            }
        }

        return result;
    }

    private static (string Key, string Label) StatKey(string dim, PacketRowDto packet)
    {
        if (dim == "protocol")
        {
            var label = ProtoLabel(packet);
            return (label, label);
        }

        if (dim == "country")
        {
            var ep = EndpointsOf(packet);
            var src = GeoOf(ep.SrcIp);
            var dst = GeoOf(ep.DstIp);
            var peer = src.Tone == "lan" || src.Tone == "mc" ? dst : src;
            return (peer.Code, $"{peer.Country}（{peer.Code}）");
        }

        var ip = EndpointsOf(packet).SrcIp;
        return (ip, ip);
    }

    private static int OwnerRank(string? key) => key switch
    {
        "exact" => 3,
        "high" => 2,
        "inferred" => 1,
        _ => 0,
    };

    private static List<StatRow> Rank(IEnumerable<(string Key, string Label, long Count, long Bytes)> items, bool byBytes)
    {
        var list = items.ToList();
        list.Sort((left, right) =>
        {
            var primary = byBytes ? right.Bytes.CompareTo(left.Bytes) : right.Count.CompareTo(left.Count);
            return primary != 0 ? primary : string.CompareOrdinal(left.Label, right.Label);
        });
        var total = byBytes ? list.Sum(item => item.Bytes) : list.Sum(item => item.Count);
        if (total <= 0)
        {
            total = 1;
        }

        var rows = new List<StatRow>(list.Count);
        for (var i = 0; i < list.Count; i++)
        {
            var item = list[i];
            var value = byBytes ? item.Bytes : item.Count;
            var pct = Math.Round(value * 1000d / total, 0, MidpointRounding.AwayFromZero) / 10d;
            rows.Add(new StatRow(i + 1, item.Label, item.Count, item.Bytes, pct));
        }

        return rows;
    }

    private static (string Key, string Label) CryptoOf(PacketRowDto packet, string protoLabel)
    {
        var key = ProtoKeyOf(protoLabel);
        if (key == "http")
        {
            return ("clear", "明文");
        }

        if (key is "tls" or "quic" || packet.AppProtocol == ProtocolId.Http3)
        {
            return ("tunnel", "未解密");
        }

        return ("other", "—");
    }

    /// <summary>包所属会话聚合键（传输层 + 排序后的端点对）；无流信息时返回空串。</summary>
    /// <param name="packet">包 DTO。</param>
    public static string FlowKeyOf(PacketRowDto packet)
    {
        var ep = ParseFlow(packet.Flow);
        return ep.HasFlow ? FlowKeyOf(ep) : string.Empty;
    }

    private static string FlowKeyOf(FlowEndpoints ep)
    {
        var left = $"{ep.SrcIp}:{ep.SrcPort}";
        var right = $"{ep.DstIp}:{ep.DstPort}";
        var pair = string.CompareOrdinal(left, right) <= 0 ? $"{left}|{right}" : $"{right}|{left}";
        return $"{ep.Transport}|{pair}";
    }

    private static (string Ip, string Port) SplitEndpoint(string endpoint)
    {
        if (endpoint.StartsWith('['))
        {
            var close = endpoint.IndexOf("]:", StringComparison.Ordinal);
            return close > 0 ? (endpoint[1..close], endpoint[(close + 2)..]) : (endpoint, "—");
        }

        var colon = endpoint.LastIndexOf(':');
        return colon < 0 ? (endpoint, "—") : (endpoint[..colon], endpoint[(colon + 1)..]);
    }

    private sealed class FlowAccumulator
    {
        private readonly string _key;
        private readonly FlowEndpoints _ep;
        private readonly PacketRowDto _first;
        private readonly Dictionary<string, int> _protocolCounts = new(StringComparer.Ordinal);
        private readonly HashSet<string> _cats = new(StringComparer.Ordinal);
        private readonly List<string> _domains = [];
        private string _processName;
        private int _processRank;
        private bool _hasPacketProcess;
        private long _bytes;
        private int _packets;
        private DateTimeOffset _lastTimestamp;

        public FlowAccumulator(string key, FlowEndpoints ep, PacketRowDto first, string? fallbackProcess)
        {
            _key = key;
            _ep = ep;
            _first = first;
            _processName = string.IsNullOrEmpty(fallbackProcess) ? "未知" : fallbackProcess!;
            FirstTimestamp = first.Timestamp;
            _lastTimestamp = first.Timestamp;
        }

        public string Key => _key;

        public DateTimeOffset FirstTimestamp { get; private set; }

        public void Add(PacketRowDto packet)
        {
            _packets++;
            _bytes += packet.CapturedLength;
            if (packet.Timestamp < FirstTimestamp)
            {
                FirstTimestamp = packet.Timestamp;
            }

            if (packet.Timestamp > _lastTimestamp)
            {
                _lastTimestamp = packet.Timestamp;
            }

            // 包自带进程归属优先：同流多包按归属质量取最强证据（exact > high > inferred > 有进程名）。
            if (!string.IsNullOrEmpty(packet.ProcessName))
            {
                var rank = Math.Max(1, OwnerRank(packet.OwnerKey));
                if (!_hasPacketProcess || rank > _processRank)
                {
                    _processName = packet.ProcessName!;
                    _processRank = rank;
                    _hasPacketProcess = true;
                }
            }

            AddDomain(packet.DnsQuery);
            AddDomain(packet.ServerName);
            AddDomain(packet.HttpHost);

            var label = ProtoLabel(packet);
            _protocolCounts.TryGetValue(label, out var count);
            _protocolCounts[label] = count + 1;
            foreach (var cat in NicCatsOf(packet))
            {
                _cats.Add(cat);
            }
        }

        public NicFlowRow ToRow()
        {
            var proto = _protocolCounts.Keys
                .OrderBy(label => Array.IndexOf(ProtocolRank, label) is var index && index >= 0 ? index : ProtocolRank.Length)
                .ThenBy(label => label, StringComparer.Ordinal)
                .FirstOrDefault() ?? _ep.Transport;
            var start = FirstTimestamp.ToLocalTime().ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture);
            var duration = DurationText(FirstTimestamp, _lastTimestamp);
            return new NicFlowRow(
                _key,
                _ep.Transport,
                $"{_ep.SrcIp}:{_ep.SrcPort}",
                $"{_ep.DstIp}:{_ep.DstPort}",
                GeoOf(_ep.SrcIp),
                GeoOf(_ep.DstIp),
                proto,
                ProtoKeyOf(proto),
                _processName,
                start,
                duration,
                _packets,
                _bytes,
                _domains.Count == 0 ? "—" : string.Join(" · ", _domains),
                _cats.OrderBy(cat => cat, StringComparer.Ordinal).ToList(),
                _first);
        }

        private void AddDomain(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return;
            }

            var trimmed = value.Trim();
            if (!_domains.Contains(trimmed, StringComparer.Ordinal))
            {
                _domains.Add(trimmed);
            }
        }
    }

    private sealed class ProcessAccumulator
    {
        private readonly HashSet<string> _flowKeys = new(StringComparer.Ordinal);
        private readonly List<string> _protos = [];
        private long _bytes;
        private string? _path;

        public ProcessAccumulator(string name) => Name = name;

        public string Name { get; }

        public int Packets { get; private set; }

        public void Add(PacketRowDto packet)
        {
            Packets++;
            _bytes += packet.CapturedLength;
            var flowKey = FlowKeyOf(packet);
            if (flowKey.Length > 0)
            {
                _flowKeys.Add(flowKey);
            }

            var label = ProtoLabel(packet);
            if (!_protos.Contains(label, StringComparer.Ordinal))
            {
                _protos.Add(label);
            }

            if (string.IsNullOrEmpty(_path) && !string.IsNullOrEmpty(packet.ProcessPath))
            {
                _path = packet.ProcessPath;
            }
        }

        public NicProcessRow ToRow() =>
            new(Name, _path ?? "—", Packets, _bytes, _flowKeys.Count, string.Join(" · ", _protos));
    }

    private sealed class GroupAccumulator
    {
        private readonly string _key;
        private readonly PacketRowDto _first;
        private readonly HashSet<string> _hosts = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _protos = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _statuses = new(StringComparer.Ordinal);
        private readonly List<TxnRow> _rows = [];
        private long _bytes;
        private DateTimeOffset _firstTimestamp;
        private DateTimeOffset _lastTimestamp;
        private string _cryptoKey = "clear";
        private string _cryptoLabel = "明文";
        private string? _packetOwnerKey;

        public GroupAccumulator(string key, TxnRow first)
        {
            _key = key;
            _first = first.Packet;
            _firstTimestamp = first.Packet.Timestamp;
            _lastTimestamp = first.Packet.Timestamp;
        }

        public string Key => _key;

        public int Reqs => _rows.Count;

        public void Add(TxnRow row)
        {
            _rows.Add(row);
            _bytes += row.Packet.CapturedLength;
            if (row.Packet.Timestamp < _firstTimestamp)
            {
                _firstTimestamp = row.Packet.Timestamp;
            }

            if (row.Packet.Timestamp > _lastTimestamp)
            {
                _lastTimestamp = row.Packet.Timestamp;
            }

            _hosts.Add(row.Host);
            _protos.TryGetValue(row.ProtoLabel, out var pc);
            _protos[row.ProtoLabel] = pc + 1;
            _statuses.TryGetValue(row.StatusKey, out var sc);
            _statuses[row.StatusKey] = sc + 1;
            if (row.CryptoKey == "tunnel" && _cryptoKey != "tunnel")
            {
                _cryptoKey = "tunnel";
                _cryptoLabel = row.CryptoLabel;
            }

            // F115：只统计包自带归属（随包落库）的最强证据；页面级缺省不参与分组归属判定。
            var packetKey = row.Packet.OwnerKey;
            if (!string.IsNullOrEmpty(packetKey) && OwnerRank(packetKey) > OwnerRank(_packetOwnerKey))
            {
                _packetOwnerKey = packetKey;
            }
        }

        public TxnGroupRow ToRow(string mode, string? processName, string ownerKey)
        {
            var protos = string.Join(" · ", _protos.OrderByDescending(pair => pair.Value).Select(pair => pair.Key));
            var range = $"{_firstTimestamp.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture)} ~ {_lastTimestamp.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture)}";
            // F115：分组的归属质量取组内最强的随包归属证据；组内均无证据时退回页面级缺省。
            var hasPacketOwner = OwnerRank(_packetOwnerKey) > 0;
            var effectiveOwnerKey = hasPacketOwner ? _packetOwnerKey! : ownerKey;
            var running = mode == "app"
                && _key is not ("未知" or "—")
                && !string.IsNullOrEmpty(_key)
                && ((processName is not null && processName != "未知") || hasPacketOwner);
            var parts = new List<string>(3);
            foreach (var (key, label) in StatusLabels)
            {
                if (_statuses.TryGetValue(key, out var count))
                {
                    parts.Add($"{label} {count}");
                }
            }

            var statusSummary = string.Join(" ", parts);
            return new TxnGroupRow(
                _key,
                _key,
                running ? "运行中" : "未运行",
                running,
                Reqs,
                _hosts.Count,
                _bytes,
                protos,
                statusSummary,
                OwnerLabel(effectiveOwnerKey),
                effectiveOwnerKey,
                _cryptoLabel,
                _cryptoKey,
                range,
                _first);
        }

        private static int OwnerRank(string? key) => key switch
        {
            "exact" => 3,
            "high" => 2,
            "inferred" => 1,
            _ => 0,
        };
    }

    private static string DurationText(DateTimeOffset start, DateTimeOffset end)
    {
        var span = end - start;
        if (span < TimeSpan.Zero)
        {
            span = TimeSpan.Zero;
        }

        return span.TotalMilliseconds >= 1000
            ? (span.TotalSeconds).ToString("0.0", CultureInfo.InvariantCulture) + " s"
            : Math.Round(span.TotalMilliseconds).ToString("0", CultureInfo.InvariantCulture) + " ms";
    }
}

/// <summary>工作台筛选条件（方向 / 协议 / 状态）；只影响显示，不丢包、不改序号（CH22）。</summary>
internal sealed class PacketFilter
{
    /// <summary>方向：all / out / in。</summary>
    public string Direction { get; set; } = "all";

    /// <summary>协议：all / tcp / udp / http。</summary>
    public string Protocol { get; set; } = "all";

    /// <summary>状态：all / pass / blocked / modified / dropped。</summary>
    public string Status { get; set; } = "all";

    /// <summary>是否未设置任何条件。</summary>
    public bool IsEmpty => Direction == "all" && Protocol == "all" && Status == "all";

    /// <summary>判断包是否命中筛选。</summary>
    /// <param name="packet">包 DTO。</param>
    public bool Matches(PacketRowDto packet)
    {
        ArgumentNullException.ThrowIfNull(packet);
        if (Direction == "out" && packet.Direction != PacketDirection.Outbound)
        {
            return false;
        }

        if (Direction == "in" && packet.Direction != PacketDirection.Inbound)
        {
            return false;
        }

        if (Protocol != "all")
        {
            var transport = TrafficAnalysis.ParseFlow(packet.Flow).Transport;
            var hit = Protocol switch
            {
                "tcp" => transport == "TCP",
                "udp" => transport == "UDP",
                "http" => TrafficAnalysis.IsHttp(packet),
                _ => true,
            };
            if (!hit)
            {
                return false;
            }
        }

        if (Status != "all" && TrafficAnalysis.VerdictKey(packet.Verdict) != Status)
        {
            return false;
        }

        return true;
    }

    /// <summary>清空全部条件。</summary>
    public void Reset()
    {
        Direction = "all";
        Protocol = "all";
        Status = "all";
    }
}
