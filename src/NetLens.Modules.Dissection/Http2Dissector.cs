namespace NetLens.Modules.Dissection;

using System.Globalization;
using System.Text;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>
/// HTTP/2 解析器（明文 h2c）：连接前言 + 帧头 + 常用帧体（SETTINGS / GOAWAY / RST_STREAM / WINDOW_UPDATE / PING / PRIORITY / HEADERS / PUSH_PROMISE）。
/// HEADERS / CONTINUATION 的头部块按 HPACK 静态表解码（Huffman 字符串仅标注长度，不展开）。
/// </summary>
public sealed class Http2Dissector : IDissector
{
    private const int FrameHeaderLength = 9;
    private const int MaxFramesPerPacket = 32;
    private const int MaxHeaderFields = 64;

    private static readonly (string Name, string Value)[] StaticTable =
    [
        (string.Empty, string.Empty),
        (":authority", string.Empty),
        (":method", "GET"),
        (":method", "POST"),
        (":path", "/"),
        (":path", "/index.html"),
        (":scheme", "http"),
        (":scheme", "https"),
        (":status", "200"),
        (":status", "204"),
        (":status", "206"),
        (":status", "304"),
        (":status", "400"),
        (":status", "404"),
        (":status", "500"),
        ("accept-charset", string.Empty),
        ("accept-encoding", "gzip, deflate"),
        ("accept-language", string.Empty),
        ("accept-ranges", string.Empty),
        ("accept", string.Empty),
        ("access-control-allow-origin", string.Empty),
        ("age", string.Empty),
        ("allow", string.Empty),
        ("authorization", string.Empty),
        ("cache-control", string.Empty),
        ("content-disposition", string.Empty),
        ("content-encoding", string.Empty),
        ("content-language", string.Empty),
        ("content-length", string.Empty),
        ("content-location", string.Empty),
        ("content-range", string.Empty),
        ("content-type", string.Empty),
        ("cookie", string.Empty),
        ("date", string.Empty),
        ("etag", string.Empty),
        ("expect", string.Empty),
        ("expires", string.Empty),
        ("from", string.Empty),
        ("host", string.Empty),
        ("if-match", string.Empty),
        ("if-modified-since", string.Empty),
        ("if-none-match", string.Empty),
        ("if-range", string.Empty),
        ("if-unmodified-since", string.Empty),
        ("last-modified", string.Empty),
        ("link", string.Empty),
        ("location", string.Empty),
        ("max-forwards", string.Empty),
        ("proxy-authenticate", string.Empty),
        ("proxy-authorization", string.Empty),
        ("range", string.Empty),
        ("referer", string.Empty),
        ("refresh", string.Empty),
        ("retry-after", string.Empty),
        ("server", string.Empty),
        ("set-cookie", string.Empty),
        ("strict-transport-security", string.Empty),
        ("transfer-encoding", string.Empty),
        ("user-agent", string.Empty),
        ("vary", string.Empty),
        ("via", string.Empty),
        ("www-authenticate", string.Empty),
    ];

    /// <inheritdoc />
    public ProtocolId Protocol => ProtocolId.Http2;

    /// <inheritdoc />
    public DissectorMetadata Metadata { get; } = new("Hypertext Transfer Protocol 2", "http2", ProtocolLayer.Application, 80, DefaultPorts: [80, 8000, 8080]);

    /// <inheritdoc />
    public bool CanDissect(in DissectionContext context)
    {
        var slice = context.Slice;
        if (slice.Length < FrameHeaderLength)
        {
            return false;
        }

        if (slice.Length >= TransportFormat.Http2PrefaceLength && TransportFormat.StartsWithHttp2Preface(slice))
        {
            return true;
        }

        return LooksLikeFrameHeader(slice);
    }

