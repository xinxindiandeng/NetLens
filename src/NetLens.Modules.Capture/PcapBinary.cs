namespace NetLens.Modules.Capture;

using System.Buffers.Binary;

/// <summary>pcap/pcapng 字节序相关读取辅助（internal）。</summary>
internal static class PcapBinary
{
    /// <summary>按指定字节序读取 16 位无符号整数。</summary>
    public static ushort ReadU16(ReadOnlySpan<byte> data, bool littleEndian) =>
        littleEndian
            ? BinaryPrimitives.ReadUInt16LittleEndian(data)
            : BinaryPrimitives.ReadUInt16BigEndian(data);

    /// <summary>按指定字节序读取 32 位无符号整数。</summary>
    public static uint ReadU32(ReadOnlySpan<byte> data, bool littleEndian) =>
        littleEndian
            ? BinaryPrimitives.ReadUInt32LittleEndian(data)
            : BinaryPrimitives.ReadUInt32BigEndian(data);

    /// <summary>按指定字节序读取 64 位无符号整数。</summary>
    public static ulong ReadU64(ReadOnlySpan<byte> data, bool littleEndian) =>
        littleEndian
            ? BinaryPrimitives.ReadUInt64LittleEndian(data)
            : BinaryPrimitives.ReadUInt64BigEndian(data);
}
