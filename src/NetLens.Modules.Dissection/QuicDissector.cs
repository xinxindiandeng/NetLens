namespace NetLens.Modules.Dissection;

using System.Buffers.Binary;
using System.Globalization;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>
/// QUIC 解析器（RFC 9000 / 9369）：长/短头部、版本、连接 ID、长包类型（Initial / 0-RTT / Handshake / Retry）、
/// Token 与载荷长度；版本协商列出支持的版本。Initial 载荷为加密内容，不做解密。
/// </summary>
public sealed class QuicDissector : IDissector
{
    /// <inheritdoc />
    public ProtocolId Protocol => ProtocolId.Quic;

    /// <inheritdoc />
    public DissectorMetadata Metadata { get; } = new("QUIC IETF", "quic", ProtocolLayer.Application, 80, DefaultPorts: [443, 4433, 8443]);

    /// <inheritdoc />
    public bool CanDissect(in DissectionContext context) =>
        TransportFormat.LooksLikeQuic(context.Slice, context.SrcPort ?? 0, context.DstPort ?? 0);

    /// <inheritdoc />
    public DissectionResult Dissect(in DissectionContext context)
    {
        var slice = context.Slice;
        var first = slice[0];
        var isLong = (first & 0x80) != 0;
        var pnLength = (first & 0x03) + 1;
        var fields = new List<FieldNode>(10)
        {
            new("quic.header_form", "头部形式", context.Offset, 1, FieldType.Boolean, isLong, isLong ? "长头部（Long Header）" : "短头部（Short Header）"),
            new("quic.packet_number_length", "包号长度", context.Offset, 1, FieldType.UInt8, pnLength, string.Create(CultureInfo.InvariantCulture, $"{pnLength} 字节")),
        };

        if (!isLong)
        {
            var spin = (first & 0x20) != 0;
            var keyPhase = (first & 0x04) != 0;
            fields.Add(new FieldNode("quic.spin", "延迟位（Spin）", context.Offset, 1, FieldType.Boolean, spin, spin ? "是" : "否"));
            fields.Add(new FieldNode("quic.key_phase", "密钥阶段", context.Offset, 1, FieldType.Boolean, keyPhase, keyPhase ? "1" : "0"));
            var shortSummary = string.Create(CultureInfo.InvariantCulture, $"Short Header (PN {pnLength}B)");
            return Finish(fields, context.Offset, context.Length, shortSummary);
        }

        var version = BinaryPrimitives.ReadUInt32BigEndian(slice.Slice(1, 4));
        fields.Add(new FieldNode("quic.version", "版本", context.Offset + 1, 4, FieldType.UInt32, version, $"{TransportFormat.QuicVersionName(version)} (0x{version:x8})"));
        var pos = 5;
        if (version == 0)
        {
            var versions = new List<string>(4);
            while (pos + 4 <= slice.Length)
            {
                var supported = BinaryPrimitives.ReadUInt32BigEndian(slice.Slice(pos, 4));
                fields.Add(new FieldNode("quic.supported_version", "支持的版本", context.Offset + pos, 4, FieldType.UInt32, supported, $"{TransportFormat.QuicVersionName(supported)} (0x{supported:x8})"));
                versions.Add(TransportFormat.QuicVersionName(supported));
                pos += 4;
            }

            var negotiationSummary = versions.Count == 0
                ? "Version Negotiation"
                : $"Version Negotiation ({string.Join(", ", versions)})";
            return Finish(fields, context.Offset, context.Length, negotiationSummary);
        }

        var packetType = (first & 0x30) >> 4;
        var typeName = LongPacketTypeName(version, packetType);
        fields.Add(new FieldNode("quic.long_packet_type", "长包类型", context.Offset, 1, FieldType.UInt8, packetType, typeName));

        if (pos >= slice.Length)
        {
            return Finish(fields, context.Offset, slice.Length, $"{typeName}（截断）", complete: false);
        }

        var dcidLength = slice[pos++];
        fields.Add(new FieldNode("quic.dcid_len", "DCID 长度", context.Offset + pos - 1, 1, FieldType.UInt8, (int)dcidLength, dcidLength.ToString(CultureInfo.InvariantCulture)));
        if (pos + dcidLength > slice.Length)
        {
            return Finish(fields, context.Offset, slice.Length, $"{typeName}（截断）", complete: false);
        }

        var dcid = slice.Slice(pos, dcidLength);
        fields.Add(new FieldNode("quic.dcid", "目的连接 ID（DCID）", context.Offset + pos, dcidLength, FieldType.Bytes, Convert.ToHexString(dcid), Convert.ToHexString(dcid)));
        pos += dcidLength;

        if (pos >= slice.Length)
        {
            return Finish(fields, context.Offset, slice.Length, $"{typeName}（截断）", complete: false);
        }

        var scidLength = slice[pos++];
        fields.Add(new FieldNode("quic.scid_len", "SCID 长度", context.Offset + pos - 1, 1, FieldType.UInt8, (int)scidLength, scidLength.ToString(CultureInfo.InvariantCulture)));
        if (pos + scidLength > slice.Length)
        {
            return Finish(fields, context.Offset, slice.Length, $"{typeName}（截断）", complete: false);
        }

        var scid = slice.Slice(pos, scidLength);
        fields.Add(new FieldNode("quic.scid", "源连接 ID（SCID）", context.Offset + pos, scidLength, FieldType.Bytes, Convert.ToHexString(scid), Convert.ToHexString(scid)));
        pos += scidLength;

        var summaryParts = new List<string>(4) { typeName, TransportFormat.QuicVersionName(version) };
        if (dcidLength > 0)
        {
            summaryParts.Add($"DCID={Convert.ToHexString(dcid)}");
        }

        if (scidLength > 0)
        {
            summaryParts.Add($"SCID={Convert.ToHexString(scid)}");
        }

        if (IsRetry(version, packetType))
        {
            var tokenLength = slice.Length - pos;
            fields.Add(new FieldNode("quic.token_length", "Token 长度", context.Offset + pos, 0, FieldType.UInt32, (uint)tokenLength, tokenLength.ToString(CultureInfo.InvariantCulture)));
            return Finish(fields, context.Offset, context.Length, string.Join(' ', summaryParts));
        }

        if (IsInitial(version, packetType))
        {
            var tokenLength = ReadVarint(slice, ref pos);
            if (tokenLength < 0 || pos + (int)tokenLength > slice.Length)
            {
                return Finish(fields, context.Offset, slice.Length, $"{string.Join(' ', summaryParts)}（截断）", complete: false);
            }

            fields.Add(new FieldNode("quic.token_length", "Token 长度", context.Offset + pos, 0, FieldType.UInt64, (ulong)tokenLength, tokenLength.ToString(CultureInfo.InvariantCulture)));
            pos += (int)tokenLength;
        }

        var payloadLength = ReadVarint(slice, ref pos);
        if (payloadLength < 0)
        {
            return Finish(fields, context.Offset, slice.Length, $"{string.Join(' ', summaryParts)}（截断）", complete: false);
        }

        fields.Add(new FieldNode("quic.payload_length", "载荷长度", context.Offset + pos, 0, FieldType.UInt64, (ulong)payloadLength, payloadLength.ToString(CultureInfo.InvariantCulture)));
        var consumed = (int)Math.Min(slice.Length, (long)pos + payloadLength);
        return Finish(fields, context.Offset, consumed, string.Join(' ', summaryParts));
    }

