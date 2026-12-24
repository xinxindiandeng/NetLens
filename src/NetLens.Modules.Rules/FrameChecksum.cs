namespace NetLens.Modules.Rules;

using System.Buffers.Binary;

/// <summary>IPv4 首部校验和与 TCP/UDP（含伪首部）校验和计算（RFC 791 / RFC 793 / RFC 768 / RFC 8200）。</summary>
internal static class FrameChecksum
{
    /// <summary>重算 IPv4 首部校验和并写回（原校验和为 0 时保持 0，兼容 TSO 包）。</summary>
    public static void UpdateIpv4Header(Span<byte> frame, int ipOffset, int headerLength)
    {
        var checksumOffset = ipOffset + 10;
        var original = BinaryPrimitives.ReadUInt16BigEndian(frame[checksumOffset..]);
        if (original == 0)
        {
            return;
        }

        var header = frame.Slice(ipOffset, headerLength);
        header[10] = 0;
        header[11] = 0;
        var value = Finish(Sum(header, checksumOffset - ipOffset));
        BinaryPrimitives.WriteUInt16BigEndian(frame[checksumOffset..], value);
    }

    /// <summary>计算 TCP/UDP 校验和（伪首部 + 传输段，校验和字段按 0 参与计算）。</summary>
    public static ushort ComputeTransport(in FrameLayout layout, ReadOnlySpan<byte> frame, int checksumOffsetInTransport)
    {
        var transportOffset = layout.TransportOffset;
        var segment = frame[transportOffset..];
        uint sum = 0;

        // 伪首部
        if (layout.IpVersion == 4)
        {
            sum += Sum(frame.Slice(layout.IpOffset + 12, 8), -1);
            sum += (uint)layout.TransportProtocol;
            sum += (uint)segment.Length;
        }
        else
        {
            sum += Sum(frame.Slice(layout.IpOffset + 8, 32), -1);
            sum += (uint)(segment.Length >> 16);
            sum += (uint)(segment.Length & 0xFFFF);
            sum += (uint)layout.TransportProtocol;
        }

        sum += Sum(segment, checksumOffsetInTransport);
        return Finish(sum);
    }

    /// <summary>把 TCP/UDP 校验和写回帧。</summary>
    public static void WriteTransportChecksum(Span<byte> frame, in FrameLayout layout, int checksumOffsetInTransport, bool zeroResultAsAllOnes)
    {
        var value = ComputeTransport(layout, frame, checksumOffsetInTransport);
        if (zeroResultAsAllOnes && value == 0)
        {
            value = 0xFFFF;
        }

        BinaryPrimitives.WriteUInt16BigEndian(frame[(layout.TransportOffset + checksumOffsetInTransport)..], value);
    }

    private static uint Sum(ReadOnlySpan<byte> bytes, int skipOffset)
    {
        uint sum = 0;
        for (var i = 0; i < bytes.Length; i += 2)
        {
            if (i == skipOffset)
            {
                continue;
            }

            var word = i + 1 < bytes.Length
                ? BinaryPrimitives.ReadUInt16BigEndian(bytes[i..])
                : (uint)bytes[i] << 8;
            sum += word;
        }

        return sum;
    }

    private static ushort Finish(uint sum)
    {
        while ((sum >> 16) != 0)
        {
            sum = (sum & 0xFFFF) + (sum >> 16);
        }

        return (ushort)~sum;
    }
}
