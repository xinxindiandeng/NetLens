namespace NetLens.UI;

using System.Globalization;
using System.Runtime.CompilerServices;
using NetLens.Application.Dto;
using NetLens.Kernel.Models;

/// <summary>
/// <see cref="TrafficAnalysis"/> 的每包派生元数据缓存（GC 与 CPU 治理）：
/// 工作台每 500 ms 重投影同一批包，逐次解析流字符串 / 拼协议名 / 拼会话键会让 1 万个包每轮产生数十万次短命字符串分配；
/// 这里以包 DTO 实例为弱键只算一次，包移出表格后随弱键一起回收。包 DTO 不可变，缓存结果与逐次重算完全一致。
/// </summary>
internal static partial class TrafficAnalysis
{
    /// <summary>分类位：ARP。</summary>
    public const int CatArp = 1 << 0;

    /// <summary>分类位：ICMP。</summary>
    public const int CatIcmp = 1 << 1;

    /// <summary>分类位：ICMPv6。</summary>
    public const int CatIcmpv6 = 1 << 2;

    /// <summary>分类位：TCP。</summary>
    public const int CatTcp = 1 << 3;

    /// <summary>分类位：UDP。</summary>
    public const int CatUdp = 1 << 4;

    /// <summary>分类位：DNS。</summary>
    public const int CatDns = 1 << 5;

    /// <summary>分类位：HTTP 事务类（HTTP/1.1、HTTP/2、WebSocket 等）。</summary>
    public const int CatHttp = 1 << 6;

    /// <summary>分类位：TLS / DTLS。</summary>
    public const int CatTls = 1 << 7;

    /// <summary>分类位：SSH。</summary>
    public const int CatSsh = 1 << 8;

    private static readonly ConditionalWeakTable<PacketRowDto, PacketMeta>.CreateValueCallback MetaFactory =
        static packet => new PacketMeta(packet);

    private static readonly ConditionalWeakTable<PacketRowDto, PacketMeta> MetaCache = new();

    // 分类掩码只有 9 位（512 种）：预生成只读分类名数组并共享，避免每包 / 每会话重复分配小集合。
    private static readonly string[][] CatsByMask = BuildCatTable(sorted: false);
    private static readonly string[][] SortedCatsByMask = BuildCatTable(sorted: true);

    /// <summary>取传输层名（TCP / UDP / SCTP / OTHER），来自流字符串解析（缓存）。</summary>
    /// <param name="packet">包 DTO。</param>
    public static string TransportOf(PacketRowDto packet) => MetaOf(packet).Flow.Transport;

    /// <summary>取包分类掩码（与 <see cref="NicCatsOf"/> 的集合语义一致，热路径按位判断不分配集合）。</summary>
    /// <param name="packet">包 DTO。</param>
    public static int NicCatMaskOf(PacketRowDto packet) => MetaOf(packet).CatMask;

    /// <summary>包所属的网卡分类（一个包可属多类；只影响显示，不丢包、不改序号）。</summary>
    /// <param name="packet">包 DTO。</param>
    public static IReadOnlyList<string> NicCatsOf(PacketRowDto packet) => MetaOf(packet).Cats;

    /// <summary>判断包是否命中网卡分类。</summary>
    /// <param name="packet">包 DTO。</param>
    /// <param name="cat">分类键（all 表示全部）。</param>
    public static bool MatchesNicCat(PacketRowDto packet, string cat)
    {
        if (string.IsNullOrEmpty(cat) || cat == "all")
        {
            return true;
        }

        var mask = MetaOf(packet).CatMask;
        return cat switch
        {
            "arp" => (mask & CatArp) != 0,
            "icmp" => (mask & CatIcmp) != 0,
            "icmpv6" => (mask & CatIcmpv6) != 0,
            "tcp" => (mask & CatTcp) != 0,
            "udp" => (mask & CatUdp) != 0,
            "dns" => (mask & CatDns) != 0,
            "http" => (mask & CatHttp) != 0,
            "tls" => (mask & CatTls) != 0,
            "ssh" => (mask & CatSsh) != 0,
            _ => false,
        };
    }

    private static PacketMeta MetaOf(PacketRowDto packet)
    {
        ArgumentNullException.ThrowIfNull(packet);
        return MetaCache.GetValue(packet, MetaFactory);
    }