    private static DissectionResult Finish(List<FieldNode> fields, int offset, int length, string summary, bool complete = true) =>
        new(new ProtocolNode(ProtocolId.Quic, "quic", "QUIC IETF", offset, length, summary, fields), IsComplete: complete);

    private static bool IsRetry(uint version, int packetType) =>
        version == 0x6b3343cf ? packetType == 0 : packetType == 3;

    private static bool IsInitial(uint version, int packetType) =>
        version == 0x6b3343cf ? packetType == 1 : packetType == 0;

    private static string LongPacketTypeName(uint version, int packetType)
    {
        if (version == 0x6b3343cf)
        {
            return packetType switch
            {
                0 => "Retry",
                1 => "Initial",
                2 => "0-RTT",
                3 => "Handshake",
                _ => string.Create(CultureInfo.InvariantCulture, $"Type {packetType}"),
            };
        }

        return packetType switch
        {
            0 => "Initial",
            1 => "0-RTT",
            2 => "Handshake",
            3 => "Retry",
            _ => string.Create(CultureInfo.InvariantCulture, $"Type {packetType}"),
        };
    }

    private static long ReadVarint(ReadOnlySpan<byte> data, ref int pos)
    {
        if (pos >= data.Length)
        {
            return -1;
        }

        var first = data[pos];
        var length = 1 << (first >> 6);
        if (pos + length > data.Length)
        {
            return -1;
        }

        long value = first & 0x3f;
        for (var i = 1; i < length; i++)
        {
            value = (value << 8) | data[pos + i];
        }

        pos += length;
        return value;
    }
}
