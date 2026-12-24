namespace NetLens.Modules.Rules;

using System.Globalization;
using System.Text;
using System.Text.Json;
using NetLens.Kernel.Models;

/// <summary>
/// 重写动作应用（<c>rewrite-request</c> / <c>rewrite-response</c>，数据驱动参数，不改动输入对象）。
/// 请求参数：<c>method</c>、<c>url</c>（或 <c>path</c>）、<c>headers</c>（对象，按名设置）、<c>headersToRemove</c>（数组）、<c>body</c>（UTF-8 文本）。
/// 响应参数：<c>statusCode</c>、<c>reasonPhrase</c>、<c>headers</c>、<c>headersToRemove</c>、<c>body</c>。
/// </summary>
internal static class RewriteActions
{
    internal const string RewriteRequestType = "rewrite-request";
    internal const string RewriteResponseType = "rewrite-response";

    /// <summary>应用请求重写动作；无变更返回 <c>false</c>。</summary>
    internal static bool TryApplyRequest(ActionDescriptor action, HttpRequestData request, out HttpRequestData result, out string? summary)
    {
        result = request;
        summary = null;
        if (action.Parameters.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        var changed = false;
        var parts = new List<string>();
        var method = request.Method;
        var scheme = request.Scheme;
        var host = request.Host;
        var path = request.Path;
        var query = request.QueryString;
        var headers = CloneHeaders(request.Headers);
        var body = request.Body;

        var newMethod = GetString(action.Parameters, "method");
        if (!string.IsNullOrEmpty(newMethod) && !string.Equals(newMethod, method, StringComparison.Ordinal))
        {
            method = newMethod;
            changed = true;
            parts.Add("method");
        }

        var url = GetString(action.Parameters, "url") ?? GetString(action.Parameters, "path");
        if (!string.IsNullOrEmpty(url) && TryApplyUrl(url, ref scheme, ref host, ref path, ref query))
        {
            changed = true;
            parts.Add("url");
        }

        if (ApplyHeaders(action.Parameters, headers))
        {
            changed = true;
            parts.Add("headers");
        }

        var newBody = GetString(action.Parameters, "body");
        if (newBody is not null)
        {
            body = BuildBody(newBody, headers.Get("Content-Type"));
            UpdateBodyHeaders(headers, body);
            changed = true;
            parts.Add("body");
        }

        if (!changed)
        {
            return false;
        }

        result = request with
        {
            Method = method,
            Scheme = scheme,
            Host = host,
            Path = path,
            QueryString = query,
            Headers = headers,
            Body = body,
        };
        summary = "rewrite-request: " + string.Join(", ", parts);
        return true;
    }

    /// <summary>应用响应重写动作；无变更返回 <c>false</c>。</summary>
    internal static bool TryApplyResponse(ActionDescriptor action, HttpResponseData response, out HttpResponseData result, out string? summary)
    {
        result = response;
        summary = null;
        if (action.Parameters.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        var changed = false;
        var parts = new List<string>();
        var status = response.StatusCode;
        var reason = response.ReasonPhrase;
        var headers = CloneHeaders(response.Headers);
        var body = response.Body;

        if (TryGetInt(action.Parameters, "statusCode", out var newStatus)
            && newStatus is >= 100 and <= 599
            && newStatus != status)
        {
            status = newStatus;
            changed = true;
            parts.Add("status");
        }

        var newReason = GetString(action.Parameters, "reasonPhrase");
        if (newReason is not null && !string.Equals(newReason, reason, StringComparison.Ordinal))
        {
            reason = newReason;
            changed = true;
            parts.Add("reason");
        }

        if (ApplyHeaders(action.Parameters, headers))
        {
            changed = true;
            parts.Add("headers");
        }

        var newBody = GetString(action.Parameters, "body");
        if (newBody is not null)
        {
            body = BuildBody(newBody, headers.Get("Content-Type"));
            UpdateBodyHeaders(headers, body);
            changed = true;
            parts.Add("body");
        }

        if (!changed)
        {
            return false;
        }

        result = response with
        {
            StatusCode = status,
            ReasonPhrase = reason,
            Headers = headers,
            Body = body,
        };
        summary = "rewrite-response: " + string.Join(", ", parts);
        return true;
    }

    private static bool TryApplyUrl(string url, ref string scheme, ref string host, ref string path, ref string query)
    {
        if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            {
                return false;
            }

            scheme = uri.Scheme;
            host = uri.IsDefaultPort ? uri.Host : uri.Authority;
            path = string.IsNullOrEmpty(uri.AbsolutePath) ? "/" : uri.AbsolutePath;
            query = uri.Query.TrimStart('?');
            return true;
        }

        if (url.StartsWith('?'))
        {
            query = url[1..];
            return true;
        }

        var normalized = url.StartsWith('/') ? url : "/" + url;
        var separator = normalized.IndexOf('?');
        if (separator >= 0)
        {
            path = normalized[..separator];
            query = normalized[(separator + 1)..];
        }
        else
        {
            path = normalized;
            query = string.Empty;
        }

        return true;
    }

    private static bool ApplyHeaders(JsonElement parameters, HttpHeaders headers)
    {
        var changed = false;
        if (TryGetProperty(parameters, "headers", out var set) && set.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in set.EnumerateObject())
            {
                if (string.IsNullOrWhiteSpace(property.Name))
                {
                    continue;
                }

                var value = property.Value.ValueKind == JsonValueKind.String
                    ? property.Value.GetString() ?? string.Empty
                    : property.Value.ToString();
                headers.Set(property.Name, value);
                changed = true;
            }
        }

        if (TryGetProperty(parameters, "headersToRemove", out var remove) && remove.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in remove.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.String)
                {
                    continue;
                }

                var name = item.GetString();
                if (!string.IsNullOrWhiteSpace(name) && headers.Remove(name))
                {
                    changed = true;
                }
            }
        }

        return changed;
    }

    private static HttpHeaders CloneHeaders(HttpHeaders source)
    {
        var clone = new HttpHeaders();
        foreach (var entry in source)
        {
            clone.Add(entry.Key, entry.Value);
        }

        return clone;
    }

    private static BodyPayload BuildBody(string text, string? contentType)
    {
        var (mediaType, charset) = SplitContentType(contentType);
        return new BodyPayload(
            Encoding.UTF8.GetBytes(text),
            mediaType,
            charset ?? "utf-8",
            contentEncoding: null,
            source: BodySource.Modified);
    }

    private static void UpdateBodyHeaders(HttpHeaders headers, BodyPayload body)
    {
        if (headers.Contains("Content-Length"))
        {
            headers.Set("Content-Length", body.RawLength.ToString(CultureInfo.InvariantCulture));
        }

        headers.Remove("Content-Encoding");
    }

    private static (string? MediaType, string? Charset) SplitContentType(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return (null, null);
        }

        var parts = value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        string? charset = null;
        foreach (var part in parts.Skip(1))
        {
            if (part.StartsWith("charset=", StringComparison.OrdinalIgnoreCase))
            {
                charset = part["charset=".Length..].Trim('"');
            }
        }

        return (parts.Length > 0 ? parts[0] : null, charset);
    }

    private static bool TryGetProperty(JsonElement obj, string name, out JsonElement value)
    {
        if (obj.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in obj.EnumerateObject())
            {
                if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    value = property.Value;
                    return true;
                }
            }
        }

        value = default;
        return false;
    }

    private static string? GetString(JsonElement obj, string name) =>
        TryGetProperty(obj, name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static bool TryGetInt(JsonElement obj, string name, out int result)
    {
        result = 0;
        return TryGetProperty(obj, name, out var value)
            && value.ValueKind == JsonValueKind.Number
            && value.TryGetInt32(out result);
    }
}
