namespace NetLens.Services.Toolbox;

using System.Globalization;
using System.Text;

/// <summary>
/// 协议工具箱（本地纯计算，不上传、不联网，TUL-1001）：输入文本/Hex，输出可读结果。
/// 失败一律抛 <see cref="FormatException"/>（消息即可直接展示的中文原因），不抛其它异常类型。
/// </summary>
public static partial class ProtocolToolbox
{
    /// <summary>执行一个工具。</summary>
    /// <param name="toolId">工具标识（见 <see cref="ProtocolToolCatalog"/>）。</param>
    /// <param name="input">用户输入（Hex 或文本，按工具语义解释）。</param>
    /// <returns>多行可读结果。</returns>
    public static string Execute(string toolId, string input)
    {
        var definition = ProtocolToolCatalog.Find(toolId)
            ?? throw new FormatException($"未知工具：{toolId}。");
        if (!definition.Implemented)
        {
            throw new FormatException($"工具「{definition.Name}」尚未实现（规划中），当前只提供已实现的工具。");
        }

        var text = input?.Trim() ?? string.Empty;
        return definition.Id switch
        {
            "hex" => HexOrText(text),
            "base64" => Base64(text),
            "url" => Url(text),
            "json" => Json(text),
            "checksum" => Checksum(text),
            "port" => Port(text),
            "suite" => Suite(text),
            "dnsname" => DnsName(text),
            "ipv4" => Ipv4(text),
            "arp" => Arp(text),
            "vlan" => Vlan(text),
            "ethertype" => EtherType(text),
            "oui" => Oui(text),
            "subnet" => Subnet(text),
            "icmp" => Icmp(text),
            "frag" => Frag(text),
            "rtt" => Rtt(text),
            "dnstype" => DnsType(text),
            "dnsflag" => DnsFlag(text),
            "cert" => Cert(text),
            "sni" => Sni(text),
            "keylog" => KeyLog(text),
            "quicver" => QuicVersion(text),
            "jwt" => Jwt(text),
            "cookie" => Cookie(text),
            "curl" => Curl(text),
            "h2" => Http2Frame(text),
            "wsframe" => WsFrame(text),
            "wsmask" => WsMask(text),
            "jsonrpc" => JsonRpc(text),
            "doh" => Doh(text),
            "seq" => Seq(text),
            "stream" => Stream(text),
            "cid" => Cid(text),
            "pb" => Pb(text),
            "grpc" => Grpc(text),
            "script" => Script(text),
            _ => throw new FormatException($"工具「{definition.Name}」缺少实现，请补充。"),
        };
    }

    /// <summary>把 Hex 串（允许空格、冒号、0x 前缀、换行）解析为字节；非法字符给出中文原因。</summary>
    internal static byte[] ParseHex(string text)
    {
        var raw = (text ?? string.Empty)
            .Replace("0x", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace(" ", string.Empty, StringComparison.Ordinal)
            .Replace("\r", string.Empty, StringComparison.Ordinal)
            .Replace("\n", string.Empty, StringComparison.Ordinal)
            .Replace("\t", string.Empty, StringComparison.Ordinal)
            .Replace(":", string.Empty, StringComparison.Ordinal);
        if (raw.Length == 0)
        {
            throw new FormatException("请先输入 Hex 内容（如 4500003c…）。");
        }

        if (raw.Length % 2 != 0)
        {
            throw new FormatException($"Hex 长度必须是偶数（2 位 1 字节），当前 {raw.Length} 个字符。");
        }

        foreach (var c in raw)
        {
            if (!Uri.IsHexDigit(c))
            {
                throw new FormatException($"包含非十六进制字符：'{c}'。");
            }
        }

        return Convert.FromHexString(raw);
    }

    /// <summary>是否为「看起来像 Hex」的输入（去分隔符后全是十六进制且长度为偶数）。</summary>
    internal static bool LooksLikeHex(string text)
    {
        var raw = (text ?? string.Empty).Replace(" ", string.Empty, StringComparison.Ordinal)
            .Replace(":", string.Empty, StringComparison.Ordinal)
            .Replace("\r", string.Empty, StringComparison.Ordinal)
            .Replace("\n", string.Empty, StringComparison.Ordinal);
        return raw.Length > 0 && raw.Length % 2 == 0 && raw.All(Uri.IsHexDigit);
    }

    /// <summary>字节转大写 Hex（两位一组，空格分隔）；也供「带入当前包」复用。</summary>
    public static string ToHex(ReadOnlySpan<byte> bytes)
    {
        var builder = new StringBuilder(bytes.Length * 3);
        for (var i = 0; i < bytes.Length; i++)
        {
            if (i > 0)
            {
                builder.Append(' ');
            }

            builder.Append(bytes[i].ToString("X2", CultureInfo.InvariantCulture));
        }

        return builder.ToString();
    }
}
