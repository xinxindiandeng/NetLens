namespace NetLens.Modules.Dissection;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>Linux cooked capture（SLL）16 字节链路层头解析器。</summary>
public sealed class LinuxSllDissector : IDissector
{
    private const int HeaderLength = 16;

    /// <inheritdoc />
    public ProtocolId Protocol => ProtocolId.LinuxSll;

    /// <inheritdoc />
    public DissectorMetadata Metadata { get; } = new("Linux cooked capture", "sll", ProtocolLayer.Link, 10);

    /// <inheritdoc />
    public bool CanDissect(in DissectionContext context) => context.Length >= HeaderLength;

    /// <inheritdoc />
    public DissectionResult Dissect(in DissectionContext context)
    {
        var reader = new ByteReader(context.Slice);
        var packetType = reader.ReadU16BE();
        var arphrd = reader.ReadU16BE();
        var addressLength = reader.ReadU16BE();
        var address = reader.ReadSlice(8);
        var protocol = reader.ReadU16BE();
        var fields = new List<FieldNode>(4)
        {
            new("sll.pkttype", "包类型", context.Offset, 2, FieldType.UInt16, packetType, packetType.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            new("sll.hatype", "硬件类型", context.Offset + 2, 2, FieldType.UInt16, arphrd, arphrd.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            new("sll.halen", "地址长度", context.Offset + 4, 2, FieldType.UInt16, addressLength, addressLength.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            new("sll.protocol", "协议", context.Offset + 14, 2, FieldType.UInt16, protocol, $"0x{protocol:x4}"),
        };
        _ = address;
        var next = EthernetDissector.ResolveEtherType(protocol);
        var summary = $"pkttype {packetType}, proto 0x{protocol:x4} ({DissectionFormat.ProtocolShortName(next)})";
        var node = new ProtocolNode(ProtocolId.LinuxSll, "sll", "Linux cooked capture", context.Offset, context.Length, summary, fields);
        return new DissectionResult(node, next, context.Offset + HeaderLength, context.Length - HeaderLength);
    }
}
