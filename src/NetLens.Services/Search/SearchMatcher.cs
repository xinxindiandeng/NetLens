namespace NetLens.Services.Search;

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Flows;

/// <summary>缓冲区内的命中结果（<see cref="Offset"/> 相对缓冲区起始，<see cref="Spans"/> 为全部命中区间，最多 32 个）。</summary>
internal readonly record struct BufferMatch(int Offset, int Length, IReadOnlyList<MatchSpan> Spans);

/// <summary>搜索匹配辅助：负载提取、协议名匹配、字节/正则/字段匹配与片段生成。</summary>
internal static class SearchMatcher
{
    private const int MaxSpans = 32;
    private static readonly Encoding StrictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>协议枚举 → 显示过滤器/搜索协议名（与解析器 FilterName 一致）。</summary>
    public static string ProtocolFilterName(ProtocolId id) => id switch
    {
        ProtocolId.Ethernet => "eth",
        ProtocolId.Vlan => "vlan",
        ProtocolId.LinuxSll => "sll",
        ProtocolId.NullLoopback => "null",
        ProtocolId.Ipv4 => "ip",
        ProtocolId.Ipv6 => "ipv6",
        ProtocolId.Arp => "arp",
        ProtocolId.Icmp => "icmp",
        ProtocolId.Icmpv6 => "icmpv6",
        ProtocolId.Tcp => "tcp",
        ProtocolId.Udp => "udp",
        ProtocolId.Dns => "dns",
        ProtocolId.Http1 => "http",
        ProtocolId.Http2 => "http2",
        ProtocolId.Http3 => "http3",
        ProtocolId.Unknown => "unknown",
        _ => id.ToString().ToLowerInvariant(),
    };

