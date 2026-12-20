namespace NetLens.Modules.Classification;

/// <summary>内置默认着色规则（优先级降序：专家 → HTTP → DNS → ARP → ICMP → TCP → UDP）。</summary>
public static class DefaultColorRules
{
    private const string ExpertId = "6f1c2d10-0001-4a01-9a01-000000000001";
    private const string HttpId = "6f1c2d10-0002-4a01-9a01-000000000002";
    private const string DnsId = "6f1c2d10-0003-4a01-9a01-000000000003";
    private const string ArpId = "6f1c2d10-0004-4a01-9a01-000000000004";
    private const string IcmpId = "6f1c2d10-0005-4a01-9a01-000000000005";
    private const string TcpId = "6f1c2d10-0006-4a01-9a01-000000000006";
    private const string UdpId = "6f1c2d10-0007-4a01-9a01-000000000007";

    /// <summary>创建默认着色规则列表。</summary>
    public static IReadOnlyList<ColorRule> Create() =>
    [
        new(Guid.Parse(ExpertId), "含专家信息", "pkt.has_expert", "#FFEBEE", "#B71C1C", 100),
        new(Guid.Parse(HttpId), "HTTP", "http", "#E8F5E9", "#1B5E20", 90),
        new(Guid.Parse(DnsId), "DNS", "dns", "#E3F2FD", "#0D47A1", 80),
        new(Guid.Parse(ArpId), "ARP", "arp", "#F3E5F5", "#4A148C", 70),
        new(Guid.Parse(IcmpId), "ICMP", "icmp", "#FFF3E0", "#E65100", 60),
        new(Guid.Parse(TcpId), "TCP", "tcp", "#F5F5F5", "#212121", 50),
        new(Guid.Parse(UdpId), "UDP", "udp", "#FFFDE7", "#827717", 40),
    ];
}
