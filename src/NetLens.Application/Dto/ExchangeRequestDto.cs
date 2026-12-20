namespace NetLens.Application.Dto;

/// <summary>HTTP 请求 DTO。</summary>
public sealed record ExchangeRequestDto(
    string Method,
    string Url,
    string HttpVersion,
    IReadOnlyList<ExchangeHeaderDto> Headers,
    string BodyPreview,
    int BodyLength,
    bool BodyTruncated,
    string? ContentType);