    private static string ComputeProtoLabel(PacketRowDto packet, string transport)
    {
        if (packet.AppProtocol != ProtocolId.Unknown)
        {
            return ProtocolLabel(packet.AppProtocol);
        }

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

    private static FlowEndpoints ComputeEndpoints(PacketRowDto packet, FlowEndpoints flow)
    {
        if (flow.HasFlow)
        {
            return flow;
        }

        if (string.IsNullOrEmpty(packet.SrcIp) && string.IsNullOrEmpty(packet.DstIp))
        {
            return flow;
        }

        return new FlowEndpoints(
            "OTHER",
            string.IsNullOrEmpty(packet.SrcIp) ? "—" : packet.SrcIp!,
            packet.SrcPort?.ToString(CultureInfo.InvariantCulture) ?? "—",
            string.IsNullOrEmpty(packet.DstIp) ? "—" : packet.DstIp!,
            packet.DstPort?.ToString(CultureInfo.InvariantCulture) ?? "—",
            false);
    }

    private static string ComputeInfoText(PacketRowDto packet, string label)
    {
        if (!string.IsNullOrWhiteSpace(packet.InfoText))
        {
            return packet.InfoText!;
        }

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

    private static int ComputeCatMask(string label, string transport)
    {
        var mask = 0;
        if (label == "ARP")
        {
            mask |= CatArp;
        }

        if (label == "ICMPv6")
        {
            mask |= CatIcmpv6;
        }
        else if (label == "ICMP")
        {
            mask |= CatIcmp;
        }

        if (transport == "TCP")
        {
            mask |= CatTcp;
        }
        else if (transport == "UDP")
        {
            mask |= CatUdp;
        }

        if (label == "DNS")
        {
            mask |= CatDns;
        }

        if (ProtoKeyOf(label) == "http")
        {
            mask |= CatHttp;
        }

        if (label is "TLS" or "DTLS")
        {
            mask |= CatTls;
        }

        if (label == "SSH")
        {
            mask |= CatSsh;
        }

        return mask;
    }

    /// <summary>取分类掩码对应的分类名数组（共享只读；原型顺序）。</summary>
    /// <param name="mask">分类位掩码。</param>
    private static string[] CatsForMask(int mask) => CatsByMask[mask & 0x1FF];

    /// <summary>取分类掩码对应的分类名数组（共享只读；按序数排序，供会话行输出）。</summary>
    /// <param name="mask">分类位掩码。</param>
    private static string[] SortedCatsForMask(int mask) => SortedCatsByMask[mask & 0x1FF];

    private static string[][] BuildCatTable(bool sorted)
    {
        var table = new string[512][];
        for (var mask = 0; mask < table.Length; mask++)
        {
            var cats = new List<string>(4);
            AddCat(cats, mask, CatArp, "arp");
            AddCat(cats, mask, CatIcmp, "icmp");
            AddCat(cats, mask, CatIcmpv6, "icmpv6");
            AddCat(cats, mask, CatTcp, "tcp");
            AddCat(cats, mask, CatUdp, "udp");
            AddCat(cats, mask, CatDns, "dns");
            AddCat(cats, mask, CatHttp, "http");
            AddCat(cats, mask, CatTls, "tls");
            AddCat(cats, mask, CatSsh, "ssh");
            if (sorted)
            {
                cats.Sort(StringComparer.Ordinal);
            }

            table[mask] = [.. cats];
        }

        return table;
    }

    private static void AddCat(List<string> cats, int mask, int bit, string name)
    {
        if ((mask & bit) != 0)
        {
            cats.Add(name);
        }
    }

    /// <summary>包级派生元数据（每条包 DTO 只构建一次）。</summary>
    private sealed class PacketMeta
    {
        public PacketMeta(PacketRowDto packet)
        {
            Flow = ParseFlow(packet.Flow);
            Endpoints = ComputeEndpoints(packet, Flow);
            FlowKey = Flow.HasFlow ? FlowKeyOf(Flow) : string.Empty;
            ProtoLabel = ComputeProtoLabel(packet, Flow.Transport);
            ProtoKey = ProtoKeyOf(ProtoLabel);
            Info = ComputeInfoText(packet, ProtoLabel);
            CatMask = ComputeCatMask(ProtoLabel, Flow.Transport);
            Cats = CatsForMask(CatMask);
        }

        /// <summary>流字符串解析结果（仅 <c>packet.Flow</c>，无回退）。</summary>
        public FlowEndpoints Flow { get; }

        /// <summary>端点（流字符串优先，非传输层帧回退到 IP 头 / ARP 地址）。</summary>
        public FlowEndpoints Endpoints { get; }

        /// <summary>会话聚合键（无流信息时为空串）。</summary>
        public string FlowKey { get; }

        /// <summary>最具体协议显示名。</summary>
        public string ProtoLabel { get; }

        /// <summary>协议语义色键。</summary>
        public string ProtoKey { get; }

        /// <summary>信息列文本。</summary>
        public string Info { get; }

        /// <summary>分类位掩码。</summary>
        public int CatMask { get; }

        /// <summary>分类键集合（原型顺序：arp / icmp / icmpv6 / tcp / udp / dns / http / tls / ssh）。</summary>
        public string[] Cats { get; }
    }
}