    /// <inheritdoc />
    public DissectionResult Dissect(in DissectionContext context)
    {
        var slice = context.Slice;
        var pos = 0;
        var fields = new List<FieldNode>(24);
        if (slice.Length >= TransportFormat.Http2PrefaceLength && TransportFormat.StartsWithHttp2Preface(slice))
        {
            fields.Add(new FieldNode("http2.preface", "连接前言", context.Offset, TransportFormat.Http2PrefaceLength, FieldType.String, "PRI * HTTP/2.0", "PRI * HTTP/2.0（h2c 明文）"));
            pos = TransportFormat.Http2PrefaceLength;
        }

        var frames = 0;
        var complete = true;
        var summaryType = -1;
        var summaryStreamId = 0u;
        var summaryHeaders = new List<(string Name, string Value)>(8);
        while (pos + FrameHeaderLength <= slice.Length && frames < MaxFramesPerPacket)
        {
            var frameOffset = context.Offset + pos;
            var length = (slice[pos] << 16) | (slice[pos + 1] << 8) | slice[pos + 2];
            var type = slice[pos + 3];
            var flags = slice[pos + 4];
            var streamId = ((uint)(slice[pos + 5] & 0x7f) << 24) | ((uint)slice[pos + 6] << 16) | ((uint)slice[pos + 7] << 8) | slice[pos + 8];
            var bodyStart = pos + FrameHeaderLength;
            var bodyAvailable = Math.Min(length, slice.Length - bodyStart);
            var frameComplete = bodyAvailable == length;

            fields.Add(new FieldNode("http2.length", "帧长度", frameOffset, 3, FieldType.UInt32, (uint)length, length.ToString(CultureInfo.InvariantCulture)));
            fields.Add(new FieldNode("http2.type", "帧类型", frameOffset + 3, 1, FieldType.UInt8, (int)type, $"{FrameTypeName(type)} ({type})"));
            fields.Add(new FieldNode("http2.flags", "标志", frameOffset + 4, 1, FieldType.UInt8, (int)flags, FlagsText(type, flags)));
            fields.Add(new FieldNode("http2.streamid", "流 ID", frameOffset + 5, 4, FieldType.UInt32, streamId, streamId.ToString(CultureInfo.InvariantCulture)));

            var headers = new List<(string Name, string Value)>(8);
            ParseFrameBody(type, flags, slice.Slice(bodyStart, bodyAvailable), frameOffset + FrameHeaderLength, fields, headers);
            if (summaryHeaders.Count == 0 && headers.Count > 0)
            {
                // 摘要优先取首个带头部的帧（HEADERS / PUSH_PROMISE / CONTINUATION），否则取首帧
                summaryHeaders.AddRange(headers);
                summaryType = type;
                summaryStreamId = streamId;
            }
            else if (frames == 0 && summaryHeaders.Count == 0)
            {
                summaryType = type;
                summaryStreamId = streamId;
            }

            frames++;
            pos = bodyStart + bodyAvailable;
            if (!frameComplete)
            {
                complete = false;
                break;
            }
        }

        var summary = BuildSummary(summaryType, summaryStreamId, summaryHeaders);
        var consumed = pos > 0 ? pos : slice.Length;
        var node = new ProtocolNode(ProtocolId.Http2, "http2", "Hypertext Transfer Protocol 2", context.Offset, consumed, summary, fields);
        return new DissectionResult(node, NextOffset: context.Offset + consumed, IsComplete: complete);
    }

    private static bool LooksLikeFrameHeader(ReadOnlySpan<byte> slice)
    {
        var length = (slice[0] << 16) | (slice[1] << 8) | slice[2];
        var type = slice[3];
        return length <= 16384 * 16 && type <= 9 && (slice[5] & 0x80) == 0;
    }

