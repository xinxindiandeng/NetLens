namespace NetLens.Services.Toolbox;

using System.Globalization;
using System.Text;

/// <summary>协议工具箱：传输层/TLS/DNS 类工具（校验和、端口、套件号、域名编码）。</summary>
public static partial class ProtocolToolbox
{
    private static readonly Dictionary<int, string> PortServices = new()
    {
        [20] = "FTP-DATA", [21] = "FTP", [22] = "SSH", [23] = "Telnet", [25] = "SMTP",
        [53] = "DNS", [67] = "DHCP 服务端", [68] = "DHCP 客户端", [69] = "TFTP",
        [80] = "HTTP", [110] = "POP3", [123] = "NTP", [135] = "MSRPC", [137] = "NetBIOS-NS",
        [139] = "NetBIOS-SSN", [143] = "IMAP", [161] = "SNMP", [389] = "LDAP", [443] = "HTTPS / QUIC",
        [445] = "SMB", [465] = "SMTPS", [514] = "Syslog", [587] = "SMTP 提交", [636] = "LDAPS",
        [853] = "DoT", [993] = "IMAPS", [995] = "POP3S", [1433] = "SQL Server", [1521] = "Oracle",
        [1883] = "MQTT", [3306] = "MySQL", [3389] = "RDP", [5353] = "mDNS", [5432] = "PostgreSQL",
        [6379] = "Redis", [8080] = "HTTP 备用", [8443] = "HTTPS 备用", [9200] = "Elasticsearch",
    };

    private static readonly Dictionary<ushort, (string Name, string Security)> TlsSuites = new()
    {
        [0x1301] = ("TLS_AES_128_GCM_SHA256", "TLS 1.3，安全"),
        [0x1302] = ("TLS_AES_256_GCM_SHA384", "TLS 1.3，安全"),
        [0x1303] = ("TLS_CHACHA20_POLY1305_SHA256", "TLS 1.3，安全"),
        [0xC02B] = ("TLS_ECDHE_ECDSA_WITH_AES_128_GCM_SHA256", "TLS 1.2 前向保密，安全"),
        [0xC02F] = ("TLS_ECDHE_RSA_WITH_AES_128_GCM_SHA256", "TLS 1.2 前向保密，安全"),
        [0xC030] = ("TLS_ECDHE_RSA_WITH_AES_256_GCM_SHA384", "TLS 1.2 前向保密，安全"),
        [0xCCA8] = ("TLS_ECDHE_RSA_WITH_CHACHA20_POLY1305_SHA256", "TLS 1.2 前向保密，安全"),
        [0x002F] = ("TLS_RSA_WITH_AES_128_CBC_SHA", "已过时，无前向保密"),
        [0x0035] = ("TLS_RSA_WITH_AES_256_CBC_SHA", "已过时，无前向保密"),
        [0x000A] = ("TLS_RSA_WITH_3DES_EDE_CBC_SHA", "不安全（3DES）"),
    };

    private static readonly Dictionary<uint, string> QuicVersions = new()
    {
        [0x00000001] = "QUIC v1（RFC 9000）",
        [0x6b3343cf] = "QUIC v2（RFC 9369）",
        [0xff00001d] = "IETF 草案 29",
    };

    private static readonly Dictionary<ushort, string> DnsRecordTypes = new()
    {
        [1] = "A", [2] = "NS", [5] = "CNAME", [6] = "SOA", [12] = "PTR", [15] = "MX",
        [16] = "TXT", [28] = "AAAA", [33] = "SRV", [43] = "DS", [46] = "RRSIG",
        [64] = "SVCB", [65] = "HTTPS", [255] = "ANY",
    };

    /// <summary>16 位反码和（RFC 1071）；不构造伪首部，结果仅作负载校验参考。</summary>
    internal static string Checksum(string text)
    {
        var bytes = ParseHex(text);
        long sum = 0;
        for (var i = 0; i < bytes.Length; i += 2)
        {
            var word = i + 1 < bytes.Length ? (bytes[i] << 8) | bytes[i + 1] : bytes[i] << 8;
            sum += word;
        }

        while (sum > 0xFFFF)
        {
            sum = (sum & 0xFFFF) + (sum >> 16);
        }

        var result = (ushort)~sum;
        return $"反码和校验：0x{result:X4}（{bytes.Length} B，未含伪首部）\n"
            + "说明：TCP/UDP 实际校验和需要 IPv4 伪首部（源/目的地址+协议+长度），请以抓包里的校验和字段为准。";
    }

