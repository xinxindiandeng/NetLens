namespace NetLens.Modules.Dissection;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>802.1Q VLAN 标签解析器（支持 QinQ 逐层解析）。</summary>
public sealed class VlanDissector : IDissector
{
    /// <inheritdoc />
    public ProtocolId Protocol => ProtocolId.Vlan;

    /// <inheritdoc />
    public DissectorMetadata Metadata { get; } = new("802.1Q VLAN", "vlan", ProtocolLayer.Link, 20);

    /// <inheritdoc />
    public bool CanDissect(in DissectionContext context) => context.Length >= 4;

    /// <inheritdoc />
    public DissectionResult Dissect(in DissectionContext context)
    {
        var reader = new ByteReader(context.Slice);
        var tci = reader.ReadU16BE();
        var etherType = reader.ReadU16BE();
        var priority = (tci >> 13) & 0x7;
        var dei = (tci >> 12) & 0x1;
        var vlanId = tci & 0x0FFF;
        var fields = new List<FieldNode>(4)
        {
            new("vlan.id", "VLAN ID", context.Offset, 2, FieldType.UInt16, vlanId, vlanId.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            new("vlan.priority", "优先级", context.Offset, 2, FieldType.UInt8, priority, priority.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            new("vlan.dei", "DEI", context.Offset, 2, FieldType.Boolean, dei != 0, dei != 0 ? "1" : "0"),
            new("vlan.etype", "内层类型", context.Offset + 2, 2, FieldType.UInt16, etherType, $"0x{etherType:x4}"),
        };

        var next = EthernetDissector.ResolveEtherType(etherType);
        var summary = $"VLAN {vlanId}, p {priority}, {DissectionFormat.ProtocolShortName(next)}";
        var node = new ProtocolNode(ProtocolId.Vlan, "vlan", "802.1Q Virtual LAN", context.Offset, context.Length, summary, fields);
        return new DissectionResult(node, next, context.Offset + 4, context.Length - 4);
    }
}
