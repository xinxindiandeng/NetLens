namespace NetLens.Application.Dto;

/// <summary>HTTP 响应 DTO。</summary>
public sealed record ExchangeResponseDto(
    int StatusCode,
    string ReasonPhrase,
    string HttpVersion,
    IReadOnlyList<ExchangeHeaderDto> Headers,
    string BodyPreview,
    int BodyLength,
    bool BodyTruncated,
    string? ContentType);
