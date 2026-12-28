namespace NetLens.Services.Replay;

using System.Globalization;
using System.Text;
using NetLens.Kernel.Models;

/// <summary>
/// 明文 HTTP/1.x 响应读取（F255）：读到响应头结束后按 <c>Content-Length</c> 或连接关闭读正文，
/// 正文按上限截断；只做展示，不做解压。分块传输按块边界解码后展示（块扩展与尾部忽略）。
/// </summary>
internal static class HttpResponseCapture
{
    private const int MaxHeadBytes = 16 * 1024;
    private const int MaxBodyBytes = 64 * 1024;
    private const int PreviewChars = 2000;
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(5);

    /// <summary>读取响应；对端未回包或状态行无法解析时返回 <c>null</c>（不抛异常）。</summary>
    /// <param name="stream">已连上对端的流。</param>
    /// <param name="ct">取消令牌。</param>
    public static async Task<ReplayHttpResponse?> TryReadAsync(Stream stream, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(ReadTimeout);
        var token = timeout.Token;
        var head = new MemoryStream();
        var chunk = new byte[4096];
        try
        {
            while (!EndsWithHeadTerminator(head))
            {
                var read = await stream.ReadAsync(chunk, token).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                head.Write(chunk, 0, read);
                if (head.Length > MaxHeadBytes)
                {
                    return null;
                }
            }

            var headBytes = head.GetBuffer().AsSpan(0, (int)head.Length);
            if (!TryParseHead(headBytes, out var response, out var headLength))
            {
                return null;
            }

            var body = new MemoryStream();
            body.Write(headBytes[headLength..]);
            var declared = ParseContentLength(response.Headers);
            var truncated = false;
            while (true)
            {
                if (declared is { } length && body.Length >= length)
                {
                    break;
                }

                var remaining = Math.Min(MaxBodyBytes - (int)body.Length, chunk.Length);
                if (remaining <= 0)
                {
                    truncated = true;
                    break;
                }

                var read = await stream.ReadAsync(chunk.AsMemory(0, remaining), token).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                body.Write(chunk, 0, read);
            }

            if (declared is { } total && body.Length < total)
            {
                truncated = true;
            }

            var bytes = body.ToArray();
            if (IsChunked(response.Headers))
            {
                bytes = DecodeChunked(bytes);
            }

            return response with { BodyBytes = bytes.Length, BodyPreview = BuildPreview(bytes, response.Headers.Get("Content-Type")), Truncated = truncated };
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // 读超时：已读到的部分若无响应头就按未回包处理。
            return null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    private static bool EndsWithHeadTerminator(MemoryStream head)
    {
        var span = head.GetBuffer().AsSpan(0, (int)head.Length);
        return span.Length >= 4 && span[^4] == '\r' && span[^3] == '\n' && span[^2] == '\r' && span[^1] == '\n';
    }

    private static bool TryParseHead(ReadOnlySpan<byte> raw, out ReplayHttpResponse response, out int headLength)
    {
        response = null!;
        headLength = 0;
        var text = Encoding.Latin1.GetString(raw);
        var separator = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
        if (separator < 0)
        {
            return false;
        }

        headLength = separator + 4;

        var lines = text[..separator].Split("\r\n");
        var parts = lines[0].Split(' ', 3);
        if (parts.Length < 2 || !parts[0].StartsWith("HTTP/", StringComparison.OrdinalIgnoreCase)
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var status))
        {
            return false;
        }

        var headers = new HttpHeaders();
        for (var index = 1; index < lines.Length; index++)
        {
            var colon = lines[index].IndexOf(':', StringComparison.Ordinal);
            if (colon <= 0)
            {
                continue;
            }

            headers.Set(lines[index][..colon].Trim(), lines[index][(colon + 1)..].Trim());
        }

        response = new ReplayHttpResponse(status, parts.Length > 2 ? parts[2].Trim() : null, headers, 0, null, false);
        return true;
    }

    private static int? ParseContentLength(HttpHeaders headers) =>
        int.TryParse(headers.Get("Content-Length"), NumberStyles.None, CultureInfo.InvariantCulture, out var length) && length >= 0
            ? length
            : null;

    private static bool IsChunked(HttpHeaders headers) =>
        headers.Get("Transfer-Encoding")?.Contains("chunked", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>按 HTTP/1.1 分块传输解码；遇到非法块格式原样返回，不丢数据。</summary>
    private static byte[] DecodeChunked(byte[] raw)
    {
        var output = new List<byte>(raw.Length);
        var index = 0;
        while (index < raw.Length)
        {
            var lineEnd = Array.IndexOf(raw, (byte)'\n', index);
            if (lineEnd < 0)
            {
                return raw;
            }

            var line = Encoding.Latin1.GetString(raw, index, lineEnd - index).TrimEnd('\r');
            var semicolon = line.IndexOf(';', StringComparison.Ordinal);
            var sizeText = (semicolon >= 0 ? line[..semicolon] : line).Trim();
            if (!int.TryParse(sizeText, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var size) || size < 0)
            {
                return raw;
            }

            index = lineEnd + 1;
            if (size == 0)
            {
                // 末块；其后的 trailer 不展示。
                break;
            }

            if (index + size > raw.Length)
            {
                return raw;
            }

            output.AddRange(raw.AsSpan(index, size).ToArray());
            index += size;
            if (index < raw.Length && raw[index] == (byte)'\r')
            {
                index++;
            }

            if (index < raw.Length && raw[index] == (byte)'\n')
            {
                index++;
            }
        }

        return [.. output];
    }

    private static string? BuildPreview(byte[] body, string? contentType)
    {
        if (body.Length == 0)
        {
            return null;
        }

        var isText = contentType is null || contentType.StartsWith("text/", StringComparison.OrdinalIgnoreCase)
            || contentType.Contains("json", StringComparison.OrdinalIgnoreCase)
            || contentType.Contains("xml", StringComparison.OrdinalIgnoreCase)
            || contentType.Contains("form-urlencoded", StringComparison.OrdinalIgnoreCase);
        if (isText)
        {
            var text = Encoding.UTF8.GetString(body);
            if (!text.Contains('\uFFFD', StringComparison.Ordinal))
            {
                return text.Length <= PreviewChars ? text : text[..PreviewChars] + "…";
            }
        }

        var shown = Math.Min(body.Length, PreviewChars / 3);
        var builder = new StringBuilder(shown * 3);
        for (var index = 0; index < shown; index++)
        {
            if (index > 0)
            {
                builder.Append(' ');
            }

            builder.Append(body[index].ToString("X2", CultureInfo.InvariantCulture));
        }

        return shown < body.Length ? builder.Append(" …").ToString() : builder.ToString();
    }
}
