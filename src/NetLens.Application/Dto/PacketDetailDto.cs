namespace NetLens.Application.Dto;

using NetLens.Kernel.Models;

/// <summary>协议字段 DTO。</summary>
public sealed record FieldDto(
    string FilterName,
    string DisplayName,
    int Offset,
    int Length,
    FieldType Type,
    string DisplayValue,
    string? FilterLiteral);

/// <summary>专家信息 DTO。</summary>
public sealed record ExpertDto(
    string Id,
    string Dissector,
    ExpertSeverity Severity,
    string Summary,
    string? Detail,
    int? Offset,
    int? Length,
    string? SuggestedFilter);

/// <summary>协议树节点 DTO（递归结构）。</summary>
public sealed record ProtocolNodeDto(
    ProtocolId Id,
    string FilterName,
    string DisplayName,
    int Offset,
    int Length,
    string Summary,
    IReadOnlyList<FieldDto> Fields,
    IReadOnlyList<ProtocolNodeDto> Children,
    IReadOnlyList<ExpertDto> Experts);

/// <summary>单包详情 DTO：摘要 + 协议树 + 专家信息 + 可选分类/着色。</summary>
public sealed record PacketDetailDto(
    long Id,
    long Sequence,
    long SessionId,
    DateTimeOffset Timestamp,
    ProtocolId TopProtocol,
    ProtocolId AppProtocol,
    int CapturedLength,
    int OriginalLength,
    PacketDirection Direction,
    PacketVerdict Verdict,
    DissectionOutcome Outcome,
    ProtocolNodeDto? Root,
    IReadOnlyList<ExpertDto> Experts,
    ClassificationDto? Classification = null);

/// <summary>包分页结果 DTO：游标分页，下一页从 <see cref="NextAfterSequence"/> 之后开始。</summary>
public sealed record PacketPageDto(
    long SessionId,
    IReadOnlyList<PacketRowDto> Items,
    long? NextAfterSequence,
    bool HasMore);
