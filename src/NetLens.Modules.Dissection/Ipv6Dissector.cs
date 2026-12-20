namespace NetLens.Modules.Dissection;

using System.Net;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>IPv6 解析器：基础 40 字节头（扩展头暂不展开，标记为部分解析）。</summary>
public sealed class Ipv6Dissector : IDissector
{
    private const int HeaderLength = 40;

    /// <inheritdoc />
    public ProtocolId Protocol => ProtocolId.Ipv6;

    /// <inheritdoc />
    public DissectorMetadata Metadata { get; } = new("Internet Protocol Version 6", "ipv6", ProtocolLayer.Network, 30);

    /// <inheritdoc />
    public bool CanDissect(in DissectionContext context) =>
        context.Length >= HeaderLength && (context.Slice[0] >> 4) == 6;

    /// <inheritdoc />
    public DissectionResult Dissect(in DissectionContext context)
    {
        var reader = new ByteReader(context.Slice);
        var versionClassFlow = reader.ReadU32BE();
        var payloadLength = reader.ReadU16BE();
        var nextHeader = reader.ReadU8();
        var hopLimit = reader.ReadU8();
        var src = reader.ReadSlice(16);
        var dst = reader.ReadSlice(16);
        var srcAddress = new IPAddress(src).ToString();
        var dstAddress = new IPAddress(dst).ToString();

        var effectivePayload = payloadLength == 0 ? context.Length - HeaderLength : Math.Min(payloadLength, context.Length - HeaderLength);
        var isExtension = nextHeader is 0 or 43 or 44 or 60;
        var next = isExtension ? ProtocolId.Unknown : Ipv4Dissector.MapProtocol(nextHeader);
        var fields = new List<FieldNode>(8)
        {
            new("ipv6.version", "版本", context.Offset, 1, FieldType.UInt8, versionClassFlow >> 28, (versionClassFlow >> 28).ToString(System.Globalization.CultureInfo.InvariantCulture)),
            new("ipv6.plen", "载荷长度", context.Offset + 4, 2, FieldType.UInt16, payloadLength, payloadLength.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            new("ipv6.nxt", "下一个头", context.Offset + 6, 1, FieldType.UInt8, nextHeader, $"{nextHeader} ({next})"),
            new("ipv6.hlim", "跳数限制", context.Offset + 7, 1, FieldType.UInt8, hopLimit, hopLimit.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            new("ipv6.src", "源地址", context.Offset + 8, 16, FieldType.IPv6, srcAddress, srcAddress),
            new("ipv6.dst", "目的地址", context.Offset + 24, 16, FieldType.IPv6, dstAddress, dstAddress),
        };

        var summary = $"{srcAddress} → {dstAddress} ({DissectionFormat.ProtocolShortName(next)})";
        var node = new ProtocolNode(ProtocolId.Ipv6, "ipv6", "Internet Protocol Version 6", context.Offset, context.Length, summary, fields);
        return new DissectionResult(
            node,
            next,
            context.Offset + HeaderLength,
            Math.Max(effectivePayload, 0),
            IsComplete: !isExtension);
    }
}
