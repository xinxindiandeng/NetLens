namespace NetLens.Services.Toolbox;

using System.Buffers.Binary;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

/// <summary>协议工具箱：链路层 / 网络层工具（VLAN、EtherType、OUI、ICMP、分片、子网）。</summary>
public static partial class ProtocolToolbox
{
    private static readonly Dictionary<ushort, (string Name, string Note)> EtherTypes = new()
    {
        [0x0800] = ("IPv4", "网际协议版本 4"),
        [0x0806] = ("ARP", "地址解析协议"),
        [0x8035] = ("RARP", "反向地址解析协议"),
        [0x8100] = ("VLAN（802.1Q）", "单层 VLAN 标签"),
        [0x86DD] = ("IPv6", "网际协议版本 6"),
        [0x8847] = ("MPLS", "MPLS 单播标签栈"),
        [0x8848] = ("MPLS", "MPLS 组播标签栈"),
        [0x8863] = ("PPPoE", "PPPoE 发现阶段"),
        [0x8864] = ("PPPoE", "PPPoE 会话阶段"),
        [0x888E] = ("EAPOL", "802.1X 端口认证"),
        [0x88A8] = ("QinQ（802.1ad）", "运营商级 VLAN 外层标签"),
        [0x88B5] = ("IEEE 802 本地实验", "本地实验用 EtherType（0x88B5–0x88B6）"),
        [0x88CC] = ("LLDP", "链路层发现协议"),
        [0x88E5] = ("MACsec", "802.1AE 链路加密"),
        [0x88F7] = ("PTP", "IEEE 1588 精确时间协议"),
        [0x8892] = ("PROFINET", "工业以太网 PROFINET"),
        [0x8906] = ("FCoE", "以太网光纤通道"),
        [0x9000] = ("Loopback", "以太网配置测试协议"),
        [0x0842] = ("WoL", "Wake-on-LAN 魔术包"),
    };

    private static readonly Dictionary<string, (string Name, string Note)> OuiVendors = new()
    {
        ["00:50:56"] = ("VMware, Inc.", "VMware 虚拟机"),
        ["00:0C:29"] = ("VMware, Inc.", "VMware 虚拟机"),
        ["00:05:69"] = ("VMware, Inc.", "VMware 虚拟机"),
        ["00:1C:14"] = ("VMware, Inc.", "VMware 虚拟机"),
        ["08:00:27"] = ("PCS Systemtechnik GmbH", "VirtualBox 虚拟机"),
        ["00:15:5D"] = ("Microsoft Corporation", "Hyper-V 虚拟网卡"),
        ["00:16:3E"] = ("Xensource, Inc.", "Xen 虚拟机"),
        ["52:54:00"] = ("QEMU / KVM", "QEMU 虚拟网卡（本地管理地址）"),
        ["00:1C:42"] = ("Parallels, Inc.", "Parallels 虚拟机"),
        ["A4:B1:C1"] = ("Apple, Inc.", "Apple 设备"),
        ["00:1B:63"] = ("Apple, Inc.", "Apple 设备"),
        ["00:25:00"] = ("Apple, Inc.", "Apple 设备"),
        ["18:65:90"] = ("Apple, Inc.", "Apple 设备"),
        ["F4:F5:D8"] = ("Google, Inc.", "Google 设备"),
        ["3C:5A:B4"] = ("Google, Inc.", "Google 设备"),
        ["00:1A:11"] = ("Google, Inc.", "Google 设备"),
        ["00:17:88"] = ("Philips Lighting B.V.", "Philips Hue 网关"),
        ["B8:27:EB"] = ("Raspberry Pi Foundation", "树莓派（旧批次）"),
        ["DC:A6:32"] = ("Raspberry Pi Trading Ltd", "树莓派 4"),
        ["E4:5F:01"] = ("Raspberry Pi Trading Ltd", "树莓派 4 / Zero 2"),
        ["00:E0:4C"] = ("Realtek Semiconductor Corp.", "Realtek 网卡"),
        ["00:1B:21"] = ("Intel Corporation", "Intel 网卡"),
        ["3C:97:0E"] = ("Wistron InfoComm", "OEM 无线网卡"),
    };

