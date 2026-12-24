namespace NetLens.Modules.Proxy;

using System.Globalization;
using System.Text;
using NetLens.Kernel.Models;

/// <summary>把 HTTP/2 流状态转为 <see cref="Exchange"/>（协议 <c>http/2</c>、来源 <see cref="ExchangeOrigin.Proxy"/>）。</summary>
internal static class Http2ExchangeBuilder
{
    /// <summary>构建事务。</summary>
    /// <param name="stream">流状态。</param>
    /// <param name="connection">连接端点信息（可空）。</param>
    /// <param name="error">错误/不完整说明（完整事务为 <c>null</c>）。</param>
    public static Exchange Build(Http2Stream stream, ConnectionInfo? connection, string? error)
    {
        var requestHeaders = stream.RequestHeaders ?? [];
        var method = Header(requestHeaders, ":method") ?? "GET";
        var path = Header(requestHeaders, ":path") ?? "/";
        var scheme = Header(requestHeaders, ":scheme") ?? "https";
        var host = Header(requestHeaders, ":authority") ?? Header(requestHeaders, "host") ?? string.Empty;
        var question = path.IndexOf('?');
        var pathOnly = question >= 0 ? path[..question] : path;
        var query = question >= 0 ? path[(question + 1)..] : string.Empty;
        var request = new HttpRequestData(
            method,
            scheme,
            host,
            string.IsNullOrEmpty(pathOnly) ? "/" : pathOnly,
            query,
            "2.0",
            ToHeaders(requestHeaders),
            ToBody(stream.RequestBody, requestHeaders, stream.RequestTruncated),
            stream.RequestAt);

        HttpResponseData? response = null;
        if (stream.ResponseHeaders is { } responseHeaders)
        {
            var status = int.TryParse(
                Header(responseHeaders, ":status"),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var code)
                ? code
                : 0;
            response = new HttpResponseData(
                status,
                string.Empty,
                "2.0",
                ToHeaders(responseHeaders),
                ToBody(stream.ResponseBody, responseHeaders, stream.ResponseTruncated),
                stream.ResponseAt,
                stream.ResponseComplete);
        }

        var end = stream.ResponseCompletedAt > stream.RequestCompletedAt
            ? stream.ResponseCompletedAt
            : stream.RequestCompletedAt;
        var timing = new ExchangeTiming(
            stream.RequestAt,
            RequestSent: NonNegative(stream.RequestCompletedAt - stream.RequestAt),
            TimeToFirstByte: response is null ? null : NonNegative(stream.ResponseAt - stream.RequestAt),
            ContentDownload: response is null ? null : NonNegative(stream.ResponseCompletedAt - stream.ResponseAt),
            Total: NonNegative(end - stream.RequestAt));

        return new Exchange
        {
            StreamId = stream.StreamId,
            Protocol = "http/2",
            Origin = ExchangeOrigin.Proxy,
            Request = request,
            Response = response,
            Timing = timing,
            Connection = connection,
            Error = error,
        };
    }

    private static HttpHeaders ToHeaders(List<(string Name, string Value)> headers)
    {
        var result = new HttpHeaders();
        foreach (var (name, value) in headers)
        {
            if (!name.StartsWith(':'))
            {
                result.Set(name, value);
            }
        }

        return result;
    }

    private static BodyPayload ToBody(MemoryStream? body, List<(string Name, string Value)> headers, bool truncated)
    {
        if (body is null && headers.Count == 0)
        {
            return BodyPayload.Empty;
        }

        var contentType = Header(headers, "content-type");
        string? mediaType = null;
        string? charset = null;
        if (!string.IsNullOrEmpty(contentType))
        {
            var parts = contentType.Split(';');
            mediaType = parts[0].Trim();
            for (var i = 1; i < parts.Length; i++)
            {
                var parameter = parts[i].Trim();
                if (parameter.StartsWith("charset=", StringComparison.OrdinalIgnoreCase))
                {
                    charset = parameter["charset=".Length..].Trim().Trim('"');
                }
            }
        }

        return new BodyPayload(
            body?.ToArray() ?? [],
            mediaType,
            charset,
            Header(headers, "content-encoding"),
            BodySource.Captured,
            truncated);
    }

    private static string? Header(List<(string Name, string Value)> headers, string name)
    {
        foreach (var (key, value) in headers)
        {
            if (string.Equals(key, name, StringComparison.Ordinal))
            {
                return value;
            }
        }

        return null;
    }

    private static TimeSpan NonNegative(TimeSpan value) => value < TimeSpan.Zero ? TimeSpan.Zero : value;
}
