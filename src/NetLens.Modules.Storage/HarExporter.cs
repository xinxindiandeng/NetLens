namespace NetLens.Modules.Storage;

using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using NetLens.Kernel.Models;

/// <summary>
/// HAR 1.2 导出器（M08）：把应用层会话序列化为标准 HAR JSON。
/// 只写流、不接触路径与 UI；请求/响应正文按选项截断，文本直接写入，二进制以 base64 写入。
/// </summary>
public sealed class HarExporter
{
    /// <summary>导出器标识。</summary>
    public const string ExporterId = "har";

    /// <summary>导出文件扩展名。</summary>
    public const string Extension = ".har";

    /// <summary>把一组应用层会话写入 HAR 1.2 JSON 流。</summary>
    /// <param name="exchanges">要导出的会话（按给定顺序写入 entries）。</param>
    /// <param name="output">目标输出流。</param>
    /// <param name="options">导出选项；<c>null</c> 使用默认值。</param>
    /// <param name="ct">取消令牌。</param>
    public static async ValueTask ExportAsync(
        IReadOnlyList<Exchange> exchanges,
        Stream output,
        HarExportOptions? options = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(exchanges);
        ArgumentNullException.ThrowIfNull(output);
        var effective = options ?? new HarExportOptions();
        using var writer = new Utf8JsonWriter(output, new JsonWriterOptions { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        writer.WriteStartObject();
        writer.WritePropertyName("log");
        writer.WriteStartObject();
        writer.WriteString("version", "1.2");
        WriteCreator(writer);
        writer.WriteStartArray("entries");
        foreach (var exchange in exchanges)
        {
            ct.ThrowIfCancellationRequested();
            WriteEntry(writer, exchange, effective);
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
        writer.WriteEndObject();
        await writer.FlushAsync(ct).ConfigureAwait(false);
    }

    private static void WriteCreator(Utf8JsonWriter writer)
    {
        writer.WritePropertyName("creator");
        writer.WriteStartObject();
        writer.WriteString("name", "NetLens");
        writer.WriteString("version", "1.0");
        writer.WriteEndObject();
    }

    private static void WriteEntry(Utf8JsonWriter writer, Exchange exchange, HarExportOptions options)
    {
        writer.WriteStartObject();
        writer.WriteString("startedDateTime", exchange.Timing.StartedAt.ToString("O", CultureInfo.InvariantCulture));
        var total = ComputeTotal(exchange.Timing);
        writer.WriteNumber("time", total);
        WriteRequest(writer, exchange.Request, options);
        WriteResponse(writer, exchange.Response, options);
        writer.WritePropertyName("cache");
        writer.WriteStartObject();
        writer.WriteEndObject();
        WriteTimings(writer, exchange.Timing);
        WriteConnection(writer, exchange);
        writer.WriteNumber("_flowId", exchange.FlowId);
        if (!string.IsNullOrEmpty(exchange.Error))
        {
            writer.WriteString("_error", exchange.Error);
        }

        writer.WriteEndObject();
    }

    private static void WriteRequest(Utf8JsonWriter writer, HttpRequestData request, HarExportOptions options)
    {
        writer.WritePropertyName("request");
        writer.WriteStartObject();
        writer.WriteString("method", request.Method);
        writer.WriteString("url", request.Url.AbsoluteUri);
        writer.WriteString("httpVersion", request.HttpVersion);
        WriteCookies(writer, "cookies", ParseCookieHeader(request.Headers.Get("Cookie")));
        WriteHeaders(writer, request.Headers);
        WriteQueryString(writer, request.QueryString);
        writer.WriteNumber("headersSize", -1);
        writer.WriteNumber("bodySize", request.Body.RawLength);
        if (options.IncludeBodies && request.Body.RawLength > 0)
        {
            WritePostData(writer, request.Body, options);
        }

        writer.WriteEndObject();
    }

    private static void WritePostData(Utf8JsonWriter writer, BodyPayload body, HarExportOptions options)
    {
        writer.WritePropertyName("postData");
        writer.WriteStartObject();
        writer.WriteString("mimeType", body.ContentType ?? "application/octet-stream");
        var (text, base64, truncated) = EncodeBody(body, options);
        writer.WriteString("text", text);
        if (base64)
        {
            writer.WriteString("encoding", "base64");
        }

        if (truncated)
        {
            writer.WriteBoolean("_truncated", true);
        }

        writer.WriteEndObject();
    }

    private static void WriteResponse(Utf8JsonWriter writer, HttpResponseData? response, HarExportOptions options)
    {
        writer.WritePropertyName("response");
        writer.WriteStartObject();
        if (response is null)
        {
            WriteEmptyResponse(writer);
            writer.WriteEndObject();
            return;
        }

        writer.WriteNumber("status", response.StatusCode);
        writer.WriteString("statusText", response.ReasonPhrase);
        writer.WriteString("httpVersion", response.HttpVersion);
        WriteCookies(writer, "cookies", ParseSetCookieHeaders(response.Headers));
        WriteHeaders(writer, response.Headers);
        WriteResponseContent(writer, response.Body, options);
        writer.WriteString("redirectURL", response.Headers.Get("Location") ?? string.Empty);
        writer.WriteNumber("headersSize", -1);
        writer.WriteNumber("bodySize", response.Body.RawLength);
        writer.WriteEndObject();
    }

    private static void WriteEmptyResponse(Utf8JsonWriter writer)
    {
        writer.WriteNumber("status", 0);
        writer.WriteString("statusText", string.Empty);
        writer.WriteString("httpVersion", string.Empty);
        writer.WriteStartArray("cookies");
        writer.WriteEndArray();
        writer.WriteStartArray("headers");
        writer.WriteEndArray();
        writer.WritePropertyName("content");
        writer.WriteStartObject();
        writer.WriteNumber("size", 0);
        writer.WriteString("mimeType", string.Empty);
        writer.WriteEndObject();
        writer.WriteString("redirectURL", string.Empty);
        writer.WriteNumber("headersSize", -1);
        writer.WriteNumber("bodySize", -1);
    }

    private static void WriteResponseContent(Utf8JsonWriter writer, BodyPayload body, HarExportOptions options)
    {
        writer.WritePropertyName("content");
        writer.WriteStartObject();
        var decoded = body.Decode();
        writer.WriteNumber("size", decoded.Length);
        writer.WriteString("mimeType", body.ContentType ?? string.Empty);
        if (options.IncludeBodies && decoded.Length > 0)
        {
            var (text, base64, truncated) = EncodeBody(body, options);
            writer.WriteString("text", text);
            if (base64)
            {
                writer.WriteString("encoding", "base64");
            }

            if (truncated)
            {
                writer.WriteBoolean("_truncated", true);
            }
        }

        writer.WriteEndObject();
    }

    private static void WriteHeaders(Utf8JsonWriter writer, HttpHeaders headers)
    {
        writer.WriteStartArray("headers");
        foreach (var header in headers)
        {
            writer.WriteStartObject();
            writer.WriteString("name", header.Key);
            writer.WriteString("value", header.Value);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    private static void WriteQueryString(Utf8JsonWriter writer, string queryString)
    {
        writer.WriteStartArray("queryString");
        var trimmed = queryString.StartsWith('?') ? queryString[1..] : queryString;
        if (!string.IsNullOrEmpty(trimmed))
        {
            foreach (var pair in trimmed.Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var equals = pair.IndexOf('=');
                var name = equals < 0 ? pair : pair[..equals];
                var value = equals < 0 ? string.Empty : pair[(equals + 1)..];
                writer.WriteStartObject();
                writer.WriteString("name", DecodeComponent(name));
                writer.WriteString("value", DecodeComponent(value));
                writer.WriteEndObject();
            }
        }

        writer.WriteEndArray();
    }

    private static void WriteCookies(Utf8JsonWriter writer, string propertyName, IReadOnlyList<KeyValuePair<string, string>> cookies)
    {
        writer.WriteStartArray(propertyName);
        foreach (var cookie in cookies)
        {
            writer.WriteStartObject();
            writer.WriteString("name", cookie.Key);
            writer.WriteString("value", cookie.Value);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    private static void WriteTimings(Utf8JsonWriter writer, ExchangeTiming timing)
    {
        writer.WritePropertyName("timings");
        writer.WriteStartObject();
        WriteOptionalTiming(writer, "dns", timing.Dns);
        WriteOptionalTiming(writer, "connect", timing.Connect);
        WriteOptionalTiming(writer, "ssl", timing.Tls);
        writer.WriteNumber("send", NonNegative(timing.RequestSent?.TotalMilliseconds ?? 0));
        writer.WriteNumber("wait", NonNegative(timing.TimeToFirstByte?.TotalMilliseconds ?? 0));
        writer.WriteNumber("receive", NonNegative(timing.ContentDownload?.TotalMilliseconds ?? 0));
        writer.WriteEndObject();
    }

    private static void WriteOptionalTiming(Utf8JsonWriter writer, string name, TimeSpan? value)
    {
        if (value is { } span)
        {
            writer.WriteNumber(name, NonNegative(span.TotalMilliseconds));
        }
        else
        {
            writer.WriteNumber(name, -1);
        }
    }

    private static void WriteConnection(Utf8JsonWriter writer, Exchange exchange)
    {
        if (exchange.Connection is not { } connection)
        {
            return;
        }

        writer.WriteString("serverIPAddress", connection.Server.Address.ToString());
        writer.WriteString("connection", connection.Server.Port.ToString(CultureInfo.InvariantCulture));
    }

    private static double ComputeTotal(ExchangeTiming timing)
    {
        if (timing.Total is { } total)
        {
            return NonNegative(total.TotalMilliseconds);
        }

        var sum = NonNegative(timing.RequestSent?.TotalMilliseconds ?? 0)
            + NonNegative(timing.TimeToFirstByte?.TotalMilliseconds ?? 0)
            + NonNegative(timing.ContentDownload?.TotalMilliseconds ?? 0);
        return sum;
    }

    private static double NonNegative(double value) => value > 0 ? value : 0;

    private static (string Text, bool Base64, bool Truncated) EncodeBody(BodyPayload body, HarExportOptions options)
    {
        var decoded = body.Decode();
        var limit = Math.Max(0, options.MaxBodyBytes);
        var truncated = decoded.Length > limit;
        var slice = decoded.Span[..Math.Min(decoded.Length, limit)];
        if (IsTextual(body.ContentType, slice))
        {
            var encoding = ResolveEncoding(body.Charset);
            return (encoding.GetString(slice), false, truncated);
        }

        return (Convert.ToBase64String(slice), true, truncated);
    }

    private static bool IsTextual(string? contentType, ReadOnlySpan<byte> bytes)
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

    private static Encoding ResolveEncoding(string? charset)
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

    private static List<KeyValuePair<string, string>> ParseCookieHeader(string? header)
    {
        var result = new List<KeyValuePair<string, string>>();
        if (string.IsNullOrWhiteSpace(header))
        {
            return result;
        }

        foreach (var part in header.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = part.Trim();
            var equals = trimmed.IndexOf('=');
            if (equals > 0)
            {
                result.Add(new KeyValuePair<string, string>(trimmed[..equals].Trim(), trimmed[(equals + 1)..].Trim()));
            }
        }

        return result;
    }

    private static List<KeyValuePair<string, string>> ParseSetCookieHeaders(HttpHeaders headers)
    {
        var result = new List<KeyValuePair<string, string>>();
        foreach (var value in headers.GetAll("Set-Cookie"))
        {
            var first = value.Split(';', 2)[0].Trim();
            var equals = first.IndexOf('=');
            if (equals > 0)
            {
                result.Add(new KeyValuePair<string, string>(first[..equals].Trim(), first[(equals + 1)..].Trim()));
            }
        }

        return result;
    }

    private static string DecodeComponent(string text)
    {
        try
        {
            return Uri.UnescapeDataString(text.Replace('+', ' '));
        }
        catch (UriFormatException)
        {
            return text;
        }
    }
}
