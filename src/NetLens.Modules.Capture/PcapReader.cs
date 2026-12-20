namespace NetLens.Modules.Capture;

using System.Buffers.Binary;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>pcap 文件读取器（支持大小端、微秒/纳秒时间戳）。</summary>
internal static class PcapReader
{
    private const uint MagicMicroLittle = 0xA1B2C3D4;
    private const uint MagicNanoLittle = 0xA1B23C4D;

    /// <summary>读取 pcap 流（流位置应位于文件起始）。</summary>
    public static IEnumerable<RawPacket> Read(Stream stream)
    {
        Span<byte> header = stackalloc byte[24];
        ReadExactly(stream, header);
        var magic = BinaryPrimitives.ReadUInt32LittleEndian(header);
        bool littleEndian;
        bool nanosecond;
        if (magic == MagicMicroLittle)
        {
            littleEndian = true;
            nanosecond = false;
        }
        else if (magic == MagicNanoLittle)
        {
            littleEndian = true;
            nanosecond = true;
        }
        else if (BinaryPrimitives.ReadUInt32BigEndian(header) == MagicMicroLittle)
        {
            littleEndian = false;
            nanosecond = false;
        }
        else if (BinaryPrimitives.ReadUInt32BigEndian(header) == MagicNanoLittle)
        {
            littleEndian = false;
            nanosecond = true;
        }
        else
        {
            throw Corrupt("pcap 文件头魔数非法。");
        }

        var linkType = (int)PcapBinary.ReadU32(header[20..], littleEndian);
        var recordHeader = new byte[16];
        var index = 0;
        while (true)
        {
            var read = ReadUpTo(stream, recordHeader);
            if (read == 0)
            {
                yield break;
            }

            if (read < recordHeader.Length)
            {
                throw Corrupt("pcap 包记录头不完整。");
            }

            var seconds = PcapBinary.ReadU32(recordHeader.AsSpan(0, 4), littleEndian);
            var fraction = PcapBinary.ReadU32(recordHeader.AsSpan(4, 4), littleEndian);
            var capturedLength = PcapBinary.ReadU32(recordHeader.AsSpan(8, 4), littleEndian);
            var originalLength = PcapBinary.ReadU32(recordHeader.AsSpan(12, 4), littleEndian);
            if (capturedLength > CaptureLimits.MaxPacketBytes)
            {
                throw Corrupt($"pcap 包长度超限：{capturedLength}。");
            }

            var data = new byte[capturedLength];
            ReadExactly(stream, data);
            var timestamp = DateTimeOffset.UnixEpoch
                .AddSeconds(seconds)
                .AddTicks(fraction * (nanosecond ? 1L : 10L));
            yield return new RawPacket(
                data,
                LinkType: linkType,
                Timestamp: timestamp,
                OriginalLength: (int)Math.Min(originalLength, int.MaxValue),
                SourceKind: CaptureSourceKind.File,
                SourceSequence: ++index,
                SourceIndex: index);
        }
    }

    private static void ReadExactly(Stream stream, Span<byte> buffer)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var read = stream.Read(buffer[offset..]);
            if (read == 0)
            {
                throw Corrupt("pcap 文件意外结束。");
            }

            offset += read;
        }
    }

    private static int ReadUpTo(Stream stream, Span<byte> buffer)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var read = stream.Read(buffer[offset..]);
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