    private static readonly Dictionary<byte, (string Name, Dictionary<byte, string>? Codes)> IcmpTypes = new()
    {
        [0] = ("Echo Reply（回显应答，ping 应答）", null),
        [3] = ("Destination Unreachable（目的不可达）", new Dictionary<byte, string>
        {
            [0] = "网络不可达", [1] = "主机不可达", [2] = "协议不可达", [3] = "端口不可达",
            [4] = "需要分片但 DF 置位", [5] = "源路由失败", [6] = "目的网络未知", [7] = "目的主机未知",
            [9] = "网络被管理策略禁止", [10] = "主机被管理策略禁止", [13] = "通信被管理策略禁止",
        }),
        [4] = ("Source Quench（源抑制，已废弃）", null),
        [5] = ("Redirect（重定向）", new Dictionary<byte, string>
        {
            [0] = "网络重定向", [1] = "主机重定向", [2] = "TOS 与网络重定向", [3] = "TOS 与主机重定向",
        }),
        [8] = ("Echo Request（回显请求，ping 请求）", null),
        [9] = ("Router Advertisement（路由器通告）", null),
        [10] = ("Router Solicitation（路由器请求）", null),
        [11] = ("Time Exceeded（超时）", new Dictionary<byte, string>
        {
            [0] = "TTL 传输超时（traceroute 常见）", [1] = "分片重组超时",
        }),
        [12] = ("Parameter Problem（参数问题）", new Dictionary<byte, string>
        {
            [0] = "指针指示错误字节", [1] = "缺少必需选项", [2] = "长度错误",
        }),
        [13] = ("Timestamp Request（时间戳请求）", null),
        [14] = ("Timestamp Reply（时间戳应答）", null),
        [15] = ("Information Request（信息请求）", null),
        [16] = ("Information Reply（信息应答）", null),
        [17] = ("Address Mask Request（地址掩码请求）", null),
        [18] = ("Address Mask Reply（地址掩码应答）", null),
        [30] = ("Traceroute（追踪路由）", null),
    };

    /// <summary>VLAN 标签解析：输入 2 B TCI，或 4 B TPID + TCI，拆 PCP / DEI / VID。</summary>
    internal static string Vlan(string text)
    {
        var bytes = ParseHex(text);
        if (bytes.Length is not (2 or 4))
        {
            throw new FormatException($"VLAN 输入应为 2 B（TCI，如 2064）或 4 B（TPID + TCI，如 81002064），当前 {bytes.Length} B。");
        }

        var builder = new StringBuilder();
        var tciBytes = bytes.AsSpan();
        if (bytes.Length == 4)
        {
            var tpid = BinaryPrimitives.ReadUInt16BigEndian(bytes);
            if (tpid is not (0x8100 or 0x88A8 or 0x9100 or 0x9200))
            {
                throw new FormatException($"前 2 字节 0x{tpid.ToString("X4", CultureInfo.InvariantCulture)} 不是常见 VLAN TPID（0x8100 / 0x88A8 / 0x9100 / 0x9200）。");
            }

            var tag = tpid switch
            {
                0x8100 => "802.1Q",
                0x88A8 => "802.1ad QinQ 外层",
                _ => "厂商扩展",
            };
            builder.Append("TPID：0x").Append(tpid.ToString("X4", CultureInfo.InvariantCulture)).Append('（').Append(tag).AppendLine("）");
            tciBytes = bytes.AsSpan(2);
        }

        var tci = BinaryPrimitives.ReadUInt16BigEndian(tciBytes);
        var pcp = (tci >> 13) & 0x7;
        var dei = (tci >> 12) & 0x1;
        var vid = tci & 0x0FFF;
        builder.Append("TCI：0x").Append(tci.ToString("X4", CultureInfo.InvariantCulture)).AppendLine();
        builder.Append("PCP（优先级）：").Append(pcp).AppendLine(pcp == 0 ? "（尽力而为，默认）" : "（0–7，数值越大优先级越高）");
        builder.Append("DEI（丢弃合格）：").Append(dei).AppendLine(dei == 1 ? "（拥塞时可优先丢弃）" : "（不优先丢弃）");
        builder.Append("VID（VLAN ID）：").Append(vid).AppendLine(vid switch
        {
            0 => "（仅表示优先级，无 VLAN）",
            4095 => "（保留值，不得使用）",
            _ => string.Empty,
        });
        return builder.ToString().TrimEnd();
    }

