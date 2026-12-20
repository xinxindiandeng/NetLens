namespace NetLens.Modules.Capture;

using System.Buffers.Binary;
using System.Net;
using NetLens.Kernel.Models;

/// <summary>从原始帧解析出的四层端点（应用归属查表键）。</summary>
internal readonly record struct PacketEndpoints(
    ProtocolId Transport,
    IPAddress SrcAddress,
    int SrcPort,
    IPAddress DstAddress,
    int DstPort);

/// <summary>
/// 轻量端点解析器（只提取传输协议与源/目的 IP、端口，供应用归属查表）；
/// 不做完整协议解析（那是 Dissection 模块的职责）。支持 Ethernet/VLAN、Null/Loopback、Raw IP 与 Linux SLL。
/// </summary>
internal static class PacketEndpointReader
{
    private const int LinkTypeNull = 0;
    private const int LinkTypeEthernet = 1;
    private const int LinkTypeRaw = 101;
    private const int LinkTypeLinuxSll = 113;
    private const int LinkTypeRaw2 = 12;
    private const int LinkTypeIpv4 = 228;
    private const int LinkTypeIpv6 = 229;

    private const byte ProtocolTcp = 6;
    private const byte ProtocolUdp = 17;

    /// <summary>尝试读取端点；非 IP/非 TCP/UDP/分片非首片/截断帧返回 <c>false</c>。</summary>
    public static bool TryRead(ReadOnlySpan<byte> frame, int linkType, out PacketEndpoints endpoints)
    {
        endpoints = default;
        if (frame.Length < 20)
        {
            return false;
        }

        var offset = linkType switch
        {
            LinkTypeEthernet => SkipEthernet(frame),
            LinkTypeNull => 4,
            LinkTypeRaw or LinkTypeRaw2 or LinkTypeIpv4 or LinkTypeIpv6 => 0,
            LinkTypeLinuxSll => 16,
            _ => -1,
        };
        if (offset < 0 || offset >= frame.Length)
        {
            return false;
        }

        var ip = frame[offset..];
        var version = ip[0] >> 4;
        return version switch
        {
            4 => TryReadIpv4(ip, out endpoints),
            6 => TryReadIpv6(ip, out endpoints),
            _ => false,
        };
    }

    private static int SkipEthernet(ReadOnlySpan<byte> frame)
    {
        if (frame.Length < 14)
        {
            return -1;
        }

        var offset = 12;
        var etherType = BinaryPrimitives.ReadUInt16BigEndian(frame[offset..]);
        // 支持最多两层 802.1Q / QinQ 标签。
        for (var i = 0; i < 2 && (etherType == 0x8100 || etherType == 0x88A8); i++)
        {
            offset += 4;
            if (offset + 2 > frame.Length)
            {
                return -1;
            }

            etherType = BinaryPrimitives.ReadUInt16BigEndian(frame[offset..]);
        }

        if (etherType != 0x0800 && etherType != 0x86DD)
        {
            return -1;
        }

        return offset + 2;
    }

    private static bool TryReadIpv4(ReadOnlySpan<byte> ip, out PacketEndpoints endpoints)
    {
        endpoints = default;
        if (ip.Length < 20 || (ip[0] & 0x0F) < 5)
        {
            return false;
        }

        var headerLength = (ip[0] & 0x0F) * 4;
        if (ip.Length < headerLength + 4)
        {
            return false;
        }

        // 非首片不含端口字段（首片偏移为 0），无法直接查表。
        var fragment = BinaryPrimitives.ReadUInt16BigEndian(ip[6..]);
        if ((fragment & 0x1FFF) != 0)
        {
            return false;
        }

        var protocol = ip[9];
        if (protocol != ProtocolTcp && protocol != ProtocolUdp)
        {
            return false;
        }

        var src = new IPAddress(ip.Slice(12, 4));
        var dst = new IPAddress(ip.Slice(16, 4));
        return TryReadPorts(ip[headerLength..], protocol, src, dst, out endpoints);
    }

    private static bool TryReadIpv6(ReadOnlySpan<byte> ip, out PacketEndpoints endpoints)
    {
        endpoints = default;
        if (ip.Length < 40)
        {
            return false;
        }

        var nextHeader = ip[6];
        var offset = 40;
        // 跳过常见扩展头：逐跳(0)、路由(43)、目的选项(60)、AH(51)、分片(44)。
        for (var i = 0; i < 4; i++)
        {
            if (nextHeader is ProtocolTcp or ProtocolUdp)
            {
                break;
            }

            if (nextHeader == 44)
            {
                if (ip.Length < offset + 8)
                {
                    return false;
                }

                var fragment = BinaryPrimitives.ReadUInt16BigEndian(ip[(offset + 2)..]);
                if ((fragment & 0xFFF8) != 0)
                {
                    return false;
                }

                nextHeader = ip[offset];
                offset += 8;
                continue;
            }

            if (nextHeader is 0 or 43 or 60)
            {
                if (ip.Length < offset + 2)
                {
                    return false;
                }

                var length = (ip[offset + 1] + 1) * 8;
                nextHeader = ip[offset];
                offset += length;
                continue;
            }

            if (nextHeader == 51)
            {
                if (ip.Length < offset + 2)
                {
                    return false;
                }

                var length = (ip[offset + 1] + 2) * 4;
                nextHeader = ip[offset];
                offset += length;
                continue;
            }

            return false;
        }

        if (offset + 4 > ip.Length || nextHeader is not (ProtocolTcp or ProtocolUdp))
        {
            return false;
        }

        var src = new IPAddress(ip.Slice(8, 16));
        var dst = new IPAddress(ip.Slice(24, 16));
        return TryReadPorts(ip[offset..], nextHeader, src, dst, out endpoints);
    }

    private static bool TryReadPorts(ReadOnlySpan<byte> transport, byte protocol, IPAddress src, IPAddress dst, out PacketEndpoints endpoints)
    {
        endpoints = default;
        if (transport.Length < 4)
        {
            return false;
        }

        var srcPort = BinaryPrimitives.ReadUInt16BigEndian(transport);
        var dstPort = BinaryPrimitives.ReadUInt16BigEndian(transport[2..]);
        endpoints = new PacketEndpoints(
            protocol == ProtocolTcp ? ProtocolId.Tcp : ProtocolId.Udp,
            src,
            srcPort,
            dst,
            dstPort);
        return true;
    }
}
