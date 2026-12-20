namespace NetLens.Modules.Dissection;

using System.Globalization;
using System.Text;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>
/// TLS 解析器：记录层头 + 握手消息（ClientHello / ServerHello 的版本、SNI、ALPN、supported_versions、密码套件）+ 告警。
/// 不解密应用数据；Huffman 编码的扩展（如 ECH）不做解码。
/// </summary>
public sealed class TlsDissector : IDissector
{
    private const int RecordHeaderLength = 5;
    private const int HandshakeHeaderLength = 4;

    /// <inheritdoc />
    public ProtocolId Protocol => ProtocolId.Tls;

    /// <inheritdoc />
    public DissectorMetadata Metadata { get; } = new("Transport Layer Security", "tls", ProtocolLayer.Application, 80, DefaultPorts: [443, 8443, 9443]);

    /// <inheritdoc />
    public bool CanDissect(in DissectionContext context) => TransportFormat.LooksLikeTls(context.Slice);

    /// <inheritdoc />
    public DissectionResult Dissect(in DissectionContext context)
    {
        var slice = context.Slice;
        var contentType = slice[0];
        var version = (ushort)((slice[1] << 8) | slice[2]);
        var recordLength = (slice[3] << 8) | slice[4];
        var complete = RecordHeaderLength + recordLength <= slice.Length;
        var consumed = complete ? RecordHeaderLength + recordLength : slice.Length;
        var fields = new List<FieldNode>(8)
        {
            new("tls.record.content_type", "内容类型", context.Offset, 1, FieldType.UInt8, (int)contentType, $"{ContentTypeName(contentType)} ({contentType})"),
            new("tls.record.version", "记录版本", context.Offset + 1, 2, FieldType.UInt16, version, VersionText(version)),
            new("tls.record.length", "记录长度", context.Offset + 3, 2, FieldType.UInt16, recordLength, recordLength.ToString(CultureInfo.InvariantCulture)),
        };

        var bodyLength = Math.Min(recordLength, slice.Length - RecordHeaderLength);
        var body = slice.Slice(RecordHeaderLength, bodyLength);
        var summary = ContentTypeName(contentType);
        switch (contentType)
        {
            case 22:
                summary = ParseHandshake(body, context.Offset + RecordHeaderLength, fields);
                break;
            case 21:
                summary = ParseAlert(body, context.Offset + RecordHeaderLength, fields);
                break;
            default:
                break;
        }

        if (!complete)
        {
            summary += string.Create(CultureInfo.InvariantCulture, $"（截断：声明 {recordLength} 字节，实际 {bodyLength} 字节）");
        }

        var node = new ProtocolNode(ProtocolId.Tls, "tls", "Transport Layer Security", context.Offset, consumed, summary, fields);
        return new DissectionResult(node, NextOffset: context.Offset + consumed, IsComplete: complete);
    }

    private static string ParseHandshake(ReadOnlySpan<byte> body, int offset, List<FieldNode> fields)
    {
        if (body.Length < HandshakeHeaderLength)
        {
            return "Handshake（握手头不完整）";
        }

        var handshakeType = body[0];
        var handshakeLength = (body[1] << 16) | (body[2] << 8) | body[3];
        var typeName = HandshakeTypeName(handshakeType);
        fields.Add(new FieldNode("tls.handshake.type", "握手类型", offset, 1, FieldType.UInt8, (int)handshakeType, $"{typeName} ({handshakeType})"));
        fields.Add(new FieldNode("tls.handshake.length", "握手长度", offset + 1, 3, FieldType.UInt32, (uint)handshakeLength, handshakeLength.ToString(CultureInfo.InvariantCulture)));
        var available = Math.Min(handshakeLength, body.Length - HandshakeHeaderLength);
        if (handshakeType is 1 or 2 && available > 0)
        {
            var detail = ParseHello(body.Slice(HandshakeHeaderLength, available), offset + HandshakeHeaderLength, handshakeType == 1, fields);
            return detail.Length == 0 ? typeName : $"{typeName} ({detail})";
        }

        return typeName;
    }

