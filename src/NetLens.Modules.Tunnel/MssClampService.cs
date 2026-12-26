namespace NetLens.Modules.Tunnel;

using System.Buffers.Binary;

/// <summary>
/// TCP MSS 钳制（M10）：对 IPv4 SYN 包的 MSS 选项钳制到隧道 MTU-40，并重算 TCP 校验和；
/// 非 IPv4/TCP、非 SYN、无 MSS 选项或无需改写时返回 <c>null</c>（不改包）。
/// </summary>
public sealed class MssClampService
{
    private readonly int _tunnelMtu;

    /// <summary>构造 MSS 钳制器。</summary>
    /// <param name="tunnelMtu">隧道 MTU（默认 1400；最小 88+40）。</param>
    public MssClampService(int tunnelMtu = 1400)
    {
        _tunnelMtu = Math.Max(88 + 40, tunnelMtu);
    }

    /// <summary>隧道 MTU。</summary>
    public int TunnelMtu => _tunnelMtu;

    /// <summary>允许的最大 MSS（MTU - 40）。</summary>
    public int MaxMss => _tunnelMtu - 40;

    /// <summary>钳制 SYN 包的 MSS 选项；无需改写返回 <c>null</c>。</summary>
    public ReadOnlyMemory<byte>? RewriteSyn(ReadOnlyMemory<byte> ipPacket)
    {
        var span = ipPacket.Span;
        if (span.Length < 40 || (span[0] >> 4) != 4)
        {
            return null;
        }

        var ihl = (span[0] & 0x0F) * 4;
        if (ihl < 20 || ihl + 20 > span.Length || span[9] != 6)
        {
            return null;
        }

        var totalLength = BinaryPrimitives.ReadUInt16BigEndian(span.Slice(2, 2));
        if (totalLength > span.Length)
        {
            return null;
        }

        var tcpOffset = ihl;
        if ((span[tcpOffset + 13] & 0x02) == 0)
        {
            return null;
        }

        var dataOffset = (span[tcpOffset + 12] >> 4) * 4;
        if (dataOffset < 20 || tcpOffset + dataOffset > totalLength)
        {
            return null;
        }

        var optionsEnd = tcpOffset + dataOffset;
        var offset = tcpOffset + 20;
        var mssOffset = -1;
        int currentMss = 0;
        while (offset < optionsEnd)
        {
            var kind = span[offset];
            if (kind == 0)
            {
                break;
            }

            if (kind == 1)
            {
                offset++;
                continue;
            }

            if (offset + 1 >= optionsEnd)
            {
                break;
            }

            var length = span[offset + 1];
            if (length < 2 || offset + length > optionsEnd)
            {
                break;
            }

            if (kind == 2 && length == 4)
            {
                mssOffset = offset;
                currentMss = BinaryPrimitives.ReadUInt16BigEndian(span.Slice(offset + 2, 2));
                break;
            }

            offset += length;
        }

        if (mssOffset < 0 || currentMss <= MaxMss)
        {
            return null;
        }

        var copy = span[..totalLength].ToArray();
        BinaryPrimitives.WriteUInt16BigEndian(copy.AsSpan(mssOffset + 2, 2), (ushort)MaxMss);
        // TCP 校验和位于 TCP 头偏移 16..17；清零后按伪首部 + TCP 段重算。
        copy[tcpOffset + 16] = 0;
        copy[tcpOffset + 17] = 0;
        var checksum = ComputeTcpChecksum(copy, ihl, totalLength);
        BinaryPrimitives.WriteUInt16BigEndian(copy.AsSpan(tcpOffset + 16, 2), checksum);
        return copy;
    }

    private static ushort ComputeTcpChecksum(byte[] packet, int ipHeaderLength, int totalLength)
    {
        uint sum = 0;
        // 伪首部：源地址、目的地址、0、协议 6、TCP 长度。
        sum += BinaryPrimitives.ReadUInt16BigEndian(packet.AsSpan(12, 2));
        sum += BinaryPrimitives.ReadUInt16BigEndian(packet.AsSpan(14, 2));
        sum += BinaryPrimitives.ReadUInt16BigEndian(packet.AsSpan(16, 2));
        sum += BinaryPrimitives.ReadUInt16BigEndian(packet.AsSpan(18, 2));
        sum += 6;
        var tcpLength = totalLength - ipHeaderLength;
        sum += (uint)tcpLength;
        var end = ipHeaderLength + tcpLength;
        for (var i = ipHeaderLength; i + 1 < end; i += 2)
        {
            sum += BinaryPrimitives.ReadUInt16BigEndian(packet.AsSpan(i, 2));
        }

        if (tcpLength % 2 == 1)
        {
            sum += (uint)(packet[end - 1] << 8);
        }

        while ((sum >> 16) != 0)
        {
            sum = (sum & 0xFFFF) + (sum >> 16);
        }

        return (ushort)~sum;
    }
}
