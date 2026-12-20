namespace NetLens.Services.Toolbox;

using System.Buffers.Binary;
using System.Globalization;
using System.Net;
using System.Text;

/// <summary>协议工具箱：报文头解析（IPv4、ARP）。</summary>
public static partial class ProtocolToolbox
{
    private static readonly Dictionary<int, string> IpProtocols = new()
    {
        [1] = "ICMP", [2] = "IGMP", [6] = "TCP", [17] = "UDP", [41] = "IPv6", [47] = "GRE",
        [50] = "ESP", [51] = "AH", [58] = "ICMPv6", [89] = "OSPF", [132] = "SCTP",
    };

    /// <summary>IPv4 头解析：字段 + 头校验和验证（校验和字段按头内实际值计算）。</summary>
    internal static string Ipv4(string text)
    {
        var bytes = ParseHex(text);
        if (bytes.Length < 20)
        {
            throw new FormatException($"IPv4 头至少 20 B，当前只有 {bytes.Length} B。");
        }

        var version = bytes[0] >> 4;
        var headerLength = (bytes[0] & 0x0F) * 4;
        if (version != 4)
        {
            throw new FormatException($"首字节版本号是 {version}，不是 IPv4（请确认输入的是 IP 头）。");
        }

        if (headerLength < 20 || headerLength > bytes.Length)
        {
            throw new FormatException($"IHL 推出的头长是 {headerLength} B，与输入长度 {bytes.Length} B 矛盾。");
        }

        var totalLength = BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(2));
        var flagsAndOffset = BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(6));
        var protocol = bytes[9];
        var checksum = BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(10));
        var source = new IPAddress(bytes.AsSpan(12, 4));
        var destination = new IPAddress(bytes.AsSpan(16, 4));

        long sum = 0;
        for (var i = 0; i < headerLength; i += 2)
        {
            sum += BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(i));
        }

        while (sum > 0xFFFF)
        {
            sum = (sum & 0xFFFF) + (sum >> 16);
        }

        var checksumOk = sum == 0xFFFF;
        var protocolName = IpProtocols.TryGetValue(protocol, out var name) ? name : $"未知({protocol})";
        var builder = new StringBuilder();
        builder.Append("版本：").Append(version).Append("    头长：").Append(headerLength).AppendLine(" B");
        builder.Append("总长：").Append(totalLength).Append(" B    标识：0x").AppendLine(BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(4)).ToString("X4", CultureInfo.InvariantCulture));
        builder.Append("标志/片偏移：0x").Append(flagsAndOffset.ToString("X4", CultureInfo.InvariantCulture))
            .Append("（DF=").Append((flagsAndOffset & 0x4000) != 0 ? '1' : '0')
            .Append(" MF=").Append((flagsAndOffset & 0x2000) != 0 ? '1' : '0')
            .Append(" 偏移=").Append((flagsAndOffset & 0x1FFF) * 8).AppendLine(" B）");
        builder.Append("TTL：").Append(bytes[8]).Append("    协议：").AppendLine(protocolName);
        builder.Append("头校验和：0x").Append(checksum.ToString("X4", CultureInfo.InvariantCulture))
            .Append(checksumOk ? "（校验通过）" : "（校验失败：抓包可能做了校验和卸载）").AppendLine();
        builder.Append("源地址：").AppendLine(source.ToString());
        builder.Append("目的地址：").Append(destination.ToString());
        return builder.ToString();
    }

    /// <summary>ARP 载荷解析（28 B：以太网/IPv4 场景）。</summary>
    internal static string Arp(string text)
    {
        var bytes = ParseHex(text);
        if (bytes.Length < 28)
        {
            throw new FormatException($"ARP 载荷至少 28 B（含地址），当前只有 {bytes.Length} B。");
        }

        var hardwareType = BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(0));
        var protocolType = BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(2));
        var operation = BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(6));
        var senderMac = FormatMac(bytes.AsSpan(8, 6));
        var senderIp = new IPAddress(bytes.AsSpan(14, 4));
        var targetMac = FormatMac(bytes.AsSpan(18, 6));
        var targetIp = new IPAddress(bytes.AsSpan(24, 4));

        var operationName = operation switch
        {
            1 => "请求（who-has）",
            2 => "应答（is-at）",
            3 => "RARP 请求",
            4 => "RARP 应答",
            _ => $"未知操作码 {operation}",
        };
        var builder = new StringBuilder();
        builder.Append("硬件类型：").Append(hardwareType).Append("（1 = 以太网）    协议类型：0x")
            .AppendLine(protocolType.ToString("X4", CultureInfo.InvariantCulture));
        builder.Append("操作码：").Append(operation).Append(" → ").AppendLine(operationName);
        builder.Append("发送方：").Append(senderMac).Append(" / ").AppendLine(senderIp.ToString());
        builder.Append("目标方：").Append(targetMac).Append(" / ").Append(targetIp.ToString());
        return builder.ToString();
    }

    private static string FormatMac(ReadOnlySpan<byte> bytes)
    {
        var builder = new StringBuilder(17);
        for (var i = 0; i < bytes.Length; i++)
        {
            if (i > 0)
            {
                builder.Append(':');
            }

            builder.Append(bytes[i].ToString("X2", CultureInfo.InvariantCulture));
        }

        return builder.ToString();
    }
}