    /// <summary>端口 → 服务名。</summary>
    internal static string Port(string text)
    {
        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var port) || port is < 0 or > 65535)
        {
            throw new FormatException($"端口必须是 0–65535 的整数，当前：{text}。");
        }

        var name = PortServices.TryGetValue(port, out var service) ? service : "未知（本地表未收录）";
        var range = port switch
        {
            < 1024 => "知名端口（0–1023）",
            < 49152 => "注册端口（1024–49151）",
            _ => "动态/私有端口（49152–65535）",
        };
        return $"端口 {port}：{name}\n范围：{range}";
    }

    /// <summary>TLS 套件号 / QUIC 版本号查询（同时接受十进制与 0x 前缀）。</summary>
    internal static string Suite(string text)
    {
        var raw = text.Replace("0x", string.Empty, StringComparison.OrdinalIgnoreCase).Trim();
        if (!uint.TryParse(raw, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value) || raw.Length == 0)
        {
            throw new FormatException($"请按十六进制输入套件号（如 0x1301、1302）。当前：{text}。");
        }

        if (value <= 0xFFFF && TlsSuites.TryGetValue((ushort)value, out var suite))
        {
            return $"TLS 套件 0x{value:X4}：{suite.Name}\n安全性：{suite.Security}";
        }

        if (QuicVersions.TryGetValue(value, out var quic))
        {
            return $"QUIC 版本 0x{value:X8}：{quic}";
        }

        if (value <= 0xFFFF)
        {
            return $"TLS 套件 0x{value:X4}：本地表未收录（可在 IANA TLS Cipher Suites 查证）";
        }

        return $"0x{value:X8}：既不是已知 TLS 套件也不是已知 QUIC 版本";
    }

    /// <summary>域名 DNS 标签编码：域名 → 长度前缀 Hex；Hex → 反向解码。</summary>
    internal static string DnsName(string text)
    {
        // 判别：不含点且形如 Hex 的输入按「编码后的名称」解码，其余按域名编码
        if (!text.Contains('.', StringComparison.Ordinal) && LooksLikeHex(text) && text.Length >= 4)
        {
            var bytes = ParseHex(text);
            var labels = new List<string>();
            var index = 0;
            while (index < bytes.Length)
            {
                var length = bytes[index];
                if (length == 0)
                {
                    break;
                }

                if (length > 63 || index + 1 + length > bytes.Length)
                {
                    throw new FormatException($"DNS 标签长度非法（{length}）或数据被截断，位置 {index}。");
                }

                labels.Add(Encoding.ASCII.GetString(bytes, index + 1, length));
                index += 1 + length;
            }

            return labels.Count == 0
                ? "该 Hex 不像 DNS 名称（首字节长度为 0）。"
                : $"Hex → 域名：{string.Join('.', labels)}（{labels.Count} 个标签）";
        }

        var name = text.TrimEnd('.');
        if (name.Length == 0)
        {
            throw new FormatException("请先输入域名（如 example.com）或 DNS 名称 Hex。");
        }

        var labelsOut = name.Split('.');
        var bytesOut = new List<byte>();
        foreach (var label in labelsOut)
        {
            if (label.Length is 0 or > 63)
            {
                throw new FormatException($"标签「{label}」长度必须在 1–63 之间。");
            }

            bytesOut.Add((byte)label.Length);
            bytesOut.AddRange(Encoding.ASCII.GetBytes(label));
        }

        bytesOut.Add(0);
        if (bytesOut.Count > 255)
        {
            throw new FormatException($"编码后 {bytesOut.Count} B 超过 DNS 名称上限 255 B。");
        }

        var hex = string.Concat(bytesOut.Select(b => b.ToString("x2", CultureInfo.InvariantCulture)));
        return $"域名 → DNS 编码：{hex}\n编码长度：{bytesOut.Count} B，标签数：{labelsOut.Length}\n"
            + "常见记录类型：" + string.Join("、", DnsRecordTypes.Take(6).Select(p => $"{p.Value}={p.Key}"));
    }
}