    private static void ParseFrameBody(byte type, byte flags, ReadOnlySpan<byte> body, int offset, List<FieldNode> fields, List<(string Name, string Value)> headers)
    {
        switch (type)
        {
            case 0:
                break;
            case 1:
                ParseHeaders(body, flags, offset, fields, headers);
                break;
            case 2:
                ParsePriority(body, offset, fields);
                break;
            case 3:
                if (body.Length >= 4)
                {
                    var error = ReadU32(body, 0);
                    fields.Add(new FieldNode("http2.rst_stream.error", "错误码", offset, 4, FieldType.UInt32, error, ErrorCodeText(error)));
                }

                break;
            case 4:
                ParseSettings(body, offset, fields);
                break;
            case 5:
                ParsePushPromise(body, flags, offset, fields, headers);
                break;
            case 6:
                if (body.Length >= 8)
                {
                    fields.Add(new FieldNode("http2.ping", "PING 数据", offset, 8, FieldType.Bytes, Convert.ToHexString(body[..8]), DissectionFormat.Hex(body[..8], 8)));
                }

                break;
            case 7:
                if (body.Length >= 8)
                {
                    var lastStreamId = ReadU32(body, 0) & 0x7fffffff;
                    var error = ReadU32(body, 4);
                    fields.Add(new FieldNode("http2.goaway.last_stream_id", "最后流 ID", offset, 4, FieldType.UInt32, lastStreamId, lastStreamId.ToString(CultureInfo.InvariantCulture)));
                    fields.Add(new FieldNode("http2.goaway.error_code", "错误码", offset + 4, 4, FieldType.UInt32, error, ErrorCodeText(error)));
                }

                break;
            case 8:
                if (body.Length >= 4)
                {
                    var increment = ReadU32(body, 0) & 0x7fffffff;
                    fields.Add(new FieldNode("http2.window_update.increment", "窗口增量", offset, 4, FieldType.UInt32, increment, increment.ToString(CultureInfo.InvariantCulture)));
                }

                break;
            case 9:
                DecodeHpack(body, offset, fields, headers);
                break;
            default:
                break;
        }
    }

    private static void ParseHeaders(ReadOnlySpan<byte> body, byte flags, int offset, List<FieldNode> fields, List<(string Name, string Value)> headers)
    {
        var start = 0;
        var padding = 0;
        if ((flags & 0x08) != 0)
        {
            if (body.Length < 1)
            {
                return;
            }

            padding = body[0];
            start = 1;
        }

        if ((flags & 0x20) != 0)
        {
            if (start + 5 > body.Length)
            {
                return;
            }

            ParsePriority(body.Slice(start, 5), offset + start, fields);
            start += 5;
        }

        var end = body.Length - padding;
        if (end <= start || end > body.Length)
        {
            return;
        }

        DecodeHpack(body.Slice(start, end - start), offset + start, fields, headers);
    }

    private static void ParsePushPromise(ReadOnlySpan<byte> body, byte flags, int offset, List<FieldNode> fields, List<(string Name, string Value)> headers)
    {
        var start = 0;
        var padding = 0;
        if ((flags & 0x08) != 0)
        {
            if (body.Length < 1)
            {
                return;
            }

            padding = body[0];
            start = 1;
        }

        if (start + 4 > body.Length)
        {
            return;
        }

        var promised = ReadU32(body, start) & 0x7fffffff;
        fields.Add(new FieldNode("http2.push_promise.promised_stream_id", "承诺流 ID", offset + start, 4, FieldType.UInt32, promised, promised.ToString(CultureInfo.InvariantCulture)));
        start += 4;
        var end = body.Length - padding;
        if (end <= start || end > body.Length)
        {
            return;
        }

        DecodeHpack(body.Slice(start, end - start), offset + start, fields, headers);
    }

    private static void ParsePriority(ReadOnlySpan<byte> body, int offset, List<FieldNode> fields)
    {
        if (body.Length < 5)
        {
            return;
        }

        var dependency = ReadU32(body, 0) & 0x7fffffff;
        var weight = body[4];
        fields.Add(new FieldNode("http2.priority.stream_dependency", "依赖流 ID", offset, 4, FieldType.UInt32, dependency, dependency.ToString(CultureInfo.InvariantCulture)));
        fields.Add(new FieldNode("http2.priority.weight", "权重", offset + 4, 1, FieldType.UInt8, (int)weight, weight.ToString(CultureInfo.InvariantCulture)));
    }

