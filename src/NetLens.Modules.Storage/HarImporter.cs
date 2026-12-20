namespace NetLens.Modules.Storage;

using System.Globalization;
using System.Text;
using System.Text.Json;

/// <summary>HAR 1.2 导入器（M08）：把 <c>.har</c> JSON 解析为中间条目（不构造帧、不接触文件路径与 UI）。</summary>
/// <remarks>
/// 仅依赖 Kernel 与 BCL；对常见导出器（Chrome DevTools / NetLens HarExporter）生成的字段宽容读取：
/// 头部/查询串/正文缺失时取空值，二进制正文按 <c>encoding=base64</c> 解码，无法解析的条目跳过并记入警告。
/// </remarks>
public sealed class HarImporter
{
    /// <summary>HAR 1.2 版本号。</summary>
    public const string HarVersion = "1.2";

    /// <summary>解析 HAR 输入流；不是 HAR 或结构非法时抛出 <see cref="InvalidDataException"/>。</summary>
    /// <param name="input">HAR JSON 输入流（UTF-8）。</param>
    /// <param name="ct">取消令牌。</param>
    /// <returns>解析结果：可回放条目 + 跳过原因（警告）。</returns>
    public static async ValueTask<HarImportResult> ImportAsync(Stream input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        using var document = await JsonDocument.ParseAsync(
            input,
            new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip },
            ct).ConfigureAwait(false);

        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("log", out var log) || log.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("不是有效的 HAR 文件：缺少 log 对象。");
        }

        if (!log.TryGetProperty("entries", out var entriesElement) || entriesElement.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException("不是有效的 HAR 文件：缺少 log.entries 数组。");
        }

        var entries = new List<HarImportEntry>();
        var warnings = new List<string>();
        var index = 0;
        foreach (var element in entriesElement.EnumerateArray())
        {
            ct.ThrowIfCancellationRequested();
            index++;
            var entry = TryReadEntry(element, index, warnings);
            if (entry is not null)
            {
                entries.Add(entry);
            }
        }

        return new HarImportResult(entries, warnings);
    }

    private static HarImportEntry? TryReadEntry(JsonElement element, int index, List<string> warnings)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            warnings.Add($"第 {index} 条不是对象，已跳过。");
            return null;
        }

        if (!element.TryGetProperty("request", out var request) || request.ValueKind != JsonValueKind.Object)
        {
            warnings.Add($"第 {index} 条缺少 request，已跳过。");
            return null;
        }

        var method = ReadString(request, "method");
        var urlText = ReadString(request, "url");
        if (string.IsNullOrWhiteSpace(method) || string.IsNullOrWhiteSpace(urlText) ||
            !Uri.TryCreate(urlText, UriKind.Absolute, out var url) ||
            (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps))
        {
            warnings.Add($"第 {index} 条请求方法或 URL 非法（仅支持 http/https），已跳过。");
            return null;
        }

        if (!TryReadStartedAt(element, out var startedAt))
        {
            warnings.Add($"第 {index} 条 startedDateTime 非法，已跳过。");
            return null;
        }

        var waitMs = ReadDouble(element, "timings", "wait");
        var requestBody = ReadRequestBody(request);
        var requestHeaders = ReadHeaders(request);
        if (requestBody.Length > 0 && !HasHeader(requestHeaders, "Content-Type"))
        {
            var mime = ReadString(request, "postData", "mimeType");
            if (!string.IsNullOrWhiteSpace(mime))
            {
                requestHeaders = [.. requestHeaders, new KeyValuePair<string, string>("Content-Type", mime)];
            }
        }

        var hasResponse = element.TryGetProperty("response", out var response) && response.ValueKind == JsonValueKind.Object;
        var status = hasResponse ? (int)ReadDouble(response, "status") : 0;
        if (status <= 0)
        {
            hasResponse = false;
        }

        return new HarImportEntry(
            StartedAt: startedAt,
            Wait: TimeSpan.FromMilliseconds(waitMs > 0 ? waitMs : 0),
            Method: method.Trim().ToUpperInvariant(),
            Url: url,
            RequestHttpVersion: NormalizeVersion(ReadString(request, "httpVersion")),
            RequestHeaders: requestHeaders,
            RequestBody: requestBody,
            HasResponse: hasResponse,
            StatusCode: hasResponse ? status : 0,
            StatusText: hasResponse ? ReadString(response, "statusText") : string.Empty,
            ResponseHttpVersion: hasResponse ? NormalizeVersion(ReadString(response, "httpVersion")) : "HTTP/1.1",
            ResponseHeaders: hasResponse ? ReadHeaders(response) : [],
            ResponseBody: hasResponse ? ReadResponseBody(response) : [],
            ServerIpAddress: ReadOptionalString(element, "serverIPAddress"),
            Connection: ReadConnection(element));
    }

    private static bool TryReadStartedAt(JsonElement element, out DateTimeOffset startedAt)
    {
        startedAt = default;
        var text = ReadString(element, "startedDateTime");
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        return DateTimeOffset.TryParse(
            text,
            CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind | DateTimeStyles.AssumeUniversal,
            out startedAt);
    }

    private static List<KeyValuePair<string, string>> ReadHeaders(JsonElement message)
    {
        var headers = new List<KeyValuePair<string, string>>();
        if (!message.TryGetProperty("headers", out var array) || array.ValueKind != JsonValueKind.Array)
        {
            return headers;
        }

        foreach (var item in array.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var name = ReadString(item, "name").Trim();
            if (name.Length == 0 || name.StartsWith(':'))
            {
                // HTTP/2 伪头（:authority/:method 等）不是合法 HTTP/1.1 头，重建报文时丢弃。
                continue;
            }

            headers.Add(new KeyValuePair<string, string>(name, ReadString(item, "value").Trim()));
        }

        return headers;
    }

    private static byte[] ReadRequestBody(JsonElement request)
    {
        if (!request.TryGetProperty("postData", out var postData) || postData.ValueKind != JsonValueKind.Object)
        {
            return [];
        }

        var bytes = ReadBodyText(postData);
        if (bytes.Length == 0 && postData.TryGetProperty("params", out var parameters) && parameters.ValueKind == JsonValueKind.Array)
        {
            // 部分导出器只写 params 不写 text：按 application/x-www-form-urlencoded 重新拼装。
            var builder = new StringBuilder();
            foreach (var parameter in parameters.EnumerateArray())
            {
                if (parameter.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                if (builder.Length > 0)
                {
                    builder.Append('&');
                }

                builder.Append(Uri.EscapeDataString(ReadString(parameter, "name")))
                    .Append('=')
                    .Append(Uri.EscapeDataString(ReadString(parameter, "value")));
            }

            return builder.Length == 0 ? [] : Encoding.UTF8.GetBytes(builder.ToString());
        }

        return bytes;
    }

    private static byte[] ReadResponseBody(JsonElement response)
    {
        if (!response.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Object)
        {
            return [];
        }

        return ReadBodyText(content);
    }

    private static byte[] ReadBodyText(JsonElement container)
    {
        var text = ReadString(container, "text");
        if (text.Length == 0)
        {
            return [];
        }

        if (string.Equals(ReadString(container, "encoding"), "base64", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                return Convert.FromBase64String(text);
            }
            catch (FormatException)
            {
                // 声明 base64 但内容非法：按 UTF-8 原文保留而不是丢弃整条事务。
                return Encoding.UTF8.GetBytes(text);
            }
        }

        return Encoding.UTF8.GetBytes(text);
    }

    private static bool HasHeader(IReadOnlyList<KeyValuePair<string, string>> headers, string name)
    {
        foreach (var header in headers)
        {
            if (string.Equals(header.Key, name, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string NormalizeVersion(string? version)
    {
        if (string.IsNullOrWhiteSpace(version))
        {
            return "HTTP/1.1";
        }

        var trimmed = version.Trim();
        if (trimmed.StartsWith("HTTP/", StringComparison.OrdinalIgnoreCase))
        {
            return trimmed.ToUpperInvariant().Replace("HTTP/2.0", "HTTP/1.1", StringComparison.Ordinal).Replace("HTTP/2", "HTTP/1.1", StringComparison.Ordinal);
        }

        return "HTTP/1.1";
    }

    private static string ReadString(JsonElement element, params string[] path)
    {
        var current = element;
        foreach (var segment in path)
        {
            if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(segment, out current))
            {
                return string.Empty;
            }
        }

        return current.ValueKind == JsonValueKind.String ? current.GetString() ?? string.Empty : string.Empty;
    }

    private static string? ReadOptionalString(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var text = value.GetString();
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }

    private static string? ReadConnection(JsonElement element)
    {
        if (!element.TryGetProperty("connection", out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.String => string.IsNullOrWhiteSpace(value.GetString()) ? null : value.GetString()!.Trim(),
            JsonValueKind.Number => value.GetRawText(),
            _ => null,
        };
    }

    private static double ReadDouble(JsonElement element, params string[] path)
    {
        var current = element;
        foreach (var segment in path)
        {
            if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(segment, out current))
            {
                return 0;
            }
        }

        return current.ValueKind == JsonValueKind.Number && current.TryGetDouble(out var number) ? number : 0;
    }
}

/// <summary>HAR 导入中间条目（一条请求/响应事务）。</summary>
public sealed record HarImportEntry(
    DateTimeOffset StartedAt,
    TimeSpan Wait,
    string Method,
    Uri Url,
    string RequestHttpVersion,
    IReadOnlyList<KeyValuePair<string, string>> RequestHeaders,
    byte[] RequestBody,
    bool HasResponse,
    int StatusCode,
    string StatusText,
    string ResponseHttpVersion,
    IReadOnlyList<KeyValuePair<string, string>> ResponseHeaders,
    byte[] ResponseBody,
    string? ServerIpAddress = null,
    string? Connection = null);

/// <summary>HAR 导入解析结果（<see cref="Warnings"/> 为被跳过条目的原因说明）。</summary>
public sealed record HarImportResult(IReadOnlyList<HarImportEntry> Entries, IReadOnlyList<string> Warnings);
