namespace NetLens.Modules.Capture;

using System.Buffers.Binary;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>pcapng 文件读取器：Section Header / Interface Description / Enhanced Packet / Simple Packet。</summary>
internal static class PcapngReader
{
    private const uint SectionHeaderType = 0x0A0D0D0A;
    private const uint InterfaceDescriptionType = 1;
    private const uint PacketBlockType = 2;
    private const uint SimplePacketType = 3;
    private const uint EnhancedPacketType = 6;

    /// <summary>读取 pcapng 流（流位置应位于 Section Header Block 起始）。</summary>
    public static IEnumerable<RawPacket> Read(Stream stream)
    {
        var interfaces = new List<PcapngInterface>();
        var littleEndian = true;
        var index = 0;
        var header = new byte[12];

        while (true)
        {
            var read = ReadUpTo(stream, header, 8);
            if (read == 0)
            {
                yield break;
            }

            if (read < 8)
            {
                throw Corrupt("pcapng 块头不完整。");
            }

            var rawType = BinaryPrimitives.ReadUInt32LittleEndian(header);
            if (rawType == SectionHeaderType)
            {
                ReadSectionHeader(stream, header, out littleEndian);
                interfaces.Clear();
                continue;
            }

            var totalLength = PcapBinary.ReadU32(header.AsSpan(4, 4), littleEndian);
            if (totalLength < 12 || totalLength > CaptureLimits.MaxBlockBytes || totalLength % 4 != 0)
            {
                throw Corrupt($"pcapng 块长度非法：{totalLength}。");
            }

            var body = new byte[totalLength - 8];
            ReadExactly(stream, body);
            if (PcapBinary.ReadU32(body.AsSpan(body.Length - 4, 4), littleEndian) != totalLength)
            {
                throw Corrupt("pcapng 块尾长度与块头不一致。");
            }

            var content = body.AsSpan(0, body.Length - 4);
            var packet = ParseBlock(rawType, content, interfaces, littleEndian, ref index);
            if (packet is not null)
            {
                yield return packet.Value;
            }
        }
    }

    private static void ReadSectionHeader(Stream stream, byte[] header, out bool littleEndian)
    {
        ReadExactly(stream, header.AsSpan(8, 4));
        var magic = header.AsSpan(8, 4);
        const uint byteOrderMagic = 0x1A2B3C4D;
        if (BinaryPrimitives.ReadUInt32LittleEndian(magic) == byteOrderMagic)
        {
            littleEndian = true;
        }
        else if (BinaryPrimitives.ReadUInt32BigEndian(magic) == byteOrderMagic)
        {
            littleEndian = false;
        }
        else
        {
            throw Corrupt("pcapng Section Header 字节序魔数非法。");
        }

        var totalLength = PcapBinary.ReadU32(header.AsSpan(4, 4), littleEndian);
        if (totalLength < 28 || totalLength > CaptureLimits.MaxBlockBytes || totalLength % 4 != 0)
        {
            throw Corrupt($"pcapng Section Header 长度非法：{totalLength}。");
        }

        var rest = new byte[totalLength - 12];
        ReadExactly(stream, rest);
        if (PcapBinary.ReadU32(rest.AsSpan(rest.Length - 4, 4), littleEndian) != totalLength)
        {
            throw Corrupt("pcapng Section Header 尾长度不一致。");
        }
    }

    private static RawPacket? ParseBlock(uint type, ReadOnlySpan<byte> content, List<PcapngInterface> interfaces, bool littleEndian, ref int index)
    {
        switch (type)
        {
            case InterfaceDescriptionType:
                interfaces.Add(ParseInterface(content, littleEndian));
                return null;
            case EnhancedPacketType:
                return ParseEnhancedPacket(content, interfaces, littleEndian, ref index);
            case SimplePacketType:
                return ParseSimplePacket(content, interfaces, littleEndian, ref index);
            case PacketBlockType:
                return ParseObsoletePacketBlock(content, interfaces, littleEndian, ref index);
            default:
                return null;
        }
    }

    private static PcapngInterface ParseInterface(ReadOnlySpan<byte> content, bool littleEndian)
    {
        if (content.Length < 8)
        {
            return new PcapngInterface(1, 0);
        }

        var linkType = PcapBinary.ReadU16(content[..2], littleEndian);
        var snapLen = (int)PcapBinary.ReadU32(content.Slice(4, 4), littleEndian);
        var tsResol = 6;
        var powerOfTwo = false;
        var offset = 8;
        while (offset + 4 <= content.Length)
        {
            var code = PcapBinary.ReadU16(content.Slice(offset, 2), littleEndian);
            var length = PcapBinary.ReadU16(content.Slice(offset + 2, 2), littleEndian);
            offset += 4;
            if (code == 0 || offset + length > content.Length)
            {
                break;
            }

            if (code == 9 && length >= 1)
            {
                var value = content[offset];
                powerOfTwo = (value & 0x80) != 0;
                tsResol = value & 0x7F;
            }

            offset += (length + 3) & ~3;
        }

        return new PcapngInterface(linkType, snapLen, tsResol, powerOfTwo);
    }

