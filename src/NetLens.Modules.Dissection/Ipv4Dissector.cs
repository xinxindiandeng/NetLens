namespace NetLens.Modules.Dissection;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>IPv4 解析器：版本/头长/总长/标识/标志/分片/TTL/协议/校验和/地址。</summary>
public sealed class Ipv4Dissector : IDissector
{
    private const int MinHeaderLength = 20;

    /// <inheritdoc />
    public ProtocolId Protocol => ProtocolId.Ipv4;

    /// <inheritdoc />
    public DissectorMetadata Metadata { get; } = new("Internet Protocol Version 4", "ip", ProtocolLayer.Network, 30);

    /// <inheritdoc />
    public bool CanDissect(in DissectionContext context) =>
        context.Length >= MinHeaderLength && (context.Slice[0] >> 4) == 4;

    /// <inheritdoc />
    public DissectionResult Dissect(in DissectionContext context)
    {
        var slice = context.Slice;
        var reader = new ByteReader(slice);
        var versionIhl = reader.ReadU8();
        var dscpEcn = reader.ReadU8();
        var totalLength = reader.ReadU16BE();
        var identification = reader.ReadU16BE();
        var flagsFrag = reader.ReadU16BE();
        var ttl = reader.ReadU8();
        var protocolNumber = reader.ReadU8();
        var checksum = reader.ReadU16BE();
        var src = reader.ReadSlice(4);
        var dst = reader.ReadSlice(4);

        var ihl = (versionIhl & 0x0F) * 4;
        var headerValid = ihl >= MinHeaderLength && ihl <= context.Length;
        var effectiveTotal = totalLength == 0 ? context.Length : Math.Min(totalLength, context.Length);
        var complete = headerValid && effectiveTotal >= ihl;
        var headerLength = headerValid ? ihl : MinHeaderLength;
        var payloadLength = complete ? effectiveTotal - headerLength : 0;
        var fragmentOffset = flagsFrag & 0x1FFF;
        var moreFragments = (flagsFrag & 0x2000) != 0;
        var dontFragment = (flagsFrag & 0x4000) != 0;
        var isFragment = fragmentOffset > 0 || moreFragments;

        var fields = BuildFields(context.Offset, versionIhl, dscpEcn, totalLength, identification, flagsFrag, ttl, protocolNumber, checksum, src, dst, fragmentOffset, moreFragments, dontFragment);
        var next = isFragment || !complete ? ProtocolId.Unknown : MapProtocol(protocolNumber);
        var summary = $"{DissectionFormat.Ipv4(src)} → {DissectionFormat.Ipv4(dst)} ({DissectionFormat.ProtocolShortName(next)})";
        var node = new ProtocolNode(ProtocolId.Ipv4, "ip", "Internet Protocol Version 4", context.Offset, complete ? effectiveTotal : context.Length, summary, fields);

        return new DissectionResult(
            node,
            next,
            context.Offset + headerLength,
            payloadLength,
            IsComplete: complete);
    }

    private static List<FieldNode> BuildFields(
        int offset,
        byte versionIhl,
        byte dscpEcn,
        ushort totalLength,
        ushort identification,
        ushort flagsFrag,
        byte ttl,
        byte protocolNumber,
        ushort checksum,
        ReadOnlySpan<byte> src,
        ReadOnlySpan<byte> dst,
        int fragmentOffset,
        bool moreFragments,
        bool dontFragment)
    {
        var flags = (dontFragment ? "DF " : string.Empty) + (moreFragments ? "MF" : string.Empty);
        return
        [
            new("ip.version", "版本", offset, 1, FieldType.UInt8, versionIhl >> 4, (versionIhl >> 4).ToString(System.Globalization.CultureInfo.InvariantCulture)),
            new("ip.hdr_len", "首部长度", offset, 1, FieldType.UInt8, (versionIhl & 0x0F) * 4, $"{(versionIhl & 0x0F) * 4} 字节"),
            new("ip.dsfield", "区分服务", offset + 1, 1, FieldType.UInt8, dscpEcn, $"0x{dscpEcn:x2}"),
            new("ip.len", "总长度", offset + 2, 2, FieldType.UInt16, totalLength, totalLength.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            new("ip.id", "标识", offset + 4, 2, FieldType.UInt16, identification, $"0x{identification:x4}"),
            new("ip.flags", "标志", offset + 6, 1, FieldType.String, flags, string.IsNullOrEmpty(flags) ? "无" : flags.Trim()),
            new("ip.frag_offset", "片偏移", offset + 6, 2, FieldType.UInt16, fragmentOffset, fragmentOffset.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            new("ip.ttl", "生存时间", offset + 8, 1, FieldType.UInt8, ttl, ttl.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            new("ip.proto", "协议", offset + 9, 1, FieldType.UInt8, protocolNumber, $"{protocolNumber} ({MapProtocol(protocolNumber)})"),
            new("ip.checksum", "首部校验和", offset + 10, 2, FieldType.UInt16, checksum, $"0x{checksum:x4}"),
            new("ip.src", "源地址", offset + 12, 4, FieldType.IPv4, DissectionFormat.Ipv4(src), DissectionFormat.Ipv4(src)),
            new("ip.dst", "目的地址", offset + 16, 4, FieldType.IPv4, DissectionFormat.Ipv4(dst), DissectionFormat.Ipv4(dst)),
        ];
    }

    /// <summary>IP 协议号 → 下一层协议。</summary>
    internal static ProtocolId MapProtocol(byte protocolNumber) => protocolNumber switch
    {
        1 => ProtocolId.Icmp,
        6 => ProtocolId.Tcp,
        17 => ProtocolId.Udp,
        58 => ProtocolId.Icmpv6,
        _ => ProtocolId.Unknown,
    };
}