    private static string ParseHello(ReadOnlySpan<byte> data, int offset, bool isClient, List<FieldNode> fields)
    {
        if (data.Length < 34)
        {
            return string.Empty;
        }

        var legacyVersion = (ushort)((data[0] << 8) | data[1]);
        fields.Add(new FieldNode("tls.handshake.version", "协商版本（legacy）", offset, 2, FieldType.UInt16, legacyVersion, VersionText(legacyVersion)));
        fields.Add(new FieldNode("tls.handshake.random", "随机数", offset + 2, 32, FieldType.Bytes, Convert.ToHexString(data.Slice(2, 32)), DissectionFormat.Hex(data.Slice(2, 32), 32)));

        var pos = 34;
        if (!TrySkipByteVector(data, ref pos))
        {
            return string.Empty;
        }

        if (isClient)
        {
            if (pos + 2 > data.Length)
            {
                return string.Empty;
            }

            var suitesLength = (data[pos] << 8) | data[pos + 1];
            pos += 2;
            if (pos + suitesLength > data.Length)
            {
                return string.Empty;
            }

            var suites = suitesLength / 2;
            fields.Add(new FieldNode("tls.handshake.cipher_suites_count", "密码套件数", offset + pos, 2, FieldType.UInt16, suites, suites.ToString(CultureInfo.InvariantCulture)));
            pos += suitesLength;
            if (!TrySkipByteVector(data, ref pos))
            {
                return string.Empty;
            }
        }
        else
        {
            if (pos + 2 > data.Length)
            {
                return string.Empty;
            }

            var suite = (ushort)((data[pos] << 8) | data[pos + 1]);
            fields.Add(new FieldNode("tls.handshake.cipher_suite", "密码套件", offset + pos, 2, FieldType.UInt16, suite, CipherSuiteText(suite)));
            pos += 2;
            if (pos >= data.Length)
            {
                return string.Empty;
            }

            pos++;
        }

        var sni = string.Empty;
        var alpn = new List<string>(4);
        string? supportedVersion = null;
        if (pos + 2 <= data.Length)
        {
            var extensionsLength = (data[pos] << 8) | data[pos + 1];
            pos += 2;
            var end = Math.Min(data.Length, pos + extensionsLength);
            var extPos = pos;
            while (extPos + 4 <= end)
            {
                var extType = (data[extPos] << 8) | data[extPos + 1];
                var extLength = (data[extPos + 2] << 8) | data[extPos + 3];
                var extDataStart = extPos + 4;
                if (extDataStart + extLength > end)
                {
                    break;
                }

                var extData = data.Slice(extDataStart, extLength);
                var extOffset = offset + extDataStart;
                switch (extType)
                {
                    case 0:
                        sni = ParseServerName(extData, extOffset, fields) ?? sni;
                        break;
                    case 16:
                        alpn = ParseAlpn(extData, extOffset, fields, alpn);
                        break;
                    case 43:
                        supportedVersion = ParseSupportedVersions(extData, extOffset, isClient, fields) ?? supportedVersion;
                        break;
                    default:
                        break;
                }

                extPos = extDataStart + extLength;
            }
        }

        var parts = new List<string>(3);
        if (sni.Length > 0)
        {
            parts.Add($"SNI={sni}");
        }

        if (alpn.Count > 0)
        {
            parts.Add($"ALPN={string.Join(",", alpn)}");
        }

        if (supportedVersion is not null)
        {
            parts.Add($"版本={supportedVersion}");
        }

        return string.Join(", ", parts);
    }

    private static bool TrySkipByteVector(ReadOnlySpan<byte> data, ref int pos)
    {
        if (pos >= data.Length)
        {
            return false;
        }

        var length = data[pos];
        if (pos + 1 + length > data.Length)
        {
            return false;
        }

        pos += 1 + length;
        return true;
    }

    private static string? ParseServerName(ReadOnlySpan<byte> data, int offset, List<FieldNode> fields)
    {
        if (data.Length < 2)
        {
            return null;
        }

        var listLength = (data[0] << 8) | data[1];
        var end = Math.Min(data.Length, 2 + listLength);
        var pos = 2;
        string? first = null;
        while (pos + 3 <= end)
        {
            var nameType = data[pos];
            var nameLength = (data[pos + 1] << 8) | data[pos + 2];
            var nameStart = pos + 3;
            if (nameStart + nameLength > end)
            {
                break;
            }

            if (nameType == 0 && nameLength > 0)
            {
                var name = Encoding.ASCII.GetString(data.Slice(nameStart, nameLength));
                fields.Add(new FieldNode("tls.handshake.extensions_server_name", "服务器名称（SNI）", offset + nameStart, nameLength, FieldType.String, name, name));
                first ??= name;
            }

            pos = nameStart + nameLength;
        }

        return first;
    }

    private static List<string> ParseAlpn(ReadOnlySpan<byte> data, int offset, List<FieldNode> fields, List<string> target)
    {
        if (data.Length < 2)
        {
            return target;
        }

        var listLength = (data[0] << 8) | data[1];
        var end = Math.Min(data.Length, 2 + listLength);
        var pos = 2;
        while (pos < end)
        {
            var length = data[pos];
            var start = pos + 1;
            if (length == 0 || start + length > end)
            {
                break;
            }

            var protocol = Encoding.ASCII.GetString(data.Slice(start, length));
            fields.Add(new FieldNode("tls.handshake.extensions_alpn_str", "ALPN 协议", offset + start, length, FieldType.String, protocol, protocol));
            target.Add(protocol);
            pos = start + length;
        }

        return target;
    }

    private static string? ParseSupportedVersions(ReadOnlySpan<byte> data, int offset, bool isClient, List<FieldNode> fields)
    {
        var names = new List<string>(4);
        if (isClient)
        {
            if (data.Length < 1)
            {
                return null;
            }

            var listLength = data[0];
            var end = Math.Min(data.Length, 1 + listLength);
            var pos = 1;
            while (pos + 2 <= end)
            {
                var version = (ushort)((data[pos] << 8) | data[pos + 1]);
                names.Add(VersionName(version));
                pos += 2;
            }

            if (names.Count > 0)
            {
                var text = string.Join(", ", names);
                fields.Add(new FieldNode("tls.handshake.extensions_supported_version", "支持的版本", offset, data.Length, FieldType.String, text, text));
            }
        }
        else
        {
            if (data.Length < 2)
            {
                return null;
            }

            var version = (ushort)((data[0] << 8) | data[1]);
            names.Add(VersionName(version));
            fields.Add(new FieldNode("tls.handshake.extensions_supported_version", "选定版本", offset, 2, FieldType.UInt16, version, VersionText(version)));
        }

        return names.Count == 0 ? null : string.Join(", ", names);
    }

