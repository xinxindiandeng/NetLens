namespace NetLens.Services.Toolbox;

using System.Globalization;
using System.Text;

/// <summary>协议工具箱：DNS 记录类型与标志位解析。</summary>
public static partial class ProtocolToolbox
{
    private static readonly Dictionary<ushort, string> DnsTypeNotes = new()
    {
        [1] = "A：IPv4 地址",
        [2] = "NS：权威名称服务器",
        [5] = "CNAME：规范名称（别名）",
        [6] = "SOA：起始授权机构",
        [12] = "PTR：反向解析指针",
        [13] = "HINFO：主机硬件 / 操作系统说明",
        [15] = "MX：邮件交换服务器",
        [16] = "TXT：文本记录（SPF / 验证等）",
        [28] = "AAAA：IPv6 地址",
        [33] = "SRV：服务位置（主机 + 端口）",
        [35] = "NAPTR：名称权威指针",
        [41] = "OPT：EDNS 伪记录",
        [43] = "DS：委派签名者",
        [44] = "SSHFP：SSH 主机密钥指纹",
        [46] = "RRSIG：DNSSEC 签名",
        [47] = "NSEC：下一个安全名称",
        [48] = "DNSKEY：DNSSEC 公钥",
        [50] = "NSEC3：哈希化 NSEC",
        [51] = "NSEC3PARAM：NSEC3 参数",
        [52] = "TLSA：TLS 证书关联（DANE）",
        [59] = "CDS：子委派签名者",
        [60] = "CDNSKEY：子 DNSKEY",
        [61] = "OPENPGPKEY：OpenPGP 公钥",
        [62] = "CSYNC：子同步",
        [63] = "ZONEMD：区域摘要",
        [64] = "SVCB：服务绑定",
        [65] = "HTTPS：HTTPS 服务绑定（含 ALPN / IP 提示）",
        [99] = "SPF：SPF 记录（已废弃，改用 TXT）",
        [108] = "EUI48：48 位 MAC 地址",
        [109] = "EUI64：64 位 EUI 地址",
        [249] = "TKEY：事务密钥",
        [250] = "TSIG：事务签名",
        [251] = "IXFR：增量区域传送",
        [252] = "AXFR：完整区域传送",
        [255] = "ANY：任意类型（查询用）",
        [256] = "URI：统一资源标识符",
        [257] = "CAA：证书颁发机构授权",
        [32768] = "TA：DNSSEC 信任锚",
        [32769] = "DLV：DNSSEC 查找验证者",
    };

    private static readonly Dictionary<int, string> DnsOpcodes = new()
    {
        [0] = "标准查询（QUERY）",
        [1] = "反向查询（IQUERY，已废弃）",
        [2] = "服务器状态（STATUS）",
        [4] = "通知（NOTIFY）",
        [5] = "动态更新（UPDATE）",
    };

    private static readonly Dictionary<int, string> DnsRcodes = new()
    {
        [0] = "NOERROR（无错误）",
        [1] = "FORMERR（请求格式错误）",
        [2] = "SERVFAIL（服务器失败）",
        [3] = "NXDOMAIN（域名不存在）",
        [4] = "NOTIMP（未实现）",
        [5] = "REFUSED（拒绝）",
        [6] = "YXDOMAIN（名称已存在）",
        [7] = "YXRRSET（记录集已存在）",
        [8] = "NXRRSET（记录集不存在）",
        [9] = "NOTAUTH（未授权）",
        [10] = "NOTZONE（不在区域内）",
    };

    /// <summary>DNS 记录类型解码：输入类型值（1 / 28 / 65 / 0x41）。</summary>
    internal static string DnsType(string text)
    {
        if (text.Length == 0)
        {
            throw new FormatException("请先输入 DNS 记录类型值（如 1、28、65）。");
        }

        ushort value;
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            if (!ushort.TryParse(text[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value))
            {
                throw new FormatException($"记录类型不是 0–65535 的数值：{text}。");
            }
        }
        else if (!ushort.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
        {
            throw new FormatException($"记录类型不是 0–65535 的数值：{text}。");
        }

        return DnsTypeNotes.TryGetValue(value, out var note)
            ? $"记录类型 {value}：{note}"
            : $"记录类型 {value}：本地表未收录（可在 IANA DNS Parameters 查证）";
    }

    /// <summary>DNS 标志位解析：输入 16 位 flags（如 0x8180），逐位拆解。</summary>
    internal static string DnsFlag(string text)
    {
        var raw = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? text[2..] : text;
        if (raw.Length is 0 or > 4 || !ushort.TryParse(raw, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var flags))
        {
            throw new FormatException($"DNS flags 应为 16 位十六进制数（如 0x8180、8180），当前：{text}。");
        }

        var qr = (flags >> 15) & 1;
        var opcode = (flags >> 11) & 0xF;
        var aa = (flags >> 10) & 1;
        var tc = (flags >> 9) & 1;
        var rd = (flags >> 8) & 1;
        var ra = (flags >> 7) & 1;
        var z = (flags >> 6) & 1;
        var ad = (flags >> 5) & 1;
        var cd = (flags >> 4) & 1;
        var rcode = flags & 0xF;

        var builder = new StringBuilder();
        builder.Append("Flags：0x").Append(flags.ToString("X4", CultureInfo.InvariantCulture))
            .Append("（二进制 ").Append(Convert.ToString(flags, 2).PadLeft(16, '0')).AppendLine("）");
        builder.Append("QR = ").Append(qr).AppendLine(qr == 1 ? " → 响应（Response）" : " → 查询（Query）");
        builder.Append("Opcode = ").Append(opcode).Append(" → ")
            .AppendLine(DnsOpcodes.TryGetValue(opcode, out var op) ? op : "未知操作码");
        builder.Append("AA = ").Append(aa).AppendLine(aa == 1 ? "（权威回答）" : "（非权威回答）");
        builder.Append("TC = ").Append(tc).AppendLine(tc == 1 ? "（报文被截断）" : "（未截断）");
        builder.Append("RD = ").Append(rd).AppendLine(rd == 1 ? "（期望递归）" : "（不期望递归）");
        builder.Append("RA = ").Append(ra).AppendLine(ra == 1 ? "（服务器支持递归）" : "（服务器不支持递归）");
        builder.Append("Z = ").Append(z).AppendLine(z == 1 ? "（保留位非 0，规范要求为 0）" : "（保留位，正常为 0）");
        builder.Append("AD = ").Append(ad).AppendLine(ad == 1 ? "（数据已由 DNSSEC 认证）" : "（未认证数据）");
        builder.Append("CD = ").Append(cd).AppendLine(cd == 1 ? "（禁用 DNSSEC 校验）" : "（未禁用 DNSSEC 校验）");
        builder.Append("RCODE = ").Append(rcode).Append(" → ")
            .AppendLine(DnsRcodes.TryGetValue(rcode, out var rc) ? rc : "未收录的响应码");
        return builder.ToString().TrimEnd();
    }
}