    /// <summary>EtherType 查询：输入 0x0800 / 0800 / 86DD 或协议名（如 IPv6、ARP）。</summary>
    internal static string EtherType(string text)
    {
        if (text.Length == 0)
        {
            throw new FormatException("请先输入 EtherType（如 0x0800、0x86DD）或协议名（如 IPv6、ARP）。");
        }

        var raw = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? text[2..] : text;
        if (raw.Length is > 0 and <= 4 && raw.All(Uri.IsHexDigit) && (raw.Length < 4 || text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) || !raw.All(char.IsDigit) || raw[0] == '0'))
        {
            var value = ushort.Parse(raw, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return EtherTypes.TryGetValue(value, out var known)
                ? $"EtherType 0x{value.ToString("X4", CultureInfo.InvariantCulture)}：{known.Name}（{known.Note}）"
                : $"EtherType 0x{value.ToString("X4", CultureInfo.InvariantCulture)}：本地表未收录（可在 IEEE EtherType 注册表查证）";
        }

        if (raw.Length > 0 && raw.Length <= 4 && raw.All(Uri.IsHexDigit))
        {
            // 4 位纯数字（如 2048）：先按十进制理解成 0x0800，再按十六进制 0x2048 兜底
            if (ushort.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var dec) && EtherTypes.TryGetValue(dec, out var byDec))
            {
                return $"EtherType 0x{dec.ToString("X4", CultureInfo.InvariantCulture)}：{byDec.Name}（{byDec.Note}）";
            }

            var hexValue = ushort.Parse(raw, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return EtherTypes.TryGetValue(hexValue, out var byHex)
                ? $"EtherType 0x{hexValue.ToString("X4", CultureInfo.InvariantCulture)}：{byHex.Name}（{byHex.Note}）"
                : $"EtherType 0x{hexValue.ToString("X4", CultureInfo.InvariantCulture)}：本地表未收录（可在 IEEE EtherType 注册表查证）";
        }

        var exact = EtherTypes.Where(pair => pair.Value.Name.StartsWith(text, StringComparison.OrdinalIgnoreCase)).ToList();
        var matches = exact.Count > 0
            ? exact
            : EtherTypes.Where(pair => pair.Value.Name.Contains(text, StringComparison.OrdinalIgnoreCase)
                || pair.Value.Note.Contains(text, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count == 0)
        {
            throw new FormatException($"未找到 EtherType 或协议名：{text}（示例：0x0800、0x86DD、IPv6、ARP）。");
        }

        var builder = new StringBuilder();
        foreach (var pair in matches)
        {
            builder.Append("0x").Append(pair.Key.ToString("X4", CultureInfo.InvariantCulture))
                .Append(" → ").Append(pair.Value.Name).Append('（').Append(pair.Value.Note).AppendLine("）");
        }

        return builder.ToString().TrimEnd();
    }

    /// <summary>MAC OUI 厂商查询：输入完整 MAC 或 3 字节 OUI，查本地厂商表并拆 I/G、U/L 位。</summary>
    internal static string Oui(string text)
    {
        var raw = text.Replace(":", string.Empty, StringComparison.Ordinal)
            .Replace("-", string.Empty, StringComparison.Ordinal)
            .Replace(".", string.Empty, StringComparison.Ordinal)
            .Replace(" ", string.Empty, StringComparison.Ordinal);
        if (raw.Length is not (6 or 12) || !raw.All(Uri.IsHexDigit))
        {
            throw new FormatException($"MAC 应为 6 组十六进制（如 A4:B1:C1:0E:7D:22）或 3 字节 OUI（如 A4B1C1），当前：{text}。");
        }

        var bytes = Convert.FromHexString(raw);
        var oui = FormatMac(bytes.AsSpan(0, 3));
        var first = bytes[0];
        var multicast = (first & 0x01) != 0;
        var local = (first & 0x02) != 0;
        var builder = new StringBuilder();
        if (bytes.Length == 6)
        {
            builder.Append("MAC：").AppendLine(FormatMac(bytes));
        }

        builder.Append("OUI：").AppendLine(oui.Replace(':', '-'));
        builder.Append("厂商：").AppendLine(OuiVendors.TryGetValue(oui, out var vendor)
            ? $"{vendor.Name}（{vendor.Note}）"
            : "本地表未收录（可在 IEEE OUI 数据库查证）");
        builder.Append("类型：").AppendLine(multicast ? "组播 / 广播（I/G=1）" : "单播（I/G=0）");
        builder.Append("管理：").AppendLine(local ? "本地管理（U/L=1，虚拟网卡或随机 MAC 常见）" : "全局唯一（U/L=0，IEEE 分配）");
        return builder.ToString().TrimEnd();
    }

    /// <summary>ICMP 类型 / 代码查询：输入 8/0、3 3、8 等。</summary>
    internal static string Icmp(string text)
    {
        var parts = text.Split(['/', ' ', ':', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length is 0 or > 2)
        {
            throw new FormatException($"ICMP 输入应为「类型」或「类型/代码」（如 8/0、3/3），当前：{text}。");
        }

        if (!byte.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var type))
        {
            throw new FormatException($"ICMP 类型必须是 0–255 的整数，当前：{parts[0]}。");
        }

        if (parts.Length == 2 && !byte.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
        {
            throw new FormatException($"ICMP 代码必须是 0–255 的整数，当前：{parts[1]}。");
        }

        var builder = new StringBuilder();
        if (!IcmpTypes.TryGetValue(type, out var info))
        {
            builder.Append("类型 ").Append(type).AppendLine("：未知类型（本地表未收录）");
            if (parts.Length == 2)
            {
                builder.Append("代码 ").Append(parts[1]).AppendLine("：随类型而定");
            }

            return builder.ToString().TrimEnd();
        }

        builder.Append("类型 ").Append(type).Append('：').AppendLine(info.Name);
        if (parts.Length == 2)
        {
            var code = byte.Parse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture);
            var meaning = info.Codes is null
                ? (code == 0 ? "该类型不区分代码（通常为 0）" : $"该类型不区分代码（通常为 0，当前输入 {code}）")
                : (info.Codes.TryGetValue(code, out var known) ? known : "该类型下的未知 / 未收录代码");
            builder.Append("代码 ").Append(code).Append('：').AppendLine(meaning);
        }
        else if (info.Codes is not null)
        {
            builder.AppendLine("常见代码：");
            foreach (var pair in info.Codes.OrderBy(pair => pair.Key))
            {
                builder.Append("  ").Append(pair.Key).Append(" = ").AppendLine(pair.Value);
            }
        }

        return builder.ToString().TrimEnd();
    }

    /// <summary>IPv4 分片偏移字段换算：13 位字段值 × 8 = 字节偏移。</summary>
    internal static string Frag(string text)
    {
        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var field) || field is < 0 or > 8191)
        {
            throw new FormatException($"分片偏移字段必须是 0–8191 的整数（13 位，单位 8 B），当前：{text}。");
        }

