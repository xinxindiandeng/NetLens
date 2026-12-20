namespace NetLens.Modules.Flows;

using NetLens.Kernel.Models;

/// <summary>解析出的一条 HTTP/1.x 消息（请求或响应）。</summary>
public sealed record Http1Message(
    Http1MessageKind Kind,
    string Method,
    string Target,
    string Version,
    int StatusCode,
    string ReasonPhrase,
    HttpHeaders Headers,
    byte[] Body,
    bool IsBodyComplete,
    bool IsBodyTruncated,
    int ConsumedBytes);
