namespace NetLens.Application.Dto;

/// <summary>HTTP 头条目 DTO（保留顺序与重复头）。</summary>
public sealed record ExchangeHeaderDto(string Name, string Value);
