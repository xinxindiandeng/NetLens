namespace NetLens.Application.Dto;

using NetLens.Kernel.Models;

/// <summary>分类证据 DTO。</summary>
public sealed record ClassificationEvidenceDto(
    string ClassifierId,
    string Summary,
    double Confidence);

/// <summary>单包分类 DTO（含着色结果）。</summary>
public sealed record ClassificationDto(
    string PrimaryCategory,
    IReadOnlyList<string> Categories,
    string? ContentType,
    ProtocolId Protocol,
    RiskLevel Risk,
    IReadOnlyList<string> RiskTags,
    double Confidence,
    IReadOnlyList<ClassificationEvidenceDto> Evidence,
    string Source,
    string? ColorBackground,
    string? ColorForeground,
    string? ColorRuleId);
