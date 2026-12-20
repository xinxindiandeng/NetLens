namespace NetLens.Modules.Dissection;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>以太网帧解析器（Ethernet II）。</summary>
public sealed class EthernetDissector : IDissector
{
    private const int HeaderLength = 14;

    /// <inheritdoc />
    public ProtocolId Protocol => ProtocolId.Ethernet;

    /// <inheritdoc />
    public DissectorMetadata Metadata { get; } = new("Ethernet II", "eth", ProtocolLayer.Link, 10);

    /// <inheritdoc />
    public bool CanDissect(in DissectionContext context) => context.Length >= HeaderLength;

    /// <inheritdoc />
    public DissectionResult Dissect(in DissectionContext context)
    {
        var reader = new ByteReader(context.Slice);
        var dst = reader.ReadSlice(6);
        var src = reader.ReadSlice(6);
        var etherType = reader.ReadU16BE();
        var fields = new List<FieldNode>(3)
        {
            new("eth.dst", "目的 MAC", context.Offset, 6, FieldType.Mac, DissectionFormat.Mac(dst), DissectionFormat.Mac(dst)),
            new("eth.src", "源 MAC", context.Offset + 6, 6, FieldType.Mac, DissectionFormat.Mac(src), DissectionFormat.Mac(src)),
            new("eth.type", "类型", context.Offset + 12, 2, FieldType.UInt16, etherType, $"0x{etherType:x4}"),
        };

        var next = ResolveEtherType(etherType);
        var summary = $"{DissectionFormat.Mac(src)} → {DissectionFormat.Mac(dst)} ({DissectionFormat.ProtocolShortName(next)})";
        var node = new ProtocolNode(ProtocolId.Ethernet, "eth", "Ethernet II", context.Offset, context.Length, summary, fields);
        return new DissectionResult(node, next, context.Offset + HeaderLength, context.Length - HeaderLength);
    }

    /// <summary>EtherType → 下一层协议。</summary>
    internal static ProtocolId ResolveEtherType(ushort etherType) => etherType switch
    {
        0x0800 => ProtocolId.Ipv4,
        0x86DD => ProtocolId.Ipv6,
        0x0806 => ProtocolId.Arp,
        0x8100 or 0x88A8 => ProtocolId.Vlan,
        _ => ProtocolId.Unknown,
    };
}