    private static RawPacket? ParseEnhancedPacket(ReadOnlySpan<byte> content, List<PcapngInterface> interfaces, bool littleEndian, ref int index)
    {
        if (content.Length < 20)
        {
            throw Corrupt("pcapng 增强包块过短。");
        }

        var interfaceId = (int)PcapBinary.ReadU32(content[..4], littleEndian);
        var timestamp = ((ulong)PcapBinary.ReadU32(content.Slice(4, 4), littleEndian) << 32) | PcapBinary.ReadU32(content.Slice(8, 4), littleEndian);
        var capturedLength = (int)PcapBinary.ReadU32(content.Slice(12, 4), littleEndian);
        var originalLength = (int)PcapBinary.ReadU32(content.Slice(16, 4), littleEndian);
        if (capturedLength < 0 || capturedLength > CaptureLimits.MaxPacketBytes || 20 + capturedLength > content.Length)
        {
            throw Corrupt($"pcapng 包长度非法：{capturedLength}。");
        }

        var info = GetInterface(interfaces, interfaceId);
        var data = content.Slice(20, capturedLength).ToArray();
        return CreatePacket(data, originalLength, info, timestamp, ref index);
    }

    private static RawPacket? ParseSimplePacket(ReadOnlySpan<byte> content, List<PcapngInterface> interfaces, bool littleEndian, ref int index)
    {
        if (content.Length < 4)
        {
            throw Corrupt("pcapng 简单包块过短。");
        }

        var originalLength = (int)PcapBinary.ReadU32(content[..4], littleEndian);
        var info = GetInterface(interfaces, 0);
        var available = Math.Min(originalLength, content.Length - 4);
        if (info.SnapLen > 0)
        {
            available = Math.Min(available, info.SnapLen);
        }

        var data = content.Slice(4, available).ToArray();
        return CreatePacket(data, originalLength, info, 0, ref index);
    }

    private static RawPacket? ParseObsoletePacketBlock(ReadOnlySpan<byte> content, List<PcapngInterface> interfaces, bool littleEndian, ref int index)
    {
        if (content.Length < 20)
        {
            throw Corrupt("pcapng Packet Block 过短。");
        }

        var interfaceId = PcapBinary.ReadU16(content[..2], littleEndian);
        var timestamp = ((ulong)PcapBinary.ReadU32(content.Slice(4, 4), littleEndian) << 32) | PcapBinary.ReadU32(content.Slice(8, 4), littleEndian);
        var capturedLength = (int)PcapBinary.ReadU32(content.Slice(12, 4), littleEndian);
        var originalLength = (int)PcapBinary.ReadU32(content.Slice(16, 4), littleEndian);
        if (capturedLength < 0 || capturedLength > CaptureLimits.MaxPacketBytes || 20 + capturedLength > content.Length)
        {
            throw Corrupt($"pcapng Packet Block 包长度非法：{capturedLength}。");
        }

        var info = GetInterface(interfaces, interfaceId);
        var data = content.Slice(20, capturedLength).ToArray();
        return CreatePacket(data, originalLength, info, timestamp, ref index);
    }

    private static PcapngInterface GetInterface(List<PcapngInterface> interfaces, int id)
    {
        if (id >= 0 && id < interfaces.Count)
        {
            return interfaces[id];
        }

        return new PcapngInterface(1, 0);
    }

    private static RawPacket CreatePacket(byte[] data, int originalLength, PcapngInterface info, ulong timestamp, ref int index)
    {
        index++;
        return new RawPacket(
            data,
            LinkType: info.LinkType,
            Timestamp: ToTimestamp(timestamp, info),
            OriginalLength: Math.Max(originalLength, data.Length),
            SourceKind: CaptureSourceKind.File,
            SourceSequence: index,
            SourceIndex: index);
    }

    private static DateTimeOffset ToTimestamp(ulong units, PcapngInterface info)
    {
        if (units == 0)
        {
            return DateTimeOffset.UnixEpoch;
        }

        var n = Math.Clamp(info.TsResol, 0, 30);
        if (info.TsResolPowerOfTwo)
        {
            var perSecond = 1UL << n;
            var seconds = (long)(units / perSecond);
            var fraction = units % perSecond;
            var ticks = (long)(fraction * 10_000_000UL / perSecond);
            return DateTimeOffset.UnixEpoch.AddSeconds(seconds).AddTicks(ticks);
        }

        var divisor = Pow10(n);
        var wholeSeconds = (long)(units / divisor);
        var remainder = units % divisor;
        var subTicks = (long)(remainder * 10_000_000UL / divisor);
        return DateTimeOffset.UnixEpoch.AddSeconds(wholeSeconds).AddTicks(subTicks);
    }

    private static ulong Pow10(int exponent)
    {
        ulong value = 1;
        for (var i = 0; i < exponent && value <= ulong.MaxValue / 10; i++)
        {
            value *= 10;
        }

        return value;
    }

    private static void ReadExactly(Stream stream, Span<byte> buffer)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var read = stream.Read(buffer[offset..]);
            if (read == 0)
            {
                throw Corrupt("pcapng 文件意外结束。");
            }

            offset += read;
        }
    }

    private static int ReadUpTo(Stream stream, byte[] buffer, int count)
    {
        var offset = 0;
        while (offset < count)
        {
            var read = stream.Read(buffer, offset, count - offset);
            if (read == 0)
            {
                break;
            }

            offset += read;
        }

        return offset;
    }

    private static NetLensException Corrupt(string message) =>
        new(new ErrorInfo(ErrorKind.Validation, "capture.file.corrupt", message));
}