    private static void ParseSettings(ReadOnlySpan<byte> body, int offset, List<FieldNode> fields)
    {
        var pos = 0;
        while (pos + 6 <= body.Length)
        {
            var id = (ushort)((body[pos] << 8) | body[pos + 1]);
            var value = ReadU32(body, pos + 2);
            fields.Add(new FieldNode("http2.settings.id", "设置项", offset + pos, 2, FieldType.UInt16, id, $"{SettingsName(id)} (0x{id:x4})"));
            fields.Add(new FieldNode("http2.settings.value", "设置值", offset + pos + 2, 4, FieldType.UInt32, value, value.ToString(CultureInfo.InvariantCulture)));
            pos += 6;
        }
    }

    private static string BuildSummary(int type, uint streamId, List<(string Name, string Value)> headers)
    {
        if (type < 0)
        {
            return "HTTP/2 连接前言";
        }

        var name = FrameTypeName((byte)type);
        if (headers.Count > 0)
        {
            var method = FirstHeader(headers, ":method");
            var path = FirstHeader(headers, ":path");
            var status = FirstHeader(headers, ":status");
            var detail = method.Length > 0 && path.Length > 0
                ? $"{method} {path}"
                : status.Length > 0 ? $":status {status}" : string.Empty;
            if (detail.Length > 0)
            {
                return $"{name} stream={streamId} {detail}";
            }
        }

        return $"{name} stream={streamId}";
    }

    private static string FirstHeader(List<(string Name, string Value)> headers, string name)
    {
        foreach (var (key, value) in headers)
        {
            if (string.Equals(key, name, StringComparison.Ordinal))
            {
                return value;
            }
        }

        return string.Empty;
    }

    private static void DecodeHpack(ReadOnlySpan<byte> block, int offset, List<FieldNode> fields, List<(string Name, string Value)> headers)
    {
        var pos = 0;
        while (pos < block.Length && headers.Count < MaxHeaderFields)
        {
            var entryOffset = offset + pos;
            var first = block[pos];
            if ((first & 0x80) != 0)
            {
                var index = ReadPrefixInt(block, ref pos, 7);
                if (index <= 0)
                {
                    break;
                }

                var entry = StaticEntry(index);
                AddHeader(fields, headers, entry.Name, entry.Value, entryOffset, pos);
                continue;
            }

            if ((first & 0x20) != 0)
            {
                _ = ReadPrefixInt(block, ref pos, 5);
                continue;
            }

            var nameBits = (first & 0x40) != 0 ? 6 : 4;
            if (!ReadLiteral(block, ref pos, nameBits, out var name, out var value))
            {
                break;
            }

            AddHeader(fields, headers, name, value, entryOffset, pos);
        }
    }

    private static void AddHeader(List<FieldNode> fields, List<(string Name, string Value)> headers, string name, string value, int offset, int length)
    {
        fields.Add(new FieldNode("http2.header.name", "头部名称", offset, length, FieldType.String, name, name));
        fields.Add(new FieldNode("http2.header.value", "头部值", offset, length, FieldType.String, value, value));
        headers.Add((name, value));
    }

    private static bool ReadLiteral(ReadOnlySpan<byte> data, ref int pos, int nameBits, out string name, out string value)
    {
        name = string.Empty;
        value = string.Empty;
        var nameIndex = ReadPrefixInt(data, ref pos, nameBits);
        if (nameIndex < 0)
        {
            return false;
        }

        if (nameIndex == 0)
        {
            if (!ReadString(data, ref pos, out name))
            {
                return false;
            }
        }
        else
        {
            name = StaticName(nameIndex);
        }

        return ReadString(data, ref pos, out value);
    }

    private static int ReadPrefixInt(ReadOnlySpan<byte> data, ref int pos, int prefixBits)
    {
        if (pos >= data.Length)
        {
            return -1;
        }

        var mask = (1 << prefixBits) - 1;
        var value = data[pos] & mask;
        pos++;
        if (value < mask)
        {
            return value;
        }

        var shift = 0;
        while (pos < data.Length && shift < 28)
        {
            var next = data[pos++];
            value += (next & 0x7f) << shift;
            if ((next & 0x80) == 0)
            {
                return value;
            }

            shift += 7;
        }

        return -1;
    }

