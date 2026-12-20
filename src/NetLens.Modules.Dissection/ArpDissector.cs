namespace NetLens.Modules.Dissection;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>ARP 解析器（以太网/IPv4 28 字节）。</summary>
public sealed class ArpDissector : IDissector
{
    private const int Length = 28;

    /// <inheritdoc />
    public ProtocolId Protocol => ProtocolId.Arp;

    /// <inheritdoc />
    public DissectorMetadata Metadata { get; } = new("Address Resolution Protocol", "arp", ProtocolLayer.Network, 30);

    /// <inheritdoc />
    public bool CanDissect(in DissectionContext context) => context.Length >= Length;

    /// <inheritdoc />
    public DissectionResult Dissect(in DissectionContext context)
    {
        var reader = new ByteReader(context.Slice);
        var hardwareType = reader.ReadU16BE();
        var protocolType = reader.ReadU16BE();
        var hardwareLength = reader.ReadU8();
        var protocolLength = reader.ReadU8();
        var operation = reader.ReadU16BE();
        var senderMac = reader.ReadSlice(6);
        var senderIp = reader.ReadSlice(4);
        var targetMac = reader.ReadSlice(6);
        var targetIp = reader.ReadSlice(4);

        var senderMacText = DissectionFormat.Mac(senderMac);
        var senderIpText = DissectionFormat.Ipv4(senderIp);
        var targetIpText = DissectionFormat.Ipv4(targetIp);
        var summary = operation switch
        {
            1 => $"Who has {targetIpText}? Tell {senderIpText}",
            2 => $"{senderIpText} is at {senderMacText}",
            _ => $"ARP op {operation}",
        };

        var fields = new List<FieldNode>(8)
        {
            new("arp.hw.type", "硬件类型", context.Offset, 2, FieldType.UInt16, hardwareType, hardwareType.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            new("arp.proto.type", "协议类型", context.Offset + 2, 2, FieldType.UInt16, protocolType, $"0x{protocolType:x4}"),
            new("arp.hw.size", "硬件地址长度", context.Offset + 4, 1, FieldType.UInt8, hardwareLength, hardwareLength.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            new("arp.proto.size", "协议地址长度", context.Offset + 5, 1, FieldType.UInt8, protocolLength, protocolLength.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            new("arp.opcode", "操作码", context.Offset + 6, 2, FieldType.UInt16, operation, operation == 1 ? "request (1)" : operation == 2 ? "reply (2)" : operation.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            new("arp.src.hw_mac", "发送方 MAC", context.Offset + 8, 6, FieldType.Mac, senderMacText, senderMacText),
            new("arp.src.proto_ipv4", "发送方 IP", context.Offset + 14, 4, FieldType.IPv4, senderIpText, senderIpText),
            new("arp.dst.hw_mac", "目标 MAC", context.Offset + 18, 6, FieldType.Mac, DissectionFormat.Mac(targetMac), DissectionFormat.Mac(targetMac)),
            new("arp.dst.proto_ipv4", "目标 IP", context.Offset + 24, 4, FieldType.IPv4, targetIpText, targetIpText),
        };

        var node = new ProtocolNode(ProtocolId.Arp, "arp", "Address Resolution Protocol", context.Offset, Length, summary, fields);
        return DissectionResult.Terminal(node);
    }
}
