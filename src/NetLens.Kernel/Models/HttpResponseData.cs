namespace NetLens.Kernel.Models;

/// <summary>HTTP 响应模型（不可变）。</summary>
public sealed record HttpResponseData(
    int StatusCode,
    string ReasonPhrase,
    string HttpVersion,
    HttpHeaders Headers,
    BodyPayload Body,
    DateTimeOffset Timestamp,
    bool IsComplete);