    private static bool ReadString(ReadOnlySpan<byte> data, ref int pos, out string value)
    {
        value = string.Empty;
        if (pos >= data.Length)
        {
            return false;
        }

        var huffman = (data[pos] & 0x80) != 0;
        var length = ReadPrefixInt(data, ref pos, 7);
        if (length < 0 || pos + length > data.Length)
        {
            return false;
        }

        var bytes = data.Slice(pos, length);
        pos += length;
        value = huffman
            ? string.Create(CultureInfo.InvariantCulture, $"<huffman:{length}B>")
            : Encoding.Latin1.GetString(bytes);
        return true;
    }

    private static (string Name, string Value) StaticEntry(int index) =>
        index >= 1 && index < StaticTable.Length ? StaticTable[index] : (":dynamic", string.Create(CultureInfo.InvariantCulture, $"#{index}"));

    private static string StaticName(int index) =>
        index >= 1 && index < StaticTable.Length ? StaticTable[index].Name : string.Create(CultureInfo.InvariantCulture, $":dynamic{index}");

    private static uint ReadU32(ReadOnlySpan<byte> data, int offset) =>
        ((uint)data[offset] << 24) | ((uint)data[offset + 1] << 16) | ((uint)data[offset + 2] << 8) | data[offset + 3];

    private static string FrameTypeName(byte type) => type switch
    {
        0 => "DATA",
        1 => "HEADERS",
        2 => "PRIORITY",
        3 => "RST_STREAM",
        4 => "SETTINGS",
        5 => "PUSH_PROMISE",
        6 => "PING",
        7 => "GOAWAY",
        8 => "WINDOW_UPDATE",
        9 => "CONTINUATION",
        _ => string.Create(CultureInfo.InvariantCulture, $"UNKNOWN({type})"),
    };

    private static string FlagsText(byte type, byte flags)
    {
        if (flags == 0)
        {
            return "0x00";
        }

        var parts = new List<string>(4);
        if ((flags & 0x01) != 0)
        {
            parts.Add(type == 4 || type == 6 ? "ACK" : "END_STREAM");
        }

        if ((flags & 0x04) != 0)
        {
            parts.Add("END_HEADERS");
        }

        if ((flags & 0x08) != 0)
        {
            parts.Add("PADDED");
        }

        if ((flags & 0x20) != 0)
        {
            parts.Add("PRIORITY");
        }

        var names = parts.Count == 0 ? "UNKNOWN" : string.Join("|", parts);
        return string.Create(CultureInfo.InvariantCulture, $"0x{flags:x2} ({names})");
    }

    private static string SettingsName(ushort id) => id switch
    {
        0x01 => "HEADER_TABLE_SIZE",
        0x02 => "ENABLE_PUSH",
        0x03 => "MAX_CONCURRENT_STREAMS",
        0x04 => "INITIAL_WINDOW_SIZE",
        0x05 => "MAX_FRAME_SIZE",
        0x06 => "MAX_HEADER_LIST_SIZE",
        _ => "UNKNOWN",
    };

    private static string ErrorCodeText(uint code)
    {
        var name = code switch
        {
            0x00 => "NO_ERROR",
            0x01 => "PROTOCOL_ERROR",
            0x02 => "INTERNAL_ERROR",
            0x03 => "FLOW_CONTROL_ERROR",
            0x04 => "SETTINGS_TIMEOUT",
            0x05 => "STREAM_CLOSED",
            0x06 => "FRAME_SIZE_ERROR",
            0x07 => "REFUSED_STREAM",
            0x08 => "CANCEL",
            0x09 => "COMPRESSION_ERROR",
            0x0A => "CONNECT_ERROR",
            0x0B => "ENHANCE_YOUR_CALM",
            0x0C => "INADEQUATE_SECURITY",
            0x0D => "HTTP_1_1_REQUIRED",
            _ => "UNKNOWN",
        };
        return string.Create(CultureInfo.InvariantCulture, $"{name} (0x{code:x2})");
    }
}
