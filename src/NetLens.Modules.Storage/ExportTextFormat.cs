namespace NetLens.Modules.Storage;

using System.Text;
using NetLens.Kernel.Models;

/// <summary>
/// 文本导出（HAR / curl / Markdown）共用的规则：正文文本判定、字符集解析、截断预览、
/// 敏感头识别与 Markdown 表格/代码围栏转义。只依赖 Kernel 模型，不接触流与路径。
/// </summary>
internal static class ExportTextFormat
{
    private static readonly string[] SensitiveHeaderNames = ["authorization", "proxy-authorization", "cookie", "set-cookie", "x-api-key"];

    /// <summary>是否为需脱敏输出的敏感头（大小写不敏感）。</summary>
    /// <param name="name">头名称。</param>
    internal static bool IsSensitiveHeader(string name) =>
        Array.Exists(SensitiveHeaderNames, item => string.Equals(item, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>按 Content-Type 与字节有效性判断正文是否可按文本展示。</summary>
    /// <param name="contentType">媒体类型（可为 <c>null</c>）。</param>
    /// <param name="bytes">正文切片。</param>
    internal static bool IsTextual(string? contentType, ReadOnlySpan<byte> bytes)
    {
        if (contentType is { Length: > 0 })
        {
            var type = contentType.ToLowerInvariant();
            if (type.StartsWith("text/", StringComparison.Ordinal) ||
                type.Contains("json", StringComparison.Ordinal) ||
                type.Contains("xml", StringComparison.Ordinal) ||
                type.Contains("javascript", StringComparison.Ordinal) ||
                type.Contains("x-www-form-urlencoded", StringComparison.Ordinal) ||
                type.Contains("graphql", StringComparison.Ordinal))
            {
                return true;
            }

            if (type.StartsWith("image/", StringComparison.Ordinal) ||
                type.StartsWith("audio/", StringComparison.Ordinal) ||
                type.StartsWith("video/", StringComparison.Ordinal) ||
                type.StartsWith("font/", StringComparison.Ordinal) ||
                type.Equals("application/octet-stream", StringComparison.Ordinal) ||
                type.Equals("application/pdf", StringComparison.Ordinal) ||
                type.Equals("application/zip", StringComparison.Ordinal))
            {
                return false;
            }
        }

        return System.Text.Unicode.Utf8.IsValid(bytes);
    }

    /// <summary>按 charset 解析文本编码（未知或缺失回退 UTF-8）。</summary>
    /// <param name="charset">charset 参数。</param>
    internal static Encoding ResolveEncoding(string? charset)
    {
        if (string.IsNullOrWhiteSpace(charset))
        {
            return Encoding.UTF8;
        }

        return charset.Trim().ToLowerInvariant() switch
        {
            "utf-8" or "utf8" => Encoding.UTF8,
            "us-ascii" or "ascii" => Encoding.ASCII,
            "iso-8859-1" or "latin1" or "latin-1" => Encoding.Latin1,
            "utf-16" or "utf-16le" => Encoding.Unicode,
            "utf-16be" => Encoding.BigEndianUnicode,
            _ => Encoding.UTF8,
        };
    }

    /// <summary>计算事务耗时（毫秒）：优先 <see cref="ExchangeTiming.Total"/>，否则累加已观测阶段；全缺失返回 <c>null</c>。</summary>
    /// <param name="timing">事务时序。</param>
    internal static double? ElapsedMilliseconds(ExchangeTiming timing)
    {
        if (timing.Total is { } total)
        {
            return Math.Max(0, total.TotalMilliseconds);
        }

        if (timing.RequestSent is null && timing.TimeToFirstByte is null && timing.ContentDownload is null)
        {
            return null;
        }

        var sum = Math.Max(0, timing.RequestSent?.TotalMilliseconds ?? 0)
            + Math.Max(0, timing.TimeToFirstByte?.TotalMilliseconds ?? 0)
            + Math.Max(0, timing.ContentDownload?.TotalMilliseconds ?? 0);
        return sum;
    }

    /// <summary>解码正文并按字节上限截断预览；截断落在多字节字符中间时回退到完整字符边界。</summary>
    /// <param name="body">消息体。</param>
    /// <param name="maxBytes">最大字节数。</param>
    internal static (string Text, bool Truncated, int TotalBytes) DecodePreview(BodyPayload body, int maxBytes)
    {
        var decoded = body.Decode();
        var total = decoded.Length;
        var limit = Math.Clamp(maxBytes, 0, decoded.Length);
        var encoding = ResolveEncoding(body.Charset);
        if (limit == total)
        {
            return (encoding.GetString(decoded.Span), false, total);
        }

        var bytes = decoded.Span[..limit];
        var strict = encoding.CodePage == Encoding.UTF8.CodePage
            ? new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true)
            : encoding;
        while (bytes.Length > 0)
        {
            try
            {
                return (strict.GetString(bytes), true, total);
            }
            catch (DecoderFallbackException)
            {
                bytes = bytes[..^1];
            }
        }

        return (string.Empty, true, total);
    }

    /// <summary>Markdown 表格单元格转义：竖线转义为 <c>\|</c>，换行折成空格。</summary>
    /// <param name="text">原始文本。</param>
    internal static string EscapeTableCell(string text) =>
        text.Replace("\r\n", " ", StringComparison.Ordinal)
            .Replace('\r', ' ')
            .Replace('\n', ' ')
            .Replace("|", "\\|", StringComparison.Ordinal);

    /// <summary>为围栏代码块选择安全围栏：至少 3 个反引号，且长于正文内最长连续反引号。</summary>
    /// <param name="content">代码块内容。</param>
    internal static string FenceFor(string content)
    {
        var longest = 0;
        var current = 0;
        foreach (var ch in content)
        {
            if (ch == '`')
            {
                current++;
                if (current > longest)
                {
                    longest = current;
                }
            }
            else
            {
                current = 0;
            }
        }

        return new string('`', Math.Max(3, longest + 1));
    }

    /// <summary>按 Content-Type 推断围栏代码块语言标签（未知回退 <c>text</c>）。</summary>
    /// <param name="contentType">媒体类型（可为 <c>null</c>）。</param>
    internal static string LanguageHint(string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType))
        {
            return "text";
        }

        var type = contentType.ToLowerInvariant();
        if (type.Contains("json", StringComparison.Ordinal))
        {
            return "json";
        }

        if (type.Contains("html", StringComparison.Ordinal))
        {
            return "html";
        }

        if (type.Contains("xml", StringComparison.Ordinal))
        {
            return "xml";
        }

        if (type.Contains("javascript", StringComparison.Ordinal))
        {
            return "javascript";
        }

        if (type.Contains("css", StringComparison.Ordinal))
        {
            return "css";
        }

        return "text";
    }
}
