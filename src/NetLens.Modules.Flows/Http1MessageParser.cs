namespace NetLens.Modules.Flows;

using System.Globalization;
using System.Text;
using NetLens.Kernel.Models;

/// <summary>
/// HTTP/1.x 报文解析器：对缓冲区起始处的一条消息做完整解析（无状态，可复用）。
/// 支持请求行/状态行、Content-Length、chunked 与响应 close-delimited 体；数据不足返回 <see cref="Http1ParseStatus.Incomplete"/>。
/// </summary>
public sealed class Http1MessageParser
{
    private readonly int _maxHeaderBytes;
    private readonly int _maxBodyBytes;
    private readonly int _maxChunkLineBytes;

    /// <summary>构造解析器。</summary>
    public Http1MessageParser(int maxHeaderBytes = 64 * 1024, int maxBodyBytes = 64 * 1024 * 1024, int maxChunkLineBytes = 8 * 1024)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxHeaderBytes, 64);
        ArgumentOutOfRangeException.ThrowIfNegative(maxBodyBytes);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxChunkLineBytes, 16);
        _maxHeaderBytes = maxHeaderBytes;
        _maxBodyBytes = maxBodyBytes;
        _maxChunkLineBytes = maxChunkLineBytes;
    }

    /// <summary>
    /// 解析缓冲区起始处的一条 HTTP/1.x 消息。
    /// <paramref name="endOfStream"/> 为 true 时按流结束收尾 close-delimited 响应体与截断的定长体。
    /// <paramref name="suppressBody"/> 为 true 时忽略消息体（如对 HEAD 请求的响应）。
    /// </summary>
    public Http1ParseResult Parse(ReadOnlyMemory<byte> buffer, bool endOfStream = false, bool suppressBody = false)
    {
        var span = buffer.Span;
        if (span.IsEmpty)
        {
            return Http1ParseResult.NeedMore;
        }

        if (!TryFindHeaderEnd(span, out var headerEnd, out var separatorLength))
        {
            return span.Length > _maxHeaderBytes
                ? Http1ParseResult.Fail($"HTTP 头部超过上限 {_maxHeaderBytes} 字节。")
                : Http1ParseResult.NeedMore;
        }

        if (headerEnd > _maxHeaderBytes)
        {
            return Http1ParseResult.Fail($"HTTP 头部超过上限 {_maxHeaderBytes} 字节。");
        }

        var head = Encoding.Latin1.GetString(span[..headerEnd]);
        var lines = head.Split('\n');
        if (!TryParseStartLine(lines[0].TrimEnd('\r'), out var kind, out var start))
        {
            return Http1ParseResult.Fail("HTTP 起始行格式非法。");
        }

        if (!TryParseHeaders(lines, out var headers))
        {
            return Http1ParseResult.Fail("HTTP 头部行格式非法。");
        }

        return BuildMessage(span, headerEnd + separatorLength, kind, start, headers, endOfStream, suppressBody);
    }

    private Http1ParseResult BuildMessage(ReadOnlySpan<byte> span, int bodyStart, Http1MessageKind kind, StartLine start, HttpHeaders headers, bool endOfStream, bool suppressBody)
    {
        var chunked = HasChunked(headers);
        long? contentLength = null;
        foreach (var value in headers.GetAll("Content-Length"))
        {
            if (!long.TryParse(value.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var parsed))
            {
                return Http1ParseResult.Fail("Content-Length 非法。");
            }

            contentLength = parsed;
        }

        var statusHasNoBody = kind == Http1MessageKind.Response
            && (start.StatusCode is >= 100 and < 200 || start.StatusCode is 204 or 304);
        var requestHasNoBody = kind == Http1MessageKind.Request && !chunked && contentLength is null;
        if (suppressBody || statusHasNoBody || requestHasNoBody)
        {
            return Complete(kind, start, headers, [], bodyStart, complete: true, truncated: false);
        }

        if (chunked)
        {
            return ReadChunked(span, bodyStart, kind, start, headers);
        }

        if (contentLength is { } length)
        {
            return ReadFixedLength(span, bodyStart, length, kind, start, headers, endOfStream);
        }

        // 响应既无 Transfer-Encoding 也无 Content-Length：以连接关闭定界，等待流结束。
        if (!endOfStream)
        {
            return Http1ParseResult.NeedMore;
        }

        var available = span.Length - bodyStart;
        var take = Math.Min(available, _maxBodyBytes);
        return Complete(kind, start, headers, span.Slice(bodyStart, take).ToArray(), span.Length, complete: true, truncated: available > _maxBodyBytes);
    }

    private Http1ParseResult ReadFixedLength(ReadOnlySpan<byte> span, int bodyStart, long length, Http1MessageKind kind, StartLine start, HttpHeaders headers, bool endOfStream)
    {
        var available = span.Length - bodyStart;
        if (available < length)
        {
            if (!endOfStream)
            {
                return Http1ParseResult.NeedMore;
            }

            var partial = Math.Min(available, _maxBodyBytes);
            return Complete(kind, start, headers, span.Slice(bodyStart, partial).ToArray(), span.Length, complete: false, truncated: true);
        }

        var size = (int)Math.Min(length, _maxBodyBytes);
        return Complete(kind, start, headers, span.Slice(bodyStart, size).ToArray(), bodyStart + (int)length, complete: true, truncated: length > _maxBodyBytes);
    }

    private Http1ParseResult ReadChunked(ReadOnlySpan<byte> span, int bodyStart, Http1MessageKind kind, StartLine start, HttpHeaders headers)
    {
        var offset = bodyStart;
        var body = new List<byte>();
        var truncated = false;
        while (true)
        {
            var lineEnd = IndexOfCrlf(span, offset);
            if (lineEnd < 0)
            {
                return span.Length - offset > _maxChunkLineBytes
                    ? Http1ParseResult.Fail("chunk 长度行超过上限。")
                    : Http1ParseResult.NeedMore;
            }

            if (lineEnd - offset > _maxChunkLineBytes)
            {
                return Http1ParseResult.Fail("chunk 长度行超过上限。");
            }

            var line = Encoding.ASCII.GetString(span[offset..lineEnd]);
            var semicolon = line.IndexOf(';');
            var sizeText = (semicolon >= 0 ? line[..semicolon] : line).Trim();
            if (!int.TryParse(sizeText, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var size) || size < 0)
            {
                return Http1ParseResult.Fail("chunk 长度非法。");
            }

            offset = lineEnd + 2;
            if (size == 0)
            {
                while (true)
                {
                    var trailerEnd = IndexOfCrlf(span, offset);
                    if (trailerEnd < 0)
                    {
                        return Http1ParseResult.NeedMore;
                    }

                    if (trailerEnd == offset)
                    {
                        offset += 2;
                        break;
                    }

                    offset = trailerEnd + 2;
                }

                return Complete(kind, start, headers, [.. body], offset, complete: true, truncated: truncated);
            }

            if (span.Length - offset < size + 2)
            {
                return Http1ParseResult.NeedMore;
            }

            if (span[offset + size] != (byte)'\r' || span[offset + size + 1] != (byte)'\n')
            {
                return Http1ParseResult.Fail("chunk 数据后缺少 CRLF。");
            }

            var room = _maxBodyBytes - body.Count;
            if (room <= 0)
            {
                truncated = true;
            }
            else if (size > room)
            {
                body.AddRange(span.Slice(offset, room));
                truncated = true;
            }
            else
            {
                body.AddRange(span.Slice(offset, size));
            }

            offset += size + 2;
        }
    }

    private static Http1ParseResult Complete(Http1MessageKind kind, StartLine start, HttpHeaders headers, byte[] body, int consumed, bool complete, bool truncated)
    {
        var message = new Http1Message(kind, start.Method, start.Target, start.Version, start.StatusCode, start.ReasonPhrase, headers, body, complete, truncated, consumed);
        return new Http1ParseResult(Http1ParseStatus.Complete, message, null);
    }

    private static bool HasChunked(HttpHeaders headers)
    {
        foreach (var value in headers.GetAll("Transfer-Encoding"))
        {
            if (value.Contains("chunked", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryFindHeaderEnd(ReadOnlySpan<byte> span, out int headerEnd, out int separatorLength)
    {
        for (var i = 0; i < span.Length; i++)
        {
            if (span[i] != (byte)'\n')
            {
                continue;
            }

            if (i + 2 < span.Length && span[i + 1] == (byte)'\r' && span[i + 2] == (byte)'\n')
            {
                headerEnd = i;
                separatorLength = 3;
                return true;
            }

            if (i + 1 < span.Length && span[i + 1] == (byte)'\n')
            {
                headerEnd = i;
                separatorLength = 2;
                return true;
            }
        }

        headerEnd = -1;
        separatorLength = 0;
        return false;
    }

    private static bool TryParseStartLine(string line, out Http1MessageKind kind, out StartLine start)
    {
        kind = Http1MessageKind.Request;
        start = default;
        if (line.Length == 0)
        {
            return false;
        }

        if (line.StartsWith("HTTP/", StringComparison.Ordinal))
        {
            var first = line.IndexOf(' ');
            if (first < 0)
            {
                return false;
            }

            var version = line[..first];
            var rest = line[(first + 1)..].TrimStart();
            var second = rest.IndexOf(' ');
            var codeText = second < 0 ? rest : rest[..second];
            if (!int.TryParse(codeText, NumberStyles.None, CultureInfo.InvariantCulture, out var code) || code is < 100 or > 999)
            {
                return false;
            }

            var reason = second < 0 ? string.Empty : rest[(second + 1)..];
            kind = Http1MessageKind.Response;
            start = new StartLine(string.Empty, string.Empty, version, code, reason);
            return true;
        }

        var methodEnd = line.IndexOf(' ');
        var versionStart = line.LastIndexOf(' ');
        if (methodEnd <= 0 || versionStart <= methodEnd)
        {
            return false;
        }

        var versionText = line[(versionStart + 1)..];
        if (!versionText.StartsWith("HTTP/", StringComparison.Ordinal))
        {
            return false;
        }

        start = new StartLine(line[..methodEnd], line[(methodEnd + 1)..versionStart], versionText, 0, string.Empty);
        return true;
    }

    private static bool TryParseHeaders(string[] lines, out HttpHeaders headers)
    {
        headers = new HttpHeaders();
        for (var i = 1; i < lines.Length; i++)
        {
            var line = lines[i].TrimEnd('\r');
            if (line.Length == 0)
            {
                continue;
            }

            var colon = line.IndexOf(':');
            if (colon <= 0)
            {
                return false;
            }

            headers.Add(line[..colon].Trim(), line[(colon + 1)..].Trim());
        }

        return true;
    }

    private static int IndexOfCrlf(ReadOnlySpan<byte> span, int start)
    {
        for (var i = start; i + 1 < span.Length; i++)
        {
            if (span[i] == (byte)'\r' && span[i + 1] == (byte)'\n')
            {
                return i;
            }
        }

        return -1;
    }

    private readonly record struct StartLine(string Method, string Target, string Version, int StatusCode, string ReasonPhrase);
}
