namespace NetLens.Application.Dto;

/// <summary>HTTP 会话列表行 DTO。</summary>
public sealed record ExchangeSummaryDto(
    long Id,
    long FlowId,
    string Protocol,
    string Method,
    string Url,
    string Host,
    string Path,
    int? StatusCode,
    string? ReasonPhrase,
    DateTimeOffset Timestamp,
    double DurationMs,
    int RequestBytes,
    int ResponseBytes,
    string? Error);
