namespace NetLens.Application.Dto;

/// <summary>HTTP 会话详情 DTO。</summary>
public sealed record ExchangeDetailDto(
    long Id,
    long FlowId,
    string Protocol,
    DateTimeOffset Timestamp,
    ExchangeRequestDto Request,
    ExchangeResponseDto? Response,
    double DurationMs,
    double? TimeToFirstByteMs,
    double? ContentDownloadMs,
    string? Client,
    string? Server,
    string? Error);
