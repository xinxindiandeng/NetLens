namespace NetLens.Modules.Dissection;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>TCP 解析器：端口/序号/确认号/数据偏移/标志/窗口/校验和 + 应用层端口启发式。</summary>
public sealed class TcpDissector : IDissector
{
    private const int MinHeaderLength = 20;

    /// <inheritdoc />
    public ProtocolId Protocol => ProtocolId.Tcp;

    /// <inheritdoc />
    public DissectorMetadata Metadata { get; } = new("Transmission Control Protocol", "tcp", ProtocolLayer.Transport, 50);

    /// <inheritdoc />
    public bool CanDissect(in DissectionContext context) => context.Length >= MinHeaderLength;

    /// <inheritdoc />
    public DissectionResult Dissect(in DissectionContext context)
    {
        var reader = new ByteReader(context.Slice);
        var srcPort = reader.ReadU16BE();
        var dstPort = reader.ReadU16BE();
        var sequence = reader.ReadU32BE();
        var acknowledgment = reader.ReadU32BE();
        var dataOffsetByte = reader.ReadU8();
        var flags = reader.ReadU8();
        var window = reader.ReadU16BE();
        var checksum = reader.ReadU16BE();
        var urgent = reader.ReadU16BE();

        var headerLength = (dataOffsetByte >> 4) * 4;
        var headerValid = headerLength >= MinHeaderLength && headerLength <= context.Length;
        var payloadLength = headerValid ? context.Length - headerLength : 0;
        var payload = headerValid ? context.Slice.Slice(headerLength, payloadLength) : ReadOnlySpan<byte>.Empty;
        var flowKey = BuildFlowKey(context, srcPort, dstPort);
        var next = ResolveApplication(payload, srcPort, dstPort);

        var fields = BuildFields(context.Offset, srcPort, dstPort, sequence, acknowledgment, headerLength, flags, window, checksum, urgent, payloadLength);
        var flagText = TransportFormat.FlagsText(flags);
        var summary = $"{srcPort} → {dstPort} [{flagText}] Seq={sequence} Ack={acknowledgment} Win={window} Len={payloadLength}";
        var node = new ProtocolNode(ProtocolId.Tcp, "tcp", "Transmission Control Protocol", context.Offset, headerValid ? headerLength : context.Length, summary, fields);
        return new DissectionResult(
            node,
            next,
            context.Offset + (headerValid ? headerLength : context.Length),
            payloadLength,
            IsComplete: headerValid,
            SrcPort: srcPort,
            DstPort: dstPort,
            FlowKey: flowKey);
    }

    private static FlowKey? BuildFlowKey(in DissectionContext context, int srcPort, int dstPort)
    {
        if (!TransportFormat.TryGetAddresses(context.Parent, out var src, out var dst))
        {
            return null;
        }

        return new FlowKey(ProtocolId.Tcp, src, srcPort, dst, dstPort);
    }

    private static ProtocolId ResolveApplication(ReadOnlySpan<byte> payload, int srcPort, int dstPort)
    {
        if (payload.Length == 0)
        {
            return ProtocolId.Unknown;
        }

        if (TransportFormat.StartsWithHttp2Preface(payload))
        {
            return ProtocolId.Http2;
        }

        // MITM 中途的 h2 明文没有连接前言，只有帧头；必须在端口启发式（443 → TLS）之前判定。
        if (TransportFormat.LooksLikeHttp2Frame(payload))
        {
            return ProtocolId.Http2;
        }

        if (LooksLikeHttp(payload))
        {
            return ProtocolId.Http1;
        }

        // 已升级连接的 WebSocket 帧（服务端未掩码 / 客户端掩码）要在端口启发式之前认出来。
        if (TransportFormat.LooksLikeWebSocketFrame(payload))
        {
            return ProtocolId.WebSocket;
        }

        if (TransportFormat.LooksLikeTls(payload))
        {
            return ProtocolId.Tls;
        }

        if (TransportFormat.IsHttpPort(srcPort) || TransportFormat.IsHttpPort(dstPort))
        {
            return ProtocolId.Http1;
        }

        if (TransportFormat.IsTlsPort(srcPort) || TransportFormat.IsTlsPort(dstPort))
        {
            return ProtocolId.Tls;
        }

        return ProtocolId.Unknown;
    }

    private static bool LooksLikeHttp(ReadOnlySpan<byte> payload)
    {
        if (payload.Length >= 5 && payload[..5].SequenceEqual("HTTP/"u8))
        {
            return true;
        }

        return payload.StartsWith("GET "u8) || payload.StartsWith("POST "u8) || payload.StartsWith("PUT "u8) ||
               payload.StartsWith("DELETE "u8) || payload.StartsWith("HEAD "u8) || payload.StartsWith("OPTIONS "u8) ||
               payload.StartsWith("PATCH "u8) || payload.StartsWith("CONNECT "u8) || payload.StartsWith("TRACE "u8);
    }

    private static List<FieldNode> BuildFields(
        int offset,
        int srcPort,
        int dstPort,
        uint sequence,
        uint acknowledgment,
        int headerLength,
        byte flags,
        int window,
        int checksum,
        int urgent,
        int payloadLength) =>
    [
        new("tcp.srcport", "源端口", offset, 2, FieldType.UInt16, srcPort, srcPort.ToString(System.Globalization.CultureInfo.InvariantCulture)),
        new("tcp.dstport", "目的端口", offset + 2, 2, FieldType.UInt16, dstPort, dstPort.ToString(System.Globalization.CultureInfo.InvariantCulture)),
        new("tcp.seq", "序号", offset + 4, 4, FieldType.UInt32, sequence, sequence.ToString(System.Globalization.CultureInfo.InvariantCulture)),
        new("tcp.ack", "确认号", offset + 8, 4, FieldType.UInt32, acknowledgment, acknowledgment.ToString(System.Globalization.CultureInfo.InvariantCulture)),
        new("tcp.hdr_len", "首部长度", offset + 12, 1, FieldType.UInt8, headerLength, $"{headerLength} 字节"),
        new("tcp.flags", "标志", offset + 13, 1, FieldType.UInt8, flags, $"0x{flags:x2} ({TransportFormat.FlagsText(flags)})"),
        new("tcp.window_size", "窗口", offset + 14, 2, FieldType.UInt16, window, window.ToString(System.Globalization.CultureInfo.InvariantCulture)),
        new("tcp.checksum", "校验和", offset + 16, 2, FieldType.UInt16, checksum, $"0x{checksum:x4}"),
        new("tcp.urgent_pointer", "紧急指针", offset + 18, 2, FieldType.UInt16, urgent, urgent.ToString(System.Globalization.CultureInfo.InvariantCulture)),
        new("tcp.len", "载荷长度", offset + 12, 1, FieldType.UInt16, payloadLength, payloadLength.ToString(System.Globalization.CultureInfo.InvariantCulture)),
    ];
}
