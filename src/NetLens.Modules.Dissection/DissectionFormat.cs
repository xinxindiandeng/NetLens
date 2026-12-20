namespace NetLens.Modules.Dissection;

using System.Text;
using NetLens.Kernel.Models;

/// <summary>解析器共用的格式化辅助（internal，不对外暴露）。</summary>
internal static class DissectionFormat
{
    /// <summary>MAC 地址格式化。</summary>
    public static string Mac(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 6)
        {
            return string.Empty;
        }

        var builder = new StringBuilder(17);
        for (var i = 0; i < 6; i++)
        {
            if (i > 0)
            {
                builder.Append(':');
            }

            builder.Append(bytes[i].ToString("x2"));
        }

        return builder.ToString();
    }

    /// <summary>IPv4 地址格式化。</summary>
    public static string Ipv4(ReadOnlySpan<byte> bytes) =>
        bytes.Length < 4 ? string.Empty : $"{bytes[0]}.{bytes[1]}.{bytes[2]}.{bytes[3]}";

    /// <summary>协议短名（用于摘要）。</summary>
    public static string ProtocolShortName(ProtocolId protocol) => protocol switch
    {
        ProtocolId.Ipv4 => "IPv4",
        ProtocolId.Ipv6 => "IPv6",
        ProtocolId.Arp => "ARP",
        ProtocolId.Icmp => "ICMP",
        ProtocolId.Icmpv6 => "ICMPv6",
        ProtocolId.Tcp => "TCP",
        ProtocolId.Udp => "UDP",
        ProtocolId.Vlan => "802.1Q",
        ProtocolId.Http1 => "HTTP",
        ProtocolId.Http2 => "HTTP/2",
        ProtocolId.Http3 => "HTTP/3",
        ProtocolId.Tls => "TLS",
        ProtocolId.Dns => "DNS",
        ProtocolId.Quic => "QUIC",
        _ => protocol.ToString(),
    };

    /// <summary>十六进制字节串（用于摘要/字段显示）。</summary>
    public static string Hex(ReadOnlySpan<byte> bytes, int max = 16)
    {
        var length = Math.Min(bytes.Length, max);
        var builder = new StringBuilder(length * 3);
        for (var i = 0; i < length; i++)
        {
            if (i > 0)
            {
                builder.Append(' ');
            }

            builder.Append(bytes[i].ToString("x2"));
        }

        if (bytes.Length > max)
        {
            builder.Append(" …");
        }

        return builder.ToString();
    }
}
