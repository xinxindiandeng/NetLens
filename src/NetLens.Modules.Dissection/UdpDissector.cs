namespace NetLens.Modules.Dissection;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>UDP 解析器：端口/长度/校验和 + DNS 端口启发式。</summary>
public sealed class UdpDissector : IDissector
{
    private const int HeaderLength = 8;

    /// <inheritdoc />
    public ProtocolId Protocol => ProtocolId.Udp;

    /// <inheritdoc />
    public DissectorMetadata Metadata { get; } = new("User Datagram Protocol", "udp", ProtocolLayer.Transport, 50);

    /// <inheritdoc />
    public bool CanDissect(in DissectionContext context) => context.Length >= HeaderLength;

    /// <inheritdoc />
    public DissectionResult Dissect(in DissectionContext context)
    {
        var reader = new ByteReader(context.Slice);
        var srcPort = reader.ReadU16BE();
        var dstPort = reader.ReadU16BE();
        var datagramLength = reader.ReadU16BE();
        var checksum = reader.ReadU16BE();

        var effectiveLength = datagramLength == 0 ? context.Length : Math.Min(datagramLength, context.Length);
        var payloadLength = Math.Max(effectiveLength - HeaderLength, 0);
        var payload = context.Slice.Slice(HeaderLength, Math.Min(payloadLength, context.Slice.Length - HeaderLength));
        var next = ResolveApplication(payload, srcPort, dstPort);
        var flowKey = BuildFlowKey(context, srcPort, dstPort);

        var fields = new List<FieldNode>(4)
        {
            new("udp.srcport", "源端口", context.Offset, 2, FieldType.UInt16, srcPort, srcPort.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            new("udp.dstport", "目的端口", context.Offset + 2, 2, FieldType.UInt16, dstPort, dstPort.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            new("udp.length", "长度", context.Offset + 4, 2, FieldType.UInt16, datagramLength, datagramLength.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            new("udp.checksum", "校验和", context.Offset + 6, 2, FieldType.UInt16, checksum, $"0x{checksum:x4}"),
        };

        var summary = $"{srcPort} → {dstPort} Len={payloadLength}";
        var node = new ProtocolNode(ProtocolId.Udp, "udp", "User Datagram Protocol", context.Offset, HeaderLength, summary, fields);
        return new DissectionResult(
            node,
            next,
            context.Offset + HeaderLength,
            payloadLength,
            IsComplete: true,
            SrcPort: srcPort,
            DstPort: dstPort,
            FlowKey: flowKey);
    }

    private static ProtocolId ResolveApplication(ReadOnlySpan<byte> payload, int srcPort, int dstPort)
    {
        if (TransportFormat.IsDnsPort(srcPort) || TransportFormat.IsDnsPort(dstPort))
        {
            return ProtocolId.Dns;
        }

        if (TransportFormat.LooksLikeQuic(payload, srcPort, dstPort))
        {
            return ProtocolId.Quic;
        }

        // STUN/TURN 用魔数识别（不依赖端口），TURN 方法与 STUN 同格式靠方法号区分。
        if (StunMessageParser.LooksLike(payload))
        {
            return StunMessageParser.Classify(payload);
        }

        return ProtocolId.Unknown;
    }

    private static FlowKey? BuildFlowKey(in DissectionContext context, int srcPort, int dstPort)
    {
        if (!TransportFormat.TryGetAddresses(context.Parent, out var src, out var dst))
        {
            return null;
        }

        return new FlowKey(ProtocolId.Udp, src, srcPort, dst, dstPort);
    }
}