    /// <summary>协议限定是否命中：匹配应用层/外层协议名或协议树任意节点名（忽略大小写）。</summary>
    public static bool MatchesProtocols(PacketRecord record, DissectedPacket? dissection, IReadOnlyList<string>? protocols)
    {
        if (protocols is null || protocols.Count == 0)
        {
            return true;
        }

        foreach (var protocol in protocols)
        {
            if (string.IsNullOrWhiteSpace(protocol))
            {
                continue;
            }

            if (EqualsName(ProtocolFilterName(record.AppProtocol), protocol) || EqualsName(ProtocolFilterName(record.TopProtocol), protocol))
            {
                return true;
            }

            if (dissection is null)
            {
                continue;
            }

            foreach (var node in dissection.Walk())
            {
                if (EqualsName(node.FilterName, protocol))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>提取传输层负载与包内绝对偏移（TCP 段负载 / UDP 负载）；无负载返回 <c>false</c>。</summary>
    public static bool TryGetPayload(PacketRecord record, DissectedPacket dissection, out ReadOnlyMemory<byte> payload, out int offset)
    {
        payload = ReadOnlyMemory<byte>.Empty;
        offset = 0;
        if (record.Buffer is null)
        {
            return false;
        }

        var frame = record.Buffer.Memory;
        var tcp = dissection.Layer("tcp");
        if (tcp is not null && TransportPayload.TryReadTcpSegment(tcp, frame, record.Timestamp, out var segment))
        {
            offset = tcp.Offset + tcp.Length;
            payload = segment.Payload;
            return payload.Length > 0;
        }

        var udp = dissection.Layer("udp");
        if (udp is not null)
        {
            offset = udp.Offset + udp.Length;
            payload = TransportPayload.ReadUdpPayload(udp, frame);
            return payload.Length > 0;
        }

        return false;
    }

    /// <summary>在缓冲区中按编译后的模式查找（字节或正则）；无命中返回 <c>false</c>。</summary>
    public static bool TryFind(CompiledSearch compiled, ReadOnlySpan<byte> data, out BufferMatch match)
    {
        if (compiled.Regex is not null)
        {
            return FindRegex(data, compiled.Regex, out match);
        }

        var pattern = compiled.Pattern ?? [];
        return FindBytes(data, pattern, compiled.IgnoreCase, compiled.WholeWord, out match);
    }

    /// <summary>协议字段精确匹配（可限定字段名），每个命中字段追加一条 <see cref="SearchHitLocation.Field"/> 命中。</summary>
    public static void MatchFields(CompiledSearch compiled, PacketRecord record, DissectedPacket dissection, List<SearchHit> hits)
    {
        var text = compiled.Text;
        var fieldName = compiled.Request.Field;
        var comparison = compiled.Request.CaseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        foreach (var node in dissection.Walk())
        {
            foreach (var field in node.Fields)
            {
                if (fieldName is not null && !string.Equals(field.FilterName, fieldName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                // 字段精确匹配同时接受「原始值」（http.host → api.example.com）与「显示值」（Host: api.example.com）。
                var rawValue = FieldValueText(field.Value);
                var matchedText = rawValue is not null && string.Equals(rawValue, text, comparison)
                    ? rawValue
                    : string.Equals(field.DisplayValue, text, comparison)
                        ? field.DisplayValue
                        : null;
                if (matchedText is null)
                {
                    continue;
                }

                var snippet = field.FilterName + "=" + matchedText;
                var span = new MatchSpan(field.FilterName.Length + 1, matchedText.Length);
                hits.Add(new SearchHit(
                    record.Id,
                    record.Sequence,
                    record.FlowId,
                    SearchHitLocation.Field,
                    field.Offset,
                    field.Length,
                    snippet,
                    [span]));
                if (hits.Count >= 8)
                {
                    return;
                }
            }
        }
    }

    /// <summary>生成命中片段与相对区间（相对片段起始字节偏移）；片段文本按 UTF-8 解码，非法字节回退 Latin-1，控制字符替换为空格。</summary>
    public static string BuildSnippet(ReadOnlySpan<byte> data, BufferMatch match, int contextBytes, out List<MatchSpan> relativeSpans)
    {
        var start = Math.Max(0, match.Offset - contextBytes);
        var end = Math.Min(data.Length, match.Offset + match.Length + contextBytes);
        relativeSpans = [];
        foreach (var span in match.Spans)
        {
            var offset = span.Offset - start;
            if (offset >= 0 && offset + span.Length <= end - start)
            {
                relativeSpans.Add(new MatchSpan(offset, span.Length));
            }
        }

        return DecodeDisplay(data[start..end]);
    }

    /// <summary>把负载字节解码为索引文本（UTF-8，非法字节替换为 U+FFFD）。</summary>
    public static string DecodeIndexText(ReadOnlySpan<byte> data) =>
        data.IsEmpty ? string.Empty : Encoding.UTF8.GetString(data);

    private static string? FieldValueText(object? value) => value switch
    {
        null => null,
        string text => text,
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString(),
    };

    private static bool EqualsName(string left, string right) => string.Equals(left, right.Trim(), StringComparison.OrdinalIgnoreCase);

    private static bool FindBytes(ReadOnlySpan<byte> data, ReadOnlySpan<byte> pattern, bool ignoreCase, bool wholeWord, out BufferMatch match)
    {
        match = default;
        if (pattern.IsEmpty || data.Length < pattern.Length)
        {
            return false;
        }

        List<MatchSpan>? spans = null;
        var first = -1;
        var limit = data.Length - pattern.Length;
        for (var i = 0; i <= limit; i++)
        {
            if (!BytesEqual(data, i, pattern, ignoreCase))
            {
                continue;
            }

            if (wholeWord && !IsWordBoundary(data, i, pattern.Length))
            {
                continue;
            }

            if (first < 0)
            {
                first = i;
            }

            spans ??= [];
            spans.Add(new MatchSpan(i, pattern.Length));
            if (spans.Count >= MaxSpans)
            {
                break;
            }

            i += pattern.Length - 1;
        }

        if (first < 0)
        {
            return false;
        }

        match = new BufferMatch(first, pattern.Length, spans!);
        return true;
    }

    private static bool FindRegex(ReadOnlySpan<byte> data, Regex regex, out BufferMatch match)
    {
        match = default;
        if (data.IsEmpty)
        {
            return false;
        }

        var text = Encoding.UTF8.GetString(data);
        List<MatchSpan>? spans = null;
        var first = -1;
        try
        {
            foreach (Match found in regex.Matches(text))
            {
                if (found.Length == 0)
                {
                    continue;
                }

                var byteOffset = Encoding.UTF8.GetByteCount(text.AsSpan(0, found.Index));
                var byteLength = Encoding.UTF8.GetByteCount(text.AsSpan(found.Index, found.Length));
                if (first < 0)
                {
                    first = byteOffset;
                }

                spans ??= [];
                spans.Add(new MatchSpan(byteOffset, byteLength));
                if (spans.Count >= MaxSpans)
                {
                    break;
                }
            }
        }
        catch (RegexMatchTimeoutException)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Timeout, "search.regex_timeout", "正则匹配超时（单包上限 250ms），请简化表达式。"));
        }

        if (first < 0)
        {
            return false;
        }

        var firstSpan = spans![0];
        match = new BufferMatch(first, firstSpan.Length, spans);
        return true;
    }

    private static bool BytesEqual(ReadOnlySpan<byte> data, int offset, ReadOnlySpan<byte> pattern, bool ignoreCase)
    {
        for (var j = 0; j < pattern.Length; j++)
        {
            var left = data[offset + j];
            var right = pattern[j];
            if (ignoreCase)
            {
                left = LowerAscii(left);
                right = LowerAscii(right);
            }

            if (left != right)
            {
                return false;
            }
        }

        return true;
    }

    private static byte LowerAscii(byte value) => value is >= (byte)'A' and <= (byte)'Z' ? (byte)(value + 32) : value;

    private static bool IsWordBoundary(ReadOnlySpan<byte> data, int offset, int length)
    {
        var beforeOk = offset == 0 || !IsWordByte(data[offset - 1]);
        var after = offset + length;
        var afterOk = after >= data.Length || !IsWordByte(data[after]);
        return beforeOk && afterOk;
    }

    private static bool IsWordByte(byte value) =>
        value is (>= (byte)'a' and <= (byte)'z')
            or (>= (byte)'A' and <= (byte)'Z')
            or (>= (byte)'0' and <= (byte)'9')
            or (byte)'_';

    private static string DecodeDisplay(ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty)
        {
            return string.Empty;
        }

        string text;
        try
        {
            text = StrictUtf8.GetString(data);
        }
        catch (DecoderFallbackException)
        {
            text = Encoding.Latin1.GetString(data);
        }

        var chars = text.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            if (char.IsControl(chars[i]))
            {
                chars[i] = ' ';
            }
        }

        return new string(chars);
    }
}
