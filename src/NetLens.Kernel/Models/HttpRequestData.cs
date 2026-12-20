namespace NetLens.Kernel.Models;

/// <summary>HTTP 请求模型（不可变）。</summary>
public sealed record HttpRequestData(
    string Method,
    string Scheme,
    string Host,
    string Path,
    string QueryString,
    string HttpVersion,
    HttpHeaders Headers,
    BodyPayload Body,
    DateTimeOffset Timestamp)
{
    /// <summary>由 Scheme + Host + Path + QueryString 组成的完整 URL。</summary>
    public Uri Url => BuildUrl();

    private Uri BuildUrl()
    {
        var host = string.IsNullOrEmpty(Host) ? "unknown" : Host;
        var path = string.IsNullOrEmpty(Path) ? "/" : Path;
        var query = string.IsNullOrEmpty(QueryString)
            ? string.Empty
            : QueryString.StartsWith('?') ? QueryString : "?" + QueryString;
        var text = $"{Scheme}://{host}{path}{query}";
        return Uri.TryCreate(text, UriKind.Absolute, out var uri) ? uri : new Uri($"{Scheme}://{host}/");
    }
}
