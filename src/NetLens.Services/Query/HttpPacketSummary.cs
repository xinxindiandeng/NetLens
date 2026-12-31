namespace NetLens.Services.Query;

using System.Globalization;
using NetLens.Kernel.Models;

/// <summary>单包 HTTP 摘要（从解析结果提取；HTTP/1.x 文本报文与 HTTP/2 可解头部可得，未解析字段为 <c>null</c>）。</summary>
/// <param name="Method">请求方法（响应包为 <c>null</c>）。</param>
/// <param name="Host">主机（<c>Host</c> 头 / HTTP/2 <c>:authority</c>；绝对 URI 且缺 <c>Host</c> 时取 URI 主机）。</param>
/// <param name="Path">路径（含查询串；绝对 URI 时取 <c>PathAndQuery</c>）。</param>
/// <param name="Status">响应状态码（请求包为 <c>null</c>）。</param>
public sealed record HttpPacketSummary(string? Method, string? Host, string? Path, int? Status);

/// <summary>从 <see cref="DissectedPacket"/> 的 HTTP 字段提取摘要的纯函数（不伪造：无字段即返回 <c>null</c>）。</summary>
public static class HttpPacketSummaryReader
{
    /// <summary>提取 HTTP 摘要；非 HTTP 报文（既无请求方法也无响应状态码）返回 <c>null</c>。</summary>
    /// <param name="dissection">单包解析结果（可空）。</param>
    public static HttpPacketSummary? Read(DissectedPacket? dissection)
    {
        if (dissection is null)
        {
            return null;
        }

        string? method = null;
        string? uri = null;
        string? host = null;
        int? status = null;
        string? pendingH2Name = null;
        foreach (var node in dissection.Walk())
        {
            foreach (var field in node.Fields)
            {
                switch (field.FilterName)
                {
                    case "http.request.method":
                        method ??= Text(field);
                        break;
                    case "http.request.uri":
                        uri ??= Text(field);
                        break;
                    case "http.host":
                        host ??= Text(field);
                        break;
                    case "http.response.code":
                        status = ParseStatus(field, status);
                        break;
                    case "http2.header.name":
                        pendingH2Name = Text(field);
                        break;
                    case "http2.header.value":
                        var value = Text(field);
                        if (value is not null)
                        {
                            switch (pendingH2Name)
                            {
                                case ":method":
                                    method ??= value;
                                    break;
                                case ":path":
                                    uri ??= value;
                                    break;
                                case ":authority" or "host":
                                    host ??= value;
                                    break;
                                case ":status":
                                    if (status is null && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var h2Code) && h2Code is >= 100 and <= 999)
                                    {
                                        status = h2Code;
                                    }

                                    break;
                            }
                        }

                        pendingH2Name = null;
                        break;
                }
            }
        }

        if (string.IsNullOrEmpty(method) && status is null)
        {
            return null;
        }

        var absolute = !string.IsNullOrEmpty(uri)
            && Uri.TryCreate(uri, UriKind.Absolute, out var parsed)
            && (parsed.Scheme == Uri.UriSchemeHttp || parsed.Scheme == Uri.UriSchemeHttps)
                ? parsed
                : null;
        if (string.IsNullOrEmpty(host) && absolute is not null)
        {
            host = absolute.Host;
        }

        var isConnect = string.Equals(method, "CONNECT", StringComparison.OrdinalIgnoreCase);
        var path = isConnect ? null : PathOf(uri, absolute);
        return new HttpPacketSummary(
            string.IsNullOrEmpty(method) ? null : method,
            string.IsNullOrEmpty(host) ? null : host,
            path,
            status);
    }

    private static int? ParseStatus(FieldNode field, int? current)
    {
        if (current is not null)
        {
            return current;
        }

        return int.TryParse(Text(field), NumberStyles.None, CultureInfo.InvariantCulture, out var code) && code is >= 100 and <= 999
            ? code
            : null;
    }

    private static string? Text(FieldNode field)
    {
        var text = field.Value?.ToString();
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }

    private static string? PathOf(string? uri, Uri? absolute)
    {
        if (string.IsNullOrEmpty(uri))
        {
            return null;
        }

        if (absolute is not null)
        {
            return absolute.PathAndQuery;
        }

        return uri;
    }
}
