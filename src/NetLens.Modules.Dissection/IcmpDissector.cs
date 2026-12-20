namespace NetLens.Modules.Dissection;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>ICMP 解析器（基础 8 字节头）。</summary>
public sealed class IcmpDissector : IDissector
{
    /// <inheritdoc />
    public ProtocolId Protocol => ProtocolId.Icmp;

    /// <inheritdoc />
    public DissectorMetadata Metadata { get; } = new("Internet Control Message Protocol", "icmp", ProtocolLayer.Network, 40);

    /// <inheritdoc />
    public bool CanDissect(in DissectionContext context) => context.Length >= 8;

    /// <inheritdoc />
    public DissectionResult Dissect(in DissectionContext context)
    {
        var reader = new ByteReader(context.Slice);
        var type = reader.ReadU8();
        var code = reader.ReadU8();
        var checksum = reader.ReadU16BE();
        var rest = reader.ReadU32BE();
        var typeName = type switch
        {
            0 => "Echo (ping) reply",
            3 => "Destination unreachable",
            8 => "Echo (ping) request",
            11 => "Time-to-live exceeded",
            _ => $"Type {type}",
        };
        var fields = new List<FieldNode>(4)
        {
            new("icmp.type", "类型", context.Offset, 1, FieldType.UInt8, type, $"{type} ({typeName})"),
            new("icmp.code", "代码", context.Offset + 1, 1, FieldType.UInt8, code, code.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            new("icmp.checksum", "校验和", context.Offset + 2, 2, FieldType.UInt16, checksum, $"0x{checksum:x4}"),
            new("icmp.rest", "剩余字段", context.Offset + 4, 4, FieldType.UInt32, rest, $"0x{rest:x8}"),
        };
        var summary = $"{typeName}, code {code}";
        var node = new ProtocolNode(ProtocolId.Icmp, "icmp", "Internet Control Message Protocol", context.Offset, context.Length, summary, fields);
        return DissectionResult.Terminal(node);
    }
}