        return $"分片偏移字段：{field}\n字节偏移：{field * 8} B（{field} × 8）\n范围：0–65528 B（13 位字段 × 8 B）\n"
            + "说明：MF=1 表示后面还有分片；偏移 0 且 MF=0 为完整报文；偏移非 0 且 MF=0 为最后一个分片。";
    }

    /// <summary>IPv4 子网计算：输入 IP/前缀（如 192.168.1.24/24），算网络 / 广播 / 可用范围。</summary>
    internal static string Subnet(string text)
    {
        var slash = text.IndexOf('/', StringComparison.Ordinal);
        if (slash <= 0 || slash == text.Length - 1)
        {
            throw new FormatException($"子网输入应为「IP/前缀」（如 192.168.1.24/24），当前：{text}。");
        }

        var ipText = text[..slash].Trim();
        var prefixText = text[(slash + 1)..].Trim();
        if (!IPAddress.TryParse(ipText, out var address) || address.AddressFamily != AddressFamily.InterNetwork)
        {
            throw new FormatException($"「{ipText}」不是合法的 IPv4 地址（本工具只算子网）。");
        }

        if (!int.TryParse(prefixText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var prefix) || prefix is < 0 or > 32)
        {
            throw new FormatException($"前缀长度必须是 0–32 的整数，当前：{prefixText}。");
        }

        var ip = BinaryPrimitives.ReadUInt32BigEndian(address.GetAddressBytes());
        var mask = prefix == 0 ? 0u : 0xFFFF_FFFFu << (32 - prefix);
        var network = ip & mask;
        var broadcast = network | ~mask;
        var total = 1UL << (32 - prefix);
        var usable = prefix >= 31 ? total : total - 2;
        var first = prefix >= 31 ? network : network + 1;
        var last = prefix >= 31 ? broadcast : broadcast - 1;

        var builder = new StringBuilder();
        builder.Append("输入：").Append(ipText).Append('/').AppendLine(prefix.ToString(CultureInfo.InvariantCulture));
        builder.Append("网络地址：").AppendLine(FormatIpv4(network));
        builder.Append("广播地址：").AppendLine(FormatIpv4(broadcast));
        builder.Append("子网掩码：").Append(FormatIpv4(mask)).Append("（/").Append(prefix.ToString(CultureInfo.InvariantCulture)).AppendLine("）");
        builder.Append("通配符掩码：").AppendLine(FormatIpv4(~mask));
        builder.Append("可用范围：").Append(FormatIpv4(first)).Append(" – ").Append(FormatIpv4(last))
            .Append('（').Append(usable.ToString(CultureInfo.InvariantCulture)).AppendLine(" 个）");
        builder.Append("地址总数：").Append(total.ToString(CultureInfo.InvariantCulture)).AppendLine();
        builder.Append("地址类型：").AppendLine(ClassifyIpv4(network));
        if (prefix == 31)
        {
            builder.AppendLine("说明：/31 为点对点链路（RFC 3021），两个地址都可用作主机地址。");
        }
        else if (prefix == 32)
        {
            builder.AppendLine("说明：/32 为单主机地址（网络地址与广播地址就是它本身）。");
        }

        return builder.ToString().TrimEnd();
    }

    private static string FormatIpv4(uint value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        return new IPAddress(bytes).ToString();
    }

    private static string ClassifyIpv4(uint address)
    {
        var a = (byte)(address >> 24);
        var b = (byte)(address >> 16);
        if (a == 10 || (a == 172 && b is >= 16 and <= 31) || (a == 192 && b == 168))
        {
            return "私有地址（RFC 1918）";
        }

        if (a == 127)
        {
            return "环回地址（本机）";
        }

        if (a == 169 && b == 254)
        {
            return "链路本地地址（APIPA）";
        }

        if (a == 100 && b is >= 64 and <= 127)
        {
            return "运营商级 NAT（CGNAT，RFC 6598）";
        }

        if (a is >= 224 and <= 239)
        {
            return "组播地址（D 类）";
        }

        if (a >= 240)
        {
            return "保留地址（E 类）";
        }

        if (a == 0)
        {
            return "本网络 / 未指定地址（保留）";
        }

        return "公网地址";
    }
}