    private static string ParseAlert(ReadOnlySpan<byte> body, int offset, List<FieldNode> fields)
    {
        if (body.Length < 2)
        {
            return "Alert（内容不完整）";
        }

        var level = body[0];
        var description = body[1];
        var levelName = level switch
        {
            1 => "warning",
            2 => "fatal",
            _ => string.Create(CultureInfo.InvariantCulture, $"level {level}"),
        };
        var descriptionName = AlertDescriptionName(description);
        fields.Add(new FieldNode("tls.alert_message.level", "告警级别", offset, 1, FieldType.UInt8, (int)level, levelName));
        fields.Add(new FieldNode("tls.alert_message.desc", "告警描述", offset + 1, 1, FieldType.UInt8, (int)description, $"{descriptionName} ({description})"));
        return $"Alert ({levelName}, {descriptionName})";
    }

    private static string ContentTypeName(byte contentType) => contentType switch
    {
        20 => "Change Cipher Spec",
        21 => "Alert",
        22 => "Handshake",
        23 => "Application Data",
        24 => "Heartbeat",
        _ => string.Create(CultureInfo.InvariantCulture, $"Content Type {contentType}"),
    };

    private static string HandshakeTypeName(byte handshakeType) => handshakeType switch
    {
        0 => "Hello Request",
        1 => "Client Hello",
        2 => "Server Hello",
        4 => "New Session Ticket",
        8 => "Encrypted Extensions",
        11 => "Certificate",
        12 => "Server Key Exchange",
        13 => "Certificate Request",
        14 => "Server Hello Done",
        15 => "Certificate Verify",
        16 => "Client Key Exchange",
        20 => "Finished",
        _ => string.Create(CultureInfo.InvariantCulture, $"Handshake Type {handshakeType}"),
    };

    private static string AlertDescriptionName(byte description) => description switch
    {
        0 => "close_notify",
        10 => "unexpected_message",
        20 => "bad_record_mac",
        40 => "handshake_failure",
        42 => "bad_certificate",
        43 => "unsupported_certificate",
        44 => "certificate_revoked",
        45 => "certificate_expired",
        46 => "certificate_unknown",
        47 => "illegal_parameter",
        48 => "unknown_ca",
        49 => "access_denied",
        50 => "decode_error",
        51 => "decrypt_error",
        70 => "protocol_version",
        71 => "insufficient_security",
        80 => "internal_error",
        86 => "inappropriate_fallback",
        90 => "user_canceled",
        100 => "no_renegotiation",
        109 => "missing_extension",
        112 => "unrecognized_name",
        116 => "certificate_required",
        120 => "no_application_protocol",
        _ => string.Create(CultureInfo.InvariantCulture, $"description {description}"),
    };

    private static string VersionText(ushort version) => $"{VersionName(version)} (0x{version:x4})";

    private static string VersionName(ushort version) => version switch
    {
        0x0300 => "SSL 3.0",
        0x0301 => "TLS 1.0",
        0x0302 => "TLS 1.1",
        0x0303 => "TLS 1.2",
        0x0304 => "TLS 1.3",
        _ => "Unknown",
    };

    private static string CipherSuiteText(ushort suite)
    {
        var name = suite switch
        {
            0x1301 => "TLS_AES_128_GCM_SHA256",
            0x1302 => "TLS_AES_256_GCM_SHA384",
            0x1303 => "TLS_CHACHA20_POLY1305_SHA256",
            0xC02B => "TLS_ECDHE_ECDSA_WITH_AES_128_GCM_SHA256",
            0xC02C => "TLS_ECDHE_ECDSA_WITH_AES_256_GCM_SHA384",
            0xC02F => "TLS_ECDHE_RSA_WITH_AES_128_GCM_SHA256",
            0xC030 => "TLS_ECDHE_RSA_WITH_AES_256_GCM_SHA384",
            0xCCA8 => "TLS_ECDHE_RSA_WITH_CHACHA20_POLY1305_SHA256",
            0xCCA9 => "TLS_ECDHE_ECDSA_WITH_CHACHA20_POLY1305_SHA256",
            0x009C => "TLS_RSA_WITH_AES_128_GCM_SHA256",
            0x009D => "TLS_RSA_WITH_AES_256_GCM_SHA384",
            0x002F => "TLS_RSA_WITH_AES_128_CBC_SHA",
            0x0035 => "TLS_RSA_WITH_AES_256_CBC_SHA",
            _ => "Unknown",
        };
        return string.Create(CultureInfo.InvariantCulture, $"{name} (0x{suite:x4})");
    }
}
